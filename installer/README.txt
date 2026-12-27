CW MULTIPLAYER @VERSION@

Multiplayer and a custom campaign for Cold Waters 1.15g on Steam, also together with other mods.
Both players need the same version of this mod, and the same other mods.

START
Start Cold Waters from Steam and press Multiplayer in the main menu. Windows may ask to let the game use the
network. Allow it.

PLAY WITH A FRIEND
1. One of you presses "Host a session" and invites the other through Steam. No port has to be opened.
   Without Steam, send the join code instead. For that, hosting asks your router to open one port, and closes it
   again when you stop.
2. In the lobby the host chooses a duel against each other or a campaign on one side, and sets it up.
   In the campaign you cannot hit each other. Each player picks a sub. The guest presses "Ready" and the host starts.
   The guest can suggest another map or conditions, and the host uses them or not.
   In a campaign battle, point at the tactical map to mark it for your friend: Ctrl+1 for "go here",
   Ctrl+2 for "attack this" and Ctrl+3 for "watch out".
3. When a battle is decided, the game shows the result and goes back to the lobby.
Torpedoes, missiles, decoys and noisemakers work between both players. A missile that drops a torpedo can hit any
sub. Other missiles only hit a sub at the surface, as in the game itself.

PLAY ALONE
"Custom campaign" on the Multiplayer page: choose who to fight, how many battles and enemies, and Easy, Normal,
Hard or Elite. Your progress is kept. To try out multiplayer alone, host a session and press "Test alone with a
simulated friend".

DEPTHS
A warning shows below test depth, and an alarm sounds when the hull is close to being crushed. The depths follow
published figures. Real limits are secret, so these are estimates.

OTHER MODS
Mods for the plain game go into ColdWaters_Data\StreamingAssets\override, and work as they are. Their submarines and
missions are in the lobby too. Your friend needs the same override folder.
DotMod is different: it replaces the game's own code, and other mods stop it with an error. This installer offers to
remove DotMod, and puts back a mod that was set aside for it. To play with DotMod after all, clear that box. Then your
friend needs DotMod too.

WHEN THE CONNECTION IS LOST
Both games try to reconnect for a minute, and the battle goes on where it was. Until then the other sub waits at its
last known place. Weapons keep running, and may miss because of it.

WHICH MODPACKS ARE MISSING
The Multiplayer page lists your modpacks. If a friend cannot join because theirs are not the same, both of you see
which ones are missing, and which ones have a different version.

PROBLEMS
The dev version writes what happens to BepInEx\LogOutput.log in the Cold Waters folder. Send that file when
something goes wrong. It holds player names and what happened in the game. The public version writes no log.
The game itself always writes output_log.txt, and the loader adds a few lines to it when it starts.

REMOVE
Run the installer again and press "Remove".

Includes BepInEx 5.4.23.2 (LGPL-2.1), https://github.com/BepInEx/BepInEx
and Valve's steam_api.dll (Steamworks SDK 1.57).
