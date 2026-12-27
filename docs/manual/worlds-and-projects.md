# Worlds and projects

A **world folder** is what the game loads. A **project** (`.7dmap`) is what you work in. It keeps the whole world and all Generate settings. Exporting writes the world folder, as described in [Validate and export](validate-and-export.md).

## Start screen

From the start screen, you can create a world, open an existing one or view help.

<img src="../images/manual/start-screen.png" alt="The cards on the start screen: Quick world, New world, Draw your own land, Open and Guided tours" width="800">

**A:** The **Quick world** card makes a world in one click. **B:** **New world...** lets you choose the settings.

The start screen has these options:

- **Quick world** card: Makes a world directly from the start screen. See [Get started](get-started.md).
- **New world...**: Opens the **New World** dialog.
- **Draw your own land...**: Asks only for the **Map size**. Click **Start drawing land** to open Land mode, where you draw the coast yourself. See [Draw land in Land mode](land-mode.md).
- **Open...**: Opens a project or world file.
- **Guided tours...**: Opens guided tours of the editor.
- **User manual**: Opens this manual.
- **Recent**: Lists worlds and projects you opened before.

When you use **Draw your own land...**, the world is named **My World**, and you can change the name when you save. It uses the **Game defaults** preset, so **Blend borders** is 0 m. The **Quick world** card uses the **Blend borders** value of the preset chosen on that card. Its **Preset** list goes back to **Game defaults** each time the start screen shows.

### The Recent list

Click any entry in **Recent** to open it. You can also open recent files from **File > Open Recent**.

Each entry shows the name, type and a small map picture, plus size and date when known. The map picture is made when you open or save the file. Until then, a plain icon shows.

Right-click an entry for more actions:

- **Pin to Recent**: Keeps the entry at the top of the list with a pin icon.
- **Unpin from Recent**: Releases a pinned entry.
- **Clear Unpinned Items**: Empties the list while keeping pinned entries. If no entry is pinned, this is **Clear Recent List**.

### Good to know: Start screen

- **Missing pinned file:** If a pinned file cannot be found and you remove it from the list, the pin is removed too.

## Make a new world

Use the **New World** dialog to choose the size, land shape, biomes and starting settings for a new world. Biomes are the game's land types, such as forest, burnt forest, desert, snow and wasteland.

<img src="../images/manual/new-world-dialog.png" alt="The New World dialog with its default settings and the Create &amp; Generate button at the bottom" width="460">

1. Click **New world...** on the start screen, or press **Ctrl+N**.
2. Adjust the settings you want.
3. Choose how to create the world:
   - Click **Create & Generate** (or press **Enter**) to make the world and run all generation stages. See [A complete generated world](workflow-complete-generated-world.md).
   - Click **Create blank** to make the world with your settings so you can run each stage or shape it yourself.
   - Click **Start drawing land** when **Land shape** is set to **Draw your own**. This button replaces the other two and opens [Draw land in Land mode](land-mode.md).

The **New World** dialog remembers your settings, except **Name**, **Preset** and **Seed**. It always opens with **Preset** on **Game defaults** and **Advanced** closed.

### Main settings

These are the first-time defaults in the **New World** dialog.

| Setting | What it does | Default |
| --- | --- | --- |
| **Name** | Sets the world name. It must work as a folder name. | My World |
| **Size (metres)** | Sets the world size from 2k to 16k. 16k is the largest size the game loads. | 6144 (6k) |
| **Preset** | Chooses ready-made generator settings. Your own saved Generate presets are in the list too. See [The Generate panel](generate.md). | **Game defaults** |
| **Seed** | Sets a number for random choices during generation. Click **Re-roll** for another number. | A new number each time |
| **Land shape** | Chooses the coast layout: **Land to the edges**, **One island** with ocean on all sides, **Several islands** with ocean between them, **Peninsula** joined to one map edge, or **Draw your own**. | **Land to the edges** |
| **Biomes** | Chooses **All biomes (generated layout)**, **One biome** where you select the **Biome**, or **By height**. With **By height**, the world starts as forest and [Stage 1: Terrain](stage-1-terrain.md) paints biome bands by height. | **All biomes (generated layout)** |
| **Layout** | Shown for **All biomes (generated layout)**. Chooses **Forest in the middle**, **Wasteland in the middle**, **Ring**, **Two rings**, **Line**, or **One biome per island** with **Several islands**. | **Forest in the middle** |
| **Blend borders** | Shown for **All biomes (generated layout)**. Mixes patches of neighbouring biomes, from 0 m for sharp borders to 256 m. Stage 1 uses the same value. | 0 m |

### Advanced settings

Click **Advanced** to open these settings.

| Setting | What it does | Default |
| --- | --- | --- |
| **Sea level (m)** | Sets the sea height, from 10 to 150. | 30 |
| **Ground height above sea level (m)** | Sets the starting ground height before stage 1. | 5 |
| **Keep ground where it is** | When selected, the ground keeps its height when you change the sea level. The box above becomes **Ground height (m)**, measured from zero. | Off |
| **Edges** | Shown for **Land to the edges**. Sets N, E, S and W to land, water or none. | Land on all four |
| **Land** | Shown for islands and peninsula. Sets the share of the map that is land, from 10 to 80%. | 45% |
| **Rough coast** | Shown for islands and peninsula. Sets coast roughness from 0 (smooth) to 100. | 50% |
| **Islands** | Shown for **Several islands**. Sets the number of islands from 2 to 12. Small islands can be dropped. | 6 |
| **Joined to** | Shown for **Peninsula**. Sets which map edge the peninsula joins. | South |
| **Biome shares** | Shown for a generated layout. Gives a slider for each biome, where 0 leaves that biome out. The bar shows the split, and **Game defaults** resets layout and shares. | The game's shares |

### Good to know: Make a new world

- **One biome per island:** The editor tries to match each biome's share of the land. Forest goes near the middle, followed outwards by burnt forest, desert, snow and wasteland so harder biomes sit farther out. With enough islands, every biome with a share above 0 gets at least one island.
- **Seeds:** The same seed always gives the same layout. The coast's seed comes from the world seed.
- **Biome shares:** A biome placed in the middle stays away from the map edges, so it can get a little less than its share. On an island world, shares are shares of the land.

## Open a world or project

You can open either a saved project or an existing world folder.

- Click **Open...** (or press **Ctrl+O**) to open a project (`.7dmap`), or to open the `dtm.raw` or `map_info.xml` file of a world.
- Click **File > Open World Folder...** to open a world folder directly.

### Good to know: Open a world or project

- **Different game folder or version:** A project remembers the game folder and version it was saved with. If that differs from your current game folder, the editor asks whether to **Switch folder** or **Don't switch**.
- **Unavailable folder or older projects:** If the saved folder is unavailable, the editor keeps the current folder and shows a warning in **Messages**. Older projects record this information the next time you save them with game data loaded.
- **Projects saved in newer versions:** An older version of the editor cannot always open a project saved by a newer version. If it cannot, it says that the project was saved by a newer version. Projects saved in version 2.10.0 need version 2.10.0 or later. A newer version of the editor opens projects from all earlier versions. If you want to keep using an older version, keep a copy of the project before you save it in the new version.
- **Missing world files:** If world files are missing in a project, the editor shows a warning.
- **Unreadable entries:** If the editor cannot read an entry in a world file, such as a POI (point of interest: a building or place in the game) or a spawn point (where players start), it leaves that entry out with a warning. The rest of the world still opens.
- **Wrong-size biome or radiation image:** If `biomes.png` or `radiation.png` does not fit the world size, the editor keeps the file unchanged and warns in the **World** tab. It does not show or paint that layer, and export writes the file back as it was.

## Save your work

Save your work as a project to keep all editor data, or save back to an opened world folder.

- Click **Save** (or press **Ctrl+S**) to write the current project file.
- Click **File > Save Project As...** (or press **Ctrl+Shift+S**) to make a new project file. Its name is used as the suggested name for its first export.

If you opened a world folder, **Save** normally writes back to that folder. If the world folder cannot keep some of your changes, the editor lists them and asks what to do:

| Choice | What happens |
| --- | --- |
| **Save Project As...** | Keeps everything in a project file. The world folder does not change, so use **File > Export World...** to update it (see [Validate and export](validate-and-export.md)). If you cancel the file dialog, the changes stay unsaved. |
| **Save World Only** | Writes to the world folder. The listed changes are lost when you close the world. |
| **Cancel** | Leaves everything unsaved. If you were closing the world, it stays open. |

### Good to know: Save your work

- **Where to save projects:** A project cannot be saved inside the game's world folders or in the editor's recovery folder. Choose another folder, such as Documents.
- **Remembered world folder:** A project remembers the world folder you opened or last exported to. [Game Link](game-link.md) uses this folder.
- **Unsaved state after export:** An export marks a saved project as unsaved only if it exports to another folder, changes or adds `main.ttw`, or adds a spawn point. If you export unsaved edits and then undo them, the project stays unsaved until you save.
- **Closing during a save or export:** If you close the editor while a save or export is running, it waits until that finishes and then asks about unsaved changes.
- **Oversized biome and radiation images:** Projects and recovery copies keep the original biome and radiation images, even if they are larger than the world.

## Recover unsaved work

Each open window saves its own recovery copy of unsaved work every 5 minutes. Saving, closing or switching worlds deletes that window's recovery copy.

When the editor starts, it offers the newest recovery copy from a window that is no longer open. This also happens when you start the editor from a project file or world folder.

| Choice | What happens |
| --- | --- |
| **Recover** | Opens the recovery copy and skips the file you started with. |
| **Not now** (or **Esc**) | Keeps the recovery copy so it is offered at the next start. |
| **Discard** | Deletes the recovery copy. |

### Good to know: Recover unsaved work

- **Other copies and old temporary files:** Other recovery copies can be offered at later starts. The recovery search also deletes temporary autosave files older than one hour from closed windows.

## Undo

Press **Ctrl+Z** to undo and **Ctrl+Y** to redo. Each stroke, placed item and stage run is one step.

### Good to know: Undo

- **Returning to the saved state:** If you undo or redo back to the point where you saved, the world has no unsaved changes and the editor does not ask about saving when you close. Undoing after **Re-roll** also brings back the old seed.
- **Failed edits:** If an edit fails, the world goes back to how it was and a message shows. A failed road or town keeps its points or plan, so you can try again.

## History

The **History** tab lists what you have done to the world so you can review changes or jump back to an earlier point. In Modern, click the clock icon to open it.

<img src="../images/manual/history-tab.png" alt="The History tab with a list of changes and their times" width="400">

**A:** The filter box. **B:** **Redo to here**. **C:** **Undo to here**. **D:** An entry with a map area. Click it to go there.

The newest entry is at the top. Type in the filter box to filter the list. Click an entry that has a map area to jump to that part of the map.

The list keeps edits, Generate runs, saves, exports and other events. Drawing in [Land mode](land-mode.md) adds no entries. Clicking **Build World** adds one entry with the number of boxes and strokes.

To move through the list, click **Undo to here** or **Redo to here** on an entry, or right-click the entry for the same choices:

- **Undo to here** undoes the edits after that entry.
- **Redo to here** redoes up to and including that entry.

The current state has no button. Each undo or redo adds a new entry to the list.

### Good to know: History

- **Undo limit and saved history:** **Undo to here** and **Redo to here** work only while the edit is still in the undo list. The editor can drop old undo steps to save memory, while the history entry stays.
- **Keeping history:** A project keeps the history, so after reopening you can read old entries and jump to their map areas. For a world opened from a folder, use **Save Project As...** to keep the history.
- **History size limit:** If history grows over 64 MB, the oldest entries are dropped when saving.

## World statistics

The **World** tab shows a summary of the world's land, biomes, placed features, roads and files. You can also open it with **View > World Info**.

<img src="../images/manual/world-tab.png" alt="The World tab with land and water, biomes, placed features and POIs by tier" width="400">

**A:** The **Land** and **Water** bar. **B:** The **Biomes** ring chart. **C:** **Placed features**. **Road length** and **Game folder** are further down.

- **Land** and **Water** bar: Shows the percent of the whole map that is land and water.
- **Height range**: Shows the lowest and highest ground.
- **Biomes**: A ring chart shows each biome's share of the land in map colours. Point at a biome to see its colour code in `biomes.xml`. The table shows land share and POI count, where each POI counts in the biome containing its centre.
- **Placed features**: Counts POIs, street tiles (the tiles that build town streets), towns (each group of touching street tiles counts as one), traders and spawn points.
- **POIs by tier**: Lists POI counts by tier. A known prefab (a ready-made building or object in the game) without a tier counts as 0. **Unknown** counts POIs that have no prefab data.
- **Road length (estimate)**: Divides the painted road area by 18 m for asphalt and 9 m for gravel. Gravel paint can include road shoulders, and other road widths change the estimate.
- **World files**: Shows prefab count, radiation and extra files.
- **Game folder**: Shows the game version, folder, loading status, user data path and a **Change...** button.

Statistics update after each edit, undo, redo and stage. After several quick edits, they update following a short pause.
