# Cold Waters 1v1: feasibility and plan

## Verdict

1v1 looks feasible, and its biggest unknown is proven. On 2026-12-26 the probe in `mod/probe` ran in the real game
(plain 1.15g): it took an enemy sub from the AI and drove it through turns, speed changes and a dive to 600 ft.
The probe's hooks also attach to DotMod's code outside the game, but it has not been run with DotMod installed.

## What the game looks like inside

Checked against Steam version 1.15g (Unity 5.4.0f3, 32-bit) and DotMod `main` at commit `56571e8`.

| Question | Finding |
|---|---|
| Can we add code? | Yes. The game is readable C#, and Cold Waters Expanded already loads through BepInEx 5 (32-bit). |
| Can a second human sub exist? | The game assumes one player sub, `playervesselsonlevel[0]`. We keep that. Each player is the "player" at home and appears as an enemy vessel with its AI off in the other game. |
| Can we drive that enemy? | Movement goes through `VesselMovement.MoveVessel` and `TranslateShipForward`. We skip both and set position ourselves. |
| Will sonar work? | Noise is computed from the vessel's speed, cavitation and damage, so sending those should make detection work normally. |
| Weapons | Launch, homing and hits use random numbers, so the two games will never match by themselves. The results must be sent, not recomputed. |
| Time compression | One function, `PlayerFunctions.SetTimeCompression`. Off in the first version. |
| Mission setup | Weather, sonar layer, spawn points and depth are partly random. The server must send one agreed setup. |

## Compatibility with DotMod and other mods

DotMod replaces the game's `Assembly-CSharp.dll`. If we did that too, only one of the two could be installed.
We therefore change no game files and attach hooks at run time.

- Test installs use `tools/dotmod`, which pins DotMod to one checked commit, backs up the plain code file and can restore it.
  Do not install older DotMod versions: before 0.4c they held code that could delete the game folder, according to DotMod's release notes.
- Some functions differ. `Enemy_Torpedo.FireTorpedo` takes one argument in the plain game and two in DotMod, so such calls need a small adapter.
- Both players must run the same game code and data. The server compares them and refuses a mismatch with a clear message.
- DotMod's player surface ships and helicopters are out of scope for the first version.

## Who decides what

- Each player's game decides where its own sub is and where its own weapons are.
- The game of the player being hit decides the hit and damage, then reports it.
- The server decides who is in the match, the mission setup, start and end. It relays messages after checking them.

## Server

Python, with a setup window (standard library Tk) and packaged as a single Windows `.exe`, so nobody needs to install Python.
Python is preferred to C++ here because two players sending small messages need no extra speed, and Python rules out most buffer overflows.

The window covers: port, match password, mission, start/stop, connected players and a log.

## Steam invites

Likely possible, not tested yet. The game ships no Steam library, so the mod has to bring its own 32-bit one.

- Steam accepts a program when the Steam client is running, the app ID is known and the account owns the game. Starting Cold Waters from Steam meets this ([Steam docs](https://partner.steamgames.com/doc/api/steam_api)).
- Steam lobbies provide the friend invite window and the "Join game" button ([Steam docs](https://partner.steamgames.com/doc/features/multiplayer/matchmaking)). They would run under Cold Waters' own app ID, 541210, which we do not control.
- If it works, the host's mod can also pass a friend's traffic through Steam to the server on the host's PC, avoiding router port forwarding.
- Joining by address and password stays as the fallback, so the mod never depends on Steam alone.
- Check Valve's terms for shipping `steam_api.dll` before a public release.

## Main menu

A Multiplayer entry sits below Single Mission and opens the host, join and invite page. It is added while the game runs,
by copying one of the game's own buttons, so no menu files change. DotMod keeps the same classic menu unless its
`UseNewGUI` setting, off by default, is turned on. That newer menu would need its own entry.

## Security requirements

Applies to the server and to the mod's network code. Each item gets an automated test.

1. Fixed maximum message size, checked before reading the body. No unbounded queues or logs.
2. Strict message format with known types only. Never `pickle`, `eval`, or anything that can run received data.
3. Every number checked for range and for NaN or infinity. Text limited in length and characters, and never used as a file path or command.
4. Join password checked with a challenge, so it is never sent in the clear. Two players at most.
5. Per-connection rate limits, handshake timeout and a cap on unauthenticated connections.
6. Messages authenticated and numbered per match, so they cannot be forged or replayed.
7. A bad message disconnects its sender. It must never crash the server or the other player's game.
8. Random-garbage (fuzz) testing of both message readers.

Known limit: each game must know where the other sub is in order to run its sonar. A player with a modified client could read that position. This is suited to playing with people you trust, not to ranked play.

## Steps

1. **Feasibility.** Code study done. Enemy sub control proven in the game. Time compression block proven. Remaining: Steam invites, the main menu entry, and a report of the player's torpedoes going backwards.
2. **Connect two games.** Steam invite test first, then the GUI server, secure handshake, and each player sees the other's sub move in the same mission.
3. **Make it a fight.** Torpedoes, noisemakers, active sonar, damage, win and loss.
4. **Easy install.** One installer that finds the Steam folder, adds the mod, works with or without DotMod, and can remove everything.
