# Gnostic - 7D2D Map Editor: User Manual

This manual tells you how to make and change worlds for 7 Days to Die.

> The manual on the `main` branch can describe changes that are not released yet. The [manual for v2.9.0](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/v2.9.0/docs/USER-MANUAL.md) agrees with the latest release.

## Contents

1. [What the editor does](#1-what-the-editor-does)
2. [Before you start](#2-before-you-start)
3. [The window](#3-the-window)
4. [Worlds and projects](#4-worlds-and-projects)
5. [The tools](#5-the-tools)
6. [The Generate panel](#6-the-generate-panel)
7. [The six stages](#7-the-six-stages)
8. [Example workflows](#8-example-workflows)
   - [Guided tours](#guided-tours)
9. [Validate and export the world](#9-validate-and-export-the-world)
10. [Keyboard shortcuts](#10-keyboard-shortcuts)
11. [Words in this manual](#11-words-in-this-manual)
12. [Report a bug](#12-report-a-bug)

## 1. What the editor does

The editor makes and changes worlds for 7 Days to Die. You can open a world that the game generated, or you can make a new world.

You can make a world in two ways:

- **With the tools.** You shape the ground, paint biomes, draw roads and put each POI, town and spawn point on the map.
- **With the Generate panel.** The editor makes the world in six stages, the way the game's world generator does.

**You can use the tools and the stages together.** For example, generate the terrain, then change one mountain with the Raise tool. Or draw a city with the Town tool, then let the Highways stage connect it to the other towns. Every stage and every tool changes the same world.

The editor writes a world folder that the game loads directly. The game does not need a mod.

The editor reads stamps, prefabs and biome colours from your copy of the game. It does not include game files.

The editor reads prefabs from `LocalPrefabs` in the user data folder. The game's prefab editor saves your prefabs in that folder. The editor also reads prefabs from mods that have a `ModInfo.xml` file. If two prefabs have the same name, the editor uses the prefab from `LocalPrefabs`, as the game does.

## 2. Before you start

You need:

- Windows 10 or 11 (64-bit).
- 7 Days to Die, version 3.x.

### Install the editor

Download the editor from the [releases page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases). Use one of these files:

- `Gnostic-7D2DMapEditor-win-Setup.exe` installs the editor for your Windows user. It does not need administrator rights.
- `Gnostic-7D2DMapEditor-win-Portable.zip` does not install. Unzip it and run `Gnostic - 7D2D Map Editor.exe`.

Windows SmartScreen can show "Windows protected your PC". The editor is not signed. Click **More info**, then click **Run anyway**.

The installed editor looks for a new version at start. If a new version is available, the editor opens a dialog.
Click **Install** to download the new version and restart the editor. The editor asks whether to save your changes before the download.
If the download fails, the editor stays open and keeps your work.
Click **Later** to close the dialog. To turn off this check, open **Edit > Settings...**. Select **General**. Turn off **Check for updates at start**.
To look for a new version, click **Help > Check for Updates...**. This menu item is unavailable while the editor is busy.

### Editor settings

Click **Edit > Settings...** or press **Ctrl+,**. Select a section in the list on the left.
Type in **Find a setting** to search all sections. Click a result to go to that setting.

- **General** controls autosave, the update check at startup and quick tips. Turn off **Autosave every 5 minutes** to stop autosave. Turn off **Show tips at startup** to start without a tip.
- **Game** sets the game folder, its user data folder and the world backup folder. Select a recent game folder from the list or click **Browse...**.
- **Game Link** sets what the editor does with the game. See [Game Link](#game-link).
- **Prefabs** controls which prefab sources the editor uses.
- **Appearance** sets the theme and the colours.

The editor saves each change when you make it. Click **Close** to close the dialog. Press **Esc** in the search box to clear the search. Press **Esc** again to close the dialog.

#### Game Link

Select **Game Link** in **Edit > Settings...**.

If Game Link is not installed, click **Get Game Link** to open the release page.

- **Teleport to the map view after export** is on by default. After a playtest export, the game moves the player to the centre of the map view. Turn it off to open the save and leave the player in place.
- **Show the player when the game connects** is off by default. Turn it on to have **Show player** turn on by itself when the game has this world open. After you turn off **Show player**, it stays off until the game opens the world again.
- **Bring the editor to the front when I type "editor" in the game** is off by default. Turn it on to have the editor come in front of the game. If this is off, or Windows does not permit it, the taskbar button of the editor flashes.
- **Save backups to keep** is 3 by default. Select 1 to 10. It applies to the backup before a rebuild and before a new playtest save. A lower number removes old backups only when the next backup is made.
- **Protect the player during camera flights** is off by default. Turn it on to stop enemies from hurting the player while the camera flies. The protection ends when the flight ends, stops early or fails. If you had god mode on before the flight, it stays on.

Game Link 1.6.0 or later is necessary to use your number for a rebuild and to protect the player. With an older Game Link, the dialog shows which file to install. Until then, a rebuild keeps 3 backups and camera flights do not protect the player. The backup before a new playtest save uses your number with any Game Link version.

#### Prefabs

Select **Prefabs** in **Edit > Settings...**. Both switches are on by default.

- Turn off **Use prefabs from Mods** to skip prefabs that only come from Mods.
- Turn off **Use prefabs from LocalPrefabs** to skip prefabs that only come from LocalPrefabs.

When you turn off a switch, the generator does not place those prefabs in towns or the wilderness. The prefab list and the trader list do not show them, so you cannot place them. The **Groups** list does not show groups from Mods when **Use prefabs from Mods** is off. Prefabs that also come with the game are always available. Prefabs on the map stay in place when you change these settings. The editor saves these settings for each game folder.

### Set the game folder

The editor finds the game through Steam. Open **Edit > Game Folder** to see the game folders you used. The most recent folder is at the top. A tick shows the current folder. Click a folder to switch to it.

To add a game folder, click **Edit > Game Folder > Browse...**. Select the folder that contains the `Data` folder.

You can also click **Change...** on the **World** tab. Wait for the current operation to finish before you change the folder. You can edit or save the world again after the editor loads the game data.

The first time a game folder has extra prefabs in Mods or LocalPrefabs, the editor asks if it can use them. Click **Use them** to include them. Click **Don't use them** to skip them. The editor remembers your choice for that game folder. To change it, open **Edit > Settings... > Prefabs**.

#### Game 2.x and Undead Legacy

For game 2.0 through 2.6, select that install in **Edit > Game Folder**. The **World** tab shows the game version and its user data folder. The default user data folder is `%APPDATA%\7DaysToDie`. A Mod Launcher install usually uses the game folder.

With a game 2.x folder, the editor arranges town districts as game 2.x does.

To change the folder for this install, open **Edit > Settings...**. Select **Game**. Under **User data folder**, click **Change...**. Select the folder that the game uses for its data. To restore automatic detection, select the folder that the editor detected for this install.
If you select a different folder named `Mods`, a game folder, or a folder in a game folder, the editor asks before it uses that folder. If a saved folder has this problem, the **World** tab shows a warning below the user data folder.

With Undead Legacy installed, the editor looks for worlds in `UndeadLegacy\GeneratedWorlds` inside the user data folder. It looks for saves in `UndeadLegacy\Saves`.

## 3. The window

The editor opens where you closed it if that screen is still connected.

Go to **Help > User manual** to open this manual. The manual opens at the version of your editor. To see the version of your editor, click **Help > About**. Press **Ctrl+C** in that window to copy the version.

The window has these areas.

| Area | What it holds |
|---|---|
| **Ribbon** (top) | The tools in four groups (Navigate, Terrain, Paint and Build). It also has **Layers** (what the map shows) and the **Generate**, **Validate**, **Export**, **Package** and **Backup** buttons. |
| **Tool panel** (left of the map) | The settings and buttons of the tool that you use. Refer to [Tool panel and map card](#tool-panel-and-map-card). |
| **Side panel** (right) | Six tabs: **Prefabs**, **Placed**, **Issues**, **World**, **Generate** and **History**. In the Flat theme, the six tabs are in one row. Each tab has an icon above its name. Drag the edge of the panel next to the map to make it wider or narrower. To move the panel to the left of the map, clear **View > Side Panel on the Right**. |
| **Status bar** (bottom) | The cursor position, height, biome and prefab under the cursor. It also shows the brush size, the world size, the latest message and the zoom. |

The side panel leaves space for the map. If you make the window narrower, the panel can also get narrower. When you make the window wider again, the panel gets its width back. The editor remembers the width you set when you close it.

You can also show the **Messages** panel under the map. Refer to [Read the messages](#read-the-messages).

In a short window, the Flat ribbon shows one row of icons.

The editor shows the game's own names, for example **Pine Forest** and **Old West**, not `pine_forest` and `oldwest`. A POI shows its game name with its file name below it, and search finds either name. Saved files keep the game's file names.

### Quick tips

The editor shows a tip when it starts on the start screen. Click **Next tip** to read another tip, or click **Close**. Clear **Show tips at startup** to stop tips from opening at startup. To open the dialog again, click **Help > Quick tips**.

### What's new

After the first installation, or an update with new features, the editor shows **What's new in Gnostic** one time. It shows when the editor starts on the start screen. The quick tip then waits for the next start. **Show tips at startup** does not change this.

- To back up a world, click **Open Back Up World...**.
- To read all the changes, click **Full release notes**. The release page opens in your web browser.
- To close the dialog, click **Continue**.

To open the dialog again, click **Help > What's new**.

### Tool panel and map card

The tools with settings have a tool panel. These are the terrain brushes, **Stamp**, **Mountain range**, **Paint biome**, **Paint radiation**, **Water fill**, **Road**, **Bridge**, **Town**, **Prefabs**, **Trader** and **Camera path**. Other world tools have no panel. In Land mode, the Land tool panel takes the place of the side panel. The name at the top shows which tool you use.

The buttons that build or remove are at the bottom of the panel. A button is grey when it cannot do anything.

- To put the world tool panel on the right of the map, click **View > Tool Panel on the Right**. The editor remembers this setting. If the side panel or side bar is on the same side, the tool panel is between it and the map.
- To read the full hint of a world tool, point at its name at the top of the panel.

A card at the bottom left of the map tells you what to do with the current tool. The mouse actions are in bold. The card has these parts:

- The name of the tool.
- What to do now.
- The keys that you can use. A **+** between two keys means that you hold the first key.
- Facts about, for example, the town plan, the bridge or the camera path. This part shows only when there are facts.
- **Right-drag to pan**: hold the right mouse button and drag to move the map. This works with all tools.

To make the card smaller, click the arrow at its top right. The card then shows only the name of the tool and the facts. To show all of the card again, click the arrow again. The setting is the same for all tools, and the editor remembers it.

The card is visible by default. To turn it off or on:

- In both themes, click **View > Map Card**.
- In the Modern theme, you can also click **Layout** in the title bar and use **Map card**. This also works in Land mode, where the **View** menu is not available.

When the card is off, it does not show in World mode or in Land mode. This includes the facts. The editor remembers this setting.

You can click, drag and zoom the map through the card. Only the arrow uses the mouse.

For a brush, the card goes away after the first stroke that changes the map or drawing. This includes **Brush** and **Erase** in Land mode. The card shows again when you start the editor again.

If there is not sufficient space for the full card, it shows only the name of the tool and the facts, without the arrow. On a small map, it shows only the facts.

### Choose a theme

The editor has two themes.

| Theme | What it shows |
|---|---|
| **Flat** | The ribbon and the side panel that this manual shows. This is the default theme. |
| **Modern** | A slim title bar, one row of tools and a side bar with icons. |

To change the theme:

1. Open **Edit > Settings...**.
2. Select **Appearance**.
3. Under **Theme**, select the **Flat** or **Modern** preview.
4. Click **Restart now** to apply the theme. If the world has changes, the editor asks you to save them.

To change the colours, open **Edit > Settings...**. Select **Appearance**. Under **Colours**, select **System**, **Light**, or **Dark**. The colours change immediately. **System** is the default and uses the light or dark setting of Windows.

The tools and the panels do the same work in the two themes. The Modern theme has these differences:

| Area | In the Modern theme |
|---|---|
| **Title bar** | It holds the menus. The **Side bar** button shows or hides the side bar. The **Layout** button holds the layout settings. |
| **Toolbar** | Each tool shows its name. **Layers**, **Generate**, **Validate**, **Export**, **Package** and **Backup** are at the right. The toolbar shows as much as fits in the window. In a narrow window, it first hides the words on these buttons, then the names below the tools. In a short window, it always hides the names below the tools. |
| **Side bar** | Click an icon to open a view. Click the icon of the open view to close the side bar. To move the side bar, click **View > Side Bar on the Right**. |
| **Status bar** | It shows the number of errors and warnings. Click the numbers to open the **Issues** view. |

### Move around the map

- Turn the mouse wheel, or press **+** and **-**, to zoom.
- Press **Home** to see the whole map.
- Drag with the right mouse button to move the map. This works with every tool.

### Layers

Click **Layers** to choose what the map shows. Select **Dead ends** to mark street tile exits with no road or street tile in front of them. This also marks exits that face the closed side of the next street tile. It does not mark airport tiles, runways, taxiways, or exits that lead into their own placed POI group. The markers update after each edit. You can see them before you run **Validate**.

Select **Town districts** to colour the street tiles in built towns by district. The **Districts** legend shows which districts are on the map. Districts with the same colour share one row. The editor uses grey for tiles with no known district. The layer is off by default. The editor remembers your selection.

Select **POI tiers** to colour points of interest (POIs) by difficulty. Tier 0 is the easiest. Tier 5 is the most difficult. Grey marks POIs with no known tier. The **POI tiers** legend shows a bar and a count for each tier. The longest bar shows the tier with the most POIs. The header shows the total number of POIs in the legend. The layer is off by default. The editor remembers your selection.

### Find a placed prefab

The **Placed** tab lists the POIs, street tiles and parts in your world. In both themes, the list shows one heading for each prefab and one line for each copy. The heading shows the friendly name, file name and difficulty tier. Each line shows the map coordinates for that copy. If biome data is available, the line also shows the biome at the centre of the copy. Point to the biome to see its colour code from `biomes.xml`.

1. Click the **Placed** tab in the side panel.
2. Type a name in the search box. Press **Ctrl+F** to move the cursor to this box. The map shows a ring around each copy that matches the search.
3. To show only one type of prefab, select a category.
4. Click a copy to zoom to it.
5. To select a copy, double-click its line or press **Enter**.
6. To zoom to a copy and select it in one click, click its crosshair button.

The list has a section for **LocalPrefabs**, one for each mod, and one for **Game**. Each mod section uses the name of the mod. Prefabs that are not installed, for example after you remove a mod, are in the section **Not in the game folder**. A prefab stays in the section of its mod when you turn off the source in **Edit > Settings... > Prefabs**. Each heading shows the number of copies that match the category and search. The editor hides sections with no matches.

Only **Game** starts open. When you change the search words, the editor opens all sections with matches. When you clear the search, the editor restores the open and closed sections from before the search. The map also shows a ring around matches in closed sections.

Click a heading to open or close its section. You can also press **Tab** to go to a heading, then press **Space** or **Enter**. Press **Down** to go to the copies below it. Closing a section keeps the current copy selected.

### Read the messages

The status bar shows only the latest message. The **Messages** panel shows all the messages of this session. Each line shows the time of the message. The header shows the number of lines. It shows the warning and error counts when there are warnings or errors. The panel shows only when a world is open.

- To show or hide the panel, click **View > Messages**, or click the **Messages** button in the status bar, at the right of the message. You can also press **Ctrl+M**. When you start the editor again, the panel is open or closed as before. The editor remembers the height you set.
- Drag the top edge of the panel to make it taller or shorter.
- The panel always leaves space for the map. If you make the window shorter, the panel can also get shorter. When you make the window taller again, the panel gets its height back.
- The newest message is at the bottom. The panel scrolls to each new message. If you scroll up to read an older message, the panel does not move.
- A circle with an X marks an error, for example **Autosave failed**. A triangle marks a warning, for example a setting that the editor could not save.
- A folder marks the start of a load or the creation of a world. A check mark in a circle marks a completed operation. A disk marks a save, a write, or an autosave.
- Autosave messages show as dim lines. They do not replace the message in the status bar.
- A message that shows progress uses one line, for example **Drawing the map image... 40%**. The editor updates that line.
- After a Generate stage runs, the panel shows the status bar message, then the full status line of each stage that changed. The name of the stage is at the start, for example **Town sites: Plan cleared.**
- Click **Copy** to copy all the messages as text. To copy only some messages, select them (Ctrl+click or Shift+click), then click **Copy** or press **Ctrl+C**.
- Click **Clear** to remove all the messages.
- When you click a line, the panel gets the keys. Then **Page Up**, **Page Down** and the arrow keys scroll the panel, and the map keys (for example **Delete**, **Q**, **E** and the tool keys) do not change the map. Click the map to use the map keys again.

The editor does not save the messages in the project. The panel keeps the last 1,000 messages.

### Go to a place in the game

You can copy a command that moves you to a place on the map when you play the world.

1. Right-click the place on the map. Do not move the mouse while you click.
2. Click **Copy teleport command**, then select the direction that you want to look in. The menu shows each command.
3. In the game, press **F1** to open the console. Paste the command and press Enter.

The game puts you on the ground at that place. The numbers in the command are the same as the numbers in the status bar.

#### Use Gnostic Game Link

Gnostic Game Link connects the editor and the game on the same PC. It works with 7 Days to Die 3.4 and 2.6. It also works with Undead Legacy on 2.6. The editor needs Game Link 1.2.0 or later. Install Game Link 1.6.0 to use all features on both game versions. Camera flights need Game Link 1.4.0 or later.

Both game versions use `%APPDATA%\7DaysToDie` as the user data folder by default. The game loads mods from `Mods` in that folder. Each user data folder can hold one Game Link build. If you play both game versions, use a separate user data folder for game 2.6, for example with a Mod Launcher install. Put the game 2.6 build in that folder's `Mods` folder.

1. Close the game.
2. Download `GnosticGameLink-1.6.0.zip` for game 3.4 or `GnosticGameLink-1.6.0-game2.zip` for game 2.6 from the editor's [release page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest).
3. Open the user data folder shown on the **World** tab.
4. Create the `Mods` folder if you need it.
5. Extract the `GnosticGameLink` folder into `Mods`. The folder `Mods\GnosticGameLink` must contain `ModInfo.xml` and `GnosticGameLink.dll`.
6. Start the game with Easy Anti-Cheat (EAC) off.
7. Play in single-player or host the game on this PC.

##### Teleport and add a waypoint

1. Open the same world in the editor and in the game. Export the world first if it has no game world folder.
2. Right-click a place in the editor. Click **Teleport Here** to go to the place in the game.
3. To mark a POI, right-click the POI and click **Add Waypoint**. The game shows a temporary waypoint on the map and compass. The game does not save the waypoint.

The waypoint option shows for POI names of up to 64 characters. The name can use letters A to Z, digits, underscores and hyphens.

The editor compares the world in the game with the world folder you opened or last exported to. If they differ, the editor asks if you want to continue. Check the world names before you continue.

The map menu shows **Teleport Here**, **Add Waypoint** and the picture options only while the game replies to Game Link (the plug icon is not grey). They stay grey until the player is in the world and alive. **Copy teleport command** always shows.

Each time you start the game, Game Link makes a new token. The editor uses this token to connect. If you get a token error, start the game again. If the problem continues, install the mod that matches the editor.

If you installed Game Link, a plug icon appears in the status bar. The icon is grey if the game does not reply. It is green if you host the game and the game has this world open. It stays green if the player dies. It is yellow at the main menu, while the game loads, or if the game has a different world open. It is also yellow if you join another player's game or if you have no export folder. It turns red if the game replies but the mod is too old or rejects the session. Point to the icon to read the connection status. If the installed build is for a different game version, the tooltip names the ZIP to install.

After a teleport, the status bar tells you if the editor has changes since export. Export again to use the latest terrain. A saved game keeps the terrain in chunks that it already generated.

##### Take pictures

You need a project file (`.7dmap`) first. After an export, or if you opened a world folder, **Save** writes the world folder and does not make a project. Click **File > Save Project As...** (Ctrl+Shift+S) to save one. Keep the suggested name to keep the link to the export folder. If you type another name, Game Link no longer matches the world in the game.

Right-click a POI or a place on the map and click **Take Picture**. The game moves the player near the target. It takes a close view from above with the HUD hidden.

The camera faces the front of a POI if there is room. The game waits for the area to draw before it takes the picture. The editor shows an error if this takes more than 20 seconds. If the area does not draw in time for a picture in a group, the editor tries that picture one more time.

The editor saves the PNG in a folder next to the `.7dmap` file. For `My World.7dmap`, the folder is `My World pictures`. The status bar shows where the editor saved the picture.

After the editor saves the picture, it deletes the game's copy. If the editor cannot delete the game's copy, the picture stays in both folders.

- To take a picture of each selected POI, use the **Multi-select** tool. Right-click the map and click **Take pictures of selection**.
- To take a picture of each issue, click **Validate**. In the **Issues** tab, click **Take pictures...**. You can click it only while the game replies to Game Link and the player is in the world and alive. An issue with no place on the map counts as a failed picture.

Press **Shift-Esc** in the editor to stop a group of pictures. Esc alone does not stop them. If the game is taking a picture, it completes that picture first. The status bar shows how many pictures the editor saved and how many failed.

#### Fly the camera along a path

1. Open a save that uses this exported world. Wait for the Game Link plug to turn green.
2. Select **Camera path** in the editor toolbar or press **J**.
3. Click two or more points on the map. Drag a point to move it. Right-click a point to remove it. You can also select a point and press **Del**.
4. Set **Height above ground** in metres and **Speed** in metres per second. The map card shows the flight distance and time.
5. Click **Play in game**. The game loads the chunks at the start of the path, then moves the camera along the line. The game hides the HUD during the flight.
6. Press **Esc** in the game to stop the flight early. The game menu also opens. Press **Esc** again to close it. Close the game menu before you fly again: the game cannot fly while it is paused. If the game pauses during a flight, the flight stops.

The player stays in place during the flight. Do not use the mouse or the keys: the player can still move, turn and attack. Enemies can attack the player. To stop enemies from hurting the player, turn on **Protect the player during camera flights** in **Edit > Settings... > Game Link**. This needs Game Link 1.6.0 or later. With an older Game Link, the status bar tells you that the player is not protected. If the start of the path does not show in 20 seconds, the game does not fly the path.

The camera height follows the ground in the editor. Export the world again after you change the ground. The camera does not go above buildings: in a city, set a larger height.

A project can have several camera paths, for example one for each shot of the map. Each path has its own points, height and speed. Use the **Path** list in the tool panel to select a path. **Play in game** flies the selected path.

- **New** adds an empty path and selects it.
- **Rename** changes the name of the selected path. A name can have up to 40 characters. Two paths cannot have the same name.
- **Delete** removes the selected path. The editor asks first if the path has points. You cannot undo this. You cannot delete the only path.
- **Clear path** removes all points of the selected path. The other paths do not change.

The map shows the other paths as thin grey lines. A path with one point shows as a grey dot. Click a line or a dot to select that path.

Save the project to keep the paths. Undo does not change camera paths. If you open a project from an older version, its path has the name "Path 1".

#### Show the player on the map

When the game has this world open, the Game Link plug is green and the player buttons appear in the bottom-right corner of the map. The buttons stay while **Show player** is on or while there is a trail. Select **Show player**. When the game has the same world open, a purple arrow shows where you are and which way you face. When you ride in a vehicle, the arrow follows the direction you look, as shown on the game compass. The arrow updates about once a second. To have **Show player** turn on by itself, turn on **Show the player when the game connects** in **Edit > Settings... > Game Link**. After you turn off **Show player**, it stays off until the game opens the world again.

Select **Follow player** to keep the player in view. Any change you make to the view turns off **Follow player**. You can drag the map, zoom, or go to an issue. If Game Link loses its connection, the arrow fades and the status bar tells you. The arrow comes back when the game replies from the matching world. Clear **Show player** to hide the arrow.

While **Show player** is on, the editor records where you go and draws a yellow trail. Select **Show trail** to show it. Clear **Show trail** to hide it. The **Clear trail** button appears when there is a trail. Select **Clear trail** to remove it. The editor starts a new trail when the game opens a different save or world, when you start a new playtest save, or when you open another world. The editor keeps the trail in memory. When you close the editor, you lose the trail.

##### Add playtest pins

1. In the game, press **F1** to open the console. Enter `pin Check the bridge` to add a pin with a note. Enter `pin` to add a pin with no note.
2. In the editor, open the project for the same world. Open **Issues** and find **Pins**. Each row shows the note, coordinates, and time. The map shows a marker for each pin.
3. Double-click a pin or select it and press **Enter** to find it on the map. Click **Teleport** to go to the pin in the game. You can click it only while the game replies to Game Link and the player is in the world and alive. Click **Delete** to delete the pin.
4. Save the project to keep your pins. Game Link keeps its copy of each pin until you save the project.

You can add pins before you open the editor. Game Link keeps the pins when you close the game. Undo does not change pins.

##### Show your place in the editor

1. In the editor, open the project that you exported for the world in the game.
2. In the game, press **F1** to open the console.
3. Enter `editor`.

The editor centres the map on your place within a few seconds. It selects the POI you stand in when you are outside Land mode. If the editor is behind the game, its taskbar button flashes. To have the editor come to the front, turn on **Bring the editor to the front when I type "editor" in the game** in **Edit > Settings... > Game Link**.

Game Link keeps the request until the editor gets it, even when the editor is closed. It keeps only the newest request for each world.

## 4. Worlds and projects

### Start screen

- Click **User manual** to open this manual in your web browser.
- Click **Make world** on the **Quick world** card to generate a complete world. The world uses the **Blend borders** value of the preset on the card.
- Click **New world...** to choose settings for a new world.
- Click **Draw your own land...** to open a dialog that asks only for the map size. Choose the **Map size**. Click **Start drawing land** to open Land mode. The editor names the world **My World**. You can change the name when you save the project. The world uses the **Blend borders** value of the last New World preset.
- Click an entry under **Recent** to open it again. Each entry shows the name, type and a small map picture of the world. The editor makes the picture when you open or save the world. Until the picture is available, the entry shows a plain icon. The size and last modified date appear when available.
- To keep an entry at the top of **Recent**, right-click it. Click **Pin to Recent**. Pinned entries show a pin icon. They stay on the list when you open other worlds. To release a pinned entry, right-click it. Click **Unpin from Recent**. If the editor cannot find a pinned entry and you remove it from the list, the editor also removes the pin.
- Click **Open...** under **Get started** to select a project or a world file.
- To select a world folder, go to **File > Open World Folder...**.
- Click **Guided tours...** to choose a tour.
- If the game folder message appears, click **Set game folder...**. Select your 7 Days to Die installation folder.

The tool panel, side panel and mini map are hidden on the start screen.

### Open a recent world or project

Go to **File > Open Recent**. Click an entry to open it. Pinned entries are above the other entries.

To clear the list when it has pinned entries, click **Clear Unpinned Items**. Pinned entries stay on the list. If there are no pinned entries, click **Clear Recent List**.

### Make a quick world

1. Select a **Size** if you want to change the default of 6k.
2. Select a **Preset** if you want to change **Game defaults**.
3. Click **Make world**.

The editor uses a random seed. It puts land on all four edges and uses the game's biome layout.
The editor shows the progress. Click **Cancel** to discard the quick world and return to the start screen.
When generation finishes, use **Validate** and **Export World...** as needed. Press **Ctrl+S** to save the new project.

### Make a new world

1. Click **New world...** on the start screen or press **Ctrl+N**.
2. Type a name.
3. Select a **Size (metres)**.
4. Select a **Preset** for the generation stages. **Game defaults** uses the game's settings. The list also includes your saved Generate presets.
5. Set the **Seed** or click **Re-roll** for a new seed.
6. Select a **Land shape**.
   - **Land to the edges** puts land across the map.
   - **One island** makes one island with ocean on all sides.
   - **Several islands** makes a group of islands with ocean between them.
   - **Peninsula** makes land that touches one edge.
   - **Draw your own** lets you place land and water in Land mode.
7. Select a **Biomes** option.
   - With **One biome**, select a **Biome** to paint the whole map.
   - With **All biomes (generated layout)**, select a **Layout**. Choose forest or wasteland in the middle, a ring, two rings, or a line.
   - For **Several islands**, you can select **One biome per island** in **Layout**. The Terrain stage also offers this choice when the map has this land shape. A hint in the Terrain stage tells you what **Generate terrain** and **Repaint biomes** paint.
   - For a generated layout, set **Blend borders** from 0 to 256 m. Use 0 m for sharp borders. The Terrain stage uses the same value.
   - **By height** starts the world with forest. Terrain paints biome bands when it generates the ground.
8. Open **Advanced** if you want to change more settings.
   - Set **Sea level (m)** from 10 to 150 m. The default is 30 m.
   - Set **Ground height above sea level (m)** to change the starting height relative to the sea. The default is 5 m above the sea.
   - Select **Keep ground where it is** to keep the ground at the same height when you change the sea level. Set **Ground height (m)** to change the starting height above zero.
   - Set **Edges** for **Land to the edges**.
   - Set **Land** and **Rough coast** for **One island**, **Several islands** or **Peninsula**.
   - Set **Islands** for **Several islands**.
   - Set **Joined to** for **Peninsula**.
   - Use **Biome shares** to set the share of each biome in a generated layout. A share of 0 leaves that biome out. The bar shows the split. Click **Game defaults** to reset the layout and shares.
9. Choose how to create the world.
   - Click **Create & Generate** or press **Enter** to create the world and run **Generate all**.
   - Click **Create blank** to create the world with the selected settings and start each stage yourself.
   - For **Draw your own**, click **Start drawing land** or press **Enter** to open Land mode. Follow the Land mode steps below.

The dialog remembers your settings after you create a world. It opens with **Advanced** closed, suggests **My World** as the name, and gives you a new seed.

With **One biome per island**, the editor tries to match each biome's share of the land. Forest goes on an island near the middle. Islands farther out get harder biomes in this order: burnt forest, desert, snow, wasteland. If there are enough islands, each biome with a share above 0 gets at least one island.

The same seed always gives the same biome layout. A biome in the middle stays away from the map edges, so it can get a little less than its share.

On an island world, the share of each biome is a share of the land. The coast seed comes from the world seed.

### Draw land in Land mode

Read the map card for instructions and keys for the current Land tool. Use the Land panel to change the settings.

1. Click **Rectangle** in the Land mode toolbar and drag a box on the map. The preview shows the coast as you draw. Draw several boxes to make islands. Land joins where two coasts meet. To make land run off the map, drag the box to the map edge.
2. Hold **Alt** while you drag a box over land to make a water box. Use it to make a bay or an inland sea.
3. Click **Select boxes**, then click a box on the map. You can also select a box from the **Box** list in the **Land** panel. Drag inside the box to move it. Drag a corner or side handle to resize it. The pointer shows which way the handle moves.
4. In the **Land** panel, change **Fill** to set how much of the box to fill. Change **Roughness** to set how ragged the coast is. Set a **Coast seed** or click **Re-roll** to change the coast of that box. Use **Delete box** to remove the box. An island with less than about 360 × 360 m of land can disappear. Make its box larger or increase **Fill**.
5. Click **Outline**. Hold the mouse button and trace around the land. Release the button to close the loop and fill it with land. Hold **Alt** when you start to trace to cut out water. The newest box or outline goes on top. A water box always goes on top of a land box. Outlines stay in place when you move a box. Press **Ctrl+Z** to remove the last outline you drew.
6. Click **Brush** and drag to paint land. Click **Erase** and drag to paint water. Set **Brush size** in the **Land** panel, or press **[** to make the brush smaller and **]** to make it larger. The newest stroke goes on top of earlier drawing. The editor does not add an outline or brush stroke whose land is smaller than about 360 × 360 m and does not touch other land. A message tells you why.
7. To use a picture as a guide, click **Import picture...** in the **Picture** section and select a PNG or JPEG. To replace the guide, click **Import...**. Click **Picture** in the toolbar. Drag the picture to move it, or drag a corner to change its size. Set **Opacity** so that you can see the picture and the map.
8. To find the land in the picture, click **Trace...** and check **Find land by**.

   - For **Sea colour**, click **Pick sea colour**, then click the sea in the picture.
   - For a heightmap, select **Heightmap** in **Find land by** and set **Sea level**. Only low ground joined to the edge of the picture becomes sea. Select **Keep inland lakes** to make all low ground water. The editor uses the heightmap only to find the coast.

   Set **Tolerance** if shown. Under **Coastline**, set **Clean up** and **Smooth**. Click an incorrect area in the preview to switch all connected cells of the same type between land and sea. Click **Apply trace** to add the trace to the drawing. The trace is one undo step. Use **Brush** and **Erase** to correct the coast. To leave the trace preview before you apply it, click **Cancel trace**.
9. Click **Save** or press **Ctrl+S** to keep the drawing in a `.7dmap` project. The project includes the guide picture and applied traces. When you open the project again, it opens in Land mode. Autosave also includes the drawing.
10. Click **Build World** when you are ready to make the terrain. The editor makes the ground, beaches, sea floor, ocean and biomes. Then it opens the normal tools. The map uses the same blue colours for water as the Land mode preview.

The guide picture and its settings stay with the project when you click **Cancel** in Land mode. The exported world has no guide picture.

Select **Grid layer** in the Land mode toolbar to show a grid with 150 m squares.

In Land mode, the **File** menu has **New World...**, **Open...**, **Open World Folder...**, **Open Recent**, **Save**, **Save Project As...**, **Close** and **Exit**. Other items are not available until you click **Build World** or **Cancel**.

If you open or start another world, close the world or the editor, or install an update, the editor asks about unsaved changes. Choose **Save** to keep the drawing. Choose **Cancel** in that message to stay in Land mode.

Use **Ctrl+Z** and **Ctrl+Y** in Land mode to undo and redo changes to the drawing. After **Build World**, press **Ctrl+Z** to put back the previous ground. The editor goes back to Land mode with your drawing. You can change it and click **Build World** again. Press **Ctrl+Y** to build the world again. If you click **Cancel**, the map shows dashed lines for the saved boxes and strokes until you build the world.

To edit the drawing for terrain you already built, go to **Generate > Terrain**. Click **Edit land**. **Build World** makes the terrain again for the whole map. It removes everything on the map, including towns and bridges you drew with the **Town** and **Bridge** tools. Run the later Generate stages again when you need them. **Cancel** discards the draft and returns to the world. If you have just started a new world and have not saved it, **Cancel** closes it and returns to the start screen.

### Open a world

- Click **Open...** or press **Ctrl+O**. Select a project (`.7dmap`), or the `dtm.raw` or `map_info.xml` file of a world.
- To open a folder, click **Open World Folder...**. Select the world folder.

Double-click a `.7dmap` file in File Explorer to open it in the installed editor. The portable copy does not register this file type.

When you save a project with game data loaded, the project keeps the game folder and version. If the saved folder differs from the current one, the editor asks before it switches. Click **Switch folder** to use the saved folder. Click **Don't switch** to keep the current folder. If the saved folder is unavailable, the editor keeps the current folder and shows a warning in **Messages**. Older projects get these details the next time you save them with game data loaded.

When you open a project with missing world files, the editor shows a warning.

Sometimes the editor cannot read an entry in a world file, for example a POI or a spawn point. Then it leaves out that entry and shows a warning. The rest of the world opens. If `biomes.png` or `radiation.png` does not fit the world size, the editor keeps the file as it is and shows a warning in the **World** tab. The map does not show or paint that layer, and export writes the file back with no change.

### Read the world statistics

Open the **World** tab in the side panel. The **Land** and **Water** bar shows the percentage of the full map. **Height range** shows the lowest and highest terrain heights in metres.

The **Biomes** ring chart shows the share of land in each biome. The chart uses the same biome colours as the map. Point to a biome to see its colour code from `biomes.xml`. The table shows the land share and POI count for each biome. A POI counts in the biome at its centre.

**Placed features** shows the counts for POIs, street tiles, towns, traders and spawn points. Each group of street tiles that touch at their edges counts as one town. The **POIs by tier** chart shows the count for each difficulty tier. The game folder supplies the tiers. A known prefab with no tier set counts as tier 0. **Unknown** shows POIs with no prefab data.

**Road length (estimate)** gives the length of asphalt and gravel in kilometres. The editor divides the painted area by 18 m for asphalt and by 9 m for gravel. Gravel paint can include road shoulders. Changes in road width change the estimate.

Select **World files** to show the prefab count, radiation details and extra files. The **Game folder** block shows the game version, folder path, loading status and user data path. Select **Change...** to choose a different game folder.

The numbers update after each edit, undo, redo and Generate stage. If you make several edits quickly, the numbers update after a short pause.

### Save your work

Click **Save** (Ctrl+S). The editor saves a project file (`.7dmap`). A project keeps all of the world and all of the Generate settings.

If you opened a world folder, **Save** usually writes to that folder. The editor asks what to save if the folder cannot keep some of your changes. The message lists the changes that need a project. You can also get this message when you click **Save** before closing a world.

- Click **Save Project As...** to save your changes in a `.7dmap` project. Use **Export World...** when you want to update the world folder. If you cancel the file dialog, your changes stay unsaved.
- Click **Save World Only** to write the world folder. The editor does not keep the listed changes when you close the world.
- Click **Cancel** to keep your changes unsaved. If you were closing the world, it stays open.

For **Save Project As**, select a folder outside the editor's recovery folder.

A project keeps the world folder you opened or last exported to. When you open the project again, Game Link uses that folder. If a project has no unsaved changes, an export marks it as unsaved only if it goes to a different folder, changes or adds `main.ttw`, or adds a spawn point. If you export unsaved edits and then undo them, the project stays unsaved until you save it.

If you use **Save Project As** with a new name, the editor makes a new project. The editor suggests the new project name for its first export.

If you close the editor during a save or export, the editor waits for the operation to finish. The editor asks about any unsaved changes before it closes.

Each editor window saves its own recovery copy of unsaved work every 5 minutes. When you save, close, or switch worlds, the editor deletes that window's copy. At startup, the editor offers the most recent recovery copy from a window that is no longer open. This also occurs when you start the editor from a project file or a world folder.

- Click **Recover** to open the recovery copy. The editor skips the project or world folder that you started it with.
- Click **Not now** to keep the copy for the next startup. Esc and the close button also keep the copy.
- Click **Discard** to delete the copy shown in the message.

The editor can offer other recovery copies at later startups. When the editor searches for recovery copies, it deletes temporary autosave files more than one hour old from windows that are no longer open.

Projects and recovery copies keep the original biome and radiation images, even if the images are larger than the world.

### Undo

Press **Ctrl+Z** to undo and **Ctrl+Y** to redo. Each stroke, each placed item and each stage run is one undo step.

The editor remembers where you saved. If you undo or redo back to that point, the world has no unsaved changes, and closing does not ask you to save. Undo after a **Re-roll** also puts back the old seed.

If an edit fails, the editor puts the world back as it was and shows a message. A failed road or town keeps its points or plan, so you can try again.

### View the history

Open **History** in the side panel. In the Modern theme, click the clock icon. The newest entry is at the top. Type words in the filter box to find an entry. Click an entry with a map area to go to that area.

History keeps edits, Generate runs, saves, exports, and other project events. In Land mode, **Build World** adds one entry with the number of boxes and strokes. Drawing boxes or strokes adds no entries.

Click **Undo to here** to undo the edits after that entry. Click **Redo to here** to redo the edits up to and including that entry. You can also right-click the entry to use the same action. The entry for the current state has no button. Each undo or redo adds an entry to the list.

You can use these actions while the edit is in the undo or redo list. When the editor drops an old undo step to save memory, its history entry stays. A `.7dmap` keeps the history. When you open it again, you can read the old entries and go to their map areas. To keep the history of a world you opened from a game folder, use **Save Project As**.

If the history is larger than 64 MB, the editor drops the oldest entries when it saves the project.

## 5. The tools

Click a tool on the ribbon, or press its key.

### Navigate

| Tool | Key | What it does |
|---|---|---|
| **Select** | V | Selects a POI, trader, street tile or spawn point. See [Select and move items](#select-and-move-items). |
| **Multi-select** | M | Selects and edits a group of items on the map. See [Multi-select](#multi-select). |
| **Camera path** | J | Draws one or more routes for the game camera. See [Fly the camera along a path](#fly-the-camera-along-a-path). |
| **Ruler** | K | Measures distance, height change, and slope. See [Ruler](#ruler). |

### Terrain

Set the size, strength, shape and edge of a terrain brush in the **Brush** section of the tool panel. Press **[** or **]** to make the brush smaller or larger.

| Tool | Key | What it does |
|---|---|---|
| **Raise** | R | Makes the ground higher. |
| **Lower** | L | Makes the ground lower. |
| **Flatten** | F | Makes the ground the same height. Ctrl+click to take the height from the map. |
| **Smooth** | S | Makes the ground smoother. |
| **Roughen** | N | Makes the ground rougher. |
| **Erode** | P | Moves soil downhill as you drag. |
| **Stamp** | T | Puts one of the game's terrain stamps on the ground. Press Q or E to turn the stamp. |
| **Mountain range** | X | Adds a mountain range, hill range or highland inside an area that you trace. |

With a square brush, press Q or E to turn the brush.

For **Erode**, select **Water** to cut gullies and deposit soil downhill. Select **Weather** to soften steep slopes. Both are on by default. **Strength** sets how much soil moves in each pass of the brush. Erosion keeps the ground under roads, bridges, prefabs and water. It also keeps the full site of a placed POI group level, with the ground between the parts. It fades into the ground around them.

To erode an open world, select **World > Erode Whole Map...**. Set **Strength**. Next to **Erosion**, select **Water**, **Weather**, or both. Set **Seed**. Click **Erode**. The dialog keeps your choices until you close the editor. The editor shows the progress. Click **Cancel** during the pass to restore the old ground. Press **Ctrl+Z** after the pass to undo it.

Lake, river and water stamps always fill with water. Water border stamps fill to the project's sea level. Other stamps fill to the level that their ground is made for. This is the sea level, unless **Keep ground where it is** is on. For the other stamps, tick **Fill water** to fill them. Stamps that set a ground height use the project's sea level and **Keep ground where it is** setting. After each stamp, the status bar tells you how much the ground went down or up, and how much new water it made.

#### Mountain range

1. Select **Mountain range** in the **Terrain** group or press **X**.
2. Hold the left mouse button and trace the area on the map.
3. Release the button to close the outline and show the preview.
4. Set **Type** and **Foothills** in the tool panel. Set the **Shape**, **Surface**, and **Seed** options below them. The preview updates as you change the options.
5. Click **Build** or press **Enter** to build the range.

Click **Cancel** or press **Esc** to cancel the preview. To change the outline, cancel the preview and trace the area again. Press **Ctrl+Z** to undo the whole range.

| Option | What it does |
|---|---|
| **Type** | **Mountains** makes ridges and peaks. **Hills** makes low, rounded slopes. **Highland** makes a high, almost flat top. |
| **Foothills** | **Gentle** makes long, low slopes. **Steep** makes short, steep slopes. **Rock steps** adds patches of cliffs and ledges. **Mixed** changes the slope style along the edge. |
| **Height** | Sets how many metres the highest point rises above the old ground. The mark on the slider shows 0 m. Set a height below the mark to make a basin. A basin does not go below 5 m. Its bottom rounds off as it gets near 5 m. |
| **Slope width** | Sets the typical distance that the foothills extend inwards from the outline. The width varies along the outline. |
| **Ridge spacing** | Sets the distance between ridges in a mountain range. |
| **Roughness** | Sets how much small detail the range has. |
| **Craggy peaks** | Sets how sharp the mountain peaks are. |
| **Seed** | Sets the pattern of the range. Click **Re-roll** to get a new seed. |

The range adds to the existing ground and leaves the outline at its old height. The ground under roads, bridges, prefabs and water keeps its height. The full site of a placed POI group also stays level, with the ground between the parts. The range slopes down to this ground. A basin slopes up to it.

### Paint

| Tool | Key | What it does |
|---|---|---|
| **Paint biome** | B | Paints the biome that you select in the **Biome** list of the tool panel. Use **Blend** to mix patches at the edge of the stroke. Use **Jitter** to make the edge wavy. |
| **Paint radiation** | D | Paints radiation. Shift+drag removes radiation. |
| **Water fill** | W | Fills an area with water. Set the water level with the slider. Ctrl+click to take the level from the map. |

The **Biome** list shows the name of each biome and its colour on the map. Point to a biome to see its colour code from `biomes.xml`. The editor writes this code to `biomes.png`. Mods can add biomes. These biomes use their own colour code on the map. If the list is full, scroll it.

In the **Paint biome** tool panel, set **Blend** to control how much of the brush radius fades from the edge inward. The rest of the brush paints solid. At **100%**, the mix goes to the centre of the brush. Set **Blend** to **0%** for a sharp edge. A brush smaller than 16 m always paints a sharp edge. Start a new stroke over the same area to paint more of the mixed edge.

Set **Jitter** to control how far the edge moves in and out. At **100%**, the edge moves up to about half of the brush radius, so the paint can go outside the brush outline. The waves stay in the same place on the map when you paint again with the same brush size. Use **Blend** to mix patches along the wavy edge. Set **Jitter** to **0%** for a smooth edge. A brush smaller than 16 m has a smooth edge.

Set **Water level** in the tool panel, from 1 m to 255 m. Water fill starts at the project's sea level when you open a world or change its sea level. A world opened from a game folder starts at 30 m.

### Build

| Tool | Key | What it does |
|---|---|---|
| **Road** | O | Draws a road. See [Roads](#roads). |
| **Bridge** | U | Builds a bridge with ramps. See [Bridges](#bridges). |
| **Prefabs** | I | Puts a POI, street tile or part on the map. Select it in the **Prefabs** tab. A click on a prefab in that tab also starts this tool. |
| **Trader** | A | Puts a trader on the map. Select a trader in the tool panel, or click **Random**. |
| **Town** | G | Makes a whole town in a rectangle that you drag. See [Towns](#towns). |
| **Spawn points** | H | Puts player spawn points on the map. |

### Select and move items

With the **Select** tool:

- Click an item to select it. A click does not move the item. For a POI, the info card shows its picture, tier, footprint, facing, position, tags and zoning. The **Facing** icon points in the direction that the front faces. The buttons on the card turn, raise, lower, replace and delete the POI.
- Drag the item to move it.
- Press **Q** or **E** to turn it.
- Press **PgUp** or **PgDn** to make it one block higher or lower.
- Press **Del** to remove it.
- Press **Ctrl+C** to copy a selected prefab or spawn point.
- Click a bridge deck or ramp to select the bridge and switch to the **Bridge** tool. See [Bridges](#bridges).
- Drag with the right mouse button to move the map.

When you select a spawn point with **Select** or **Spawn points**, the status bar shows its position and the direction it faces.

While you drag a prefab or spawn point, press **Esc** or switch tools to finish the move. You can undo the move with **Ctrl+Z**. If another window takes control of the mouse during the drag, the item goes back to its starting position.

While you drag a prefab, **PgUp** and **PgDn** do nothing. The prefab goes on the ground where you release it. To change its height, release the mouse button first, then press **PgUp** or **PgDn**.

To replace a selected prefab, click **Replace…** on its info card. Then select the new prefab in the **Prefabs** tab. The info card shows the new prefab as the replacement. Click **Replace** to swap the prefabs. The new prefab faces the same direction. If the old prefab is not in the game folder, the editor uses the size saved in the project to centre the new prefab. To cancel, click **Back** or press **Esc**. When you change the tool or select a different prefab on the map, the editor also cancels the replacement. If you do not click **Replace…** first, a click on a prefab in the **Prefabs** tab starts the **Prefabs** tool.

To paste, press **Ctrl+V** and move the pointer over the map. Press **Q** or **E** to turn the preview. Click to put the copy on the map, or press **Esc** to cancel.

You can paste into a different project or editor window. The editor skips prefabs missing from the prefab library. The status bar shows how many items it put on the map and how many prefabs it skipped.

Click **☆** next to a prefab to make it a favourite. **Favourites** in the category list shows your favourites.

The prefab list has a section for **LocalPrefabs**, one for each mod, and one for **Game**. Each mod section uses the name of the mod. The list of POI groups has no sections. Only **Game** starts open. Each heading shows the number of prefabs that match the filters and search. The editor hides sections with no matches. When you change the search words, the editor opens all sections with matches. When you clear the search, the editor restores the open and closed sections from before the search. Changing a filter by itself does not open a section.

Click a heading to open or close its section. You can also press **Tab** to go to a heading, then press **Space**. Press **Down** to go to the prefabs below it. Closing a section keeps the current prefab selected.

If the same prefab name occurs in more than one source, it appears only in the section for the file the editor uses. `LocalPrefabs` has priority over mods, and mods have priority over the game. If two mods have the same prefab name, the mod that the game loads last has priority. If you turn off a source in **Edit > Settings... > Prefabs**, its section is hidden. A game prefab that a mod replaces is then in the **Game** section.

#### Multi-select

Click **Multi-select** next to **Select**, or press **M**.

- Drag a box around items on the map. The box must contain the whole item. For a placed POI group, the box must contain every piece. The box also selects parts that stand on their own. A part on a street tile or POI moves with that tile or POI.
- Hold **Shift** and drag to add items to the selection. Hold **Shift** and click an item to add or remove it. Click any piece of a placed POI group to pick the whole group. Click empty ground to clear the selection.
- Drag a selected item to move the group. Street tiles stay level, and the POIs on them move with them. Each placed POI group keeps its shape and the heights of its pieces relative to one another. Its ground moves with it. Other POIs stay the same number of blocks above or below the ground, also after a turn. Spawn points sit on the ground at the new location.
- Press **Q** or **E** to turn the group around its centre. Press the other key to put the items back where they were. Press **PgUp** or **PgDn** to move the selected prefabs one block higher or lower. The status bar shows the new height. If the selected prefabs are at different heights, it shows the lowest and the highest height. Press **Del** to remove the group.
- The editor stops a move or turn if any part of a prefab would go outside the map. The editor also stops a turn if a prefab would overlap a POI outside the selection.
- A drop replaces covered prefabs. The editor stops the drop if a selected street tile partly overlaps another street tile, or if the group overlaps a bridge. Bridges made with the Bridge tool or Highways stay in place.
- Each group edit takes one undo step. The map shows the selection.
- Select two or more prefabs and click **Save as group...** on the selection card. Enter a name and click **Save**. Find the group in **Prefabs > Groups** in any project. Saving does not change the map.
- Press **Ctrl+C** to copy the group, then press **Ctrl+V** to paste it. The copy keeps the spacing, directions and height offsets of the items. The editor skips pieces of bridges made with the **Bridge** tool or the **Highways** stage.
- Turn and put the group on the map as in **Select**. Hold **Alt** to put it on the map without snapping to street tiles. The same map edge and overlap rules apply as for a group move. A paste takes one undo step and selects the new items.

#### Ruler

Click **Ruler** in the toolbar, or press **K**.

1. Click the map to add each point. Move the pointer to see the next part of the path.
2. Double-click the last point or press **Enter** to finish. The path stays on the map until you click again or press **Esc**.

To measure one straight line, press and hold the left mouse button. Drag to the end point, then release the button.
Press **Backspace** to remove the last point. Press **Esc** to clear the ruler. Press **Esc** again to go back to **Select**.

Each line shows its horizontal length, the height change, and the slope, in that order.
The ruler takes the height at each point from the nearest terrain cell. The slope is the height change divided by the horizontal length, as a percentage.
**Total** shows the sum of the horizontal lengths. The ruler does not change the map.

### Roads

1. Click on the map to add each point of the road.
2. Press **Enter** to finish the road. Press **Backspace** to remove the last point. Press **Esc** to cancel the road. Press **Esc** again to go back to **Select**.

Set the road in the tool panel. The **Preset** list sets the size of common roads. **Highway** (18 m) and **Country road** (9 m gravel) are the same as the game's roads. Select **Asphalt road** or **Gravel road** in the **Surface** list. **Size** sets the width of the road. **Grade the terrain under the road** changes the ground to fit the road.

The road snaps as you draw:

- A segment within 5° of north, south, east or west becomes straight.
- Click near the end of a road to continue it. The new road gets the same surface and width.
- Click near the end of a bridge to start or finish a road on it. The road meets the deck at the deck's height.
- Hold **Alt** to draw without snapping.

To remove a road, hold **Shift** and drag over it. While you hold **Shift**, the outline at the pointer shows the eraser. Set the **Size** and **Shape** of the eraser in the **Eraser** section of the tool panel. The size starts at 24 m. You can also press **[** or **]** to change it. The other brushes keep their size. With a square eraser, press **Q** or **E** to turn it.

When you grade a road, the ground beside it slopes gently. The slope is wider where the ground is steep.
Near a street tile, the slope ends at the edge of the tile and meets the ground there.

Roads make their flat parts level to whole metres. Prefabs also sit at whole metres, so a POI next to a road meets it with no step.

### Bridges

The Bridge tool panel is unavailable while the editor is busy, for example when it runs a stage, saves or exports.

1. Choose the **Bridge** tool. Click where the bridge starts, then click where it ends.
2. The bridge locks to north-south or east-west, whichever is nearer, and to whole 9 m pieces (at least 2). The preview shows the pieces, the length and the deck height. It also shows the ramp road at each end, with its length and grade (the average slope, in %). An orange ramp is steeper than 6%, or does not reach the ground. If a ramp stops at a town or a POI, the preview gives its name.
3. Over water the beams are 5 m above the water, as the Highways stage builds them. Over land the deck is level with the higher end's ground. To use another height, change **Deck height** before you build.
4. Press **Enter** to build it. Press **Esc** to cancel it. Press **Esc** again to go back to **Select**. The bridge, its footings and a ramp road from each end down to the ground are one undo step.

Click the deck or a ramp to select the bridge. The editor shows an outline around the deck and ramps. Drag the middle of the deck to move the bridge along its line. Drag a ramp or the end of the deck to make the bridge longer or shorter. Change **Deck height** to rebuild the bridge at a different height. Press **Delete** to take down the bridge, its footings and its ramps. The editor puts back the ground under the bridge and ramps. If you changed the ground after you built the bridge, for example when you drew a road, those changes stay. For bridges from older versions, this applies after the editor rebuilds them.

A ramp that comes to a town or a POI stops at its edge, level with its ground. **Car wrecks** puts a wreck on the deck about every 100 to 150 m. **Rebuild all** builds all your bridges again with the current rules, as one undo step. The editor asks you first. It calculates each deck height again, so a height that you set is lost. It removes a bridge that does not fit any more. Press **Ctrl+Z** to get the bridges back.

If there is a road plan in the Highways stage, building, moving or changing a bridge clears it (see [Stage 4: Highways](#stage-4-highways)). Delete keeps the plan.

The tool lists only its own bridges in the project. The Highways stage keeps its own bridges and does not touch these. The stages keep their roads and POIs off your bridges and their ramps. Stages 2 to 5 build your bridges again when they run. New terrain (stage 1 or **Build World**) removes them, because their shores changed. Draw them again on the new ground.

In the game, the ground beside a bridge has a small groove where it meets the deck, and a small pit around each pillar. The game makes these gaps, for every bridge: changing the heights does not remove them. They are only a visual problem: vehicles and players cross the ends without catching.

On a hill, a flat building cannot meet a sloped road level. The editor shows a warning. To prevent this, flatten the ground first:

1. Select the **Flatten** tool and set **Whole metres** on.
2. With a large brush, drag along the road and the ground where the building goes.
3. Put the building on the map.

### Prefabs, street tiles and traders

- To find a prefab in the **Prefabs** tab, press **Ctrl+F** and type a name, tag or zone.
- A **street tile** snaps to the 150 m grid of a street tile nearby, so the streets align. Hold **Alt** to put a tile anywhere.
- Street tiles cannot overlap. Drop a tile on the middle of another tile to replace it.
- A **POI** or trader snaps to the edges of street tiles near it. Hold **Alt** to put it anywhere, also in a street-tile lot.
- A POI in a street-tile lot faces the street. Press **Q** or **E** to turn it to another side, while you put it on the map or after you select it. It stays in the lot. If it does not fit the lot when it turns, the status bar tells you. When you drag a turned POI to a different lot, it keeps its turn. You can also press **Q** or **E** while you drag a POI. If it does not fit that lot with the turn, it faces the street.
- To replace a POI, drag a new POI over it until the old POI becomes red. Then drop the new POI.
- A prefab that you put next to a road gets the height of the road. The road does not change.

### POI groups

1. Open the **Prefabs** tab.
2. Select **Groups** in the category list.
3. Select a saved group or a group from an installed mod. To load an XML group, click **Load group from file...**.
4. Move the pointer onto the map. The group is centered on the pointer.
5. Press **Q** or **E** to turn the group.
6. Check the ground height, cut and fill on the map card. Red boxes show the prefabs that placement will replace.
7. Click to place the group. Press **Esc** to cancel before you place it. Press **Ctrl+Z** to undo the whole placement.

**Load group from file...** keeps a copy of the XML file in **Documents > Gnostic Groups**. If the group is already in the list, the editor selects it. If prefabs are missing or turned off in **Edit > Settings...**, their names are below the list. Placement leaves out those pieces. A group with no available pieces cannot be placed.

The editor levels the land under the group and closes small gaps between its pieces. It blends the edges into the land around the group. All pieces keep their heights relative to one another. Roads inside the site keep their paint.

If the outline is red, read the reason on the map card or the status bar. The group must fit inside the map, clear of bridges. To replace an existing street tile, one of the group's street tiles must cover its center. The card also shows how much of the site is under water.

Use **Select** and click any piece to select the whole group. Drag it to move it. Use **Q** and **E** to turn it, **PgUp** and **PgDn** to change its height, or **Del** to delete it. The editor also moves or removes the prefabs that stand on its pieces. A move puts back the old ground and water, then uses the ground height at the new site. A turn in place keeps the group at the same height. Land that you changed by hand beside the group, and the roads that you drew there, follow the ground when you move, raise, lower or delete the group. If a prefab or group is in the way, drag the group and press **Q** or **E** before you place it. Press **Esc** during a drag to cancel the move.

The info card shows the group's name, size, ground height and number of pieces. Click **Ungroup** to edit the pieces one at a time. The land stays level. Use **Ctrl+Z** to put the group back.

If a group has prefabs that are not in the game folder, the info card shows how many pieces are missing, their names and the number of copies. You can fix them without **Ungroup**:

- Click **Replace missing...** to replace them. The window has one row for each missing prefab. Each list shows the prefabs of the same type that fit in the same space. The editor selects the most similar prefab if there is one. To find a prefab, open the list and type the start of its name. To keep a missing prefab, select **Leave as it is**. Click **Replace** to replace all copies in this group.
- Click **Remove missing pieces** to delete only the missing pieces. Separate parts on a missing piece go with it. All other pieces of the group stay, also parts that are pieces of the group. If every piece is missing, this button is off. Press **Del** to delete the group.

The group keeps its site and its level ground after these changes. Each change is one undo step.

To save a group from the map, select it and click **Save as group...** on the info card. You can also save prefabs with **Multi-select**. The editor leaves out bridge pieces, unknown prefabs and spawn points. It keeps the height of each loose POI relative to its ground. Parts on another prefab move with it. Street tiles stay level, and pieces in a placed group keep their heights relative to one another.

Right-click a saved group in the list or focus it and press **Shift+F10**. Click **Rename...** to change its name. Click **Delete...** to move the file to the Recycle Bin. Copies on the map stay. To share the group, use **Show in folder** and send the XML file. The other user needs the same prefabs and can open the XML with **Load group from file...**.

Use **Ctrl+C** and **Ctrl+V** to copy and paste the group. The pieces keep their heights relative to one another. A new group can replace a whole group. To replace one piece with a separate prefab, first ungroup or delete the group.

Save a project (**.7dmap**) to keep the group. If you open a world folder, its prefabs are separate. Groups placed in earlier versions of the editor also open as separate prefabs.

The Highways stage uses a placed group as one town (see [Stage 4: Highways](#stage-4-highways)). The **Town** tool and Generate stages keep clear of placed group sites. When you generate new terrain, a group that you placed keeps its position and height. The editor blends the new ground into its site.

The Town sites stage can find sites for groups and place them for you (see [POI groups in the town plan](#poi-groups-in-the-town-plan)).

### Towns

The **Town** tool makes a complete town: streets, districts, POIs, traders and flat ground.

The Town tool panel is unavailable while the editor is busy, for example when it runs a stage, saves or exports.

1. Drag a rectangle on the map. The rectangle snaps to the world's 150 m street-tile grid. The towns from the Town sites stage use the same grid, so the towns align. To see the grid, click **Layers** and select **World grid**.
2. Select the town type in the **Township** list of the tool panel.
3. Change the town if necessary:
   - Drag an edge or a corner of the rectangle to change its size.
   - Click a green link road to remove it. Click the dashed line to add it again.
   - Change the **Seed**, or click **Re-roll**, to get a different plan.
4. Press **Enter** to build the town. Press **Esc** to cancel it. Press **Esc** again to go back to **Select**.

When the map shows the town plan, the **Districts** legend in the top-right corner shows the district colours and the tile count for each colour in the plan.

A warning about the plan shows above the **Build** button. If the editor cannot plan a town in the rectangle, **Build** is grey. **Cancel** stays available.

**Organic town**

Select **Organic town** in the **Township** list to make a town with a street-tile centre and curved streets round it. The POIs outside the centre stand beside the curved streets. Each of these POIs has flat ground, and a short road joins its own drive or car park to the street.

- Drag a rectangle of at least 6 × 6 tiles (900 × 900 m). The centre uses the tiles in the middle. The streets and the other POIs use the remaining area.
- The editor uses the districts and the POI rules of a game town type that fits the biome and the size.
- The seed sets the pattern of the streets. Click **Re-roll** for a different pattern.
- The tiles show first. The streets and POIs round them show when their plan is ready. In a large town, this can take a few seconds. If you click **Build** before that, the editor builds the town when the plan is ready.
- On steep ground or beside water, the town gets fewer streets and POIs.
- To replace an organic town that you drew before, draw a rectangle around all of its street tiles with **Replace prefabs in the way** on. The new town takes its place. The old streets and the old POIs outside the centre go too.

The Generate stages do not build on the area of an organic town. New highways start at the ends of its main streets.

Hold **Alt** when you start to drag to start the grid at the mouse position. Use this to put a town tightly against a road.
The Town tool leaves a gap of at least 150 m from street tiles that stay in the world.
It also leaves out cells that overlap a bridge or a ramp built with the Bridge tool, even when **Replace prefabs in the way** is on.

Some street tiles from mods have a street that does not meet the middle of the tile edge. Such a street cannot join the street of the next tile. The editor does not use these tiles in the towns that it makes, but you can put them on the map by hand.

## 6. The Generate panel

The **Generate** tab in the side panel makes the world in stages, the way the game's world generator does.

### Make the world in one run

1. Set the game folder under **Edit > Game Folder**.
2. Set the options for the stages you want to run.
3. Click **Generate all** at the top of the panel.
4. If the editor asks to replace the terrain, click **Generate terrain** to continue.

The terrain stage uses the whole map. The town stage plans and builds towns in two undo steps. If you already have a town plan, the editor builds it. If you have a road plan, the editor builds that plan with your changes. If an earlier stage must run again, that stage clears the road plan, and the editor plans new roads.

If some stages are complete, click **Generate remaining** to run the stages that still need to run. This includes stages that an earlier stage made out of date. A stage that ran and placed nothing counts as complete. The editor skips town sites if all the counts of towns and POI groups are zero. It skips features if all their counts are zero. It skips wilderness POIs if the percentage next to **Game count** is zero.

The status bar shows the current stage. Click **Cancel** to stop the run. Completed steps stay in the world. Press **Ctrl+Z** to undo one step. Click **Re-roll** on a stage to run it again with a new seed.

### The stages

| Stage | What it makes |
|---|---|
| 1 Terrain | Plains, hills and mountains |
| 2 Town sites | Towns and cities, with traders |
| 3 Water & landforms | Water and holes in the ground |
| 4 Highways | Asphalt roads between the towns |
| 5 Wilderness POIs | POIs outside the towns, and gravel roads to them |
| 6 Spawn points | Player spawn points |

Select a stage at the top of the panel. With the keyboard, press **Tab** to reach the selector, then use the arrow keys to select a stage. A green check shows that a stage is **Done**. An amber exclamation mark shows that a stage **Needs attention**. Select **Highways** to read its warning above the buttons at the bottom.

An outlined circle shows **Nothing placed** when a stage ran and placed nothing. Point to a stage or move the keyboard focus to it to read its status. **Generate remaining** skips that stage. If highways placed nothing because there are no towns, a run of an earlier stage that builds no town does not change this.

The selected stage shows its **Seed** and a **Help** button above its settings. Click **Help** to read about the stage. Click **Read more in the manual** in the Help text to open the stage's section in this manual. Open a group, for example **Sea level & erosion**, to see its settings. A closed group shows a summary. Scroll through the settings to make changes. The stage buttons stay at the bottom.

The settings and the stage buttons are unavailable while the editor is busy, for example when it runs a stage, saves, or imports or exports a heightmap. You can still select a stage and read the Help text.

Under the name of the selected stage, a status line tells you what the stage did last. Point to the line to read all of it. When you run or remove a stage, the full text also goes to the **Messages** panel (refer to [Read the messages](#read-the-messages)). A stage can also change the result of other stages, for example new terrain takes down towns. Then the text of each stage that changed goes to the panel. Undo and redo do not add these texts again.

### Use stages and tools together

The stages and the tools change the same world. You can use them in any mix:

- Run a stage, then change its result with a tool.
- Make something with a tool, and a later stage uses it.
- Run a stage again later. The other stages and your tool work stay. Stage 1 is different: new terrain removes everything on it (see Stage 1).

These are some examples:

- Generate the terrain. Then use **Raise** and **Smooth** to change one area.
- Draw a city with the **Town** tool. The **Highways** stage connects it to the other towns.
- Put a trader with the **Trader** tool. The **Spawn points** stage uses it.
- Draw a road with the **Road** tool. The **Wilderness** stage can connect gravel roads to it.
- Open a world that the game generated. Run only the **Spawn points** stage to make new spawns.

### Skip a stage

You do not have to run all six stages. You can skip a stage if you do not want what it makes, or if you make it with the tools.

Some stages use the result of an earlier stage, or of a tool. This table shows what each stage needs.

| Stage | It needs | You can skip it if |
|---|---|---|
| 1 Terrain | A biome map | You want to keep the current ground, or shape it with the tools. |
| 2 Town sites | Nothing | You want no towns, or you draw them with the Town tool. |
| 3 Water & landforms | Nothing | You want no water features, or you add water with the Water fill tool. |
| 4 Highways | Towns in the world, from stage 2, the Town tool or an opened world | You want no highways, or you draw roads with the Road tool. |
| 5 Wilderness POIs | Nothing. Its gravel roads connect to any road. | You want no wilderness POIs, or you put them with the Prefabs tool. |
| 6 Spawn points | Traders in the world, from stage 2, the Trader tool or an opened world | You put spawn points with the Spawn points tool. |

The editor gives a message if a stage cannot run. For example, the Highways stage shows "There are no towns to join: build towns first."

**Do the stages in sequence, 1 to 6.** A later stage uses the result of the earlier stages. For example, the Highways stage connects the towns that are in the world when it runs.

### Seeds

The seed controls the random choices. The same seeds always make the same world.

- **World seed** is under **World settings** at the top of the panel. This section starts closed. Click **World settings** to open it. Change the seed or click **Re-roll** to get a new world seed. The seed of each stage comes from the world seed, so all the seed boxes change with it.
- Each stage shows its own **Seed** next to its name and has a **Re-roll** button at the bottom. **Re-roll** runs that stage again with a new seed. It does not change the seeds of the other stages. If you cancel, the old seed stays. Undo restores the old seed even when the run places nothing.

### Presets

A preset is a saved set of Generate settings. Open **World settings** to use, save or delete a world preset.

- To use a preset, select it in the **World preset** list and click **Use**. The seeds, the map edges and the tiles that you painted do not change.
- To save your settings as a new preset, open **World preset actions** (**...**) and select **Save as new preset...**. Type a new name. Click **Save** or press **Enter**. To close the name box, click **Cancel** or press **Esc**.
- To put the current settings in a saved preset, select it and use **Replace saved preset** in the same menu.
- To remove a saved preset, select it and use **Delete preset** in the same menu.

You cannot replace or delete a built-in world preset. Use a different name for a new preset. Uppercase and lowercase letters match.

If a saved preset has the same name as a built-in preset, the editor adds ` (saved)` to the saved preset's name.

The editor has eleven built-in presets. Each preset starts from the game's settings for your world size.

| Preset | What it changes |
|---|---|
| Game defaults | Uses the game's own settings. |
| Big cities | Half the game's town count. Each town can have up to 2.5 times the street tiles. |
| Many cities | 2.5 times the game's town count. Uses the game's street tile limits. |
| Many small towns | 150% of the game's towns and roadside stops. The maximum street tile count for each town is 60% of the game's limit, or the minimum if it is higher. |
| Road trip | Two times the roadside stops. Highways have more bends. Two highways can connect the same towns. Shortcut bridges give a shorter route between islands. |
| Frontier | Half the towns and 150% of the roadside stops. More wilderness POIs with higher difficulty. Gravel roads up to 1.5 km. |
| Easy start | Easier wilderness POIs. Each town gets a trader. At least 20 spawns across all biomes, near roads and within 1.2 km of a trader. |
| Hardcore | 70% of the game's town count. More wilderness POIs with higher difficulty. Two times the craters. |
| Rugged | Plains 1, hills 3, mountains 6. Lakes on mountains. Three times the canyons. |
| Flatlands | Plains 7, hills 3, no mountains. Half the canyons. |
| Waterways | Long rivers of up to 12 stamps. Two times the lakes and rivers. Causeways up to 100 m. |

### Common buttons

Most stages have these buttons:

- **Generate terrain**, **Generate features**, **Generate POIs** and **Generate spawns** start their stages. Each removes the result of the last run of the stage and makes a new result. Items you place by hand with a stage tool stay. It is one undo step.
- Use the remove command in **More actions** to remove the stage results and put back the ground in one undo step. The Water & landforms command also removes features you placed by hand.
- **Reset to game values** puts back the game's values for your world size. The seed does not change.
- **Drop** removes one item.

Each stage runs in the background. A progress bar shows. Click **Cancel** to stop the stage.

In stage 3, click **More actions > Place or remove features** to start its map tool. The controls for one item, for example **Place** and **Drop**, show only while that map tool is on. For stage 6, use the **Spawn points** tool (**H**).

## 7. The six stages

### Stage 1: Terrain

This stage makes plains, hills and mountains. It divides the map into tiles of 256 m. Each tile gets plains, hills or mountains. Then the editor puts the game's terrain stamps on the tiles.

The stage needs a biome map. If the world has no biome map, paint biomes first.

**Settings:**

- In **Terrain mix**, set the relative weights for **Plains**, **Hills** and **Mountains**. The editor compares the three numbers. The game uses 4, 4 and 2.
- With **By height**, set one mix for the whole map.
- With a biome layout, select a biome in **Biome overrides** to set its mix. If you leave the wasteland box clear, it gets no mountains.
- In **Sea level & erosion**, **Sea level** sets the water level for the project, in metres. Terrain uses it the next time you generate. Run **Whole map** to rebuild all ground and water. Later stages use the new sea level when you run them.
- In **Sea level & erosion**, select **Erosion** to wear the ground after the terrain takes shape. Erosion is off by default. Set **Strength** to control how much the ground changes. Set the **Seed** below **Strength** to control the erosion pattern. A new world seed also sets a new erosion seed. Changing the preset keeps your erosion settings. When you generate an area, erosion fades at its edges.
- In **Sea level & erosion**, **Keep ground where it is** keeps the original ground heights. A higher sea covers low ground connected to the sea. A lower sea can expose more ground. With the box clear, the ground moves with the sea.
- **Land shape**: the shape of the land, as in **New World**. For a preset with a coast, **Coast seed** and **Re-roll** change the coast. The terrain seed stays the same. If this **Re-roll** changes the biome choice, cancel or undo to restore it. If you make a new biome choice after the run, undo keeps that choice. For **Draw your own**, click **Edit land** to open the drawing in Land mode.
- For **Land to the edges**, select an edge type for **North**, **East**, **South** and **West**. The types are **Land** (rough raised land), **Water** (ocean) and **None** (no change). The editor makes the edges again only when you generate the whole map.
- **Generate on**:
  - **Whole map** makes all of the terrain again.
  - **Selected area** makes the tiles in a rectangle. Click **Select area**, then drag on the map. The new tiles blend into the land around them.

On an island or a peninsula, sea tiles get no plains, hills or mountains.

Click **Generate terrain** to make the terrain.

New terrain removes towns, separate POIs, bridges, roads and spawn points on the new ground. This includes the items that you put with the tools, for example a city from the **Town** tool or a bridge from the **Bridge** tool. These items cannot stay, because the ground under them changed. [POI groups](#poi-groups) that you placed, and the prefabs that stand on them, stay at the same height. The editor blends the new land into their sites. POI groups that stage 2 placed come down with the towns. For **Selected area**, the editor removes the items in the area and near it. When it removes a street tile or a POI, it also removes the POIs and parts (for example cars) on it, even if they are outside the area. New terrain also removes all the spawn points of stage 6, on the whole map. The editor asks before it starts. Undo puts everything back.

New terrain for the whole map also clears every planned town and planned POI group. Undo puts the plans back.

New terrain for **Selected area** removes the towns of stage 2 in the area and near it. It removes the built towns and the planned towns. It does the same with the POI groups of stage 2. Before it starts, the editor tells you how many towns and groups it removes, and the town types. The editor does not plan towns there again. To put a town there, use the **Town** tool. To put a group there, use the **Prefabs** tab. Towns and groups far from the area stay. Undo puts the towns back.

#### Biomes

After **New World**, **Biomes** shows **Current layout**, because **New World** has already painted the biomes. If you selected **By height** in **New World**, **Biomes** shows **By height**. Use **Biomes** to change how the editor paints the map.

If you change the land shape while **Current layout** is selected, **Biomes** changes to the layout from **New World**. The next terrain run fits the biomes to the new land. Select **Current layout** again to keep the biomes as they are.

- **Current layout** keeps the biome layout, including biomes that you painted by hand. If you change a land drawing and click **Build World**, the editor fits the saved layout to the new land.
- **One biome** fills the map with the biome that you select.
- **All biomes** uses the **Pattern**, **Share of the map** and **Biome seed** settings. The pattern sets where the biomes start. Move the sliders to change the shares. The dots show the colours of the biomes on the map. Point to a dot to see the colour code from `biomes.xml`. Click **Game defaults** to reset the pattern and shares. Click **Re-roll** next to **Biome seed** to paint with a new seed on the current ground.
- **One biome per island** is available when **Land shape** or the land on the map is **Several islands**. Move the **Share of the map** sliders to change how the editor assigns biomes to the islands. Click **Game defaults** to reset the shares.
- **By height** paints bands after it makes the terrain. With **Selected area**, it paints the area and the land where the new ground blends into the old ground.

With **Whole map**, click **Generate terrain** to apply the selected biome choice and make the terrain. A new layout replaces biomes that you painted by hand. Undo puts them back. With **Selected area**, the editor keeps the existing layout unless you select **By height**. When you use a layout, mountain stamps can change the biomes they cover.

Click **Repaint biomes** to apply the selected choice to the whole map. The ground stays the same. By default, the editor keeps the biomes under built towns and street tiles. It plans unbuilt towns again. **Repaint biomes** is available for every choice except **Current layout**.

Select **Also repaint under towns** to paint under built towns and street tiles, including towns you placed by hand. **Repaint biomes** and **Re-roll** use this setting. POIs, streets and traders stay in place. The repaint can put them in a different biome. **Blend borders** also applies under towns. A town can then stand on more than one biome, even with **Let towns cross biome borders** off. The status line shows how many towns now have a different main biome. **Generate terrain** ignores this setting.

With **All biomes**, **One biome per island**, **By height**, or **Current layout**, set **Blend borders** to mix patches of nearby biomes. The value sets how far the mix can reach on each side of a border. Set it to **0 m** for sharp borders. **Generate terrain** and **Repaint biomes** use this setting. With **Current layout**, **Generate terrain** mixes the edges of new mountain biome paint. With **Selected area**, all modes except **By height** mix the edges of new mountain biome paint inside the selection. **By height** also mixes the bands where the new ground fades into the old ground.

**Repaint biomes** and **Re-roll** paint for the land on the map. A change to **Land shape** applies only when you click **Generate terrain**.

With **One biome per island** selected, a hint appears below **Biomes** if only one of **Land shape** and the land on the map is **Several islands**. The hint tells you which button paints one biome per island and which button puts forest in the middle.

With **By height**, set each band's start height in metres above sea level. The bands use the project's sea level. The default start heights are Desert 0 m, Forest 6 m, Burnt forest 42 m, Wasteland 56 m and Snow 70 m. Wasteland is off by default. The editor keeps the biome below sea level.

Select **Only paint the bands that are on** to keep the current biome where a band is off. Clear it to fill gaps with a band that is on.

### Stage 2: Town sites

This stage plans towns and cities, and then builds them. It uses the game's town types and the game's counts for your world size.
Towns have a gap of at least one 150 m cell between them.

**Town presets**

- The editor adds 12 starter presets. For 6K, 8K and 10K maps, there are three presets: **Many towns** (the counts the game uses when you set Towns to Many), **Countryside** (more villages, fewer cities) and **Cities** (more and bigger cities). There are also **12K Large**, **16K Huge** and **Sparse (any size)**, which has few towns. You can replace or delete these presets.
- To save the current town settings, open **Town preset actions** (**...**) and select **Save as new preset...**. Type a new name and click **Save**.
- Select a preset in the **Town preset** list and click **Use**. The editor restores the town table, trader setting, biome border setting, edge margin, spacing, and biome list. The town seed, the **POI groups** list and the other stages stay the same.
- Save a preset for each map size. The editor uses the saved values at any map size.
- If your game has different town types, the editor skips types it does not know. For types missing from the preset, it keeps the current values or uses the game's values.
- To replace or remove a preset, select it in the list. Use **Replace saved preset** or **Delete preset** in **Town preset actions**. The editor keeps town presets in its settings so you can use them in other worlds.
- Click **Reset to game values** to put back the game's values for your world size. The **POI groups** list does not change.

**Settings:**

- The town table has one row for each town type, for example **Big city** or **Roadside stop**. The column headings stay at the top while you scroll through the table.
- In **Count & size**:
  - **Count** is the number of towns of this type.
  - **Min** and **Max** give the size of one town in street tiles. One street tile is 150 m.
  - **Width** gives the approximate width of one town. In a narrow panel, this value is under the town name. Point at a town name to read its description.
- In **Spacing & biomes**:
  - **Edge margin** gives the distance of the towns from the map edge, in % of the map. The game uses 10%.
  - **Apart** gives the minimum number of street tiles between two towns.
  - **Biomes** gives the biomes where a town can start. Leave it empty to use the game's list.
- **One trader per town**:
  - Off: the game's rules. Each biome gets its own trader, 2 to 4 times, in the biggest towns of that biome.
  - On: each town gets one trader.
- **Let towns cross biome borders**:
  - Off: the game's rules. The editor plans all street tiles of a town in one biome.
  - On: a town can be on two biomes. Each lot gets POIs and traders for the biome under it. A POI group can have up to half of its site in a different biome.
- **Organic towns**:
  - Off: the game's rules. The editor makes all towns from street tiles only.
  - On: each town has an even chance to be an organic town, with a smaller street-tile centre and curved streets with POIs round it. **Old West** towns and roadside stops do not change. If there is not sufficient free land for an organic town, the editor makes a usual town. The town plan first shows the area for the curved streets as white squares. The streets and POIs replace the squares when their plan is ready. On a large map, this can take a few seconds.
- **POI groups**: saved groups and groups from installed mods. See [POI groups in the town plan](#poi-groups-in-the-town-plan).
- At the bottom of the settings, the estimate shows the number of towns and POI groups you requested. It also shows the approximate tile count and area of the towns.

**Plan, then build:**

1. Click **Plan towns**. The editor selects the town sites and shows each planned town on the map. The planned towns stay on the map on every tab, until you build or clear them. The world does not change yet. This is one undo step. Undo puts back the previous town sites. Redo puts back the new town sites.
2. Look at the plan on the map. Click **Replan** to plan again, or **Re-roll** to plan again with a new seed.
3. Click **Build towns**. The editor builds all the planned towns: streets, districts, POIs, traders and flat ground. This is one undo step.

The **Districts** legend in the top-right corner of the map shows the district colours in the planned towns.

If you save a project before you build the towns, the same planned sites show when you open it again. You can then click **Build towns** or **More actions > Clear plan**.

To put a town in a specific position, use the **Town** tool on the ribbon (G).

After you build the towns, you can still click **Plan towns** or **Re-roll**. If there are built towns, or POI groups that this stage placed, the editor asks before it takes them down. It also removes generated lakes, rivers, canyons and craters, and the highways, wilderness POIs and spawns from Generate. Features you placed by hand stay. Then the editor plans new towns. **Re-roll** also asks and removes later stages when there are no built towns to remove. Press **Ctrl+Z** to put everything back.

If building a town skips a cell with a POI you placed by hand, the POI stays when the editor takes down that town.

**File > Import Heightmap** takes down the towns and POI groups that Generate built. It keeps their sites. Click **Build towns** to build them on the imported ground.

16-bit PNGs keep their full height precision, including images with colour or an alpha channel. The editor reads heights from the red channel of a colour image and ignores alpha. An 8-bit PNG has steps of 1 metre.

You can also import greyscale and indexed PNGs with 1, 2 or 4 bits per pixel. Fewer bits give larger height steps in a greyscale PNG.

**More actions > Clear plan** removes all planned towns and planned POI groups. Built towns and groups stay.

All towns use the world's 150 m street-tile grid. The towns align with each other, and street tiles fit between them. To see the grid on the map, click **Layers** and select **World grid**. The grid shows when you zoom in.

The stage does not make roads between the towns. Stage 4 makes them.

#### POI groups in the town plan

Some mods have large [POI groups](#poi-groups), for example an airport or a shopping mall. This stage can find a site for each group and place it.

1. Open **POI groups** below the town table. The list shows saved groups and groups from installed mods. If you rename or delete a saved group, existing requests for its old name show **Not installed**. The editor keeps those counts.
2. Set **Count** to the number of times you want the group in the world, from 0 to 20. 0 is off.
3. Click **Plan towns**. The map shows the outline of each planned group.
4. Click **Build towns**. The editor places the groups and builds the towns in one undo step.

You can set all the town counts to 0 to place only groups.

**How the editor selects a site:**

- The groups get their sites before the towns. The editor selects one of the flattest free sites and the turn of the group. **Re-roll** can select other sites.
- A group is never on water, mountains or radiation. It stays inside the edge margin. It also stays off prefabs, bridges, and features that you placed by hand.
- There is at least one free 150 m cell between a group and a town or a different group.
- Each group goes into its own biome. The list shows the biome after the size of the group. The editor finds the biome in this order:
  1. The name of the group, for example **Mall snow**.
  2. The trader in the group. The game gives each trader one biome, for example Trader Rekt is in the forest.
  3. The biomes in the file of the mod. If the mod gives no biomes, the group can be in all biomes.
- With **Let towns cross biome borders** off, the full site of the group must be in its biome. With it on, up to half of the site can be in other biomes. The editor does this only if no level site is fully in the biome.
- Some mods tell the game how far a group must be from other prefabs. The editor obeys this rule. If you change the biomes after you plan, **Build towns** skips a group that is no longer in its biome. The status line gives the reason.
- If every free site needs more than 30 m of cut or fill, the editor does not place the group. The status line gives the reason.
- With **One trader per town** off, the traders in the groups count toward the number of traders for each biome.

**Groups with missing files:**

- If the mod of a group is not installed, the group shows **Not installed**. The editor keeps the count, but does not plan the group. When you install the mod again, the group works again.
- If some prefabs of a group are missing, the list shows a warning. The editor places the group without them.

**After you build:**

- You can move, turn, raise or lower a group that this stage placed. **Plan towns** and **Re-roll** still take it down with the towns, and the ground goes back.
- The groups that you placed from the **Prefabs** tab stay. If you click **Ungroup** on a group, or paste a copy of it, the pieces or the copy are yours and also stay.

### Stage 3: Water & landforms (lakes, rivers, canyons, craters)

This stage presses lakes, rivers, canyons and craters into the ground. It uses the game's counts for your world size.

**File > Import Heightmap** clears the features and the water they added. Features you placed by hand stay ready for **Generate** to draw on the new ground. The import also takes down the towns and POI groups of stage 2 and removes the spawn points that Generate placed. It adjusts the height of the other spawn points to fit the new ground. **Undo** restores the previous ground, features, water, towns and spawn points.

Highways, wilderness POIs and bridges stay in place. If you remove them later, the imported ground stays.

The **Features** table has one row for each feature.

- **Count** is the number to place. If a feature does not fit, the editor leaves it out.
- **Min scale** and **Max scale** set the size of the stamps. Scale 1 is a stamp about 700 m wide.
- **Reset to game values** puts back the counts and scales for your world size.

When features share the same **Few** and **Many** counts, **Game counts for this world size** shows them below the table. If the counts are different, the table shows the game counts next to the feature names.

Open **Lakes & rivers** to change these settings.

- **Mountain lakes** lets lakes fill to the height of their rim. Lakes can then hold water in the mountains.
- With **Long rivers** on, each river goes downhill, stamp after stamp, until it gets to water or the map edge. Where a river goes through higher ground, it cuts a channel. A river that stops on dry land ends in a lake.
- **River stamps** sets the maximum number of stamps in one long river. This setting shows when **Long rivers** is on.

To place or remove features by hand, click **More actions > Place or remove features**. The panel scrolls to **Place by hand**. Select a feature in **Place**, then click empty ground. To remove one feature, click it and then click **Drop**. **Drop** removes all of a long river.

A POI on level ground in the feature keeps its height and its level ground. The ground around the POI slopes to the restored ground, and a larger height difference makes a wider slope.

Features you place by hand stay when you click **Generate features** or **Re-roll**. **More actions > Remove all, including placed by hand** removes them too.

If a terrain run removes a long river that you placed by hand, the next Features run puts it back. Its water level follows the new ground.

A crater or canyon that touches water fills with water, as in the game.

No feature starts in the sea of an island or a peninsula.

### Stage 4: Highways

This stage connects the towns with asphalt highways. It uses the towns that are in the world when it runs. These can come from stage 2, from the Town tool, or from an opened world.

Click **Plan roads** to show the routes in red.

If a planned town or POI group is not built, the editor asks what to do when you plan, re-roll, or build roads.

- Click **Build towns, then plan roads** to build the towns and groups and plan the roads. If you started with **Re-roll**, the editor uses a new seed. Building the towns clears any road plan. It also takes down the highways, wilderness POIs and spawn points that Generate placed. Check the new plan before you click **Build roads**.
- Click **Plan roads anyway** to plan routes for the built towns and groups only.
- Click **Build roads anyway** to build the current road plan.
- Click **Cancel** to stop the action.

If there are no built towns, the editor shows only **Build towns, then plan roads** and **Cancel**.

- Click a road to select it. The selected road is blue.
- Press **Del** to remove the selected road. A bridge and its approaches are removed together.
- Use **Undo (Ctrl+Z)** to bring back the removed road.
- Press **Esc** or click empty ground to clear the selection.
- Move the pointer over a road to show its handle. Drag the handle to change the route.
- Drag from a town to another town or a planned road.
- A road from a town to a planned road uses the same surface as the planned road. You cannot join a bridge deck or the part of its approach next to the deck.
- Check the route on the map as you drag. Release the mouse button to keep the route. Press **Esc** during the drag to cancel it. If the route cannot reach the pointer, the preview turns orange.
- To return from another tool, choose **Select**. Click a planned road where there is no prefab or spawn point.
- Click **Build roads** to build the planned roads and bridges in one undo step. If a planned road or bridge crosses a placed POI group, the editor does not build the plan. A warning tells you the reason and what to do.

The plan stays visible when you change tabs. The project saves the plan. A warning above the Highways buttons shows when a town has no road or a road ends in the open. The warning tells you what **Build roads** will do and gives steps to change the plan. If you build while a town has no road, the town stays without a highway. A town has no road if its planned roads end in the open and do not reach another town or a built road.

If you move or remove a road, a road that ends on it can end in the open. This also occurs if you erase a built road that a planned road ends on. The editor keeps that road. It marks the open end on the map and shows a warning in the Highways stage. If you click **Build roads**, the road has a dead end there. The mark goes away when the end meets a road again. To remove the road with the open end, select it and press **Del**. To connect its town again, drag from the town to a planned road. Undo (Ctrl+Z) puts back the road that you moved or removed.

**Replan** plans again. **Re-roll** plans again with a new seed. **Re-roll** keeps the roads you added or changed, and the roads they end on. A kept road that ends in the open stays, and the editor marks the open end. It drops a kept road if it no longer reaches its town exit. **More actions > Clear plan** discards the plan. Roads already in the world stay.

If you plan again after a build, the editor asks before it removes the roads, wilderness POIs and spawn points that Generate placed. A Terrain or Features run clears the plan. **File > Import Heightmap** also clears the plan. **Erode Whole Map** clears the plan only when it changes the ground. Building or taking down towns also clears the plan. The Bridge tool also clears the plan when you build, move or resize a bridge, change its **Deck height** or click **Rebuild all**. Then click **Plan roads** again, so that the routes go around the bridge. Undo restores the plan.

The game's rules connect each town exit to the nearest of its three nearest towns. Big cities get ring roads. Towns that have no exits get gravel roads.

Each placed [POI group](#poi-groups) with street tiles is one town. Roads meet it at the gateway tiles on its outer edge. If no gateway tile has an open exit there, roads use the other open street exits on the outer edge. If there are none, no road goes to the group. When you plan roads between other towns, the status line tells you. If a street of the group meets a street of a town next to it, the two are already connected, and no road is necessary between them. Roads do not go to airport tiles, runways or taxiways, also when they are not in a group. A gateway tile next to an airport is a normal street tile, so roads can go to it.

A gravel road goes around a steep hill when it can. Where the road is still too steep, the stage cuts into the hill and fills the dips. Then the road rises no more than 1 m in 4 m (25%). If every route around the hill is too steep, the gravel road goes over the hill, so that the town keeps its road. The stage cuts and fills the ground on that road too. The status line tells you how many gravel roads go over steep hills. Near a town, a POI or another road, a gravel road must stay at their height, so there it can be steeper than 25%. Highways do not change: they keep the game's heights.

A highway joins an existing road when both roads go the same way. The highway uses that part of the road.

Where a new road meets, crosses or runs on an existing road, the existing road keeps its height. The new road slopes up or down to that height, also on a causeway.

Roads leave room for their shoulders and for the ground to slope back to the nearby terrain. They meet street tiles at the street exits.

A highway can turn sharply on a slope or meet another highway at a different height. There, the stage changes the step across the road into a short ramp. It does this for steps of more than one block. Within 60 m of a street exit, it also does this for steps of more than half a block.

The ground next to a street tile keeps its height at the tile edge when the stage makes a ramp nearby.

**Connections** has these settings.

- **Join every town**: after the game's rules, the editor connects a group of towns that has no road to the other towns.
- **Bridge islands** (with **Join every town**): the editor connects towns on different islands with bridges. It uses the game's bridge sections, `rwg_bridge_tile_01` and `rwg_bridge_end_01`. Each bridge goes straight north–south or east–west. A highway goes from each town to the bridge. On by default.

These settings show when **Bridge islands** is on.

- With **Shortcut bridges** on, the editor first connects all the islands. Then it adds a direct bridge between two islands if the route between them crosses three or more bridges.
- **Car wrecks on bridges** puts a car wreck on the deck about every 100 to 150 m. On by default.
- **Longest bridge** sets the maximum length of water that a bridge crosses, in metres.

Open **Route settings** to change these settings.

- **Route wiggle** sets how much the seed bends the routes, in %. The default is 15%. Set 0 to turn off these bends.
- **Longest causeway** sets the longest crossing over water, in metres. The default is 120 m. A highway goes around wider water.
- With **Allow a second road** on, two highways can connect the same pair of towns. With it off, one highway connects two towns.

The bottom of each bridge is 5 m above the water, so boats can go under it. The editor puts a footing under each row of pillars. The footing stays under the water.

If two islands have no straight crossing within the longest bridge, the editor does not connect them. The status line tells you. No other road connects to a highway within 80 m of a bridge.

**More actions > Remove all roads** removes the roads and bridges that this stage built and puts back the ground under them.

### Stage 5: Wilderness POIs (POIs and gravel roads)

This stage puts POIs outside the towns. It also connects them to the roads with gravel roads. A gravel road goes around a steep hill when it can. Where the road is still too steep, the stage cuts into the hill and fills the dips. Then the road rises no more than 1 m in 4 m (25%). If every route from a POI to a road is too steep, the POI gets no gravel road. The status line tells you how many POIs have no road. Where a gravel road has a step across it, the stage changes the step into a short ramp, as the Highways stage does.

In each biome, the editor first uses free 150 m cells far from towns. Each cell gets the wilderness POI that fits best. The ground must be dry, flat enough, and in one biome.

**Settings:**

- **POI count**: in **Game count**, select **Few**, **Default** or **Many**. Use **Multiplier** to adjust that count. At 100%, the count is the same as in the game. The chart shows the requested total and the count for each biome, in the colours of the map. If some POIs do not fit, the stage puts fewer POIs on the map.
- **POI difficulty**: move the slider left toward **Easier** or right toward **Harder**. **Game mix** is in the middle.
- **Placement**
  - **Gap from towns and roads**: the minimum distance from towns and roads, in metres. A POI on ground that is higher or lower than a town stays farther away: 4 m for each metre of difference, plus 6 m. This gives a road room to go up or down between them.
  - **Gravel roads**: a gravel road goes from the road exit of each POI to the nearest road. This can include a road that you drew.
  - **Longest gravel road**: a POI farther from a road than this gets no gravel road. This setting shows when **Gravel roads** is on.

To put a POI in a specific position, use the **Prefabs (POIs)** tool on the ribbon (I).

### Stage 6: Spawn points

This stage puts player spawn points on the map, the way the game does:

1. Along the gravel roads from stage 5, next to POIs of tier 0 and 1, near a trader of the same biome. The spawns are at least 60 m apart.
2. Then on the free cells nearest to a trader, until there are enough spawns.

The stage uses all traders in the world. These can come from stage 2, from the Trader tool, or from an opened world. If the world has no traders, no spawns go along the gravel roads.

**Settings:**

- **Allowed biomes**: tick the biomes for spawns. The game uses only the forest. Clear all five to allow any biome and any trader.
- **Spawn count**
  - **Minimum**: spawns that are already in the world count. The game uses 12.
  - **Maximum**: set 0 for no limit, as in the game.
- **Trader requirements**
  - **Max trader distance**: the maximum distance from a trader to a spawn along a gravel road, in metres. The game uses 900.
  - **Near the opening quest's trader**: the game's first quest sends each new player to one trader. With this setting, all spawns are within 750 m of that trader. On for new projects.

When there are no gravel roads for spawns, the stage adds spawns only up to the minimum.

- **No gravel roads yet** shows above the stage buttons when **Wilderness POIs** has not run. Run **Wilderness POIs** to add gravel roads for roadside spawns.
- **No gravel roads** shows when **Wilderness POIs** ran but placed no gravel roads that spawns can use. Turn on **Gravel roads** in **Wilderness POIs**. Run **Wilderness POIs** again.

To add, move, turn or remove spawns by hand, use the **Spawn points** tool (**H**). A spawn that you add or move stays when you run the stage again.

**File > Import Heightmap** removes the spawn points that this stage placed. It keeps all other spawn points, including points you moved or turned. It adjusts their height to fit the imported ground. Click **Generate spawns** to place new spawn points.

## 8. Example workflows

### Guided tours

Click **Guided tours...** on the start screen or go to **Help > Guided tours**. Select a tour.

- **Draw your own islands**
- **Stages and tools together**
- **Trace a picture**
- **Change a world you have**

If the open world is not a drawn world, **Draw your own islands** and **Trace a picture** start with **New World**.
In Land mode, **Stages and tools together** and **Change a world you have** first tell you to click **Build World** or **Cancel**.

In **Trace a picture**, click **Apply trace** to add the trace to the drawing. The map card shows how to use the trace preview.
**Draw your own islands** ends with a tip after **Build World**.

Tips use dark colours in the light editor and light colours in the dark editor.
Do the action in each tip or click **Next**. Click **Back** to see an earlier step. Click **Close** to end the tour.
For a Generate step, the tour also moves on when the selector shows **Nothing placed** for that stage.

The editor can offer the islands tour after you click **Create blank** or **Start drawing land**.
The editor skips the offer when **Create & Generate** or **Quick world** runs **Generate all**.
The offer closes when a Generate run starts.
Click **Start tour** to start the tour.
To stop the offer without starting the tour, select **Don't show again**, then click **Close**.

### A complete generated world

1. Click **New world...** on the start screen.
2. Select the size.
3. Select a **Preset**, or keep **Game defaults**.
4. Select **All biomes (generated layout)** and choose a **Layout**.
5. Click **Create & Generate**.
6. Wait for the stages to finish.
7. Press **F7** to validate.
8. Press **Ctrl+E** to export.

### A world with your own city

1. Run stage 1 to make the terrain.
2. Draw your city with the **Town** tool and press **Enter**.
3. Run stage 2. Set **Count** for the city type to 0 if you want no other cities.
4. Run stage 4. The highways connect your city to the other towns.
5. Run stages 5 and 6.

### A world with land that you draw

1. Click **New world...** on the start screen or press **Ctrl+N**. Under **Land shape**, select **Draw your own**. Select the biomes. Click **Start drawing land**. Land mode opens.
2. Click **Rectangle** to draw land boxes. Click **Outline** to trace land by hand. With **Rectangle** or **Outline**, hold **Alt** when you start to draw to make water. Use **Brush** to paint land and **Erase** to paint water along the coast.
3. Click **Select boxes** to move or resize a box. In the **Land** panel, set **Fill** and **Roughness** for each box.
4. Click **Build World**. The editor makes the terrain (stage 1) and the biomes for your land.
5. Run stages 2, 3, 4, 5 and 6.
6. Press **F7** to validate. Then press **Ctrl+E** to export.

To change the land later, go to **Generate > Terrain** and click **Edit land**. **Build World** clears the later stages and removes everything on the map. Run the stages again, and draw your towns and bridges again.

### New spawns for a world that you have

1. Open the world folder.
2. Select **6 Spawn points** and set the settings.
3. Click **Generate spawns**.
4. Save the world.

### Run stages from the command line (for developers)

> This section is for developers. The release download does not include `mapeditor-cli`. To use it, build it from the source code (`src/MapEditor.Cli`).

Use `mapeditor-cli generate` to run stages on a saved project that has Generate settings. The command uses the settings and seeds in the project. It needs a game install.

```text
mapeditor-cli generate MyMap.7dmap --stages highways,wilderness --out MyMap-New.7dmap
```

Use commas between stage names. Choose from `terrain`, `towns`, `features`, `highways`, `wilderness` and `spawns`. Use `all` to run all stages. The command runs the selected stages in the same order as the Generate panel.

The `highways` stage builds the saved road plan if the project has one. If `terrain`, `towns` or `features` runs first, that stage clears the plan, and `highways` lays new roads.

Use `--seed <number>` to change the seed when you select one stage. With `highways`, `--seed` lays new highways and drops the saved road plan.

Use `--out <file.7dmap>` to save to a different file. Without `--out`, the command replaces the input file. Use `--export <worldFolder>` to export the world after the project saves. Use a new or empty folder for the export.

The command reports the generated items it removes and how many tool bridges it can build again. Run any later stages that you want to add again.

If the world has no spawn points, the `new`, `export` and `generate --export` commands add one on the dry ground nearest the centre. If there is no dry ground, the commands show an error and do not write the world folder.

## 9. Validate and export the world

### Validate

Press **F7**, or click **Validate**. The **Issues** tab groups issues by check. Each group has a heading with its name and the number of rows. Each row shows the item with the problem and its value when there is one. For example, a road height mismatch shows the POI name and the largest gap.

Click a heading, or press **Space** on it, to open or close the group. A group with more than 100 rows is closed at first. The editor keeps the groups that you open or close when Validate runs again. It forgets them when you close the world or open a different world.

Click an issue to see the full text and the **Fix** and **Teleport** buttons when available. Click the same row again to close it. Double-click an issue or press **Enter** to go to it on the map.

Validate also checks:

- **Prefabs that are not in the game folder**: the game skips them. Validate shows one warning for each copy. Double-click a warning to go to the prefab on the map. Click **Teleport** to go to its position in the game. To replace or delete the prefab, select it on the map. If the prefab is a piece of a placed POI group, the warning gives the name of the group. Select the group and use **Replace missing...** or **Remove missing pieces** on its info card (see [POI groups](#poi-groups)).
- **Bridges**: steps at the deck ends, roads to each end, steep approaches, ground under the deck, footings and the room under the beams.
- **Dead ends**: a street tile exit with no road or street tile in front of it, or an exit that faces the closed side of the next street tile. The check skips airport tiles, runways, taxiways, and exits that lead into their own placed POI group. In the game, the street stops at the exit. Double-click the warning to go to the exit.
- **The opening quest's trader**: the game's first quest sends each new player to one forest trader. Validate warns if there is no such trader, or if a spawn is 750 m or more from it.
- **Steps across roads**: a difference in height of more than one block between two adjacent metres of road. Vehicles cannot drive over the step. Use the **Smooth** tool on it. Validate skips road under a prefab, because the game shows the prefab's ground there.
  Validate skips road near a prefab if the prefab library does not have its size. If the game folder is not set, Validate does not check road steps on a map with prefabs.
- **Dry ground under distant water**: from about 30 m away, the game shows one flat water surface over each 16 m chunk that has water. Dry ground in that chunk that is lower than the water then looks flooded. Validate lists this ground. It skips a narrow strip of shore, roads and prefab footprints. If the game folder is not set, Validate does not check this on a map with prefabs.

Some issues have a **Fix** button. Click it to fix the issue. Then Validate runs again. Press **Ctrl+Z** to undo a fix.

- **A POI does not meet the road level**: **Level road** sets the road and the ground near the POI to the height of the POI.
  The road then changes height gradually over 20 m. Validate skips this warning for bridges and for car wrecks on a bridge deck.
- **A spawn point is under water or outside the world**: **Move spawn** moves it to the nearest dry ground. That ground is in the world and not in a prefab.
- **Dry ground under distant water**: **Raise ground** lifts the dry ground to just above the distant water surface. It slopes the raised ground down to the land around it. Roads, prefab footprints and wet ground keep their height.

Other issues need you to decide what to do, so they have no **Fix** button.

### Check POIs in the game

Open the exported world in the game. In the editor, open the **Issues** tab. Click **Check in game** when the Game Link plug is green. This check needs Game Link 1.5.0 or later.

The editor compares the game's POIs with `prefabs.xml` in the export folder. The list shows missing POIs, extra POIs, and differences in position, rotation, or height. If the POIs match, the status bar shows a message. The check makes no changes to the project or the save.

Click a row to show the full text and **Teleport** when available. Double-click a row or press **Enter** to go to it on the map. Use **Step through** or click **Teleport** to visit a place in the game. Click **Validate** to show the validation issues again.

To save these rows as a teleport list, click **Teleport list...** before you click **Validate**.

### Check the world in the game

With Gnostic Game Link installed, select a list in **Step through** on the **Issues** tab. Select **Issues**, **Traders**, **Spawn points**, **Tier 5 POIs**, or **Towns**. In the **Issues** list, click a row to show its buttons. Click **Teleport** on a row to go to that stop in the game. The editor selects that row after you arrive. If the row is in a closed group, the editor opens the group. Double-click a row or press **Enter** on it to find the stop on the map. Click **Validate** to return to the **Issues** list.

You can use **Teleport** and **Take pictures...** only while the game replies to Game Link and the player is in the world and alive.

Issues with no place on the map have no **Teleport** button. The same applies to rows in the other lists.

Select **Enable in-game shortcuts**. These shortcuts work while the game or the editor is in front. Press **Ctrl+Alt+Right** to go to the next stop. Press **Ctrl+Alt+Left** to go to the previous stop. The shortcuts also go to rows in closed groups. They skip rows without a teleport destination and rows at the same stop as the selected row. Click a different row to start from there. With no row selected, **Ctrl+Alt+Right** takes you to the first available stop. Clear the check box when you finish. The editor turns the shortcuts off when you close the world or open another one.

Select **Issues** to use **Teleport list...** or **Take pictures...**.

You can make a list of teleport commands, one for each issue that Validate finds. Then you can go to each issue in the game.

1. Click **Teleport list** in the **Issues** tab. You can click it after Validate finds issues, or after you fix an issue with a **Fix** button.
2. The editor validates the world again. Then select where to save the list (a Markdown file).
3. In the game, press **F1** to open the console. Paste one command from the list and press Enter.

Each command puts you on the ground 15 m from the issue, and you look at it. The editor puts you on the first side that is on the map, out of the water and not in a prefab. Issues that are less than 5 m apart share one command. The list also shows the issues that have no place to go to, for example a missing trader or no spawn points. These issues have no command.

The list also shows the issues that you fixed with a **Fix** button while the world is open. These rows start with **Fixed** and tell what the editor did. For a spawn point that the editor moved, the command goes to the new position of the spawn point. Use these commands to make sure that each fix is good in the game. If you undo a fix, the list shows the issue again and not the fix. When you close the world or open a different world, the editor removes the fixes from the list.

### Export

1. Press **Ctrl+E**, or click **Export**.
2. If the **Missing POIs** dialog opens, select one of the options below.
3. To play the world, click **Use the game's GeneratedWorlds folder**. The editor selects the folder for the current install.
4. Under **Validation**, select **Show issues** to review any errors or warnings. The list opens automatically if the world has errors. Double-click an issue to close the dialog and go to the issue on the map.

The editor suggests the location of the last export or the world you opened. If that location is in another known game's `GeneratedWorlds` folder, the editor suggests the selected game's `GeneratedWorlds` folder. If the games share that location, the editor keeps it. Custom locations stay the same. The suggested world name stays the same when you change the game folder.

The editor checks each POI against the current game folder before it opens **Export World**. If a POI is missing, the **Missing POIs** dialog shows its name, count and suggested replacement. If there is no match, the list shows **No similar POI** or **No similar trader**. Press **Ctrl+C** to copy the list.

- Click **Replace with similar POIs** to replace each missing POI with a match. A match has the same zoning and difficulty tier. It fits inside the original footprint. Only a trader can replace a trader. A trader cannot replace any other POI. POIs with no match stay in the world. The editor lists them in **Messages** and checks the world again. Press **Ctrl+Z** to undo all the replacements in one step.
- Click **Export anyway** to continue with the missing POIs in the world.
- Click **Cancel** to stop the export.

If the world has no spawn points, the editor adds one on the dry ground nearest the centre. After export, you can remove this spawn point with **Undo**. If there is no dry ground, Validate shows an error and the editor stops the export. Make dry ground before you export again.

The world then shows under **New Game** in the game.

Export writes the world files. Changes that only a project can keep stay unsaved. Save a `.7dmap` project to keep these changes.

If the export folder already has a readable `main.ttw` with a world ID and the same game version and file format as the export, the export keeps the folder's world ID. This also applies when you export back to the original folder after you export a copy. Uppercase and lowercase letters in the folder name match.

If you export a world from game 3.x to a different folder for game 2.x, the editor checks the world's `main.ttw`. If the file is too new, the editor replaces it. It keeps the export folder's ID when the folder has a matching `main.ttw`. Otherwise, it gives the world a new ID. For game 2.x, the editor uses a compatible template from `GeneratedWorlds` when available. If there is no template, the editor writes a new `main.ttw`.

Under **After export**, select **Do nothing**, **Start a new playtest save in the game**, **Open the playtest save in the game**, or **Rebuild changed chunks in the open save**. The editor keeps your selection for the next export.

#### Open the world in the game

The playtest save is a save named `<world> Playtest`. **Export World** has two options for it:

- **Start a new playtest save in the game**: the game makes a new playtest save from the exported world. All of the world is new, also trees, POIs and enemy spawn points. The playtest player starts new: you lose the inventory, skills, quests, day and buildings of the old playtest save.
- **Open the playtest save in the game**: the game continues the playtest save. The game keeps the chunks that it already made in this save, so map changes do not show in those chunks. To update them, use [Rebuild changed chunks in the open save](#rebuild-changed-chunks-in-the-open-save). This option is unavailable until a playtest save exists. Put the pointer on the option to see why it is unavailable.

Set the game folder in **Edit > Game Folder** to use these options. In **Export World**, click **Use the game's GeneratedWorlds folder**, or select another world folder that the game uses. The editor disables the options for other folders.

The game limits the save name to 50 characters. It also limits which characters you can use. If the editor disables the options for the save name, change the world name.

Before **Start a new playtest save in the game** opens the game, the editor makes a backup of the old playtest save and then deletes it. It does this only when the game is closed or at the main menu, after the game saved and left the playtest save. The backup goes to the same folder as the backup before a rebuild. The editor keeps the last 3 backups. To change this number, use **Save backups to keep** in **Edit > Settings... > Game Link**. The Messages panel shows the backup folder. To restore a backup, do the steps in [The save backup](#the-save-backup). If the editor cannot make the backup, it does not delete the old save and does not open the game. The Messages panel tells you the folder and the cause. The exported world stays. If there is no old playtest save, the editor does not make a backup.

While the status bar shows "Backing up the playtest save", press **Shift-Esc** to cancel. The game then does not open the playtest save. If the editor did not start to delete the old playtest save, the old save and its old backups do not change. If you close the editor during this step, the editor first completes the step. If the world has changes that are not saved, the editor then asks if you want to save them. If you start to close the editor before the game opens the playtest save, the game does not open it, also if you then click **Cancel**.

To keep a save that you play, play it with a different name. Then use **Rebuild changed chunks in the open save** to update it. **Start a new playtest save in the game** changes only the `<world> Playtest` save. It does not change other saves.

- If the game does not run, the editor starts it and opens the playtest save.
- If the game is at the main menu with Gnostic Game Link, the editor writes the world and opens the playtest save.
- If you have a save open with Game Link, click **Start new save** or **Open save** to save it and go to the main menu. The editor then writes the world and opens the playtest save. Click **Cancel** to stop the export. If other players share the game, the editor stops the export.
- If the game is open without Game Link, the editor writes the world. It does not delete the playtest save. Open the world from the game's menu.
- If the game has an older Game Link, the plug turns red. The editor stops the export and does not write the world.

While the editor waits for the game to save and go to the main menu, press **Shift-Esc** to stop waiting. The editor then does not write the world. The editor also stops by itself if the game closes.

With Game Link, the game moves the player to the centre of the map view at the time you click **Export** in **Export World**. The status bar shows the coordinates. When the status bar shows the shortcut, press **Shift-Esc** to cancel the automatic teleport. The game continues to load. If the editor starts the game without Game Link, it shows the coordinates in the status bar. To open the save and leave the player in place, turn off **Teleport to the map view after export** in **Edit > Settings... > Game Link**. **Shift-Esc** then stops the wait for the game.

If the game cannot open an old playtest save, the editor shows a message. To make a new playtest save, export again with **Start a new playtest save in the game**.

#### Rebuild changed chunks in the open save

Start the game with Gnostic Game Link. Open a save that uses the world you export to. Play alone in this save. Select **Rebuild changed chunks in the open save** in **Export World**. The editor shows the save name. Put the pointer on the option to see why you cannot select it.

The game rebuilds only the chunks that your map changes touch. A chunk is a square of 16 m by 16 m. The changes can be anywhere on the map. You do not have to go to them first. The editor compares the export with the world files that are already in the export folder. It finds changes to ground height, paint, water, biomes, radiation and POIs. For a POI that you add, move, turn or remove, it uses the old position and the new position. The game also rebuilds all of each POI on these chunks, so it does not cut a POI in half. Chunks that did not change keep their buildings, loot, bedrolls and land claims.

The editor keeps a list of changed chunks for each export folder that the game uses. This includes worlds in `GeneratedWorlds` and mod worlds in `Mods` inside the user data folder. The editor adds the changed chunks to the list before it writes the world files. This applies to all options under **After export**. If the editor cannot save the list, the export continues and the status bar shows a warning.

The rebuild resets all the chunks on the list. When the rebuild is complete, the editor removes the rebuilt chunks from the list. Changes from an export during the rebuild stay on the list. If the rebuild fails or you cancel it, the editor keeps the list. Thus you can export with **Do nothing** now and rebuild later with no new edit. The option is unavailable only when the map has no changes since the last export to that folder, the list is empty, and you did not restore the world from a backup after that export. The list is for the export folder, not for one save: after you rebuild one save, other saves of the same world can keep old chunks. The `export` command of `mapeditor-cli` (a developer tool) does not add to the list.

If the editor cannot read the list, it rebuilds all the chunks of the map. If the export folder has no earlier export but the game has saves of that world, the editor also counts all the chunks of the map as changed.

**File > Back Up World... > Restore...** also changes the list, because the restored ground can be different from the ground in the save:

- If you restore the world and its saves, the editor uses the list from the backup.
- If you restore only the world, the editor adds the chunks that are different between the replaced world and the restored world. If it cannot compare the two worlds, it counts all the chunks of the map. It also does this when there was no world to replace, or when the size of a changed POI is not known.
- If you restore only the saves, the next rebuild covers the whole map.
- If you restore a backup from version 2.9.0 or earlier with its saves, the next rebuild covers the whole map, because the backup has no list.
- If the game has no save of the world after the restore, the editor clears the list.

After you restore a world, you can select **Rebuild changed chunks in the open save** for each project that exports to that folder, also with no new edit. This applies until the next export to the folder is complete.

If an export fails and the world files stay as they were, the editor removes the chunks that this export added to the list. If the editor cannot restore the world files, it keeps the chunks on the list.

Read the warning before you click **Rebuild**. The heading shows the number of chunks to rebuild. Below it, the warning shows the save name, the number of areas, and how far the farthest area is from the player. You lose player buildings, loot, bedrolls and land claims in the chunks that the game rebuilds. If you exported with **Do nothing** while the game had the world open, the game still has the older POIs. The warning counts those POIs too, so it can show a few more chunks than the game rebuilds. Click **Cancel** to stop the export and keep the save as it is.

If the rebuild includes more than half of the chunks of the map, a caution starts with "This rebuilds most of the map". If the save is not the playtest save (`<world> Playtest`), a caution at the top tells you this. The bases and loot of that save in the rebuilt chunks are lost. In these two cases, **Cancel** is the default button, so Enter does not start the rebuild. In other cases, **Rebuild** is the default button.

The game saves, goes to the main menu, and opens the same save after the export. The player goes back to the same map position, at the new ground height. The game makes the rebuilt chunks near the player at once. It makes the other rebuilt chunks when the player goes to them. Press **Shift-Esc** in the editor to stop waiting. The game can still finish the rebuild.

Each step of the rebuild has a time limit of 5 minutes: the backup of the save, the load of the save, and the chunk reset. The editor waits up to 16 minutes for all the steps.

Move vehicles and collect dropped backpacks before you rebuild. The game can remove them in the rebuilt chunks. The game makes the trees and rocks in the rebuilt chunks again from the exported world files, the way it does for a new save. Thus they stand on the new ground. Trees that you cut down in the rebuilt chunks come back. Trees and rocks in other chunks stay as they are. The warning tells you this too. On a large map, the game can stop for some seconds while it makes the trees and rocks again. If the game cannot make them again, the rebuilt chunks keep the old trees and rocks at their old positions and heights. The game log gives the cause, after `[Gnostic Game Link]`. The rebuilt chunks get the sleeping enemies and triggers of the new POIs. A POI in the rebuilt chunks starts fresh, also when it did not move: its sleeping enemies come back, and its triggers work again.

##### The save backup

Game Link makes a backup of the save before the rebuild. It makes the backup at the main menu, before the game opens the save again. Click **Show details** to see the full backup folder. Game Link stores backups in `GnosticGameLink\Backups\<world>` inside the user data folder shown on the **World** tab. By default, this is `%APPDATA%\7DaysToDie\GnosticGameLink\Backups\<world>`. With Undead Legacy, use the same backup folder. Each backup is a folder with the save name and the date and time, for example `My Save 2026-11-29 142530`. Game Link always keeps the backup it just made, even if its date and time are earlier than those of other backups. In total, it keeps 3 backups of the same save by default. The other backups that it keeps have the latest dates and times. To change the number, use **Save backups to keep** in **Edit > Settings... > Game Link**. A number other than 3 needs Game Link 1.6.0 or later. Game Link deletes older backups only after the new backup is complete. After the rebuild, the status bar shows the full path of the backup. The game does not show the backups on its **Continue** page.

If Game Link cannot make the backup, it does not rebuild. For example, the disk can be full. The editor tells you that the backup failed and that nothing was rebuilt. The game stays at the main menu, and the save does not change. Continue the save from the main menu. The game log shows the cause.

To restore a backup:

1. Close the game, or go to the main menu.
2. Open the user data folder shown on the **World** tab. In it, find `Saves\<world>\<save>`. With Undead Legacy, find `UndeadLegacy\Saves\<world>\<save>`. Rename the save folder, for example to `<save> old`.
3. Copy the backup folder into the same `<world>` folder. Use the copy as the complete save folder.
4. Rename the copy to the save name, `<save>`.
5. Continue the save in the game. When the save is correct, you can delete the `<save> old` folder.

### Back up worlds and saves

**File > Back Up World...** copies worlds from the `GeneratedWorlds` folder into zip files. You do not have to open a world. Each world gets one zip. The name of the zip has the world name and the date and time, for example `My World 2026-11-29 142530.zip`. The zip holds all files of the world. It can also hold all saves of the world. A zip with a world and its saves also holds the list of changed chunks that the editor keeps for **Rebuild changed chunks in the open save**. If the list is too long for the zip, the editor does not include it.

The backup copies the files on the disk. It does not include changes in the editor that you did not export.

Back Up World and Restore can show biome colours while the editor makes shaded map thumbnails.

To make a backup:

1. To include saves, close the game.
2. Click **Backup**, or click **File > Back Up World...**. The **Backup** button shows only when a world is open.
3. In **Worlds in GeneratedWorlds**, select one or more worlds. The list shows the world size, the number and size of its saves, and when it was last modified. Dates and times use the region settings of Windows.
4. To include the saves, select **Include game saves**. You cannot select it while the game runs.
5. Check the **Backup folder** and the size before compression. Click **Back up**.
6. When the backup is complete, click **Open folder** to see the ZIP files.

The editor makes sure that the disk has enough free space before it starts. Click **Cancel** to stop the backup. A cancelled or failed backup does not leave an incomplete zip. If you select more than one world, the zip files that are already complete stay. The window tells you which worlds have a complete backup.

The editor never deletes these backups, and it does not replace an existing file. Delete old backups yourself.

The default backup folder is `Gnostic World Backups` in your Documents folder. To change it, click **Change...** in the window. You can also open **Edit > Settings...**, select **Game**, and click **Change...** under **World backup folder**. The backup folder cannot be in the `GeneratedWorlds` or `Saves` folder.

To restore a backup:

1. Close the game.
2. Click **Backup**, or click **File > Back Up World...**. Then click **Restore...**.
3. Select a backup. Click **Browse...** to select a backup zip from a different folder.
4. To replace all current saves of the world with the saves from the backup, select **Also restore the saves**. If the backup has only saves, Restore selects this option for you.
5. Click **Restore**. Read which files the backup replaces, then confirm with **Restore**.
6. If the world was open in the editor, open it again to see the restored version.

Keep the game closed until the restore is complete. Before it replaces any files, the editor puts the current files in a new zip in the backup folder. The name contains **before restore**. To undo the replacement, select that zip in **Restore...** and restore the world or saves that it contains. If your `Saves` or `GeneratedWorlds` folder is a link to a different drive, Restore cannot replace the files in it.

A restore also updates the list of changed chunks for the world, so that a later rebuild includes the chunks that do not match the restored files. After a restore of only the saves, or of a backup from version 2.9.0 or earlier with its saves, the next rebuild covers the whole map. The same applies to a backup that has no list. See [Rebuild changed chunks in the open save](#rebuild-changed-chunks-in-the-open-save). If the editor cannot save the list, the restore is still complete, and the window tells you that a later rebuild can miss chunks. A cancelled restore does not change the list.

### Export a picture of the map

Click **File > Export Map Image**. The editor saves the whole map as a PNG, north at the top, with no windows or tools on it. Under **Image size**, select the size (1024, 2048, 4096, or 1 pixel for each metre). Under **Layers**, select the layers, POIs and world grid to show. Click **Save PNG** and select where to save the file.

If the export fails or you cancel it, the editor keeps the existing PNG file.

### Package maps as a mod

Use **Package** to share your maps with other players. The editor puts one or more exported maps into a mod zip. The zip includes only the prefabs and parts that the maps use from `LocalPrefabs`. Put your own prefabs in `LocalPrefabs` to include them. A player unzips the package into the game's `Mods` folder.

1. Set the game folder first (**Edit > Game Folder**). The editor uses it to find the game's prefabs and installed mods.
2. Click **Package**, or click **World > Package Maps**. You do not have to open a world.
3. Select the maps in **Maps in GeneratedWorlds**. Use the thumbnail, size and modification date to identify a map. To select all maps, click the check box in the header. The counter shows how many maps you selected.
4. Read the **Prefabs** list. The editor shows which prefabs it will include. The editor always leaves out the game's prefabs and prefabs from mod folders. The editor lists the excluded prefabs by mod. Players must install those mods. The list also shows prefabs from unknown sources and prefabs that the editor cannot find.
5. Type a **Display name**. The editor uses it to make the **Name** for the mod folder. You can change the **Name**.
6. Check the **Version**. You can also fill in **Description**, **Author** and **Website**.
7. To include a **Config folder**, click **Browse...**. Select the folder.
8. Click **Save as...**. If the editor shows a prefab warning, review the list before you continue. Select where to save the zip.

The editor remembers the author and the website.

Package can show biome colours while the editor makes shaded map thumbnails.

Share other authors' prefabs only if they give you permission. The editor cannot tell if someone copied a mod prefab into `LocalPrefabs`.

The game keeps the chunks that it already generated in a saved game. To see all of your changes, start a new game.

## 10. Keyboard shortcuts

Press **F1** in the editor to see this list. In the **Keyboard Shortcuts** window, type an action or a key in the search box, for example `save` or `ctrl+s`. To see one group only, click its category, for example **Brushes**.

| Key | Action |
|---|---|
| V, M, R, L, F, S, N, P, T, X | Select, Multi-select, Raise, Lower, Flatten, Smooth, Roughen, Erode, Stamp, Mountain range |
| K | Ruler |
| J | Camera path |
| B, D, W | Paint biome, Paint radiation, Water fill |
| O, U, I, A, G, H | Road, Bridge, Prefabs, Trader, Town, Spawn points |
| [ and ] | Smaller or larger brush or road eraser, including **Brush** and **Erase** in Land mode |
| Q and E | Turn the square brush, stamp, prefab or spawn |
| Ctrl+click | Take the height (Flatten) or water level (Water fill) from the map |
| Shift+drag | Remove roads or radiation |
| Alt+click | Put a road point, POI, trader or street tile without snapping |
| Alt+drag | Draw a town off the shared street-tile grid |
| Enter, Backspace | Finish, or remove the last point (roads, towns) |
| Del (Camera path) | Remove the selected point |
| Enter, Backspace (Ruler) | Finish the path, or remove its last point |
| Esc | Cancel what the tool is doing or clear the ruler. Press it again to go back to **Select**. In **Select**, clear the selection. |
| Del, PgUp, PgDn | Remove the selected prefab, or move it one block higher or lower |
| Wheel, + and -, Home | Zoom, see the whole map |
| Ctrl+M | Show or hide the **Messages** panel |
| Ctrl+, | Open **Edit > Settings...** |
| Right drag | Move the map with any tool |
| Right-click | Open the map menu (**Copy teleport command**) |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+C, Ctrl+V | Copy or paste items in Select and Multi-select |
| Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S, Ctrl+E | New, open, save, save project as, export |
| Ctrl+F | Search the prefabs. If the **Placed** tab is open, search the prefabs in your world |
| Ctrl+Alt+Left | Teleport to the previous stop when **Enable in-game shortcuts** is on in the **Issues** tab |
| Ctrl+Alt+Right | Teleport to the next stop when **Enable in-game shortcuts** is on in the **Issues** tab |
| Shift+Esc | Stop a group of pictures. Stop the wait for the game to save, the automatic teleport or the rebuild wait |
| F7, F1 | Validate, show shortcuts |

## 11. Words in this manual

| Word | Meaning |
|---|---|
| **Biome** | An area of one type: forest, burnt forest, desert, snow or wasteland. |
| **Deck** | The road surface of a bridge. |
| **Footing** | Ground that the editor raises under the pillars of a bridge. |
| **Land shape** | The outline of the land. Choose land to the edges, one island, several islands, a peninsula or your own drawing. |
| **POI** | A point of interest: a building or other place that a player can visit. |
| **Prefab** | An object from the game that you can put on the map: a POI, a street tile or a part. |
| **Project** | A `.7dmap` file. It keeps the world and all of your settings. |
| **Ramp** | The road from the end of a bridge deck down to the ground. |
| **Seed** | A number that controls the random choices. The same seed gives the same result. |
| **Stage** | One step in the Generate panel. |
| **Stamp** | A height map from the game that the editor puts on the ground. |
| **Street tile** | A 150 m square of town streets. A town consists of street tiles. |
| **Tier** | How difficult a POI is, from 0 (easy) to 5 (difficult). |
| **World folder** | The folder of files that the game loads. |

## 12. Report a bug

Open an [issue](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues) on GitHub. Tell us:

- The world size.
- The stage or tool that you used.
- What happened, and what you expected.

A screenshot helps. To add the messages, click **Copy** in the **Messages** panel (Ctrl+M) and paste them into the issue. If the editor crashed, attach `crash.log` from `%APPDATA%\7D2DMapEditor`.

*This is a fan-made tool. It is not made by or affiliated with The Fun Pimps.*
