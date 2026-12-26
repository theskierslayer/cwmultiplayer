# cwmultiplayer

Multiplayer for Cold Waters: two players fight sub against sub, each in their own game. You host from the game's main menu and invite a
friend through Steam or with a join code. It works with and without DotMod, and it replaces no game files.

This is an early test version, 0.12.0. Movement, torpedoes, noisemakers, active sonar and damage are shared, and a lobby sets up the
map, conditions and subs. Missiles are not shared yet. There is also a custom campaign against computer subs, for one
player or for two on the same side. So far it has been played against the built-in simulated friend, not yet
between two PCs.

## Documentation

| For | Read |
|---|---|
| Playing: install, host, join, campaign, test alone, fix problems, remove | [Player guide](docs/player-guide.md) |
| Working on the code: build, test, how it fits together | [Developer guide](docs/developer-guide.md) |
| The network messages, byte by byte | [Network messages](docs/protocol.md) |
| Test and crush depths of each sub, with sources | [Diving depths](docs/depths.md) |
| What was checked for security, and the known limits | [Security audit](docs/security-audit.md) |
| Why it is built this way, and what comes next | [Feasibility and plan](docs/plan.md) |

## Quick build

You need Mono and your own copy of the game. No game files are stored here.

```sh
tests/run.sh                                                             # tests, no game needed
mod/build.sh <game Managed folder> <BepInEx core folder>                 # the mod
installer/build.sh <game Managed folder> <BepInEx zip> <steam_api.dll>   # the mod in an installer
```

## Branches

`dev` writes a detailed log and `public` writes none. They differ in one line of `mod/game/Log.cs`. Work happens on `dev`.

## License

The code in this repository is under the [MIT License](LICENSE). The installer also holds BepInEx (LGPL-2.1) and Valve's `steam_api.dll`,
which have their own terms. This is a fan project, not made or endorsed by the makers of Cold Waters or DotMod.
