import asyncio
import math
import random
import secrets
import struct
from dataclasses import replace

import pytest

from cwserver import protocol as p
from cwserver import server as s

CODE = "ABCD-EFGH-JKMN"
GAME = (b"g" * 16, b"d" * 32)
STATE = p.State(1234, 10.5, 998.0, -20.25, 1.0, 218.0, 0.0, 1.5, 3, True)


class Client:
    """A minimal player, written against the documented message format."""

    async def connect(self, port):
        self.reader, self.writer = await asyncio.open_connection("127.0.0.1", port)
        payload = await self.read()
        self.first = payload
        if payload[0] == p.HELLO:
            assert payload[1:5] == p.MAGIC
            self.server_nonce = payload[7:]
        return self

    async def read(self):
        async with asyncio.timeout(3):
            return await p.read_frame(self.reader)

    async def join(self, name="Frank", code=CODE, game=GAME, version=p.VERSION):
        key, nonce = p.code_key(code), secrets.token_bytes(32)
        self.writer.write(p.frame(bytes([p.JOIN]) + p.pack_join(key, self.server_nonce, nonce, name, *game, version)))
        answer = await self.read()
        if answer[0] == p.WELCOME:
            assert answer[2:] == p.welcome_proof(key, self.server_nonce, nonce)
            self.channel = p.Channel(key, self.server_nonce, nonce, is_server=False)
        return answer

    def send(self, kind, body=b""):
        message = self.channel.seal(kind, body)
        self.writer.write(message)
        return message

    async def receive(self):
        return self.channel.open(await self.read())

    async def closed(self):
        """True if the server closes the connection, whatever it sent before that."""
        try:
            async with asyncio.timeout(3):
                while await self.reader.read(4096):
                    pass
        except ConnectionError:
            pass
        except TimeoutError:
            return False
        return True


def run(test, **settings):
    async def body():
        log = []
        server = s.MatchServer(s.Settings(0, CODE, "The Duel", host="127.0.0.1", **settings), log.append)
        await server.start()
        try:
            await test(server, log)
        finally:
            await server.stop()
    asyncio.run(body())


async def pair(server):
    a, b = await Client().connect(server.port), await Client().connect(server.port)
    assert (await a.join("Frank"))[:2] == bytes([p.WELCOME, 0])
    assert (await b.join("Friend"))[:2] == bytes([p.WELCOME, 1])
    assert await a.receive() == (p.PEER_JOINED, b"Friend")
    assert await b.receive() == (p.PEER_JOINED, b"Frank")
    return a, b, await a.receive(), await b.receive()


async def started(server):
    a, b, _, _ = await pair(server)
    a.send(p.READY)
    b.send(p.READY)
    assert (await a.receive())[0] == p.START
    assert (await b.receive())[0] == p.START
    return a, b


def test_two_players_get_one_setup_and_see_each_other():
    async def test(server, log):
        a, b, (kind_a, mission_a), (kind_b, mission_b) = await pair(server)
        assert kind_a == kind_b == p.MISSION
        va, vb = struct.unpack_from(">I8fB", mission_a), struct.unpack_from(">I8fB", mission_b)
        assert va[0] == vb[0]
        assert va[1:5] == vb[5:9] and va[5:9] == vb[1:5]
        assert math.dist(va[1:3], va[5:7]) * s.YARDS_PER_UNIT == pytest.approx(15000, rel=1e-4)
        assert mission_a.endswith(b"\x08The Duel")
        a.send(p.READY)
        b.send(p.READY)
        assert (await a.receive())[0] == p.START
        assert (await b.receive())[0] == p.START
        for sender, receiver in ((a, b), (b, a)):
            sender.send(p.STATE, p.pack_state(STATE))
            kind, body = await receiver.receive()
            assert kind == p.STATE and p.unpack_state(body) == STATE
        a.send(p.PING)
        assert (await a.receive())[0] == p.PONG
    run(test)


def test_leaving_frees_the_seat_and_a_new_match_can_start():
    async def test(server, log):
        a, b = await started(server)
        b.send(p.LEAVE)
        assert (await a.receive())[0] == p.PEER_LEFT
        c = await Client().connect(server.port)
        assert (await c.join("Other"))[:2] == bytes([p.WELCOME, 1])
        assert await a.receive() == (p.PEER_JOINED, b"Other")
        assert (await a.receive())[0] == p.MISSION
    run(test)


def test_refusals():
    async def test(server, log):
        async def answer(**arguments):
            client = await Client().connect(server.port)
            result = await client.join(**arguments)
            assert result[0] != p.REJECT or await client.closed()
            return result, client
        assert (await answer(code="WRON-GCOD-E000"))[0] == bytes([p.REJECT, p.REJECT_CODE])
        assert (await answer(version=99))[0] == bytes([p.REJECT, p.REJECT_VERSION])
        _, a = await answer()
        assert (await answer(game=(b"x" * 16, GAME[1])))[0] == bytes([p.REJECT, p.REJECT_GAME])
        _, b = await answer(name="Friend")
        assert (await answer(name="Third"))[0] == bytes([p.REJECT, p.REJECT_FULL])
        assert not any(CODE in line for line in log)
    run(test)


def test_code_guessing_is_blocked():
    async def test(server, log):
        for _ in range(s.MAX_WRONG_CODES):
            await (await Client().connect(server.port)).join(code="WRON-GCOD-E000")
        blocked = await Client().connect(server.port)
        assert blocked.first == bytes([p.REJECT, p.REJECT_BUSY])
    run(test)


def test_wrong_code_memory_is_limited_and_expires():
    now = [0.0]
    wrong = s.WrongCodes(lambda: now[0])
    for i in range(s.MAX_TRACKED_ADDRESSES * 2):
        wrong.add(str(i))
    assert len(wrong._entries) == s.MAX_TRACKED_ADDRESSES
    for _ in range(s.MAX_WRONG_CODES):
        wrong.add("a")
    assert wrong.blocked("a")
    now[0] = s.WRONG_CODE_WINDOW + 1
    assert not wrong.blocked("a")


def test_silent_and_excess_connections(monkeypatch):
    monkeypatch.setattr(s, "HANDSHAKE_SECONDS", 0.5)

    async def test(server, log):
        silent = [await Client().connect(server.port) for _ in range(s.MAX_PENDING)]
        extra = await Client().connect(server.port)
        assert extra.first == bytes([p.REJECT, p.REJECT_BUSY])
        assert all([await c.closed() for c in silent])
        assert (await (await Client().connect(server.port)).join())[0] == p.WELCOME
    run(test)


def test_idle_player_is_dropped(monkeypatch):
    monkeypatch.setattr(s, "IDLE_SECONDS", 0.3)

    async def test(server, log):
        client = await Client().connect(server.port)
        await client.join()
        assert await client.closed()
    run(test)


@pytest.mark.parametrize("raw", [b"\x00\x00", b"\xff\xff" + b"A" * 2000, b"\x02\x01" + b"A" * 513])
def test_bad_sizes_disconnect_before_the_body_is_read(raw):
    async def test(server, log):
        client = await Client().connect(server.port)
        client.writer.write(raw)
        assert await client.closed()
        assert any("is not allowed" in line for line in log)
    run(test)


def _altered(message):
    return message[:-1] + bytes([message[-1] ^ 1])


@pytest.mark.parametrize("attack", ["forged", "replayed", "unknown", "extra content", "flood", "early ready twice"])
def test_a_bad_player_is_removed_and_the_other_stays(attack):
    async def test(server, log):
        a, b = await started(server)
        if attack == "forged":
            a.writer.write(_altered(a.channel.seal(p.PING)))
        elif attack == "replayed":
            a.writer.write(a.send(p.PING))
        elif attack == "unknown":
            a.send(200)
        elif attack == "extra content":
            a.send(p.PING, b"x")
        elif attack == "flood":
            for _ in range(s.MESSAGE_BURST * 2):
                a.send(p.PING)
        else:
            a.send(p.READY)
        assert await a.closed()
        assert (await b.receive())[0] == p.PEER_LEFT
        b.send(p.PING)
        assert (await b.receive())[0] == p.PONG
    run(test)


@pytest.mark.parametrize("change", [
    {"x": math.nan}, {"y": math.inf}, {"z": -math.inf}, {"x": 5001.0}, {"y": 0.0}, {"speed": 50.0},
    {"telegraph": 100}, {"heading": 1e30}])
def test_bad_positions_never_reach_the_other_player(change):
    async def test(server, log):
        a, b = await started(server)
        a.send(p.STATE, p.pack_state(replace(STATE, **change)))
        assert await a.closed()
        assert (await b.receive())[0] == p.PEER_LEFT
    run(test)


@pytest.mark.parametrize("name", ["", "a\nb", "../../x", "x" * 25, "<b>"])
def test_bad_names_are_refused(name):
    async def test(server, log):
        client = await Client().connect(server.port)
        client.writer.write(p.frame(bytes([p.JOIN]) + p.pack_join(
            p.code_key(CODE), client.server_nonce, bytes(32), name, *GAME)))
        assert await client.closed()
        assert not any(name and name in line for line in log)
    run(test)


def test_a_player_who_stops_reading_is_dropped(monkeypatch):
    monkeypatch.setattr(s, "MAX_UNSENT_BYTES", 0)

    async def test(server, log):
        a, b = await started(server)
        player = server._players[1]
        # Fill the network buffers, which the operating system keeps outside our limit.
        for _ in range(200_000):
            if player._writer.is_closing():
                break
            player.send(p.STATE, p.pack_state(STATE))
        assert player._writer.is_closing()
        assert (await a.receive())[0] == p.PEER_LEFT
    run(test)


def test_random_garbage_only_raises_protocol_errors():
    rng = random.Random(1)
    channel = p.Channel(bytes(32), bytes(32), bytes(32), is_server=True)
    good_join = p.pack_join(bytes(32), bytes(32), bytes(32), "Frank", *GAME)
    good_state = p.pack_state(STATE)
    for _ in range(30_000):
        noise = rng.randbytes(rng.randrange(0, p.MAX_FRAME))
        changed_join, changed_state = bytearray(good_join), bytearray(good_state)
        changed_join[rng.randrange(len(good_join))] = rng.randrange(256)
        changed_state[rng.randrange(len(good_state))] = rng.randrange(256)
        for reader, data in ((p.unpack_join, noise), (p.unpack_state, noise), (channel.open, noise),
                             (p.unpack_join, bytes(changed_join)), (p.unpack_state, bytes(changed_state))):
            try:
                reader(data)
            except p.ProtocolError:
                pass


def test_random_garbage_on_the_wire_leaves_the_server_working():
    async def test(server, log):
        rng = random.Random(2)
        for _ in range(200):
            client = await Client().connect(server.port)
            client.writer.write(rng.randbytes(rng.randrange(1, 1500)))
            client.writer.write_eof()
            assert await client.closed()
        a, b = await started(server)
    run(test)


@pytest.mark.parametrize("bad", [{"port": 70000}, {"mission": "../x"}, {"mission": ""}, {"distance_yards": 1},
                                 {"depth_ft": 5000}])
def test_bad_settings_are_refused(bad):
    with pytest.raises(ValueError):
        s.Settings(**{"port": 1, "code": CODE, "mission": "The Duel", **bad})


def test_join_codes():
    codes = {p.new_join_code() for _ in range(100)}
    assert len(codes) == 100
    assert p.code_key(CODE) == p.code_key(" abcdefghjkmn ")
