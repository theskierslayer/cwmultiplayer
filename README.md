# cwmultiplayer

Multiplayer for Cold Waters. Early stage: two games can connect and fight each other, or play a campaign on one side
against enemies of a chosen difficulty. The campaign can also be played alone. Missiles are not shared yet.

- [Feasibility and plan](docs/plan.md)
- `mod/game`: the mod itself: menu page, Steam, shared battles and the campaign
- `mod/net`: hosting, joining and the message format, with no ties to the game
- `installer`: the installer, which holds the mod and everything it needs, and can add DotMod
- `tests/run.sh`: tests for `mod/net` and the installer, including forged, oversized and random messages
- `tools/HookCheck.cs`: checks the mod's hooks against a given copy of the game code

Build the mod with Mono: `mod/build.sh <game Managed folder> <BepInEx 5 x86 core folder>`.
Build the installer, with the mod in it: `installer/build.sh <game Managed folder> <BepInEx zip> <steam_api.dll> <.NET Framework zip>`.
You need your own copy of the game. No game files are stored here.

Two branches: `dev` writes a detailed log, `public` writes none. They differ in one line of `mod/game/Log.cs`.
Work happens on `dev`.
