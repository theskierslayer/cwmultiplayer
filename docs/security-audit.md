# Security audit, 2026-12-26

Covers the mod at version 0.9.0 (commit 5214dd0): the network code, the Steam link, the router request, what the game
does with a friend's messages, the DotMod scripts and the bundled third-party files. The standalone server on
`claude/standalone-server` is not in use and was only read through.

The question asked throughout: what can a stranger on the internet, a device on the home network, or a friend with a
modified game do to this PC?

## Result

No way was found for another player to run code on this PC, read or write its files, or overflow memory. Messages have a
fixed maximum size that is checked first, received text never becomes a path or a command, and queues are limited.
The mod is C#, which checks every array access; the only direct memory use is the Steam link, whose buffers were checked by hand.

## Fixed

| # | Risk | Problem | Fix | Test |
|---|---|---|---|---|
| 1 | Medium | A stranger who found the open port could hold all four waiting places, which kept friends out, Steam friends included. | 16 places, at most 4 per address, and separate places for Steam. | `SilentVisitors` |
| 2 | Medium | The Steam lobby was open to all of the host's Steam friends, so an uninvited one could take the seat. | The lobby is by invitation only. | None: needs Steam |
| 3 | Medium | The DotMod installer checked one of the two program files, and only after writing everything. | Every program file is checked before anything is written, and unknown ones are refused. | Gone: since 0.17.0 nothing is downloaded |
| 4 | Low | Each refused connection wrote a line to the log and covered the message on screen, without limit. | After 20, one line per 10 seconds. A friend joining has its own allowance. | `ConnectionFlood` |
| 5 | Low | A device on the home network could answer the router search with text that kept a processor core busy for a long time. | The answer is read in one pass. | `SlowRouterAnswer` |
| 6 | Low | Positions travelled readably over direct connections. | Everything after the introduction is encrypted. | `Hidden` |
| 7 | Low | Connections were accepted without limit within one frame, and one that broke at the wrong moment could interrupt the mod's update. | At most 8 per frame, and such errors are handled. | `ConnectionFlood` |
| 8 | Low | A join code could name an address that is not a single PC, such as a broadcast address. | Refused. | `JoinCodes` |
| 9 | Low | The old scripts looked for PowerShell and curl by name, so a planted copy could run instead. Removing DotMod could follow a folder link. | The scripts are gone. The installer starts only itself, as administrator, and only if the player agrees. It refuses links. | `Links` |
| 10 | Low | Sending through Steam after it was shut down could crash the game while quitting. | Refused. | None: needs Steam |

Commit d124c73 fixed one more: a friend could send an engine order that the game does not have, which can cause errors inside it.

`HostileFriend` also sends random content in every kind of message from a friend who has the right code.

## Two-player campaign, version 0.11.0

The new messages (enemy reports, battle settings and battle results) were reviewed at commit b9e8ee3. Sizes, list lengths,
places in lists and numbers are checked before use, and only the host decides which game commands an enemy.

Fixed there, from this audit:

- If the game cannot build a friend's torpedo or noisemaker, the attempt no longer repeats or leaves objects behind.
- An error caused by a friend's data closes the session instead of repeating in every frame.
- A friend who keeps changing mission can no longer fill the log.

## Installer, version 0.12.0

One program in `installer` replaces the DotMod scripts. It was reviewed at commit da1818a, together with the build script and
the log switch. The build accepts BepInEx and `steam_api.dll` only with the right SHA-256.

| Risk | Problem | Fix | Test |
|---|---|---|---|
| Medium | A tampered DotMod download could hide a program behind a name such as `evil.dll/.`, which Windows turns into `evil.dll`. The download comes over HTTPS from a fixed version, so an attacker would first have to get past that. | Every part of the path is checked. | Gone: since 0.17.0 nothing is downloaded |
| Low | A link planted in the game folder under the name of a temporary file could send a new file to another place. | What is there is deleted first, and the file must be new. | `Links` |
| Low | The new error handling in the mod handled the enemies before it closed the session, so a broken enemy could keep the session open. | The session is closed first. | None: needs the game |

Version 0.12.2 of the installer has updated an older version on a real Windows PC. It is not signed, so Windows may warn about an unknown publisher. Only get it from the
project's own page.

## Missiles, version 0.13.0

The missile sharing was reviewed at commit 71e9856. Height, speed, number and kind of a friend's weapons are checked before
use. New ones appear at most 5 times a second, a missile that vanished from the friend's list flies on for at most a second,
and each hit report counts once. No way to run code or to fill the memory was found.

| Risk | Problem | Fix | Test |
|---|---|---|---|
| Low | An error while moving a friend's weapon would have come back in every physics step, slowing the game and filling the log. | That weapon is ended after the first error. | None: needs the game |

## Suggestions and map markers, version 0.14.0

The three new messages were reviewed at commit de1f518. Their size and values are checked, only the guest can suggest and only
the host can answer, and a suggestion changes nothing until the host accepts it. Each player has at most three markers.

| Risk | Problem | Fix | Test |
|---|---|---|---|
| Low | With logging on, a friend who sends markers all the time could write about 40 lines a second to the log. | At most one line a second for each kind of marker. | None: needs the game |

## Submarines from a plain-game mod, versions 0.15.0 and 0.16.0

These installers could convert the submarines of another mod for DotMod. The review at commit 54a5ad5 led to three low-risk
fixes: names that led outside `override`, files without a size limit, and a mod that could stay in the backup. Version 0.17.0
no longer has this code. It only takes the converted files away again, and still checks every name first (`ConvertedPaths`).

## Modpack lists, version 0.16.0

The list of modpacks that players exchange when they connect was reviewed at commit cb8b7cd. No problem was found. The number
of packs, every length and every character are checked, and the longest introduction fits in one message. The host shows its
list only to someone who has the join code, and the guest uses the host's list only if the host has proven to know the code.
400,000 random and altered introductions caused nothing but refusals, and none that was altered passed as proven.

## Reconnecting and removing DotMod, version 0.17.0

Reviewed at commit 41c04c1. When a connection is lost, the host keeps the seat for 60 seconds. A caller only gets it back with
a proof from the first handshake, on top of the join code, and every reconnect makes new keys. Someone who has the join code
and also recorded the first handshake could make that proof, which is one more reason to keep the code private.

The installer no longer downloads or converts anything. It removes DotMod with a copy of the plain game code whose SHA-256 is right.

| Risk | Problem | Fix | Test |
|---|---|---|---|
| Low | A friend with a modified game could drop and take back the seat all the time, which piled up connections and log lines on the host's PC. | At most 10 reconnects at once, then one per 3 seconds. After that the session ends. | `ReconnectFlood` |
| Low | If removing DotMod stopped half way, for example at a link, the installer did not offer it again, and the player's other mod could stay in the backup. | Links are looked for before anything is changed, and it can be repeated. | `RemovesDotModAgain` |
| Low | A link could make the installer delete an empty folder in another place. | Links are refused there too. | None |

## Known limits

- **Cheating.** Each game must know where the other sub is, and believes the other game about its position, weapons and
  damage. A friend with a modified game can cheat. Play with people you trust.
- **The join code is the key.** Whoever has it can join until hosting stops, so do not show it on a stream.
- **Names are not proof.** A player can call themselves anything.
- **Addresses.** A join code contains the host's internet address. Steam may also connect the two PCs directly.
- **Router.** Some routers only open a port permanently. If the game crashes, such a port stays open, with nothing behind it,
  until the next session closes it.
- **The introduction is readable.** Player names, the fingerprints of the game files and, since version 0.16.0, the
  list of modpacks are signed but not encrypted.

## Third-party files

`steam_api.dll` carries a valid signature by Valve Corp.

The mod loads through BepInEx 5.4.23.2. Its 13 program files were compared with BepInExPack 5.4.2304 from thunderstore.io:

- 7 are identical: Harmony, Mono.Cecil and MonoMod.
- 5 are BepInEx's own files, built from a different version. They use no kinds of system functions that the published ones do not.
- `winhttp.dll`, the 32-bit loader, has no published counterpart there. The text inside it matches Unity Doorstop 4.3.0,
  and it shows no network functions of its own.

The audit itself therefore could not match the last six to an official file. The build work then downloaded
`BepInEx_win_x86_5.4.23.2.zip` from BepInEx's GitHub release and found all files identical, `winhttp.dll` included
(SHA-256 of the zip: `7dd51193587a86c11a58530aeeb4789b15763cc6cf2c55e71785cef4ef214253`).
