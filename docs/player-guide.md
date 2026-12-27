# Player guide

This guide covers test version 0.17.1. The mod lets two people play Cold Waters together, sub against sub or side by side in a campaign.
Alone, you can play the [custom campaign](#custom-campaign) too, or [test the multiplayer part](#test-alone) with a simulated friend.

- [What you need](#what-you-need)
- [Install](#install)
- [Host a session](#host-a-session)
- [Join a session](#join-a-session)
- [Set up the duel in the lobby](#set-up-the-duel-in-the-lobby)
- [During the fight](#during-the-fight)
- [Custom campaign](#custom-campaign)
- [Test alone](#test-alone)
- [Depth warning](#depth-warning)
- [Other mods](#other-mods)
- [Update, turn off or remove](#update-turn-off-or-remove)
- [Troubleshooting](#troubleshooting)
- [Known limits](#known-limits)
- [Privacy and safety](#privacy-and-safety)

## What you need

- The Steam version of Cold Waters on Windows, version 1.15g. Other versions have not been checked.
- A friend with the same game and the same mod version. Give them the same installer you used.
- The same [other mods](#other-mods) on both PCs, or none.
- Steam running, if you want to use invites. Without it, you can join with a code instead.

## Install

There is no public download yet. The mod comes as one program:

| File | Which version |
|---|---|
| `CWMultiplayer-Installer-<version>.exe` | Public: the mod writes no log |
| `CWMultiplayer-Installer-<version>-dev.exe` | Dev: the mod writes a log, which helps to find problems |

You and your friend can use either one, as long as the version number is the same.

1. Close Cold Waters.
2. Open the installer. It looks for the game in your Steam libraries. If it does not find it, press **Browse...** and choose the folder that holds
   `ColdWaters.exe`. In Steam, right-click the game and choose **Manage > Browse local files** to see where that is.
3. If you have DotMod, a ticked box offers to remove it. Clear the box to keep it, see [DotMod](#dotmod). Without DotMod, the box is gray.
4. Press **Install or update** and wait for **DONE**. If it says **STOPPED**, the message says why.
5. Start the game from Steam.

A **Multiplayer** entry should appear in the main menu, below **Single Mission**. If it does not, see
[Troubleshooting](#troubleshooting).

The installer has updated an older version on a real Windows PC. Removing the mod or DotMod passes its tests, but has not been tried on Windows yet. It is not
signed, so Windows may warn about an unknown publisher.

No game file is replaced. The mod is loaded when the game starts, by the mod loader BepInEx, which the installer adds. If you already have
BepInEx for other mods, the installer uses yours and leaves it as it is.

## Host a session

1. In the main menu, open **Multiplayer** and press **Host a session**. If Windows asks whether the game may use the network,
   allow it.
2. Bring your friend in, in one of two ways:

| Way | What to do | Works when |
|---|---|---|
| Steam invite | Press **Invite a Steam friend** and pick them in the Steam window. | You are Steam friends and the Steam overlay is on. No port has to be opened. |
| Join code | Press **Copy code** and send it to them. | They are on your own network, or your router opened the port. The page tells you which. |

The Steam invite is the easier one. The code is made new each time you host, so an old one stops working.

### What the page says about the join code

| Message | Meaning |
|---|---|
| Asking your router to open port ... | Wait a few seconds. |
| Your router opened port ... | A friend anywhere can use the code. Copy it now, because it may differ from the one shown before. |
| Your router did not open the port ... | The code works only on your own network. Use a Steam invite, or [forward the port yourself](#forward-the-port-yourself). |
| Your internet connection cannot be reached directly ... | Your internet provider shares one address between customers. Use a Steam invite for friends elsewhere. |
| Windows did not let the game open a port ... | Only Steam invites work. |

The mod closes the port again when you stop hosting or quit. It asks the router for four hours at a time and does not renew, so
if you host for longer than that, stop and host again before someone new joins with a code.

### Forward the port yourself

1. In your router's settings, forward the TCP port shown on the page to this PC. It is normally 27541. The mod picks another
   one if that is taken.
2. Type your public address into the box on the page. The code changes to include it.
3. Copy the new code and send it.

## Join a session

- **By Steam invite:** accept it in Steam. If the game is closed, Steam starts it and the mod joins by itself.
- **By code:** open **Multiplayer**, paste the code into the box and press **Join**. Capital letters, spaces and dashes do not matter.

The two games then check that you have the same game version, mods and game data, and mod versions that understand each other. If
something differs, the message says what. Some mod versions can connect but behave differently, so still use the same version on both PCs.

### Compare your modpacks

The bottom of the Multiplayer page lists your modpacks, with their version or their number of ships and subs. If yours and your friend's are not the same,
the friend cannot join, and both of you see which packs one of you is missing and which ones differ.

| Name | What it is |
|---|---|
| Cold Waters itself | The game's own files |
| DotMod | [DotMod](#dotmod) |
| Converted submarines | What version 0.15 or 0.16 of the installer added to DotMod from another mod |
| Mod in override, Mod in priority | Files that another mod put in that folder |
| Other mod folders | Everything else in the game's data folder |

"Some files are not the same" means that both of you have the pack in the same version, but its files differ.

## Set up the duel in the lobby

The lobby opens as soon as you are connected. At the top, the host chooses what to **Play**:

- **Duel: fight each other**
- **Campaign: both against the computer**, where you cannot hit each other. See [With a friend](#with-a-friend).

The rest of this part is about the duel.

| Setting | Who picks it | Choices |
|---|---|---|
| Map | Host | The places used by the game's single missions, including those of your mods |
| Time | Host | Dawn, day, dusk or night |
| Weather, sea, sonar layer | Host | The game's own lists |
| Your sub | Each player | Submarines the game offers both to the player and as an opponent |

1. The host sets up the duel, and each player picks a sub.
2. The guest presses **Ready**. If the host changes the map or conditions after that, the guest has to press it again. The same goes for a guest who picks another sub.
3. The host presses **Start game**. It only works while the guest is ready and still has the lobby open.
4. Both games load the same mission. Continue from the briefing as usual.

### Suggest something else

The guest cannot change the map or conditions, but can suggest others, for a duel or for the next campaign battle:

1. Once the host has set up a battle, the guest presses **Suggest another map or conditions**.
2. The guest picks the map, time, weather, sea and sonar layer, and presses **Send suggestion**.
3. The host sees the suggestion and presses **Use this** or **No, thanks**. Nothing changes until then, and the guest is told the answer.

In a campaign, an accepted suggestion only changes the next battle, and it is forgotten when the host closes the game.

### Start from the game's menu instead

You can also start a normal mission from the game's menu. Both of you must pick the same single mission or training mission, and it
needs an enemy submarine, which becomes your friend's sub. The weather and sonar layer can then differ between the two games.
The game's own campaign cannot be shared.

## During the fight

This is about a duel. In a campaign, see [With a friend](#with-a-friend).

Your friend's sub takes the place of the enemy submarine, moved by their game instead of the computer.

**Shared:** the subs' movement, noise and damage, torpedoes, missiles, decoys, noisemakers, knuckles and active sonar.

- A hit counts in the game of the player who was hit. Your torpedo or missile passes through your friend's sub on your screen until their
  game reports the hit, and then you see "Your torpedo hit ..." or "Your missile hit ...".
- A missile that drops a torpedo can hit any sub. Other missiles only hit a sub at the surface, as in the game itself.
- Time compression cannot be switched on while your friend's sub is in the mission.

### When the connection is lost

Both games try to reconnect for 60 seconds, and a box counts down. This works in the lobby, in a duel and in a campaign, by Steam invite and by join code.

- The battle goes on meanwhile. The other sub waits at its last known place, and so do its weapons. Your own weapons keep running, and may miss because of it.
- When the connection is back, the battle goes on where it was, and hits from that time still count.
- If it does not come back in time, the session ends.
- A game that was closed or has crashed cannot come back this way. That player has to join again, and the host's game may keep the seat for a minute or two first.

This is new in 0.17.0 and has not been tried between two real PCs yet.

### How it ends

| You see | When |
|---|---|
| **YOU WIN** | Your friend's sub sinks, or they leave the battle for the menu |
| **YOU SUNK** | Your sub sinks |
| **GAME ENDED** | Your friend leaves the session, or the connection is lost and does not come back |

The result shows for 8 seconds, and then the game returns to the lobby. The lobby stays open for another round for as long as
you are both connected. This is new in 0.8.0 and has not been tried in the real game yet.

## Custom campaign

A row of battles against submarines that the computer commands, alone or with a friend on your side. It is new and has not been tried in the real
game yet.

### Alone

1. Open **Multiplayer** and press **Custom campaign**. The button is not there while you host or join, so leave the session first.
2. Choose what the campaign is made of:

| Setting | Choices |
|---|---|
| Your sub | The same list as in the lobby. You can change it before every battle. |
| Enemies | Subs of every navy, of one navy, or only one kind of sub |
| Map | One map, or another one in each battle |
| Difficulty | Easy, normal, hard or elite |
| Battles | 1 to 20 |
| Enemy subs | 1 to 8 in the first battle |
| Later on | The same number in every battle, or one more each time, up to 8 |

3. Press **Begin campaign**, then **Start battle 1**.

Sink every enemy sub to win a battle. If you are sunk or leave early, you can try the same battle again. After each battle the game goes back to the
campaign's page. You start every battle with a repaired and fully loaded sub.

Higher difficulty brings quieter enemies, a weaker hull and slower reloading. Later battles bring quieter enemies too. The time, weather, sea and sonar layer
differ from battle to battle. The mod uses the game's own difficulty setting during a battle and puts yours back afterwards.

Your progress is saved, so you can quit the game and press **Continue your campaign** another day. There is one campaign at a time. To change its settings,
give it up and make a new one.

### With a friend

1. Host a session, let your friend join, and set **Play** to **Campaign: both against the computer**.
2. Make a campaign or go on with your own. It is always the host's campaign, and the host keeps the progress.
3. Your friend picks a sub and presses **Ready**. They can also [suggest another map or conditions](#suggest-something-else). Then press **Start game**.

You start about 600 yards apart. A line on the screen shows how many enemies are left, and your friend's bearing, distance and damage.

- You cannot hit each other. Your weapons pass your friend's sub, and theirs pass yours.
- On the map, your friend's sub has your own color and "friend" after its contact name. If you select it as your target, a box says that it is on your side.
- Each enemy hunts one of you, and can turn to the other.
- If one of you is sunk or leaves the battle, the other fights on alone. If they then sink every enemy, the battle still counts as won.
- If your friend leaves the session, you also fight on alone.

#### Mark the map for your friend

While you both fight the same battle, you can put markers on each other's tactical map. Point at a place on the map and press:

| Keys | Marker |
|---|---|
| Ctrl+1 | Go here |
| Ctrl+2 | Attack this. It jumps to an enemy contact close to the pointer. |
| Ctrl+3 | Watch out |

- A marker stays on both maps for 3 minutes. You each have one of every kind, so a new one replaces your last one of that kind.
- Your friend also sees a line of text for 20 seconds with the bearing and distance from their sub. If you marked an enemy that their sonar has
  found, the line gives their own name for that contact, because each game names its contacts itself.

To try the campaign without a friend, use the [simulated friend](#test-alone). It stays close to you, fires at the enemies and marks its target on your map, but no enemy hunts it. You cannot hit it here either, so choose
the duel to practice shooting at it.

## Test alone

1. Host a session.
2. Press **Test alone with a simulated friend**. The lobby opens. Here you pick the simulated friend's sub too.
3. Wait about two seconds for it to be ready, then press **Start game**.

In the lobby, it suggests another time of day once, so you can try answering a suggestion.

What the simulated friend does in a duel:

- It appears about 3,000 yards off your right side, at your depth, and circles slowly at 8 to 16 knots.
- It fires a torpedo after about 45 seconds, and again from time to time, one at a time. If its sub carries both, it takes turns with torpedoes and missiles.
- It drops a noisemaker when your torpedo gets close, at most every 30 seconds.
- Your noisemakers have an even chance of distracting its torpedo for a while.
- Two hits from you sink it.

It uses a real network connection on your own PC, so it tests everything except Steam and your router. It needs a port on this PC,
so the button is off when Windows did not give the game one.

## Depth warning

The game crushes a sub that goes too deep, without warning. The mod adds one, in every mission, alone or together:

- **Yellow, "Below test depth":** you are deeper than the sub's test depth.
- **Red with an alarm, "CRUSH DEPTH NEAR - COME UP NOW":** you are within 150 feet of the depth that crushes the hull, or will reach
  it in about 20 seconds at your present rate of descent.

Damage makes the crush depth shallower, and the warning takes that into account.

Since 0.9.0 the depths themselves are different too, in every mission. The mod uses published test and crush depths instead of the game's, and the crush
depth no longer varies by chance. [Diving depths](depths.md) lists them for each sub, with sources. Real limits are secret, so these are
estimates. A sub that is not on the list keeps the game's own depths.

## Other mods

Mods for the plain game go into the folder `ColdWaters_Data\StreamingAssets\override` and work as they are. Follow that mod's own instructions. Their
submarines and missions are in the lobby too. Your friend needs the same files, and the Multiplayer page [compares them](#compare-your-modpacks).

A mission that needs a sea map you have not downloaded is not in the lobby's list of maps.

### DotMod

DotMod is different: it replaces the game's own code, and mods for the plain game stop it with an error. Since 0.17.0 the installer therefore no longer
installs DotMod. If it finds DotMod, it offers to remove it, and the box for that is already ticked.

- **Removing it** deletes the `dotmod` folder and puts the plain game code back. The installer uses a copy that is still on your PC, and changes nothing if there is
  no good one. If the installer or DotMod had set another mod aside, that mod goes back into `override`.
- **Half removed:** if only the `dotmod` folder is gone, the game cannot load. The installer can finish the job.
- **Keeping it:** clear the box. The mod still works with DotMod 0.4c, but your friend then needs the same DotMod. Leave DotMod's newer menu, `UseNewGUI`, off, because the
  Multiplayer entry is only added to the classic menu.
- **Submarines from another mod** that version 0.15 or 0.16 of the installer added to DotMod are taken out when you remove DotMod, and the original mod comes back.

**Do not use DotMod versions before 0.4c.** According to DotMod's own release notes, they held code that could delete the game folder.

## Update, turn off or remove

- **Update:** close the game, open the new installer and press **Install or update**. Your campaign is kept, also from the test versions that came as a zip. Your friend
  needs the same version.
- **Turn off for now:** rename `winhttp.dll` in the game folder to `winhttp.dll.off`. Rename it back to turn the mod on. This also turns off other BepInEx mods.
- **Remove:** open the installer and press **Remove**. This also deletes your saved campaign. If the box for DotMod is ticked,
  DotMod is removed too. BepInEx stays if you had it before or other mods use it.

If the installer finds no good copy of the plain game code, it cannot remove DotMod. Then choose **Properties > Installed Files > Verify integrity** for the game in Steam, which brings the plain game files back,
and run the installer again.

## Troubleshooting

Only the dev version of the mod writes a log: `BepInEx\LogOutput.log` in the game folder. It starts afresh each time the game starts, so copy it before you restart. With the public
version, install the dev version with the same number over it, and make the problem happen again.

The game itself always writes `output_log.txt`. With either version, the mod loader adds a few lines to it at the start, which cannot be turned off.

### Installing

| Message | What to try |
|---|---|
| Cold Waters is not in this folder. ... | Choose the folder that has `ColdWaters.exe` in it. |
| Cold Waters is running. ... | Close it. If you do not see it, end it in Task Manager. |
| Windows did not allow it ... | Answer **Yes** when the installer offers to open again as administrator. |
| Another mod loader is installed ... | Another mod put its own `winhttp.dll` in the game folder. Remove that mod first. |
| There is no good copy of the plain game code to go back to. ... | In Steam, choose **Properties > Installed Files > Verify integrity**, then try again. |
| The override folder has other files in it, so your other mod stays in ... | Move those files away, and move the mod from the folder that the message names into `override` yourself. |
| ... is a link to another place. ... | A folder in the game folder points somewhere else. Remove that link yourself. |

### Starting the game

| Problem | What to try |
|---|---|
| DotMod stops with an error after you added another mod | That mod is probably made for the plain game. Remove one of the two, see [DotMod](#dotmod). |
| DotMod is only half removed, so the game cannot load. ... | Close the game, run the installer and leave the box for removing DotMod ticked. |
| The game does not open | End any old Cold Waters in Task Manager and try again. If it still does not open, [turn the mod off](#update-turn-off-or-remove). If it opens then, the mod is the cause, and the log should show why. |
| No Multiplayer entry in the menu | Check that `winhttp.dll` is next to `ColdWaters.exe`. With DotMod, check that `UseNewGUI` is off. Then look in the log: it should say `MOD READY` and `menu: Multiplayer entry added`. |
| The log says `MOD LOADED WITH ... FAILED HOOKS` | Your game version is not one the mod knows, or another mod changes the same things. |
| There is no log, with the dev version | The mod loader did not start. Run the installer again, and check whether your antivirus removed `winhttp.dll`. |

### Steam

| Message | What to try |
|---|---|
| Steam: not available. Is Steam running? | Start Steam, sign in, and start the game from Steam. |
| The Steam overlay is off ... | Turn on the overlay in Steam's settings, or use the join code. |
| Steam: could not load steam_api.dll ... | Run the installer again. |
| Could not join: the session is full or has ended. | Ask your friend to host again and send a new invite. |

### Connecting

| Message | What to try |
|---|---|
| Still reading the game's data files ... | Wait a few seconds after the game starts, then try again. |
| That join code is not complete or has a typing mistake. | Copy the whole code again. |
| The join code is wrong or from an older session. | Ask the host for the code now on their page. |
| Could not reach the host. ... | The host must still be hosting, and their page must say the router opened the port. Otherwise use a Steam invite. |
| The host did not answer. | Something answered but did not finish connecting. Try again, or use a Steam invite. |
| The host has a different version of this mod. | Install the same version on both PCs. |
| You and ... need the same modpacks. ... | The message names the packs that are missing or different, see [Compare your modpacks](#compare-your-modpacks). Only files that change a fight count, such as ships, weapons, sensors and missions. Verify the game files in Steam and remove other mods on both PCs, then put the same [mods](#other-mods) on both. |
| You have the same mod files as ..., but a different game version, or DotMod is only half installed ... | Both need game version 1.15g. Run the installer on both PCs. |
| The session already has two players. | Only two can play. If you were in it and your game closed, wait a minute or two and join again. |
| The connection to ... is lost. Reconnecting. | Wait. See [When the connection is lost](#when-the-connection-is-lost). |
| The connection to ... was lost too often. | It broke more than ten times in a short while. Host again, and look for the cause, such as weak Wi-Fi. |
| The host did not wait any longer. Join again. | The connection came back too late. Join again. |
| Lost the connection to ... | The two games could not reconnect in time. Host again and rejoin. |

### In the lobby and the fight

| Problem | What to try |
|---|---|
| Your weapons do not hit your friend, or the simulated friend | You are in a campaign, where you are on the same side. Choose the duel in the lobby to fight each other. |
| **Start game** stays off | The guest must press **Ready** and keep the lobby open. They have to press it again after any change to the battle or to their own sub. |
| "Your game does not have the map ..." | Pick another map, and check that you both have the same mods. |
| "This mission has no enemy submarine ..." | Use the lobby, or pick a mission with an enemy submarine, such as The Duel. |
| "... is in a different mission." | Both of you must start the same mission. |
| "Campaign battles cannot be shared." | Use the lobby or a single mission. |
| "The session was closed because of an error." | Host again, and send the log. |
| "The battle could not be started." | Send the log, which says why. |

When you report a problem, say what you were doing and add `BepInEx\LogOutput.log`. The log contains your friend's Steam name and the list of your modpacks.
The mod does not write the join code or Steam IDs to it.

## Known limits

- Two players only.
- Surface ships and aircraft are not shared.
- These have not been tried in the real game yet: the match ending, the new diving depths, the campaign, removing DotMod, reconnecting, suggestions in the lobby, map markers, missiles between players, a second real player, joining by code from another PC, and opening a router port. The
  parts that do not need the game pass their tests.
- If the game crashes while hosting, the router normally closes the port within four hours. Some routers only accept a
  port without a time limit. On those it stays open until you remove "Cold Waters multiplayer" in the router's settings.
- Only Windows has been tried.

## Privacy and safety

- **Only give the join code to the person you play with.** It holds your network address and the session's secret. Anyone who has it can
  try to take the second place while you are hosting.
- What the games send each other during play is encrypted and cannot be changed on the way. Your player name, a fingerprint of your game files
  and the list of your modpacks are sent readably while joining.
- Each game has to know where the other sub is. A friend with an altered game could cheat, so play with people you trust.
- With a Steam invite, only the people you invite can join.
- The [security audit](security-audit.md) lists what was checked and what the limits are.
