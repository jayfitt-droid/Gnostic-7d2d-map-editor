# Gnostic Game Link

**An optional mod for 7 Days to Die that connects the game to Gnostic - 7D2D Map Editor. Teleport to any spot on the editor's map and take pictures of POIs. Play your world straight after export, and pin notes in the game that show up in the editor.**

## New in 1.6.0

- **Protect the player during camera flights.** Enemies cannot hurt you while the game camera flies.
- **Save backups to keep.** Set how many backups of a save a rebuild keeps, from 1 to 10.

Both options are in the editor, in **Edit > Settings... > Game Link**. You need the editor v2.9.0 or later for them.

## New in 1.5.0

- **Camera flights.** Draw a camera path in the editor and click **Play in game**. The game camera flies along the path with the HUD hidden. Press **Esc** to stop.
- **Check in game.** The editor compares the POIs that the game loaded with the exported world. It lists each POI that is missing, extra, or at another position, rotation or height.
- **Rebuilds.** After a failed export, a rebuild no longer resets chunks that did not change. A rebuild of a large save no longer times out while the game still loads it.

**Gnostic Game Link 1.6.0 for game 3.4 works with the editor v2.5.0 or later. Use the editor v2.6.0 or later for the `editor` command, v2.8.0 or later for camera flights and Check in game, and v2.9.0 or later for the options that are new in 1.6.0. For game 2.6, use the editor v2.7.1 or later.** The editor v2.9.0 also works with Game Link 1.2.0 to 1.5.0, without the features that are new in later Game Link versions.

## What it does

**Teleport from the editor.** Right-click the map and click **Teleport Here**. You arrive in the game at that same spot.

**Check each issue in the game.** In the editor's Issues tab, click **Teleport** next to an issue to go straight to it.

**Fly through your world.** In the editor, press **J** and click points on the map to draw a camera path. Set the height above the ground and the speed, then click **Play in game**. The game camera flies along the path with the HUD hidden. Press **Esc** in the game to stop.

**Check the POIs.** In the editor's Issues tab, click **Check in game**. The editor compares the POIs that the game loaded with the export. It lists each POI that is missing, extra, or at another position, rotation or height. Double-click a row to go to it on the map, or teleport to it.

**Take pictures.** Right-click a POI or a place on the map and click **Take Picture**. The game moves you near it and takes a picture from above, with the HUD hidden. The editor saves the PNG in a `<project name> pictures` folder next to the project. To take a group of pictures, use **Take pictures of selection** with the **Multi-select** tool, or **Take pictures...** in the Issues tab.

**Play your world after export.** In **Export World**, select **After export > Start a new playtest save in the game**. If the game does not run, the editor starts it. If you have a save open, the editor asks first, and the game saves it and goes to the main menu. If there is an old playtest save, the editor makes a backup of it and deletes it. Then the game makes a new save named `<world> Playtest`, and you arrive at the centre of the editor's view. To continue the playtest save, select **Open the playtest save in the game** instead. Your other saves do not change.

**Rebuild changed chunks in the open save.** In **Export World**, select **After export > Rebuild changed chunks in the open save**. The game saves, and the editor writes the world. Then Game Link makes a backup of the save. The game loads the same save and makes the changed chunks again from the new world. The changes can be anywhere on the map. This changes your save: read "Before a rebuild" below.

**Pin notes in the game.** Press **F1** and enter `pin Check the bridge`, or only `pin`. Then open the project for that world. The editor shows each pin on the map and in the **Pins** list in the Issues tab, with **Teleport** and **Delete**. Game Link keeps the pins until you save the project, also when you close the game.

**Mark a POI.** Right-click a POI and click **Add Waypoint**. The game shows a temporary waypoint on its map and compass.

**See yourself on the map.** **Show player** (bottom right of the map) shows a purple arrow where you are and the way you face, and a trail where you went. **Follow player** keeps you in view while you walk.

**Find your place in the editor.** Press **F1** and enter `editor`. The editor centres its map on you and selects the POI you stand in.

**Step through the map.** In the editor's Issues tab, **Step through** lists the issues, traders, spawn points, tier 5 POIs or towns. Teleport to each in turn, also with **Ctrl+Alt+Right** in the game.

**A plug in the status bar** shows the state of the link. Grey: the game does not reply. Yellow: the game replies, but it does not have this world open. Green: you host the game, and it has this world open. Red: the mod is older than the editor needs, or the session check fails. Point to the plug to see why.

The editor checks that the game has the same world open before it teleports you or shows you on the map.

## Requirements

- 7 Days to Die 3.4 or 2.6 (also Undead Legacy), with Easy Anti-Cheat (EAC) off
- Single-player, or a game that you host on the same PC
- [Gnostic - 7D2D Map Editor](https://7daystodiemods.com/mods/gnostic-7d2d-map-editor) v2.5.0 or later (v2.9.0 or later for all features, v2.7.1 or later for game 2.6), on the same PC

Game Link does not work when you join another player's game or a dedicated server.

## Install

1. Close the game.
2. Download the file for your game from GitHub: **[GnosticGameLink-1.6.0.zip](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest/download/GnosticGameLink-1.6.0.zip)** for game 3.4, or **[GnosticGameLink-1.6.0-game2.zip](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest/download/GnosticGameLink-1.6.0-game2.zip)** for game 2.6.
3. Extract the `GnosticGameLink` folder into `%AppData%\7DaysToDie\Mods`. If the game uses its own user data folder (for example a Mod Launcher install), use the `Mods` folder there. One user data folder can hold only one of the two files. Create the `Mods` folder if it does not exist. The folder `Mods\GnosticGameLink` must contain `ModInfo.xml` and `GnosticGameLink.dll`. If you have an older Game Link, replace its folder.
4. Start the game with EAC off. With EAC on, the game does not load the mod.

To uninstall the mod, delete the `GnosticGameLink` folder.

## Quick start

1. Open your world in the editor.
2. Press **Ctrl+E**. Click **Use the game's GeneratedWorlds folder**, then select **After export > Start a new playtest save in the game**.
3. Click **Export**. The game starts and makes the playtest save.
4. In the editor, right-click the map and click **Teleport Here**.

The [user manual](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/v2.9.0/docs/USER-MANUAL.md#use-gnostic-game-link) explains each step.

## Before a rebuild

**Rebuild changed chunks in the open save** changes your save. In the rebuilt chunks, you lose player buildings, loot, land claims and bedrolls. The game can also remove vehicles and dropped backpacks there. A rebuild includes all of each POI on the changed chunks. Each of these POIs starts new, and trees that you cut down in the rebuilt chunks come back.

- Use the playtest save that the editor makes (`<world> Playtest`), not a save that you play for real. For another save, the warning tells you, and **Cancel** is the default button.
- Move vehicles and collect dropped backpacks first. Finish or drop the quests in the area. If a rebuild moves or deletes the POI of an active clear quest, the quest can fail when the save loads. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Read the warning before you click **Rebuild**. Click **Cancel** if you are not sure.

Game Link makes a backup of the save before the rebuild, in `%AppData%\7DaysToDie\GnosticGameLink\Backups\<world>` (or in the `GnosticGameLink` folder of the game's own user data folder). To restore a backup:

1. Close the game, or go to the main menu.
2. Rename the save folder, `%AppData%\7DaysToDie\Saves\<world>\<save>`. Do not copy the backup over it.
3. Copy the backup folder into `%AppData%\7DaysToDie\Saves\<world>`.
4. Rename the copy to the save name, `<save>`.
5. Continue the save in the game.

## Safe by design

- The mod listens only on your own PC (127.0.0.1, port 7790). Other computers cannot connect to it.
- Each time the game starts, the mod makes a new session token in your user folder. It accepts only requests that send this token, so a program that cannot read your files cannot control the game.
- It does not change your world or other players. Only **Rebuild changed chunks in the open save** changes your save (see above). The playtest save options use the `<world> Playtest` save and do not change your other saves.
- Waypoints are temporary. The game does not save them.
- It needs no other mods and changes no game files.

## For mod and tool authors

Your own tools can use Game Link too. The protocol is one line of text over a local TCP connection, with a JSON reply. Each request sends the session token from `%AppData%\7DaysToDie\GnosticGameLink\session-token`. The [developer guide](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/v2.9.0/docs/GAME-LINK.md) describes each request and reply, with a short example client. The source is in the editor's [repository](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/tree/main/mod/GnosticGameLink), under the GPL-3.0 licence.

---

## Bugs and feedback

To report a bug, use the [bug report form](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/new?template=bug_report.yml) on GitHub, and say that you use Game Link. No GitHub account? Post in the comments with the editor version (**Help > About**), the game version, and what happened. The game's log (`%AppData%\7DaysToDie\logs`) has lines that start with `[Gnostic Game Link]`.

## Support my work

The editor and the mod are free, and I build them in my spare time. If they save you time, you can buy me a coffee on [Ko-fi](https://ko-fi.com/jayfitt). Thank you!

---

*This is a fan-made mod. It is not made by or affiliated with The Fun Pimps.*
