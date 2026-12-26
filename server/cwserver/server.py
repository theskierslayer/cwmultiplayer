"""The 1v1 match server. It has no window of its own, so it can be tested and run without one."""

import asyncio
import contextlib
import math
import secrets
import socket
import time
from collections import OrderedDict
from dataclasses import dataclass

from . import protocol as p

HANDSHAKE_SECONDS = 5
IDLE_SECONDS = 15
MAX_PENDING = 8
MAX_WRONG_CODES = 5
WRONG_CODE_WINDOW = 60
MAX_TRACKED_ADDRESSES = 1000
MESSAGES_PER_SECOND = 60
MESSAGE_BURST = 120
MAX_UNSENT_BYTES = 64 * 1024
PLAYERS = 2
YARDS_PER_UNIT = 75.13


@dataclass(frozen=True)
class Settings:
    port: int
    code: str
    mission: str
    distance_yards: int = 15000
    depth_ft: int = 300
    host: str = "0.0.0.0"

    def __post_init__(self):
        if not 0 <= self.port <= 65535:
            raise ValueError("The port must be between 1 and 65535.")
        if not p.MISSION_NAME.fullmatch(self.mission):
            raise ValueError("The mission name may only use letters, digits, spaces, - and _ (40 at most).")
        if not 2000 <= self.distance_yards <= 60000:
            raise ValueError("The starting distance must be between 2000 and 60000 yards.")
        if not 60 <= self.depth_ft <= 1000:
            raise ValueError("The starting depth must be between 60 and 1000 feet.")


class RateLimit:
    def __init__(self, rate=MESSAGES_PER_SECOND, burst=MESSAGE_BURST, clock=time.monotonic):
        self._rate, self._burst, self._clock = rate, burst, clock
        self._tokens, self._last = burst, clock()

    def allow(self):
        now = self._clock()
        self._tokens = min(self._burst, self._tokens + (now - self._last) * self._rate)
        self._last = now
        if self._tokens < 1:
            return False
        self._tokens -= 1
        return True


class WrongCodes:
    """Slows down guessing. Remembers a limited number of addresses for a limited time."""

    def __init__(self, clock=time.monotonic):
        self._clock = clock
        self._entries = OrderedDict()  # address: (count, window end)

    def blocked(self, address):
        count, end = self._entries.get(address, (0, 0))
        return count >= MAX_WRONG_CODES and self._clock() < end

    def add(self, address):
        now = self._clock()
        count, end = self._entries.pop(address, (0, 0))
        if now >= end:
            count, end = 0, now + WRONG_CODE_WINDOW
        self._entries[address] = (count + 1, end)
        if len(self._entries) > MAX_TRACKED_ADDRESSES:
            self._entries.popitem(last=False)


class Player:
    def __init__(self, slot, join, channel, writer):
        self.slot, self.name = slot, join.name
        self.game = (join.game_code, join.game_data)
        self.ready = False
        self._channel, self._writer = channel, writer

    def send(self, kind, body=b""):
        if self._writer.is_closing():
            return
        if self._writer.transport.get_write_buffer_size() > MAX_UNSENT_BYTES:
            self._writer.transport.abort()  # Too slow to keep up. Its own read loop then cleans up.
            return
        self._writer.write(self._channel.seal(kind, body))


class MatchServer:
    """Call start and stop from one event loop. `log` gets text, `changed` gets the list of player names."""

    def __init__(self, settings, log, changed=lambda names: None):
        self.settings = settings
        self._log, self._changed = log, changed
        self._key = p.code_key(settings.code)
        self._players = [None] * PLAYERS
        self._pending = 0
        self._wrong_codes = WrongCodes()
        self._tasks = set()
        self._server = None
        self._running = False  # a match has started
        self._setup = None

    @property
    def port(self):
        return self._server.sockets[0].getsockname()[1]

    async def start(self):
        self._server = await asyncio.start_server(self._connection, self.settings.host, self.settings.port,
                                                  limit=2 * p.MAX_FRAME)
        self._log(f"Server started on port {self.port}. Waiting for two players.")

    async def stop(self):
        self._server.close()
        for task in list(self._tasks):
            task.cancel()
        await asyncio.gather(*self._tasks, return_exceptions=True)
        self._log("Server stopped.")

    async def _connection(self, reader, writer):
        task = asyncio.current_task()
        self._tasks.add(task)
        address = writer.get_extra_info("peername", ("unknown",))[0]
        player = None
        try:
            player, channel = await self._admit(reader, writer, address)
            if player:
                await self._play(player, channel, reader)
        except p.ProtocolError as e:
            self._log(f"Disconnected {player.name if player else address}: {e}.")
        except TimeoutError:
            self._log(f"Disconnected {player.name if player else address}: no answer.")
        except (asyncio.IncompleteReadError, OSError):
            pass  # The other side closed the connection.
        except asyncio.CancelledError:
            pass  # The server is stopping, and this task is finished either way.
        finally:
            if player:
                self._remove(player)
            writer.close()
            self._tasks.discard(task)

    async def _admit(self, reader, writer, address):
        """Runs the handshake. Returns (player, channel), or (None, None) after a refusal."""
        if self._pending >= MAX_PENDING or self._wrong_codes.blocked(address):
            return await self._refuse(writer, p.REJECT_BUSY)
        self._pending += 1
        try:
            async with asyncio.timeout(HANDSHAKE_SECONDS):
                nonce = secrets.token_bytes(p.NONCE_SIZE)
                writer.write(p.frame(bytes([p.HELLO]) + p.pack_hello(nonce)))
                payload = await p.read_frame(reader)
                if payload[0] != p.JOIN:
                    raise p.ProtocolError("expected a join message")
                join = p.unpack_join(payload[1:])
                if join.version != p.VERSION:
                    self._log(f"{address} uses a different version of the mod.")
                    return await self._refuse(writer, p.REJECT_VERSION)
                if not p.join_proof_ok(self._key, nonce, join):
                    self._wrong_codes.add(address)
                    self._log(f"{address} used a wrong join code.")
                    return await self._refuse(writer, p.REJECT_CODE)
                reason = self._check_seat(join)
                if reason:
                    return await self._refuse(writer, reason)
        finally:
            self._pending -= 1
        # No await between the seat check and taking the seat, so two players cannot get the same one.
        slot = self._players.index(None)
        channel = p.Channel(self._key, nonce, join.nonce, is_server=True)
        player = Player(slot, join, channel, writer)
        self._players[slot] = player
        with contextlib.suppress(OSError):
            writer.get_extra_info("socket").setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        writer.write(p.frame(bytes([p.WELCOME, slot]) + p.welcome_proof(self._key, nonce, join.nonce)))
        self._log(f"{player.name} joined.")
        self._players_changed()
        if None not in self._players:
            self._new_match()
        return player, channel

    def _check_seat(self, join):
        if None not in self._players:
            self._log(f"{join.name} could not join: the match is full.")
            return p.REJECT_FULL
        for other in self._players:
            if other and other.game != (join.game_code, join.game_data):
                self._log(f"{join.name} could not join: their game or mods differ from {other.name}'s.")
                return p.REJECT_GAME
        return None

    @staticmethod
    async def _refuse(writer, reason):
        writer.write(p.frame(bytes([p.REJECT, reason])))
        with contextlib.suppress(TimeoutError):
            async with asyncio.timeout(1):
                await writer.drain()
        return None, None

    def _new_match(self):
        first, second = self._players
        self._setup = self._place_players()
        for player, other in ((first, second), (second, first)):
            player.ready = False
            player.send(p.PEER_JOINED, p.pack_name(other.name))
            player.send(p.MISSION, p.pack_mission(self._setup[player.slot]))
        self._log(f"Both players are here. Loading {self.settings.mission}.")

    def _place_players(self):
        """Both start the chosen distance apart on a random line through the map centre, on random headings."""
        angle = secrets.randbelow(360)
        half = self.settings.distance_yards / YARDS_PER_UNIT / 2
        x, z = half * math.sin(math.radians(angle)), half * math.cos(math.radians(angle))
        spawns = [p.Spawn(side * x, side * z, self.settings.depth_ft, secrets.randbelow(360)) for side in (1, -1)]
        seed = secrets.randbits(31)
        return [p.Mission(self.settings.mission, seed, spawns[i], spawns[1 - i]) for i in range(PLAYERS)]

    async def _play(self, player, channel, reader):
        limit = RateLimit()
        while True:
            async with asyncio.timeout(IDLE_SECONDS):
                payload = await p.read_frame(reader)
            if not limit.allow():
                raise p.ProtocolError("too many messages")
            kind, body = channel.open(payload)
            if kind == p.STATE:
                p.unpack_state(body)
                other = self._players[1 - player.slot]
                if self._running and other:
                    other.send(p.STATE, body)
                continue
            if body:
                raise p.ProtocolError("message has unexpected content")
            if kind == p.PING:
                player.send(p.PONG)
            elif kind == p.READY:
                self._ready(player)
            elif kind == p.LEAVE:
                return
            else:
                raise p.ProtocolError(f"unknown message type {kind}")

    def _ready(self, player):
        if self._setup is None or self._running:
            raise p.ProtocolError("ready message at the wrong time")
        player.ready = True
        if all(other and other.ready for other in self._players):
            self._running = True
            for other in self._players:
                other.send(p.START)
            self._log("Match started.")

    def _remove(self, player):
        self._players[player.slot] = None
        self._running = False
        self._setup = None
        self._log(f"{player.name} left.")
        other = self._players[1 - player.slot]
        if other:
            other.ready = False
            other.send(p.PEER_LEFT)
        self._players_changed()

    def _players_changed(self):
        self._changed([player.name for player in self._players if player])
