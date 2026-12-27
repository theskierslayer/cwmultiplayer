# Network messages

This describes protocol version 11, used since mod version 0.17.0. The code is in `mod/net`: `Wire.cs`, `Modpacks.cs`, `Lobby.cs`, `Combat.cs` and
`Session.cs`. If this page and the code disagree, the code is right, so please correct the page.

- [Transport](#transport)
- [Joining](#joining)
- [Reconnecting](#reconnecting)
- [Protection after joining](#protection-after-joining)
- [Message types](#message-types)
- [Limits](#limits)
- [Join code](#join-code)
- [Steam lobby](#steam-lobby)
- [Changing the format](#changing-the-format)

All numbers are little-endian, and "float" is a 32-bit IEEE number. Positions use the game's units: 1 is about 75 yards, sea level is
y = 1000, and speed is a tenth of the knots.

## Transport

A message is at most 512 bytes (`Wire.MaxMessage`), including its type byte and tag. An `ILink` carries whole messages in order.

| Link | How it carries a message |
|---|---|
| `TcpLink` | A 2-byte size, then the message. The size is checked before the message is read. |
| `SteamLink` | One reliable Steam P2P packet per message, on channel 0. |

## Joining

The first byte of every message is its type. The guest speaks first.

| Step | Sender | Type | Content |
|---|---|---|---|
| 1 | Guest | `Hello` (1) | `CWMP` in ASCII, protocol version (2 bytes), guest nonce (32 bytes) |
| 2 | Host | `Challenge` (2) | Host nonce (32 bytes) |
| 3 | Guest | `Join` (3) | Resume proof (32 bytes, all zeros for a new player), identity and proof |
| 4 | Host | `Welcome` (4) | Identity and proof |

Instead of step 2 or 4, the host can send `Reject` (5) with one byte for the reason, and close:

| Byte | Reason |
|---|---|
| 1 | Wrong secret |
| 2 | Session full |
| 3 | Other protocol version |
| 4 | Other game code |
| 5 | Other game data |
| 6 | Too late to reconnect |

For reasons 4 and 5, the guest has already proven that it knows the secret. The host's identity and proof then follow the reason, so that both players
can be told which modpacks differ.

An identity is:

| Bytes | Content |
|---|---|
| 16 | Module ID of the loaded `Assembly-CSharp.dll`. It differs between game versions and DotMod. |
| 32 | SHA-256 over the game's data files (`GameFiles.cs`) |
| 1 | Length of the player name, 1 to 24 |
| 1 to 24 | Player name: English letters, digits, space, `_`, `-` and `.` |
| 1 | Number of modpacks, at most 6 |
| 11 to 58 each | The modpacks |
| 32 | Proof |

A modpack is:

| Bytes | Content |
|---|---|
| 1 | Length of the name, 1 to 24 |
| 1 to 24 | Name, with the same characters as a player name |
| 1 | Length of the detail, 0 to 24 |
| 0 to 24 | Detail: its version, or how many ships and subs it has |
| 8 | Start of the SHA-256 over its files |

The modpacks only explain a difference. The host decides by the game code and game data.

The key and proofs are HMAC-SHA256, where `|` joins bytes:

```
key   = HMAC(secret, "CWMP session")
proof = HMAC(key, "Join", "Welcome" or "Reject" | host nonce | guest nonce | identity without the proof)
```

The secret itself is never sent over this connection. The host checks, in this order: the proof, the resume proof, whether the seat is free, the game
code, then the game data. The guest checks the host's proof too.

## Reconnecting

When the connection is lost, the guest calls again and goes through the same steps, with new nonces. The host keeps the seat for 60 seconds. The guest shows that it is the
same player with the resume proof in its `Join`:

```
resume key   = HMAC(key, "resume key" | host nonce | guest nonce), with the nonces of the first time
resume proof = HMAC(resume key, "resume" | host nonce | guest nonce), with the new nonces
```

- If the resume proof is right, the old session goes on over the new link, with new keys and with counters from 0.
- If it is neither right nor all zeros, the host answers with reason 6.
- Through Steam, the new `Hello` can arrive on the link that the host still thinks is fine. The host then treats that link as lost and starts the joining steps on it.

**What is sent again.** Each side counts the messages it has received, except `State`, `Weapons`, `Enemies`, `Ping` and `Leave`, and tells the other side the number in every
`Ping`. The sender keeps those messages until they are confirmed. Right after a reconnect both sides send a `Ping`, and then everything the other side does not have yet, in the
old order.

## Protection after joining

Every later message is encrypted and ends in a 16-byte tag. Both are made with HMAC-SHA256:

```
tag key  = HMAC(key, "to host" or "to guest" | host nonce | guest nonce)
mask key = HMAC(key, "mask to host" or "mask to guest" | host nonce | guest nonce)
mask     = HMAC(mask key, "mask" | counter (8 bytes) | block (4 bytes)) for each block of 32 bytes, from 0
hidden   = type and content, XOR mask
tag      = HMAC(tag key, "message" | counter (8 bytes) | hidden), first 16 bytes
message  = hidden | tag
```

Each direction counts its messages from 0. The counter is not sent, so a forged, repeated, missing or reordered message fails the check
and ends the session. The tag is checked before anything is decrypted.

The messages of [joining](#joining) are signed but not encrypted, so names, lists of modpacks and the fingerprints of the game files can be read on the way.

## Message types

| Type | Number | Sent | Content |
|---|---|---|---|
| `Mission` | 10 | When the sender enters or leaves a mission, and on connecting | Mission number (4 bytes). 0 means none, and -1 one that cannot be shared. |
| `State` | 11 | Every 0.1 s in the same mission | The sender's sub |
| `Ping` | 12 | Every 2 s, and right after a reconnect | How many messages the sender has received that are [sent again](#reconnecting) if they get lost (4 bytes) |
| `Leave` | 13 | When the sender leaves the session | Nothing |
| `Weapons` | 14 | With every `State` | All torpedoes, decoys and missiles that the sender's game steers |
| `WeaponGone` | 15 | When a weapon of the receiver ends in the sender's game | Weapon ID (2), whether it hit (1) |
| `Countermeasure` | 16 | When the sender, or an enemy its game commands, drops a noisemaker or leaves a knuckle | Type (2), x, y, z (floats) |
| `Damage` | 17 | Every 2 s, and at once when sinking | Damage from 0 to 1 (float), whether it is sinking (1) |
| `Lobby` | 18 | When the sender's lobby state changes | See below |
| `Start` | 19 | Host only, when the host starts the battle | Nothing. It means the battle in the last `Lobby` message. |
| `Enemies` | 20 | Every 0.2 s in a shared campaign battle | See below |
| `BattleWon` | 21 | Guest only, when every enemy of a shared campaign battle is sunk | Number of the battle (1 byte) |
| `Suggestion` | 22 | Guest only, when its player suggests another map or conditions | See below |
| `Answer` | 23 | Host only, when its player answers the suggestion | Whether it was accepted (1 byte, 0 or 1) |
| `Marker` | 24 | When the sender marks the map in a shared campaign battle | See below |

Mission numbers are 1000 plus the number of a single mission, 2000 plus that of a training mission, 3000 plus the map of a lobby duel, or
5000 plus the number of a shared campaign battle.
`State`, `Weapons`, `Enemies` and the four combat events (`WeaponGone`, `Countermeasure`, `Damage` and `Marker`) are ignored while the sender has not announced a mission.

### State, 34 bytes

| Bytes | Field | Allowed |
|---|---|---|
| 0-3 | Sender's clock in milliseconds | Any |
| 4-15 | x, y, z | x and z from -5000 to 5000, y from 900 to 1001 |
| 16-27 | Pitch, heading, roll in degrees | -360 to 360 |
| 28-31 | Speed | -3 to 7 |
| 32 | Telegraph (signed) | 0 to 6 |
| 33 | Flags: 1 cavitating, 2 active sonar | 0 to 3 |

### Weapons, 29 bytes each, at most 16

| Bytes | Field | Allowed |
|---|---|---|
| 0-1 | Weapon ID, chosen by its owner | Unique in the message |
| 2-3 | Type, the game's own weapon number | Checked against the game's list before use |
| 4-15 | x, y, z | x and z as in `State`, y from 900 to 2000 |
| 16-23 | Pitch, heading | -360 to 360 |
| 24-27 | Speed in game units per second | 0 to 40 |
| 28 | Flags: 1 searching, 2 homing on the receiver, 4 passive, 8 fired by a computer enemy | 0 to 15 |

The list is always complete. A weapon that is missing from it has ended. A missile's copy may fly on for up to a second, because the
receiver's game decides whether it hits. A torpedo that a missile drops is a new weapon with its own ID, from the moment it is in the water.

### Enemies, 5 bytes and 36 for each enemy, at most 8

In a shared campaign battle, each enemy is commanded by one of the two games. The host decides which. Each game reports the enemies it commands,
and every sunk one.

| Bytes | Field | Allowed |
|---|---|---|
| 0 | One bit for each enemy that the guest's game commands | 0 when the guest sends it |
| 1-4 | Sender's clock in milliseconds | Any |

Then for each enemy:

| Bytes | Field | Allowed |
|---|---|---|
| 0 | Place in the battle's list of enemies | 0 to 7, each once |
| 1-30 | Bytes 4 to 33 of a `State` | As in `State` |
| 31-34 | Damage | 0 to 1 |
| 35 | Whether it is sinking | 0 or 1 |

### Lobby, 24 bytes

| Bytes | Field |
|---|---|
| 0-1 | Map: its number in the game's list of single missions, or 0 for none yet |
| 2, 3, 4, 5 | Place of the time, weather, sea and sonar layer in their lists |
| 6-9 | Seed for the sonar conditions, so both games roll the same |
| 10 | Number of the campaign battle, or 0 for a duel |
| 11 | Battles in the campaign, at most 20 |
| 12 | Difficulty, 0 to 3 |
| 13 | Number of enemies, at most 8. 0 for a duel, and only then. |
| 14-21 | Place of each enemy in the list of subs |
| 22 | Place of the sender's sub in the list of subs |
| 23 | Ready: 0 or 1 |

The guest sends the host's battle (bytes 0 to 21) back, to show what it is ready for. The host can only start when the two are equal. The guest's
game loads the battle only if its player is ready for exactly that one.

### Suggestion, 6 bytes

| Bytes | Field |
|---|---|
| 0-1 | Map, as in `Lobby`, but never 0 |
| 2, 3, 4, 5 | Place of the time, weather, sea and sonar layer in their lists |

The host's player only sees a suggestion whose map and places the host's game knows. A new suggestion replaces the last one, and an open one is dropped when
the battle starts. The suggestion itself changes nothing: if the host accepts, the new battle arrives in a `Lobby` message as usual. An `Answer` without an
open suggestion is ignored.

### Marker, 10 bytes

| Bytes | Field | Allowed |
|---|---|---|
| 0 | Meaning: 0 go here, 1 attack this, 2 watch out | 0 to 2 |
| 1 | Place of the marked enemy in the battle's list, counted from 1, or 0 for none | 0 to 8 |
| 2-9 | x, z | -5000 to 5000 |

## Limits

Breaking a limit closes the connection, unless the table says otherwise. Lines in the log about players who come and go are limited too: after 20, one every 10 seconds.

| Limit | Value |
|---|---|
| Direct connections waiting to finish joining | 16, and 4 from one address |
| Steam links waiting to finish joining | 4 |
| New direct connections taken in one frame | 8. The rest wait. |
| Time to finish joining | 25 s |
| Silence once connected | 90 s, because loading a mission freezes the game. The guest already tries to reconnect after 20 s. |
| Time to reconnect | 60 s, with 10 s for each attempt and 3 s between them |
| Reconnects | 10 at once, then one every 3 s |
| Sent messages that wait to be confirmed | 1000 |
| Messages | 40 a second on average, with 3600 saved up for after a freeze |
| Combat events waiting to be handled | 200 |
| Unsent data on a direct connection | 64 KiB |
| Messages waiting on a Steam link | 4000 |

## Join code

A code is 15 bytes, written as 24 characters in groups of four:

| Bytes | Content |
|---|---|
| 4 | IPv4 address |
| 2 | Port, high byte first |
| 8 | The session's secret |
| 1 | First byte of the SHA-256 of the rest, to catch typing mistakes |

The characters are `ABCDEFGHJKMNPQRSTVWXYZ0123456789`, five bits each, highest bit first. There is no I, L, O or U. Codes
with an address that is not a single PC, 0.x.x.x or 224.0.0.0 and above, are refused.

## Steam lobby

The host opens a private lobby for two, which only invited players can enter, and puts the secret in its data under `cwmp_secret`, as hexadecimal bytes joined by dashes. The
guest reads it from there, sends to the lobby's owner, and joins with the same steps as above. The host only listens to members of its lobby.

## Changing the format

1. Raise `Wire.Version` whenever two versions could misunderstand each other. The host refuses any other number.
2. Check the size, every number and every list position of what you read. Throw a `ProtocolException` for anything out of range.
3. Make sure the largest message still fits in 512 bytes with its type byte and tag.
4. Add tests to `tests/NetTests.cs` for the good case and for bad values.
5. Update this page.
