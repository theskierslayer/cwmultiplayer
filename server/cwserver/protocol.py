"""Message format shared by the server and the mod. docs/protocol.md describes it for other languages.

Every received byte is untrusted. Any problem raises ProtocolError, and the caller disconnects the sender.
"""

import hashlib
import hmac
import math
import re
import secrets
import struct
from dataclasses import dataclass

VERSION = 1
MAGIC = b"CWMP"
MAX_FRAME = 512
NONCE_SIZE = 32
PROOF_SIZE = 32
TAG_SIZE = 16
LENGTH = struct.Struct(">H")

HELLO, JOIN, WELCOME, REJECT = 1, 2, 3, 4
MISSION, PEER_JOINED, PEER_LEFT, READY, START, STATE, PING, PONG, LEAVE = range(10, 19)

REJECT_CODE, REJECT_FULL, REJECT_VERSION, REJECT_GAME, REJECT_BUSY = 1, 2, 3, 4, 5

CODE_ALPHABET = "ABCDEFGHJKMNPQRSTVWXYZ0123456789"
CODE_LENGTH = 12
NAME = re.compile(r"[A-Za-z0-9 _.\-]{1,24}")
MISSION_NAME = re.compile(r"[A-Za-z0-9 _\-]{1,40}")


class ProtocolError(Exception):
    """The other side sent something that is not allowed."""


def new_join_code():
    """60 random bits, so a recorded handshake cannot be used to guess the code."""
    code = "".join(secrets.choice(CODE_ALPHABET) for _ in range(CODE_LENGTH))
    return "-".join(code[i:i + 4] for i in range(0, CODE_LENGTH, 4))


def code_key(code):
    plain = code.replace("-", "").replace(" ", "").upper()
    return hashlib.sha256(b"CWMP code" + plain.encode("ascii")).digest()


def _mac(key, *parts):
    return hmac.new(key, b"".join(parts), hashlib.sha256).digest()


@dataclass(frozen=True)
class Join:
    version: int
    nonce: bytes
    name: str
    game_code: bytes  # identifies Assembly-CSharp.dll, 16 bytes
    game_data: bytes  # hash over the mod-sensitive data files, 32 bytes
    proof: bytes
    signed: bytes  # everything before the proof


_JOIN_HEAD = struct.Struct(">4sH32s16s32sB")


def pack_hello(server_nonce):
    return MAGIC + struct.pack(">H", VERSION) + server_nonce


def pack_join(key, server_nonce, nonce, name, game_code, game_data, version=VERSION):
    raw = name.encode("ascii")
    signed = _JOIN_HEAD.pack(MAGIC, version, nonce, game_code, game_data, len(raw)) + raw
    return signed + _mac(key, b"join", server_nonce, signed)


def unpack_join(body):
    if len(body) < _JOIN_HEAD.size + PROOF_SIZE:
        raise ProtocolError("join message too short")
    magic, version, nonce, game_code, game_data, name_size = _JOIN_HEAD.unpack_from(body)
    if magic != MAGIC:
        raise ProtocolError("not a Cold Waters multiplayer client")
    if len(body) != _JOIN_HEAD.size + name_size + PROOF_SIZE:
        raise ProtocolError("join message has the wrong size")
    signed, proof = body[:-PROOF_SIZE], body[-PROOF_SIZE:]
    try:
        name = signed[_JOIN_HEAD.size:].decode("ascii")
    except UnicodeDecodeError:
        raise ProtocolError("player name has characters that are not allowed") from None
    if not NAME.fullmatch(name):
        raise ProtocolError("player name has characters that are not allowed")
    return Join(version, nonce, name, game_code, game_data, proof, signed)


def join_proof_ok(key, server_nonce, join):
    return hmac.compare_digest(_mac(key, b"join", server_nonce, join.signed), join.proof)


def welcome_proof(key, server_nonce, client_nonce):
    """Shows the client that the server knows the code too."""
    return _mac(key, b"welcome", server_nonce, client_nonce)


class Channel:
    """Seals and opens messages after the handshake.

    The tag covers a counter that is never sent, so a forged, repeated, dropped or reordered message fails.
    """

    def __init__(self, key, server_nonce, client_nonce, is_server):
        to_server = _mac(key, b"to server", server_nonce, client_nonce)
        to_client = _mac(key, b"to client", server_nonce, client_nonce)
        self._send_key, self._receive_key = (to_client, to_server) if is_server else (to_server, to_client)
        self._sent = self._received = 0

    def seal(self, kind, body=b""):
        plain = bytes([kind]) + body
        tag = _mac(self._send_key, struct.pack(">Q", self._sent), plain)[:TAG_SIZE]
        self._sent += 1
        return frame(plain + tag)

    def open(self, payload):
        if len(payload) < 1 + TAG_SIZE:
            raise ProtocolError("message too short")
        plain, tag = payload[:-TAG_SIZE], payload[-TAG_SIZE:]
        expected = _mac(self._receive_key, struct.pack(">Q", self._received), plain)[:TAG_SIZE]
        if not hmac.compare_digest(expected, tag):
            raise ProtocolError("message failed its authenticity check")
        self._received += 1
        return plain[0], plain[1:]


def frame(payload):
    if not 0 < len(payload) <= MAX_FRAME:
        raise ValueError("payload size")
    return LENGTH.pack(len(payload)) + payload


async def read_frame(reader):
    """Reads one message. The size is checked before any of the body is read."""
    size, = LENGTH.unpack(await reader.readexactly(LENGTH.size))
    if not 0 < size <= MAX_FRAME:
        raise ProtocolError(f"message size {size} is not allowed")
    return await reader.readexactly(size)


@dataclass(frozen=True)
class State:
    """Where a sub is. Positions use the game's units: 1 is about 75 yards and sea level is y = 1000."""

    time_ms: int
    x: float
    y: float
    z: float
    pitch: float
    heading: float
    roll: float
    speed: float  # the game's shipSpeed.z, a tenth of the speed in knots
    telegraph: int
    cavitating: bool


_STATE = struct.Struct(">I7fbB")
_LIMITS = (("x", -5000, 5000), ("y", 900, 1001), ("z", -5000, 5000), ("pitch", -360, 360),
           ("heading", -360, 360), ("roll", -360, 360), ("speed", -3, 7), ("telegraph", -1, 10))


def pack_state(s):
    return _STATE.pack(s.time_ms, s.x, s.y, s.z, s.pitch, s.heading, s.roll, s.speed, s.telegraph, s.cavitating)


def unpack_state(body):
    if len(body) != _STATE.size:
        raise ProtocolError("position message has the wrong size")
    values = _STATE.unpack(body)
    if values[-1] > 1:
        raise ProtocolError("position message has a bad flag")
    state = State(*values[:-1], bool(values[-1]))
    for name, low, high in _LIMITS:
        value = getattr(state, name)
        if not math.isfinite(value) or not low <= value <= high:
            raise ProtocolError(f"position message has {name} out of range")
    return state


@dataclass(frozen=True)
class Spawn:
    x: float
    z: float
    depth_ft: float
    heading: float


@dataclass(frozen=True)
class Mission:
    """The one setup that both games load. The first spawn is the receiving player's own."""

    name: str
    seed: int
    own: Spawn
    other: Spawn


def pack_mission(m):
    raw = m.name.encode("ascii")
    spawns = [value for s in (m.own, m.other) for value in (s.x, s.z, s.depth_ft, s.heading)]
    return struct.pack(">I8fB", m.seed, *spawns, len(raw)) + raw


def pack_name(name):
    return name.encode("ascii")
