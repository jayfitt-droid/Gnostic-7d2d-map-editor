# Validate and export

Check your world for problems, export it to a world folder for the game, and inspect issues inside the game. A POI (point of interest) is a building or place in the game.

## Validate the world

1. Press **F7** or click **Validate**. The **Issues** tab shows the problems, grouped by check. Each group has a heading with the number of rows.
2. Click a row for the full text.
3. Double-click a row, or press **Enter**, to go to that spot on the map.
4. Click **Fix** if the row has one. The editor fixes the problem and validates again. Press **Ctrl+Z** to undo a fix.

<img src="../images/manual/issues-tab.png" alt="The Issues tab with four warnings in three groups, one of them open" width="400">

**A:** **Validate**, or press **F7**. **B:** A selected row with its full text. **C:** The **Fix** button of this issue, called **Level road**.

Issues have two levels:

- **Error:** The game cannot load the world, or loads it broken.
- **Warning:** The game loads the world, but something is probably not what you want.

The **Teleport** button in a row, **Step through**, **Take pictures...**, **Teleport list...** and **Check in game** are for checking your world inside the game. See [Check the world inside the game](#check-the-world-inside-the-game) below and [Game Link](game-link.md).

### What Fix can do

| Issue | Fix button | What it does |
| --- | --- | --- |
| Road height mismatch (a POI does not meet the road level) | **Level road** | Sets the road and the ground near the POI to the POI's height. The road then changes height gradually over 20 m. |
| Spawn point under water or outside the world | **Move spawn** | Moves the spawn point to the nearest dry ground in the world and outside prefabs. |
| Dry ground under distant water | **Raise ground** | Lifts the ground to just above the water surface seen from far away and slopes it to the land around. Roads, prefab footprints and wet ground keep their height. |

Other issues need your decision, so they have no **Fix** button.

### What it checks

- **Missing prefabs:** A prefab is not in the game folder, so the game skips it. There is a warning for each copy. Select it on the map to replace or delete it.
- **Missing pieces in a POI group:** For a missing piece of a placed POI group (a set of prefabs placed as one piece), the warning names the group. Select the group and use **Replace missing...** or **Remove missing pieces**.
- **Bridges:** Checks for steps at deck ends, roads to each end, steep approaches, ground under the deck, footings and room under the beams.
- **Dead ends:** A street tile exit has no road or tile in front, or faces a closed side, so the street stops there in the game. This check skips airport tiles, runways, taxiways and exits inside their own placed group.
- **Opening quest trader:** The game's first quest sends each new player to one forest trader. This check warns if there is none, or if a spawn point is 750 m or more from it.
- **Road steps:** There is more than one block of height between two neighbouring metres of road, so vehicles cannot drive over it. Use **Smooth** there.
- **Dry ground under distant water:** From about 30 m away, the game shows one flat water surface over each 16 m chunk with water, so lower dry ground in that chunk looks flooded. This check skips a narrow strip of shore, roads and prefab footprints.
- **Traders:** Shows a warning if there is none.
- **Other checks:** Also checks for overlapping prefabs, prefabs outside the map, flooded prefabs, world size (the game expects a multiple of 512) and a wrong `main.ttw`. The game shows no ground with a wrong `main.ttw`. Export the world to replace the file.

### Good to know: Validate the world

- **Opening and closing groups:** Click a heading, or press **Space**, to open or close a group. Groups with more than 100 rows are closed at first. Your choice stays until you close the world.
- **Skipped road level checks:** The road level check skips bridges and wrecks on bridge decks.
- **Skipped road step checks:** The road step check skips road under a prefab, because the game shows the prefab's ground. It also skips road near a prefab whose size is not in the library.
- **Without a game folder:** Without a game folder, road steps and distant water are not checked on a map with prefabs.

## Export the world

1. Press **Ctrl+E** or click **Export**.
2. If **Missing POIs** opens, choose what to do (see below).
3. Click **Use the game's GeneratedWorlds folder** to play the world. This uses the folder of the current game install.
4. Check **World name** and **Location**.
5. Under **Validation**, open **Show issues** to list errors and warnings. It opens by itself when there are errors. Double-click an issue to close the dialog and go to it.
6. Under **After export**, choose what happens next. The default is **Do nothing**, and your choice is remembered.
7. Click **Export**, or **Export anyway** when there are errors. The world appears in the game under **New Game**.

<img src="../images/manual/export-world-dialog.png" alt="The Export World dialog with the folder button, the World name box and the Export button" width="560">

**A:** The button for the game's folder. **B:** The **World name** box. **C:** The **Export** button. Your folder will be different.

For the other **After export** choices, see [Playtest and rebuild](playtest-and-rebuild.md):

- **Start a new playtest save in the game:** Everything in the test save is new.
- **Open the playtest save in the game:** Goes on with your last test save.
- **Rebuild changed chunks in the open save:** Updates a save that you play, only where the map changed. A chunk is a square of 16 by 16 m.

Export writes the game's files only. Things that only a project (`.7dmap`) can keep stay unsaved until you save the project.

### Missing POIs

The **Missing POIs** dialog compares every POI with the current game folder. It shows each name, count and suggested replacement, or **No similar POI** or **No similar trader**. Press **Ctrl+C** to copy the list.

Choose one of these buttons:

- **Replace with similar POIs:** Replaces missing POIs that have a match, then checks the world again.
- **Export anyway:** Continues the export without replacing them.
- **Cancel:** Stops the export.

A replacement has the same zoning and tier, and fits inside the old footprint. Only another trader can replace a trader, and a trader never replaces another POI.

POIs with no match stay in the world and are listed in **Messages**. One **Ctrl+Z** undoes all replacements.

### Good to know: Export the world

- **Suggested location:** The dialog suggests the last export folder or the world you opened. If that is in another known game's `GeneratedWorlds` folder, it suggests the current game's folder instead, unless both use the same folder. Your own locations and the suggested name stay when you change the game folder.
- **No spawn points:** If there are no spawn points, the editor adds one on the dry ground nearest the centre. **Undo** removes it after the export. If there is no dry ground, an error stops the export, so make dry ground first.
- **World ID:** The file `main.ttw` in the world folder holds the world ID. If the export folder already has a readable `main.ttw` with the same game version and format, the export keeps that ID, also when you export back to the original folder after a copy. Upper and lower case in the folder name count as the same.
- **Wrong `main.ttw`:** If the game shows no ground with the world's `main.ttw`, the export replaces the file. The world keeps its ID when you export to the folder that you opened or last exported to. In another folder, the export keeps the ID of the wrong or matching `main.ttw` there. If there is no ID to keep, the world gets a new one. **Messages** tells you what happened.
- **Exporting from game 3.x to a folder for game 2.x:** A `main.ttw` that is too new is replaced. The editor keeps the folder's ID if there is a matching file there, or gives the world a new ID. It copies a fitting `main.ttw` from `GeneratedWorlds`, or writes a new file.

## Check the world inside the game

### Without Game Link

You can save a list of teleport commands to check issues in the game.

1. Validate the world, then click **Teleport list...** on the **Issues** tab. The editor validates the world again.
2. Choose where to save the Markdown file.
3. In the game, press **F1**, paste a command and press **Enter**.

Each command puts you on the ground 15 m from the issue, looking at it. It picks the first side that is on the map, dry and outside a prefab.

Issues less than 5 m apart share one command. Issues without a place, such as no trader or no spawn points, are listed without a command.

### With Game Link

Game Link is a small mod that connects the editor to the running game. To install it, see [Game Link](game-link.md).

Click **Teleport** in an issue's row to go there in the game. This needs the game answering Game Link and the player alive in the world. Issues without a place have no **Teleport** button.

<img src="../images/manual/step-through.png" alt="The Issues tab while the game is connected, with a selected issue and the Game Link section at the bottom" width="437">

**A:** **Check in game**. **B:** **Teleport** for the selected issue. **C:** The **Step through** list. **D:** **Enable in-game shortcuts**.

**Step through:** Choose **Issues**, **Traders**, **Spawn points**, **Tier 5 POIs** or **Towns**, then click **Teleport** on a row. The editor selects the row when you arrive, and opens its group if it is closed.

Double-click a row, or press **Enter**, to find the stop on the map. Click **Validate** to go back to the issues.

**Enable in-game shortcuts:** Select **Enable in-game shortcuts** to use **Ctrl+Alt+Right** for the next stop and **Ctrl+Alt+Left** for the previous stop while the game or the editor is in front. With no row selected, the next stop is the first. The shortcuts go into closed groups too, and skip rows without a place or at the same stop.

Click another row to start there. Clear **Enable in-game shortcuts** when you finish. Closing or opening a world turns them off.

**Teleport list...** and **Take pictures...** need **Issues** selected in **Step through**.

**Check in game:** When the plug icon in the status bar is green, click **Check in game** to compare the game's POIs with `prefabs.xml` in the export folder. It lists missing and extra POIs and differences in position, rotation or height.

If all POIs match, the status bar says so. This check changes nothing in the world. It needs Game Link 1.5.0 or later.

Click a row for the full text and **Teleport**. **Teleport list...** then saves these rows. Click **Validate** to show the issues again.

### Good to know: Check the world inside the game

- **Fixed issues in the teleport list:** The teleport list also has issues you fixed with **Fix** while the world was open. They are marked **Fixed**, with what the editor did, so you can check the fix.
- **Moved spawns and undone fixes:** A moved spawn point has its new place in the list. An undone fix shows as an issue again. Closing the world forgets the fixes.
