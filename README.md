# cwmultiplayer

Multiplayer for Cold Waters. Early stage: there is no playable multiplayer yet.

- [Feasibility and plan](docs/plan.md)
- `mod/probe`: a small test mod that checks we can control an enemy sub in the real game
- `tools/HookCheck.cs`: checks the test mod's hooks against a given copy of the game code

Build the probe with Mono: `mod/build-probe.sh <game Managed folder> <BepInEx 5 x86 core folder>`.
You need your own copy of the game. No game files are stored here.
