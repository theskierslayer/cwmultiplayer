# Developer guide

For anyone who works on the mod's code. It describes version 0.11.0. To play, see the [player guide](player-guide.md).

- [How it works in short](#how-it-works-in-short)
- [Repository layout](#repository-layout)
- [Build](#build)
- [Test](#test)
- [How the code fits together](#how-the-code-fits-together)
- [Hooks into the game](#hooks-into-the-game)
- [A match from start to end](#a-match-from-start-to-end)
- [The campaign](#the-campaign)
- [Working with DotMod](#working-with-dotmod)
- [Pitfalls](#pitfalls)
- [Common changes](#common-changes)
- [Make a test zip](#make-a-test-zip)
- [Not finished](#not-finished)

## How it works in short

Cold Waters knows one player sub. The mod keeps that: each player is "the player" in their own game, and another submarine of
the mission stands in for the other one. In a duel that is the first enemy. Its AI is switched off, and it follows the positions the other game sends.

The two games never run in step, because the game uses random numbers for launches, homing and hits. So results are sent, not worked out twice:

| Question | Decided by |
|---|---|
| Where a sub is | Its player's game |
| Where a torpedo is and what it chases | The game of the player who fired it |
| Whether a torpedo hits, and the damage | The game of the player who is hit |
| Whether a sub sinks | Its player's game |
| A computer enemy, and what it fires | The game that commands it, see [The campaign](#the-campaign) |
| Who may join, the map, the conditions, and which game commands which enemy | The host's game |

There is no separate server. The host's game listens, and the guest connects to it directly or through Steam.

## Repository layout

| Path | What it is |
|---|---|
| `mod/net/` | Connections, messages, lobby rules and the simulated friend. It uses nothing from the game or Unity, so it can be tested alone. |
| `mod/probe/` | The part that runs inside the game: hooks, menu page, Steam, subs, weapons |
| `mod/build-probe.sh` | Builds both into `build/CWMultiplayer.Probe.dll` |
| `tests/` | Tests for `mod/net` |
| `tools/HookCheck.cs` | Checks the hooks against a copy of the game code, outside the game |
| `tools/dotmod/` | DotMod installer and remover for Windows |
| `docs/` | This documentation |

"Probe" is left over from the first feasibility test. It is now the mod itself.

The branch `claude/standalone-server` holds an earlier Python server with its own window. It is on hold, because hosting moved into the game.

## Build

You need:

- **Mono** with `mcs`. On Ubuntu 24.04 this is enough for the tests:
  `sudo apt-get install mono-mcs mono-runtime libmono-system-core4.0-cil`
- **Your own copy of the game**, for the folder `ColdWaters_Data/Managed`
- **BepInEx 5, 32-bit (x86).** Version 5.4.23.2 is the one in the test zip. The build needs its `BepInEx/core` folder.

```sh
mod/build-probe.sh "<game>/ColdWaters_Data/Managed" "<BepInEx>/core"
```

Copy `build/CWMultiplayer.Probe.dll` to `BepInEx/plugins/CWMultiplayer/` in the game folder, next to `steam_api.dll`, and restart the game.

The game runs on Unity 5.4 with an old Mono. The build therefore uses C# 6 and the game's own `mscorlib.dll` and `System.dll`, so newer .NET
functions fail at compile time instead of in the game. Never commit files from the game, BepInEx or Steam. `.gitignore` covers `*.dll` and `*.exe`.

## Test

### Network tests

```sh
tests/run.sh
```

This needs Mono but not the game, and takes about 15 seconds. It prints `ok` or `FAILED` for each test and ends with `ALL OK`. The tests use
real connections on this PC and a clock they set themselves. They cover:

- join codes, joining, every reason for refusal, and the lobby's rules
- the simulated friend, as an opponent and as a comrade
- the campaign's settings and battles, and the reports about enemies
- encryption
- forged, repeated, oversized, out-of-range and random messages, floods, and silent or stalled players
- the router code, against a pretend router

They compile `mod/net` with desktop Mono, which has more functions than the game's. Only a build of the mod shows that the code also fits the game.

### Hook check

`tools/HookCheck.cs` attaches every hook to a copy of `Assembly-CSharp.dll` and compiles every method of the mod against it. It finds hooks
and fields that are missing from a game version.

Make one folder for the plain game and one for DotMod. Put in each:

- the built `CWMultiplayer.Probe.dll`, the same one in both
- every file from `BepInEx/core`
- from that game's `ColdWaters_Data/Managed`: `Assembly-CSharp.dll`, `Assembly-CSharp-firstpass.dll`, `UnityEngine.dll`, `UnityEngine.UI.dll` and
  `UnityEngine.Networking.dll`
- for DotMod also its `INIFileParser.dll`

Then run this in each folder:

```sh
mcs -langversion:6 -out:HookCheck.exe -r:CWMultiplayer.Probe.dll -r:0Harmony.dll \
  -r:Assembly-CSharp.dll -r:UnityEngine.dll <repository>/tools/HookCheck.cs
mono HookCheck.exe
```

It ends with `ALL OK` or the number that failed.

### In the game

Nothing here can test the game itself, Steam or a real router. After a change to `mod/probe`:

1. Start the game and look for `MOD READY` in `BepInEx/LogOutput.log`.
2. Play a duel with [the simulated friend](player-guide.md#test-alone).
3. Read the log. While a friend's sub is in the mission, it records both subs every five seconds: place, depth, heading, speed and damage. It
   also records every shot, homing, hit, noisemaker and message from the game.

## How the code fits together

```
ProbePlugin ── starts everything, calls it each frame
 ├─ Hooks          attaches to the game's functions
 ├─ MainMenu       the Multiplayer entry and page
 ├─ Depths         published test and crush depths, also in single player
 ├─ DepthAlarm     depth warning, also in single player
 ├─ SteamFriends   invites and links through Steam ── SteamApi (functions of steam_api.dll)
 └─ Multiplayer    one session and the mission in it
     ├─ HostedSession / Session    connection and joining ── TcpLink or SteamLink
     ├─ PortOpener                 opens the router's port
     ├─ Lobby                      who agreed to which battle
     ├─ Duels                      lists of maps and subs, starts the mission
     ├─ RemoteSub                  the friend's sub ── Puppet (a sub that the other game moves)
     ├─ EnemySubs                  the campaign's enemies ── Puppet
     ├─ SharedWeapons              torpedoes, decoys, noisemakers
     ├─ Campaign                   the campaign and its progress
     ├─ Difficulty                 the game's difficulty during a battle
     ├─ MatchEnd                   result on screen, back to the lobby
     └─ SimulatedFriend            pretend guest for testing alone
```

### `mod/net`

| File | Job |
|---|---|
| `Wire.cs` | Message building blocks, identity, `SubState`, and `Channel`, which encrypts, signs and checks messages |
| `TcpLink.cs` | `ILink`, the interface of a connection, and the direct TCP one. It never blocks and uses fixed memory. |
| `Session.cs` | `Session` is the talk with one player. `HostedSession` listens and keeps one guest. `LimitedReports` keeps strangers from filling the log. |
| `Lobby.cs` | `BattleSettings` (a duel or a campaign battle), `LobbyState`, and the rule that both must agree on the same battle |
| `Combat.cs` | `WeaponState`, `CombatEvent`, `EnemyState` and `EnemyReport` |
| `Campaign.cs` | `CampaignSettings`, which also works out each battle |
| `JoinCode.cs` | Address, port and secret as one text |
| `PortOpener.cs` | Asks the router for a port by UPnP, on its own thread |
| `GameFiles.cs` | One hash over the data files that change a fight |
| `SimulatedFriend.cs` | A guest that sails, shoots and sinks, and helps in a campaign |

The messages are described in [Network messages](protocol.md).

`GameFiles` counts the `.txt` files in `StreamingAssets` whose own name, or whose folder's name, starts with one of the words in its `Relevant` list,
such as `vessels`, `weapons` or `missions`. Languages, sounds, pictures and key bindings may differ. Line endings are ignored.

### `mod/probe`

| File | Job |
|---|---|
| `ProbePlugin.cs` | The BepInEx plugin, with the version number, the message line, the log and the hook table |
| `Multiplayer.cs` | Hosting, joining, and what the games tell each other in a mission |
| `MainMenu.cs` | Copies the Single Mission button to make the Multiplayer entry, and draws the pages |
| `Duels.cs` | Reads the maps and subs from the game's files and starts a mission the way the mission editor does |
| `RemoteSub.cs` | The sub that stands in for the friend: an enemy in a duel, a comrade in a campaign |
| `Puppet.cs` | Takes any sub from the AI, moves it as the other game says, and can give it back |
| `EnemySubs.cs` | The campaign's enemies, and which game commands each |
| `SharedWeapons.cs` | Reports own weapons, and shows copies of the friend's |
| `Campaign.cs` | The campaign's progress, its choice of enemies and its next battle |
| `Difficulty.cs` | Borrows the game's own difficulty setting during a battle |
| `MatchEnd.cs` | Shows the result for 8 seconds and leaves the battle |
| `Depths.cs` | Puts published depths in place of the game's, in memory. The figures and sources are in [Diving depths](depths.md). |
| `DepthAlarm.cs` | Depth warning and its sound |
| `SteamFriends.cs`, `SteamApi.cs` | Steam lobby, invites and P2P packets, using our own `steam_api.dll` |

### Timing

`Update` runs every frame and does all network work on the game's main thread, without blocking. `FixedUpdate` moves the friend's sub together
with the game's own movement. Only two things run on other threads: hashing the game files at start, and talking to the router.

## Hooks into the game

The mod changes no game files. It attaches to the game's functions with Harmony while the game runs, by name and one at a time, so one miss does not
stop the rest. The table is in `ProbePlugin.cs`.

| Game function | Hook | Why |
|---|---|---|
| `LevelLoadManager.LoadLevel` | after | A mission is loaded: set the crush depths and take over the friend's sub and the enemies |
| `VesselMovement.MoveVessel`, `TranslateShipForward` | instead | The friend's sub, and enemies the friend's game commands, are moved by us |
| `PlayerFunctions.SetTimeCompression` | instead | Time compression cannot be switched on in a shared mission |
| `Enemy_Torpedo.FireTorpedo` | instead | The game must not fire for subs that the other game moves |
| `Enemy_Missile.LaunchMissile` | instead | The same for missiles |
| `Torpedo.SetTorpedoTargetsList` | after | In a campaign, our torpedoes do not go after the friend |
| `Compartment.OnTriggerEnter` | instead | Torpedoes pass through subs that the other game moves, a comrade's torpedo does not hurt us, and hits by copies are noted |
| `Compartment.SinkShip` | after | Log |
| `Torpedo.FixedUpdate`, `TranslateTorpedoForward` | instead | Copies of the friend's torpedoes follow their owner |
| `SensorManager.InitialiseOceanCharacteristics` | before and after | Both games roll the same sonar conditions in a lobby duel |
| `SensorManager.AddNoiseMakerToArray` | after | Report our noisemakers and knuckles |
| `PlayerFunctions.PlayerMessage` | before | Log |

"Instead" hooks only act on subs and weapons that the other game steers, or while a friend is there. Otherwise the game's own function runs.

## A match from start to end

This is a duel. [The campaign](#the-campaign) differs from step 4 on.

1. **Host.** `Multiplayer.Host` makes a random secret, listens on TCP port 27541 (or a free one), asks the router to open it, and opens a Steam lobby.
2. **Join.** A `Session` on each side goes through the [joining steps](protocol.md#joining). `HostedSession.Guest` is then the friend.
3. **Lobby.** `Lobby.Update` runs every frame and sends changes. When the host starts, both games call `Duels.Start` with the same settings.
4. **Mission loaded.** `Multiplayer.MissionLoaded` takes the enemy sub. The guest swaps places with it, because both games put
   their player at the same spot.
5. **Fight.** Ten times a second, each game sends its sub and weapons. Damage follows every two seconds. Between positions, the other game keeps the sub and
   its weapons moving for a moment and then smooths out the difference.
6. **A torpedo hits.** The copy in the target's game hits with the game's own damage code. That game sends `WeaponGone`, and the owner's game removes the real torpedo.
7. **End.** `MatchEnd` shows the first result, leaves the battle and loads the menu. The menu opens the lobby again, since the session goes on.

## The campaign

The host's game keeps the campaign. Alone, nothing about it goes over the network, and a battle's mission number is -1, "cannot be shared".

- **Same seed, same battles.** `CampaignSettings.NextBattle` works out the map, conditions and enemies from the settings and the number of battles won, so a lost battle comes back the same.
- **Enemies.** The chosen subs are sorted from loud to quiet. Half of them can appear in a battle. Difficulty, and to a smaller part progress, moves that half towards the quiet end.
- **Start.** `Duels.Start` builds the mission, as for a lobby duel, with one group for each enemy.
- **Result.** `Multiplayer.Judge` watches the battle and hands the result to `MatchEnd`. A win raises `Cleared` and is saved at once.
- **Difficulty.** The plain game and DotMod keep the setting in different places, so `Difficulty` finds both by name. The player's own setting is put back after the battle.
- **Progress** is one line in `BepInEx/config/theskierslayer.cwmultiplayer.probe.cfg`: the packed settings as hexadecimal, and the name of the player's sub. The
  file can be edited by anyone, so it is checked like a message. If `CampaignSettings.Pack` changes, raise its `Format`. Older saves are then dropped.

With a friend:

- **The host sends the finished battle** in the lobby, enemies included, so the guest's game does not work anything out.
- **The friend's sub** is one more vessel at the end of the enemy list. `RemoteSub.TakeComrade` moves it to another side, so that it is no enemy.
- **Each enemy has one commander.** The game's AI can only hunt the player of its own game. So each enemy runs on the AI of one of the two games, and is a `Puppet` in the
  other. That game also works out its damage. `EnemySubs.Divide` runs on the host: it splits them evenly at first, and later moves an undamaged enemy to the player who is
  much closer, at most every 30 seconds.
- **If a player sinks or leaves,** the other game takes command of every enemy that is left. If the guest wins after the host has sunk, it sends `BattleWon`, and the host counts the battle.
- **The simulated friend** never commands an enemy.

## Working with DotMod

DotMod replaces `Assembly-CSharp.dll`, so the mod must not replace it too, and must fit both versions of the code.

- Build the released file against the plain game. Build against DotMod too, to see that it compiles, and run the hook check on the released file for both.
- Where they differ, look things up by name while the game runs. `SharedWeapons.ModelOf` does so for `weaponObject`, a field in the plain game and a property in DotMod.
- Hooks are found by name only, because `Enemy_Torpedo.FireTorpedo` takes one argument in the plain game and two in DotMod.
- DotMod keeps single missions in `missions/single/`. `Duels.LoadMaps` handles both.
- `tools/dotmod/dotmod.ps1` is tied to one commit of DotMod by its file count and the hash of its code file. To move to a newer DotMod, check that version
  first, then change `$Commit`, `$FileCount` and `$DotModHash` together.

## Pitfalls

Each of these has already gone wrong once, or is easy to get wrong.

- **No Unity audio in `Awake`.** The plugin wakes on Unity's loading thread, and making a sound there stopped the game from starting. `DepthAlarm` makes its sound on first use.
- **`DllImport("steam_api")` does not find our file** in the game's old Mono. `SteamApi` looks up each function in the loaded library instead.
- **.NET's web classes do not work** in the game, because `Mono.Security.dll` is missing. `PortOpener` uses a plain socket.
- **`Environment` is also a class of the game.** Write `System.Environment`.
- **The menu is rebuilt after every mission.** `MainMenu.Update` checks for a new one every frame.
- **Loading a mission freezes the game.** Limits on time and message rate must allow for it, which is why a silent player gets 90 seconds.
- **Everything received is untrusted**, also after joining. The [security audit](security-audit.md) lists the risks that were found. Check numbers when reading the message, and check list positions again before using them on the game's lists.
- **Keep what you send within the limits too.** `RemoteSub.Read` clamps its values, because one odd value would end the session.

## Common changes

**Share something new between the games**

1. Decide which game decides it. See [the table above](#how-it-works-in-short).
2. Add the message as described in [Changing the format](protocol.md#changing-the-format).
3. Send it from `Multiplayer.SendOwn` or a hook, and handle it in `Multiplayer.Receive` or `Handle`.
4. Teach `SimulatedFriend` about it, so it can be tried alone.

**Add a hook**

1. Add a row to `Hooks.Table`, and a private static method with that name.
2. Return `true` from a prefix to let the game's own function run.
3. Run the hook check for the plain game and for DotMod.

**Change or add a sub's depths**

1. Change its line in the `Depths` constructor. Subs are listed by class, so `usn_99_ssn_seawolf` is `seawolf`.
2. Change the same figures and the source in [Diving depths](depths.md).
3. Start the game and read the `depths:` line in the log. It names the subs that still have the game's own depths.

**Add a lobby setting**

1. Add it to `BattleSettings`: the field, `Size`, `Pack` and `Unpack`.
2. Check it in `Duels.IsKnown`, use it in `Duels.Compose`, and draw it in `MainMenu.DrawDuel`.
3. Raise `Wire.Version`.

## Make a test zip

There is no script for this yet. The zip has the game folder's layout, so players extract it straight into the game folder. Zip the contents
of your folder, not the folder itself:

| File | From |
|---|---|
| `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`, `BepInEx/core/` | BepInEx 5.4.23.2 for Windows x86, without its changelog |
| `BepInEx/config/BepInEx.cfg` | Ours. It starts BepInEx from `UnityEngine.dll`, type `MonoBehaviour`, method `.cctor`. Without it, BepInEx does not start in this old Unity. |
| `BepInEx/plugins/CWMultiplayer/CWMultiplayer.Probe.dll` | The build |
| `BepInEx/plugins/CWMultiplayer/steam_api.dll` | Valve's file (Steamworks SDK 1.57), unchanged, from the Windows-x86 folder of the `Steamworks.NET-Standalone_20.2.0.zip` release |
| `CWMultiplayer-README.txt` | Short instructions for players |

The SHA-256 of that `steam_api.dll` is `df431862608823f54df423428296273e1ca65c9928fa93633b882fe1c3d7d153`.

Before you make one:

1. Raise the version in the `BepInPlugin` line of `ProbePlugin.cs`, and in the README text.
2. Raise `Wire.Version` if the new version cannot play with the last one. The games compare only this number, not the mod version.
3. Run the network tests, the hook check for both game versions, and a duel in the game.

Before a public release, check Valve's terms for passing on `steam_api.dll`, and include the BepInEx license.

## Not finished

- **Missiles** are not shared.
- **Never tried in the real game:** a second real player, a join code from another PC, a real router, the match ending, the new diving depths, and the campaign, alone or together.
- **Installer.** Players still extract a zip by hand.
- **Many weapons at once.** Only the first 16 torpedoes and decoys that each game steers are shared.

The order of work is in the [plan](plan.md#steps).
