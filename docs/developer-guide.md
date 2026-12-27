# Developer guide

For anyone who works on the mod's code. It describes version 0.17.1. To play, see the [player guide](player-guide.md).

- [How it works in short](#how-it-works-in-short)
- [Repository layout](#repository-layout)
- [Branches and the log](#branches-and-the-log)
- [Build](#build)
- [Test](#test)
- [How the code fits together](#how-the-code-fits-together)
- [Hooks into the game](#hooks-into-the-game)
- [A match from start to end](#a-match-from-start-to-end)
- [When the connection is lost](#when-the-connection-is-lost)
- [The campaign](#the-campaign)
- [Working with DotMod](#working-with-dotmod)
- [Pitfalls](#pitfalls)
- [Common changes](#common-changes)
- [The installer](#the-installer)
- [Not finished](#not-finished)

## How it works in short

Cold Waters knows one player sub. The mod keeps that: each player is "the player" in their own game, and another submarine of
the mission stands in for the other one. In a duel that is the first enemy. Its AI is switched off, and it follows the positions the other game sends.

The two games never run in step, because the game uses random numbers for launches, homing and hits. So results are sent, not worked out twice:

| Question | Decided by |
|---|---|
| Where a sub is | Its player's game |
| Where a torpedo or missile is and what it chases | The game of the player who fired it |
| Whether a torpedo or missile hits, and the damage | The game of the player who is hit |
| Whether a sub sinks | Its player's game |
| A computer enemy, and what it fires | The game that commands it, see [The campaign](#the-campaign) |
| Who may join, the map, the conditions, and which game commands which enemy | The host's game |

There is no separate server. The host's game listens, and the guest connects to it directly or through Steam.

## Repository layout

| Path | What it is |
|---|---|
| `mod/net/` | Connections, messages, lobby rules and the simulated friend. It uses nothing from the game or Unity, so it can be tested alone. |
| `mod/game/` | The part that runs inside the game: hooks, menu page, Steam, subs, weapons |
| `mod/build.sh` | Builds `net` and `game` into `build/CWMultiplayer.dll` |
| `tests/` | Tests for `mod/net` and the installer |
| `tools/HookCheck.cs` | Checks the hooks against a copy of the game code, outside the game |
| `installer/` | The Windows installer, which holds the mod and can remove DotMod |
| `docs/` | This documentation |

The branch `claude/standalone-server` holds an earlier Python server with its own window. It is on hold, because hosting moved into the game.

## Branches and the log

Work happens on `dev`. `public` is the same code with logging off. They differ in one line, `Log.On` in `mod/game/Log.cs`. `main`, the branch
that GitHub shows first, holds the same as `public`.

With `Log.On` off, the mod writes nothing, not even errors, and the installer also turns off BepInEx's log file, its console output,
Harmony's messages and listening to Unity's log. BepInEx still adds a few startup lines to the game's own `output_log.txt`, and has no setting for that. Always write through `Log.Info`, `Log.Warning` or
`Log.Error`, never to BepInEx directly. Messages on the screen do not depend on it, so whatever a player must know goes on the screen.

## Build

You need:

- **Mono** with `mcs`. On Ubuntu 24.04 this is enough for the tests:
  `sudo apt-get install mono-mcs mono-runtime libmono-system-core4.0-cil libmono-system-io-compression4.0-cil`
- **Your own copy of the game**, for the folder `ColdWaters_Data/Managed`
- **BepInEx 5, 32-bit (x86).** Version 5.4.23.2 is the one in the installer. The build needs its `BepInEx/core` folder.

```sh
mod/build.sh "<game>/ColdWaters_Data/Managed" "<BepInEx>/core"
```

Copy `build/CWMultiplayer.dll` to `BepInEx/plugins/CWMultiplayer/` in the game folder, next to `steam_api.dll`, and restart the game. For the first time on a PC, use [the installer](#the-installer), which
also sets up BepInEx.

The game runs on Unity 5.4 with an old Mono. The build therefore uses C# 6 and the game's own `mscorlib.dll` and `System.dll`, so newer .NET
functions fail at compile time instead of in the game. Never commit files from the game, BepInEx or Steam. `.gitignore` covers `*.dll` and `*.exe`.

## Test

### Automatic tests

```sh
tests/run.sh
```

This needs Mono but not the game, and takes about 15 seconds. It prints `ok` or `FAILED` for each test, and `ALL OK` after the network tests and again after the installer tests. The network tests use
real connections on this PC and a clock they set themselves. The network tests cover:

- join codes, joining, every reason for refusal, the comparison of modpacks, and the lobby's rules
- reconnecting: messages that got lost, a link that stays silent, coming back too late or too often, and a stranger who tries to take the seat
- the guest's suggestions and the markers on the map
- the simulated friend, as an opponent and as a comrade
- the campaign's settings and battles, and the reports about enemies
- encryption
- forged, repeated, oversized, out-of-range and random messages, floods, and silent or stalled players
- the router code, against a pretend router

The installer tests use a made-up game folder and a small made-up DotMod. They cover installing, updating, removing, a BepInEx that was there before,
removing DotMod, also when it is half gone, putting another mod back, paths outside the game folder and links. The window and Windows itself are not tested.

The tests compile `mod/net` with desktop Mono, which has more functions than the game's. Only a build of the mod shows that the code also fits the game.

### Hook check

`tools/HookCheck.cs` attaches every hook to a copy of `Assembly-CSharp.dll` and compiles every method of the mod against it. It finds hooks
and fields that are missing from a game version.

Make one folder for the plain game and one for DotMod. Put in each:

- the built `CWMultiplayer.dll`, the same one in both
- every file from `BepInEx/core`
- from that game's `ColdWaters_Data/Managed`: `Assembly-CSharp.dll`, `Assembly-CSharp-firstpass.dll`, `UnityEngine.dll`, `UnityEngine.UI.dll` and
  `UnityEngine.Networking.dll`
- for DotMod also its `INIFileParser.dll`

Then run this in each folder:

```sh
mcs -langversion:6 -out:HookCheck.exe -r:CWMultiplayer.dll -r:0Harmony.dll \
  -r:Assembly-CSharp.dll -r:UnityEngine.dll <repository>/tools/HookCheck.cs
mono HookCheck.exe
```

It ends with `ALL OK` or the number that failed.

### In the game

Nothing above can test the game itself, Steam or a real router. After a change to `mod/game`:

1. Start the game with a dev build and look for `MOD READY` in `BepInEx/LogOutput.log`.
2. Play a duel with [the simulated friend](player-guide.md#test-alone).
3. Read the log. While a friend's sub is in the mission, it records both subs every five seconds: place, depth, heading, speed and damage. It
   also records every shot, homing, hit, noisemaker and message from the game.

## How the code fits together

```
MultiplayerPlugin ── starts everything, calls it each frame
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
     ├─ MapMarkers                 the players' markers on the tactical map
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
| `Lobby.cs` | `BattleSettings` (a duel or a campaign battle), `LobbyState`, `Suggestion`, and the rule that both must agree on the same battle |
| `Combat.cs` | `WeaponState`, `CombatEvent` (map markers too), `EnemyState` and `EnemyReport` |
| `Campaign.cs` | `CampaignSettings`, which also works out each battle |
| `JoinCode.cs` | Address, port and secret as one text |
| `PortOpener.cs` | Asks the router for a port by UPnP, on its own thread |
| `GameFiles.cs` | One hash over the data files that change a fight, and one for each modpack |
| `Modpacks.cs` | `Modpack`: the name, version and hash of one part of the data, and the text that tells players what differs |
| `SimulatedFriend.cs` | A guest that sails, shoots and sinks, and helps in a campaign |

The messages are described in [Network messages](protocol.md).

`GameFiles` counts the `.txt` files in `StreamingAssets` whose own name, or whose folder's name, starts with one of the words in its `Relevant` list,
such as `vessels`, `weapons` or `missions`. Languages, sounds, pictures and key bindings may differ. Line endings are ignored.

It also sorts the same files into modpacks by their folder: `default`, `dotmod`, `override`, `priority`, or any other. Files that version 0.15 or 0.16 of the
installer converted count as a pack of their own. The packs only explain a difference. Whether two players match is decided by the one hash over everything.

### `mod/game`

| File | Job |
|---|---|
| `MultiplayerPlugin.cs` | The BepInEx plugin, with the version number, the message line, the log and the hook table |
| `Multiplayer.cs` | Hosting, joining, and what the games tell each other in a mission |
| `MainMenu.cs` | Copies the Single Mission button to make the Multiplayer entry, and draws the pages |
| `Duels.cs` | Reads the maps and subs from the game's files and starts a mission the way the mission editor does |
| `RemoteSub.cs` | The sub that stands in for the friend: an enemy in a duel, a comrade in a campaign |
| `Puppet.cs` | Takes any sub from the AI, moves it as the other game says, and can give it back |
| `EnemySubs.cs` | The campaign's enemies, and which game commands each |
| `SharedWeapons.cs` | Reports own weapons, and shows copies of the friend's |
| `MapMarkers.cs` | Places and draws the markers of a shared campaign battle, and shows the friend's newest one as text |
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
stop the rest. The table is in `MultiplayerPlugin.cs`, together with the hooks.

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
| `Torpedo.FixedUpdate`, `TranslateTorpedoForward` | instead | Copies of the friend's torpedoes and missiles follow their owner |
| `SensorManager.InitialiseOceanCharacteristics` | before and after | Both games roll the same sonar conditions in a lobby duel |
| `SensorManager.AddNoiseMakerToArray` | after | Report our noisemakers and knuckles |
| `PlayerFunctions.PlayerMessage` | before | Log |

"Instead" hooks only act on subs and weapons that the other game steers, or while a friend is there. Otherwise the game's own function runs.

## A match from start to end

This is a duel. [The campaign](#the-campaign) differs from step 4 on.

1. **Host.** `Multiplayer.Host` makes a random secret, listens on TCP port 27541 (or a free one), asks the router to open it, and opens a Steam lobby.
2. **Join.** A `Session` on each side goes through the [joining steps](protocol.md#joining). `HostedSession.Guest` is then the friend.
3. **Lobby.** `Lobby.Update` runs every frame and sends changes. The guest can send a `Suggestion`, and only
   `Multiplayer.Answer` on the host's side puts it into the battle. When the host starts, both games call `Duels.Start` with the same settings.
4. **Mission loaded.** `Multiplayer.MissionLoaded` takes the enemy sub. The guest swaps places with it, because both games put
   their player at the same spot.
5. **Fight.** Ten times a second, each game sends its sub and weapons. Damage follows every two seconds. Between positions, the other game keeps the sub and
   its weapons moving for a moment and then smooths out the difference.
6. **A torpedo hits.** The copy in the target's game hits with the game's own damage code. That game sends `WeaponGone`, and the owner's game removes the real torpedo.
   A missile works the same way. Its copy may fly on for up to a second after the owner's game has ended it, because it runs a little behind. A torpedo that a missile
   drops is shared as a new weapon once it is in the water.
7. **End.** `MatchEnd` shows the first result, leaves the battle and loads the menu. The menu opens the lobby again, since the session goes on.

## When the connection is lost

`Session` handles this alone, so the rest of the mod keeps its `Session` object, and `Connected` stays true. `Reconnecting` tells the two apart.

- **Noticing.** A side notices when its link is closed. The guest also gives up a link that has been silent for 20 seconds, because a lost Steam connection only shows as silence.
- **Calling again.** The guest was given a `redial` function, which makes a new link by join code or through Steam. It tries every few seconds, for 60 seconds. Each attempt is a
  small `Session` of its own that does the [handshake](protocol.md#reconnecting). `TakeOver` then moves its link into the old session.
- **The host waits** for the same 60 seconds and keeps the seat. Only the player who was there before can take it back.
- **Nothing important gets lost.** Messages that must arrive are kept until the other side confirms them, and sent again after a reconnect. Positions are not, since newer ones follow.
- **Not too often.** Ten reconnects can follow each other at once, and after that one every 3 seconds. A friend who goes over that is dropped, because every reconnect costs a
  connection, a line in the log and all the kept messages.
- **In the battle,** `Multiplayer` shows the countdown and leaves the friend's sub and weapons where they were last seen.
- **The simulated friend** has no `redial`, so reconnecting can only be tried with two games.

## The campaign

The host's game keeps the campaign. Alone, nothing about it goes over the network, and a battle's mission number is -1, "cannot be shared".

- **Same seed, same battles.** `CampaignSettings.NextBattle` works out the map, conditions and enemies from the settings and the number of battles won, so a lost battle comes back the same.
- **Enemies.** The chosen subs are sorted from loud to quiet. Half of them can appear in a battle. Difficulty, and to a smaller part progress, moves that half towards the quiet end.
- **Start.** `Duels.Start` builds the mission, as for a lobby duel, with one group for each enemy.
- **Result.** `Multiplayer.Judge` watches the battle and hands the result to `MatchEnd`. A win raises `Cleared` and is saved at once.
- **Difficulty.** The plain game and DotMod keep the setting in different places, so `Difficulty` finds both by name. The player's own setting is put back after the battle.
- **Progress** is one line in `BepInEx/config/theskierslayer.cwmultiplayer.cfg`: the packed settings as hexadecimal, and the name of the player's sub. The
  file can be edited by anyone, so it is checked like a message. If `CampaignSettings.Pack` changes, raise its `Format`. Older saves are then dropped.

With a friend:

- **The host sends the finished battle** in the lobby, enemies included, so the guest's game does not work anything out.
- **The friend's sub** is one more vessel at the end of the enemy list. `RemoteSub.TakeComrade` moves it to another side, so that it is no enemy.
  `RemoteSub.MarkComrade` marks it on the map every frame, because the game reports it like any other contact and can even make it the target.
- **Each enemy has one commander.** The game's AI can only hunt the player of its own game. So each enemy runs on the AI of one of the two games, and is a `Puppet` in the
  other. That game also works out its damage. `EnemySubs.Divide` runs on the host: it splits them evenly at first, and later moves an undamaged enemy to the player who is
  much closer, at most every 30 seconds.
- **If a player sinks or leaves,** the other game takes command of every enemy that is left. If the guest wins after the host has sunk, it sends `BattleWon`, and the host counts the battle.
- **An accepted suggestion** goes to `Campaign.Change`, which replaces the map and conditions of the next battle only. It is kept in memory and not saved.
- **Map markers** name an enemy by its place in the battle's list, because each game numbers its sonar contacts in its own order. `Multiplayer.SharesMap` says
  when they work: both players must be in the same battle.
- **The simulated friend** never commands an enemy. It marks the enemy that it fires at.

## Working with DotMod

DotMod replaces `Assembly-CSharp.dll`, so the mod must not replace it too, and must fit both versions of the code. Since 0.17.0 the installer offers to
remove DotMod instead of adding it, but the mod still runs with it.

- Build the released file against the plain game. Build against DotMod too, to see that it compiles, and run the hook check on the released file for both.
- Where they differ, look things up by name while the game runs. `SharedWeapons.ModelOf` does so for `weaponObject`, a field in the plain game and a property in DotMod.
- Hooks are found by name only, because `Enemy_Torpedo.FireTorpedo` takes one argument in the plain game and two in DotMod.
- DotMod keeps single missions in `missions/single/`. `Duels.LoadMaps` handles both.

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

## The installer

`installer/` is a small Windows program that carries the mod inside it.

| File | Job |
|---|---|
| `Program.cs` | The window |
| `GameFolder.cs` | Finds the game in the Steam libraries. Every file that is written or deleted goes through it. It refuses paths outside the game folder, and links. |
| `ModFiles.cs` | Installs and removes the mod and BepInEx, changes the BepInEx settings, and cleans up after versions before 0.12.0 |
| `DotMod.cs` | Removes DotMod and puts back a mod that was set aside for it |
| `README.txt` | Becomes `CWMultiplayer-README.txt` in the game folder |
| `build.sh` | Builds the mod and the installer |

It writes a small marker file when it installs BepInEx itself. Without the marker, BepInEx belongs to the player and is neither changed nor removed. The settings it writes start
BepInEx from `UnityEngine.dll`, type `MonoBehaviour`, method `.cctor`. Without them, BepInEx does not start in this old Unity.

### Removing DotMod

The installer only takes DotMod out. `DotMod.Remove` works in this order:

1. It finds a copy of the plain code with the right SHA-256: the game's own if Steam has already brought it back, the one an earlier installer kept in `CWMultiplayer-Backup`, or DotMod's own `Assembly-CSharp.bak`. Without one, or if
   there is a link in a folder it has to move or delete, it stops and changes nothing.
2. It puts that code back and deletes the `dotmod` folder.
3. It puts another mod back into `override`. DotMod sets such a mod aside in `override_disabled`. Versions 0.15 and 0.16 of the installer kept it in `CWMultiplayer-Backup`
   and wrote converted files, listed in `override/CWMultiplayer-files.txt`. Every name in that list is checked before anything is deleted.
4. It deletes `INIFileParser.dll` last. `Installed` looks for that file, so a removal that stopped half way can be tried again.

### Build it

You also need `python3` and `unzip`.

```sh
installer/build.sh "<game>/ColdWaters_Data/Managed" BepInEx_win_x86_5.4.23.2.zip steam_api.dll \
  microsoft.netframework.referenceassemblies.net45.1.0.3.nupkg
```

- The BepInEx zip is the one from BepInEx's GitHub release.
- `steam_api.dll` is Valve's file (Steamworks SDK 1.57), from the Windows-x86 folder of the `Steamworks.NET-Standalone_20.2.0.zip` release.
- The last one is version 1.0.3 of the NuGet package `Microsoft.NETFramework.ReferenceAssemblies.net45`. Mono's own libraries have functions that Windows lacks, and an
  installer built against those can fail there.

The script checks the SHA-256 of all three and stops if one is a different file. Use the plain game's `Managed` folder. The result is
`build/CWMultiplayer-Installer-<version>.exe`, with `-dev` at the end if logging is on.

### Release a version

1. Raise `Version` in `MultiplayerPlugin.cs`. The installer takes its number from there.
2. Raise `Wire.Version` if the new version cannot play with the last one. The games compare only this number, not the mod version.
3. Run the tests, the hook check for both game versions, and a battle in the game.
4. Build the dev installer from `dev`. Then bring `dev` into `public`, keep `On = false` in `mod/game/Log.cs`, and build the public one. Bring `main` to
   the same commit as `public`.

Before a public release, check Valve's terms for passing on `steam_api.dll`, and include the BepInEx license.

## Not finished

- **Never tried in the real game:** a second real player, a join code from another PC, a real router, the match ending, the new diving depths, the campaign, alone or together, suggestions, map markers, reconnecting, and missiles.
- **The installer** has updated an older version on Windows. Removing the mod or DotMod has only run in the tests, with Mono on Linux.
- **Many weapons at once.** Each game shares at most 16 weapons at a time. A further one waits until another has ended.

The order of work is in the [plan](plan.md#steps).
