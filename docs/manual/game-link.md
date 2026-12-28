# Game Link

Gnostic Game Link is a small mod that connects the editor and the game on the same PC. With it you can teleport to a place on the map, take pictures, see the player on the map, set pins, open a playtest save and rebuild changed chunks (see [Playtest and rebuild](playtest-and-rebuild.md)). A chunk is a square of 16 by 16 m.

You do not need Game Link to play your worlds.

## Copy a teleport command

You can copy a game teleport command from the map without installing Game Link.

1. Right-click the place on the map. Do not move the mouse while you click.
2. Click **Copy teleport command**, then choose the direction to look in. The menu shows each command.
3. In the game, press **F1**, paste the command, and press **Enter**. You appear on the ground at that spot.

The coordinates in the command match the numbers shown in the status bar.

## Install Game Link

Game Link works with game versions 3.4 and 2.6, including Undead Legacy on 2.6.

1. Close the game.
2. Download the matching zip file from the [release page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest). Use `GnosticGameLink-1.6.0.zip` for game 3.4, or `GnosticGameLink-1.6.0-game2.zip` for game 2.6. You can also click **Get Game Link** in **Edit > Settings... > Game Link** to open the release page.
3. Open the user data folder shown on the **World** tab.
4. Create a `Mods` folder there if none exists.
5. Extract `GnosticGameLink` into `Mods`. Inside `Mods\GnosticGameLink`, you must see `ModInfo.xml` and `GnosticGameLink.dll`.
6. Start the game with Easy Anti-Cheat (EAC) turned off.
7. Play single-player, or host the game on this PC.

### Good to know: installing Game Link

- **Using both game 3.4 and 2.6:** Both game versions use `%APPDATA%\7DaysToDie` by default, and one user data folder can hold only one Game Link build. If you play both versions, use a separate user data folder for 2.6, for example with a Mod Launcher install, and place the 2.6 build in its `Mods` folder.

**Required versions:** Install Game Link 1.6.0 to get every feature. Earlier versions support fewer features:

| Game Link version | Required for |
| --- | --- |
| 1.2.0 or later | Connecting to the editor. |
| 1.4.0 or later | Camera flights. |
| 1.5.0 or later | **Check in game**. |
| 1.6.0 or later | Changing the number of rebuild backups, and player protection during camera flights. |

## The plug icon

When Game Link is installed, a plug icon appears in the status bar. Point at the icon to read the connection status.

<img src="../images/manual/game-link-plug.png" alt="The end of the status bar with the green plug icon, below the Game Link section of the Issues tab" width="437">

**A:** The plug icon. It is green here, and its tooltip says "Game Link connected: the game has this world loaded."

| Plug colour | What it means |
| --- | --- |
| Grey | The game does not reply. |
| Green | You host the game and it has this world open, including while the player is dead. |
| Yellow | The game is at the main menu, is loading, or has another world open. It is also yellow when you joined another player's game, or when your project (`.7dmap`) has no export folder. |
| Red | The game replies, but the mod is too old or rejects the session. |

### Good to know: the plug icon

- **Wrong game version:** If the installed Game Link build is for another game version, the tooltip names the zip file to install.
- **Token errors:** The game makes a new token, a password for the connection, each time it starts. After a token error, restart the game. If the error stays, install the Game Link version that matches the editor.

## Teleport and add a waypoint

You can move the player straight to a spot on the map, or place a temporary waypoint on a POI. A POI (point of interest) is a building or place in the game.

1. Open the same world in the editor and in the game. Export the world first if it has no world folder.
2. Right-click on the map and choose an action:
   - Click **Teleport Here** on any place to move the player there.
   - Click **Add Waypoint** on a POI to add a temporary waypoint on the game's map and compass. The game does not save this waypoint.

### Good to know: teleport and waypoints

- **When menu options appear:** **Teleport Here**, **Add Waypoint** and the picture options appear only while the game replies. They stay grey until the player is alive in the world. **Copy teleport command** always appears.
- **World mismatch:** If the world open in the game is not the world folder you opened or last exported to, the editor asks before going on. Check the world names before you confirm.
- **Unsaved map changes:** After a teleport, the status bar tells you if the editor has changes made since the last export. Export again to see the latest ground. Remember that a saved game keeps chunks it has already made.
- **POI names for waypoints:** **Add Waypoint** appears only for POI names of up to 64 characters using letters A to Z, digits, underscores and hyphens.

## Take pictures

Game Link can move the player near a POI or place and take a close picture from above, without the HUD (the bars and icons on the screen).

1. Save a project first with **File > Save Project As...**, and keep the suggested name. If you use another name, Game Link no longer matches the world in the game.
2. Right-click a POI or place on the map and click **Take Picture**.

Pictures are saved as PNG files in a folder beside your project. For `My World.7dmap`, the folder is `My World pictures`. The status bar shows where the picture was saved.

To take several pictures at once, use **Multi-select**, right-click, and click **Take pictures of selection**. You can also validate your world and click **Take pictures...** on the **Issues** tab.

Press **Shift+Esc** in the editor to stop a group of pictures. Pressing **Esc** alone does not stop it. The current picture finishes first, and the status bar reports how many pictures were saved and how many failed.

### Good to know: taking pictures

- **Camera angle and timeouts:** The camera faces the front of a POI if there is room. The game waits until the area is drawn, and reports an error after 20 seconds.
- **Retries and failed issues:** In a group, a picture that times out is tried once more. An issue that has no place on the map counts as failed.
- **Game's temporary copy:** After saving a picture, the editor deletes the game's own copy. If it cannot delete it, the picture remains in both folders.
- **Opening a world folder directly:** After you open a world folder or export a world, **Save** writes the world folder and does not create a project.

## Fly the camera along a path

The **Camera path** tool draws a route on the map, and the game camera flies along it. You can use it to look at your world from the air, or to record a video with your own recording program.

<img src="../images/manual/camera-path.png" alt="A camera path across the map with the Camera path panel on the left and the map card" width="1000">

**A:** The **Path** list, with **Height above ground** and **Speed** below it. **B:** **Play in game**, grey here because no game is connected. **C:** The length and time of the flight. **D:** Another path. **E:** The selected path.

1. Export the world and open a save of it in the game. Wait until the plug icon is green.
2. Select **Camera path** (or press **J**) in the editor.
3. Click on the map to add at least two points. The editor draws a smooth line through them.
4. Set **Height above ground** and **Speed** in the tool panel. The map card shows the length of the flight and how long it takes.
5. Click **Play in game**. The editor brings the game to the front if it can. The game loads the area at the start of the path, hides the HUD and flies the camera along the line.

To stop a flight early, press **Esc** in the game. The game menu opens too. Press **Esc** again to close it.

To change the selected path:

- **Move a point:** Drag the point on the map.
- **Remove a point:** Right-click the point, or click it to select it and press **Del**.
- **Add a point:** Click an empty place on the map. The new point always goes at the end of the path.
- **Clear the path:** Click **Clear path** to remove all points from the selected path. Other paths stay.

Each path has its own settings in the tool panel.

| Setting | What it does | Default |
| --- | --- | --- |
| **Height above ground** | How high the camera flies above the ground, from 5 to 300 m. | 40 m |
| **Speed** | How fast the camera moves along the path, from 2 to 60 m/s (metres per second). | 15 m/s |

### Use several paths

A project can have more than one camera path, for example one for each shot. Select a path from the **Path** list in the tool panel. The map then moves and zooms to show the whole path. **Play in game** flies the selected path.

- **New:** Adds an empty path and selects it.
- **Rename:** Changes the name of the selected path. A name can be up to 40 characters long, and two paths cannot have the same name.
- **Delete:** Removes the selected path. The editor asks first if the path has points. You cannot delete the only path.

On the map, other paths appear as thin grey lines. A path with one point appears as a grey dot. Click a grey line or dot to select that path.

Save the project to keep your paths. A world folder does not keep them.

### Good to know: camera paths

- **Undo:** Undo does not change camera paths. You cannot undo **Clear path** or **Delete**.
- **When Play in game is grey:** Point at **Play in game** to read the reason.
- **During a flight:** The player stays where they are, but can still move, turn and attack. Do not touch the mouse or the keys while the camera flies. Enemies can also attack.
- **Protecting the player:** **Protect the player during camera flights** in **Edit > Settings... > Game Link** stops enemies from hurting the player. This needs Game Link 1.6.0 or later. With an older version, the status bar says that the player is not protected.
- **Paused game:** The game cannot fly the camera while it is paused. Close the game menu before you click **Play in game** again. If the game pauses during a flight, the flight stops.
- **Loading timeout:** If the start of the path does not show within 20 seconds, the game does not fly the path.
- **Ground changes:** The camera height follows the ground in the editor, not the ground in the exported world. Export the world again after you change the ground.
- **Buildings:** The camera does not rise to clear buildings. Use a larger **Height above ground** over a city.
- **Path too long:** A path can be too long to fly. When this happens, the map card says **Path is too long.** Shorten the path.
- **Older projects:** A project from an earlier version of the editor had only one path. That path is now called **Path 1**.

## Show the player on the map

When the plug icon is green, player buttons appear at the bottom right of the map. They stay visible while **Show player** is on or while a trail exists.

<img src="../images/manual/player-and-trail.png" alt="A purple player arrow on a yellow trail across the map, with four player buttons at the bottom right" width="1000">

**A:** The trail. **B:** The player arrow. **C:** The player buttons. From top to bottom: **Show player**, **Follow player**, **Show trail** and **Clear trail**.

- **Show player:** Draws a purple arrow showing where you are and which way you look, updated about once a second. In a vehicle, it follows your view too.
- **Follow player:** Keeps the player arrow in view. Moving or zooming the map turns it off.
- **Show trail:** Draws a yellow line showing where you went. The trail is recorded while **Show player** is on.
- **Clear trail:** Removes the trail line.

### Good to know: showing the player

- **Lost connection:** When the connection is lost, the arrow fades and the status bar tells you. The arrow comes back when the matching world connects again.
- **When trails reset:** A new trail starts when the game opens another save or world, when you start a new playtest save, or when you open another world in the editor. Trails are not saved, so closing the editor loses them.

## Add playtest pins

Playtest pins let you mark places while you play so you can fix them later in the editor.

<img src="../images/manual/pins.png" alt="A pin on the map and the Pins list with three pins" width="1000">

**A:** A pin on the map with its note. **B:** **Teleport**. **C:** **Delete**.

1. In the game, press **F1** and type `pin Check the bridge` to leave a note, or type `pin` on its own.
2. In the editor, open the project for that world. The **Issues** tab lists **Pins** with each pin's note, coordinates and time, and markers appear on the map.
3. Work with your pins in the list:
   - Double-click a pin, or select it and press **Enter**, to find it on the map.
   - Click **Teleport** to go to that pin in the game. The player must be alive in the world.
   - Click **Delete** to remove a pin.
4. Save the project to keep your pins.

### Good to know: playtest pins

- **Adding pins before opening the editor:** You can add pins while the editor is closed. Game Link keeps them when the game closes, and holds them until you save the project.
- **Undo:** Undo does not change pins.

## Show your place in the editor

You can jump the editor's map straight to where you are standing in the game.

1. Open the project that you exported for this world.
2. In the game, press **F1** and type `editor`. Within a few seconds, the map centres on your position and selects the POI you stand in, except in [Land mode](land-mode.md).

### Good to know: showing your place

- **Editor behind the game:** If the editor is behind the game, its taskbar button flashes.
- **Queued requests:** Game Link keeps the newest request for each world until the editor gets it, even when the editor is closed.

## Game Link settings

Open **Edit > Settings... > Game Link** to change how Game Link works.

| Setting | What it does | Default |
| --- | --- | --- |
| **Teleport to the map view after export** | After a playtest export, moves the player to the centre of the map view. | On |
| **Show the player when the game connects** | Turns on **Show player** when the game has this world open. If you turn **Show player** off, it stays off until the game opens the world again. | Off |
| **Bring the editor to the front when I type "editor" in the game** | Brings the editor to the front when you type `editor` in the game. If this setting is off, or if Windows does not allow it, the taskbar button flashes. | Off |
| **Save backups to keep** | Number of backups kept before a rebuild and before a new playtest save, from 1 to 10. Lowering the number removes old backups only at the next backup. | 3 |
| **Protect the player during camera flights** | Stops enemies from hurting the player while the camera flies. Protection ends with the flight, also when the flight stops early or fails. If god mode was already on, it stays on. | Off |

### Good to know: Game Link settings

- **Older Game Link versions:** If you have a Game Link version older than 1.6.0, the settings dialog names the file to install. Until you update, a rebuild keeps 3 backups and camera flights do not protect the player. The backup before a new playtest save uses your chosen number with any version.
