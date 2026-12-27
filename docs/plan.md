# Cold Waters 1v1: feasibility and plan

This is the record of why the mod is built the way it is. For how it works now, see the [player guide](player-guide.md),
[developer guide](developer-guide.md) and [network messages](protocol.md).

## Verdict

1v1 looks feasible, and its biggest unknown is proven. On 2026-12-26 the first test version ran in the real game
(plain 1.15g): it took an enemy sub from the AI and drove it through turns, speed changes and a dive to 600 ft.
It ran the same way with DotMod installed, and the Steam invite window opened from the game's menu under Cold Waters' own app ID.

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
| Mission setup | Weather, sonar layer, spawn points and depth are partly random. Not shared yet: both players pick the same mission and the game rolls the rest separately. |

## Compatibility with DotMod and other mods

DotMod replaces the game's `Assembly-CSharp.dll`. If we did that too, only one of the two could be installed.
We therefore change no game files and attach hooks at run time.

- The installer no longer adds DotMod, because other mods stop it with an error. It offers to remove it instead.
  Do not install older DotMod versions: before 0.4c they held code that could delete the game folder, according to DotMod's release notes.
- Some functions differ. `Enemy_Torpedo.FireTorpedo` takes one argument in the plain game and two in DotMod, so such calls need a small adapter.
- Both players must run the same game code and data. The host compares them and refuses a mismatch with a clear message.
- DotMod's player surface ships and helicopters are out of scope for the first version.

## Who decides what

- Each player's game decides where its own sub is and where its own weapons are.
- The game of the player being hit decides the hit and damage, then reports it.
- The host's game decides who may join. There is no separate server program.

## Hosting and joining

One player presses "Host a session" in the game's Multiplayer page. The other joins in one of two ways:

- **Steam invite.** Steam carries the connection, through its own relays if a direct one fails, so no port has to be opened
  ([Steam docs](https://partner.steamgames.com/doc/api/ISteamNetworking)). It is an older Steam interface that Valve calls deprecated.
  We ship our own `steam_api.dll`, and it needs far less code than its replacement.
- **Join code.** One text with the address, port and a random secret. The mod asks the router to open the port (UPnP) and closes it again.
  If the router refuses, the code still works on the same network, and the player can forward the port by hand.
  If the internet provider shares one address between customers, only a Steam invite works from outside.

"Test alone with a simulated friend" joins the hosted session with a pretend player, over a real connection on the same PC.
It covers everything except Steam's part.

An earlier standalone server with its own window is parked on the branch `claude/standalone-server`.

### Messages

`mod/net` holds the format. Guest: hello with version and nonce. Host: nonce. Guest: name, game code ID, game data hash, and a
proof (HMAC-SHA256) made from the secret and both nonces. Host: the same about itself. After that every message carries a 16-byte tag
that also covers a counter. Positions go out ten times a second.

Check Valve's terms for shipping `steam_api.dll` before a public release.

## Main menu

A Multiplayer entry sits below Single Mission and opens the host, join and invite page. It is added while the game runs,
by copying one of the game's own buttons, so no menu files change. DotMod keeps the same classic menu unless its
`UseNewGUI` setting, off by default, is turned on. That newer menu would need its own entry.

## Security requirements

Applies to the mod's network code. `tests/run.sh` checks each item against connections on the test machine.

1. Fixed maximum message size, checked before reading the body. No unbounded queues or logs.
2. Strict message format with known types only. Never `pickle`, `eval`, or anything that can run received data.
3. Every number checked for range and for NaN or infinity. Text limited in length and characters, and never used as a file path or command.
4. The session's secret is proven with a challenge and never sent over the direct connection. Two players at most.
5. Per-connection rate limits, handshake timeout and a cap on unauthenticated connections.
6. Messages authenticated and numbered per match, so they cannot be forged or replayed.
7. A bad message disconnects its sender. It must never crash the other player's game.
8. Random-garbage (fuzz) testing of the message readers.
9. Router answers are size limited, and only the device that answered on the home network is contacted.

After joining, messages are encrypted and authenticated: someone on the network path can neither read nor change them. Names and the
fingerprints of the game files, sent while joining, are readable.

Known limit: each game must know where the other sub is in order to run its sonar. A player with a modified client could read that position. This is suited to playing with people you trust, not to ranked play.

## Steps

1. **Feasibility.** Done.
2. **Connect two games.** Hosting, joining, Steam invites and sub movement are built. Proven in the game with the simulated friend; still to prove with a real one.
3. **Make it a fight.** Torpedoes, noisemakers, active sonar, damage, win and loss are built and
   pass the tests outside the game; still to prove in the game. Missiles are
   shared the same way since 0.13.0: the game that fired one steers it, and the game of the sub it reaches decides the hit.
   Proven outside the game only.
   The lobby has a duel maker: the host picks the map, time, weather, sea and sonar layer, each player picks a sub,
   and both games build the same mission from that. Proven in the game with the simulated friend.
   A custom campaign can be fought alone or by two players on one side. The game's AI only hunts the player of its own
   game, so each enemy is commanded by one of the two games, which the host decides, and the other game shows it as a
   puppet. Still to prove in the game.
4. **Easy install.** `installer` builds one program that finds the Steam folder, adds the mod, offers to remove DotMod, and can remove everything.
   Installing over an older version worked on a real PC with 0.12.2. Removing, also of DotMod, is tested outside Windows only.
