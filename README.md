# cwmultiplayer

Multiplayer for Cold Waters. Early stage: two games can connect and fight one against one. Torpedoes, noisemakers, active sonar and
damage are shared, and a lobby sets up the map, weather and subs. Missiles are not shared yet.

- [Feasibility and plan](docs/plan.md)
- `mod/probe`: the mod itself, still an early test version: menu page, Steam, and the friend's sub in your mission
- `mod/net`: hosting, joining and the message format, with no ties to the game
- `tests/run.sh`: tests for `mod/net`, including forged, oversized and random messages
- `tools/HookCheck.cs`: checks the test mod's hooks against a given copy of the game code

Build the mod with Mono: `mod/build-probe.sh <game Managed folder> <BepInEx 5 x86 core folder>`.
You need your own copy of the game. No game files are stored here.
