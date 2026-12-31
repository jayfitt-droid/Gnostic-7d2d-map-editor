# The Generate panel

The **Generate** tab makes a world in six stages, the way the game's world generator does.

## Make the whole world in one run

1. Check the game folder under **Edit > Game Folder**.
2. Set the options of the stages you want.
3. Click **Generate all** at the top of the panel.
4. If the editor asks to replace the terrain, click **Generate terrain**.

The status bar shows the current stage. Click **Cancel** to stop the run. Finished steps stay. Press **Ctrl+Z** to undo one step.

When some stages are done, the button says **Generate remaining**. Clicking it runs the stages that still need to run, including stages that an earlier stage made out of date.

### Good to know: Make the whole world in one run

- **Stage 1 and Stage 2:** [Stage 1: Terrain](stage-1-terrain.md) uses the whole map. [Stage 2: Town sites](stage-2-town-sites.md) plans and builds in two undo steps, and builds an existing town plan as it is.
- **Existing road plan:** An existing road plan from [Stage 4: Highways](stage-4-highways.md) is built with your changes, unless an earlier stage must run and clears it.
- **Stages that placed nothing:** A stage that ran and placed nothing counts as done.
- **Skipped stages:** The run skips town sites if all counts of towns and POI groups (sets of ready-made buildings placed as one piece) are zero. It skips water and landforms if all counts are zero. It skips wilderness POIs (points of interest: buildings or places in the game) if **Multiplier** is 0%.

## The six stages

Run the stages in order from 1 to 6, because a later stage uses the result of earlier ones. If a stage cannot run, a message says why.

| Stage | What it makes | What it needs | When you can skip it |
| --- | --- | --- | --- |
| [Stage 1: Terrain](stage-1-terrain.md) | Plains, hills and mountains. | A biome map (the environment types across the world). | Keep the existing ground or shape it yourself. |
| [Stage 2: Town sites](stage-2-town-sites.md) | Towns and cities with traders. | Nothing. | No towns, or draw them with the [**Town**](tools-roads-bridges-towns.md) tool. |
| [Stage 3: Water & landforms](stage-3-water-and-landforms.md) | Lakes, rivers, canyons and craters. | Nothing. | None of these, or use **Water fill**. |
| [Stage 4: Highways](stage-4-highways.md) | Asphalt highways between towns. | Towns in the world (Stage 2, the **Town** tool or an opened world). | No highways, or draw roads yourself. |
| [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) | POIs outside towns, with gravel roads. | Nothing. Its gravel roads join any road. | None, or place POIs yourself. |
| [Stage 6: Spawn points](stage-6-spawn-points.md) | Where players start. | Traders in the world (Stage 2, the **Trader** tool or an opened world) for spawns along gravel roads. | Place spawn points yourself. |

## The parts of the panel

<img src="../images/manual/generate-panel.png" alt="The Generate panel with six stage buttons at the top and the settings of the Terrain stage below" width="400">

**A:** The six stages, each with its status mark. **B:** The stage's **Seed**, with **Help** beside it and the status line below. **C:** The stage's buttons.

Click a stage at the top to open it. With the keyboard, press **Tab** to move to the stage selector, then use the arrow keys. When you make or open a world, the panel opens on [Stage 1: Terrain](stage-1-terrain.md).

Point at a stage to read its status. Each stage shows one of three marks:

- Green check: **Done**
- Amber exclamation mark: **Needs attention**
- Outlined circle: **Nothing placed**

Above the stage selector, **World settings** and [**Keep areas**](#keep-areas) open when you click them.

Below the stage selector, you see the stage's **Seed** and **Help**. In **Help**, **Read more in the manual** opens the page for that stage.

Next is a status line showing what the stage did last. Point at it to read the full text.

Below the status line are the stage's settings. Closed groups show a summary. The stage buttons stay at the bottom.

Settings and buttons are unavailable while the editor is busy running a stage, saving or working on a heightmap. You can still choose a stage and read its help.

### Good to know: The parts of the panel

- **When a stage changes others:** A stage can change other stages. For example, new terrain takes down towns. The full text of every stage that changed goes to the **Messages** panel. Undo and redo do not repeat it.
- **Stage 4 mark with no towns:** If [Stage 4: Highways](stage-4-highways.md) placed nothing because there are no towns, running an earlier stage that builds no town does not change its mark.

## Buttons that most stages have

| Button | What it does |
| --- | --- |
| **Generate terrain**, **Generate features**, **Generate POIs**, **Generate spawns** | Removes the last result of the stage and makes a new one as one undo step. Items you placed by hand with a stage's map tool stay. ([Stage 2: Town sites](stage-2-town-sites.md) and [Stage 4: Highways](stage-4-highways.md) plan first, then build.) |
| **Re-roll** | Does the same as the generate button with a new seed. |
| Remove command under **More actions** (**...**) | Removes the stage's result and puts back the ground as one undo step. What is in a [Keep area](#keep-areas) stays. In [Stage 3: Water & landforms](stage-3-water-and-landforms.md), it also removes features placed by hand, but a feature under a tunnel entrance [stays](stage-3-water-and-landforms.md#good-to-know). |
| **Reset to game values** | Sets the stage to the game's values for this world size. Keeps the seed. |
| **Cancel** | Stops a running stage. A progress bar shows while it runs. |

## Keep areas

A Keep area protects part of the map from **Generate** stages. Use one when you like a town or a valley and want new terrain, towns or roads around it. **Plan roads** and **Highways** can make a way through the area for a town that has no road out.

<img src="../images/manual/keep-areas.png" alt="Two numbered Keep areas with stripes on the map, and the Keep areas list in the Generate panel with the second area selected" width="1000">

### Draw a Keep area

1. Open **Keep areas** near the top of the **Generate** panel (it is closed at first).
2. Click **Rectangle** or **Outline**.
3. For a rectangle, drag on the map from one corner to the opposite corner. For an outline, hold the mouse button and trace around the land.
4. Release the mouse button. The area appears on the map with stripes and a number, and in the list in the panel.
5. Click the button that is on to go back to **Select**.

The edge follows small squares, so an outline has small steps. The edge you see is the edge of the protected area.

### Change or delete a Keep area

Click an area in the list. The map moves to it and selects it. You can also click it on the map while **Rectangle** or **Outline** is on.

| Action | How |
| --- | --- |
| Move an area | Drag it on the map. |
| Resize a rectangle | Select it, then drag one of its eight handles. |
| Change the shape of an outline | Delete it and trace it again. |
| Delete an area | Select it and press **Del**, or click the delete button in its row. |
| Stop a drag, clear the selection or leave the tool | Press **Esc**. |

In the list, use the **Up** and **Down** arrow keys to select an area, **Enter** to go to it and **Del** to delete it.

You can't start a new area inside another one, because the drag moves that area. Start outside it and drag over it. When areas overlap, a click selects the smallest one.

### Good to know: Keep areas

- **Things partly inside:** A town, POI group, bridge, lake or river that is partly inside an area stays whole. A road is cut at the edge, and new roads join it there.
- **Numbers:** What stays counts towards the numbers of its stage. For example, if you ask for 10 towns and 2 stay, the stage adds 8.
- **Around an area:** New roads can cross the part of a kept river that is outside the area. They can also cross the ground beside a kept town.
- **Towns with no road out:** **Plan roads** and **Highways** look for a way through the area from each blocked street. New roads go around buildings, towns, water, landforms, spawn points and existing roads. If every way out is blocked, one new road can cross a gravel road to a wilderness POI. The ground changes only in narrow strips along the new roads. If a town still gets no road, **Messages** says whether something in the area or outside it is in the way.
- **Roads that are missing:** Now and then, a town or POI loses its road at the edge of an area. The status line of the stage and the **Messages** panel say so. Draw the missing piece with the [**Road**](tools-roads-bridges-towns.md) tool. New terrain removes that piece again.
- **Older road plans:** If a road plan is older than an area, the build leaves out the roads and bridges that the area is in the way of. Make a new road plan to join the towns again. If you added or changed one of them yourself, the build stops and tells you what to do.
- **What stayed:** After a run, the status line of the stage says how many towns, roads and other things stayed.
- **Tools:** The map tools still work inside an area. **Erode Whole Map** and **Repaint biomes** leave the areas alone.
- **Import Heightmap:** An import replaces the ground inside the areas too. The editor warns you first.
- **Saving and undo:** The areas are saved in the project, but not in a preset. **Ctrl+Z** undoes each change to an area.

## Seeds

A seed controls random choices. The same seeds and settings always make the same world.

- **All stages at once:** Open **World settings** at the top of the panel (it is closed at first). Changing **World seed** or clicking **Re-roll** there sets the seed of every stage.
- **One stage at a time:** A stage's own **Seed** and **Re-roll** change only that stage.
- **Cancelling and undoing:** If you cancel a run, the old seed stays. Undo restores the previous seed, even when the run placed nothing.

## Presets

A preset is a saved set of **Generate** settings under **World settings > World preset**.

### Use a preset

1. Open **World settings** at the top of the panel.
2. Select a preset in **World preset**.
3. Click **Use**. Your seeds and map edges stay.

For a new world, **World preset** shows the preset you made it with. A world that has no saved **Generate** settings yet shows **Game defaults**. When you open a project with saved settings, the box shows **Choose a preset**, because the project does not store which preset you used. **Use** is off until you select a preset.

### Save, replace or delete a preset

Click **World preset actions** (**...**) to manage saved presets:

- **Save as new preset...:** Type a name, then click **Save** or press **Enter**. Click **Cancel** or press **Esc** to close.
- **Replace saved preset:** Replaces the selected saved preset with the current settings.
- **Delete preset:** Deletes the selected saved preset. The box then shows **Choose a preset**.

### Built-in presets

Built-in presets start from the game's settings for your world size. A street tile is a square piece of a town's street layout. A causeway is a low bank of ground carrying a road over water.

| Preset | What it sets |
| --- | --- |
| **Game defaults** | The game's own settings. |
| **Big cities** | Half the towns, each with up to 2.5 times the street tiles. |
| **Many cities** | 2.5 times the towns, with the game's street tile limits. |
| **Many small towns** | 150% of the towns and roadside stops. The largest size is 60% of the game's limit, never below the minimum. |
| **Road trip** | Twice the roadside stops, highways with more bends, two highways allowed between the same towns, and shortcut bridges. |
| **Frontier** | Half the towns, 150% of the roadside stops, more and harder wilderness POIs, and gravel roads up to 1.5 km. |
| **Easy start** | Easier wilderness POIs, a trader in each town, and at least 20 spawns in all biomes, near roads and within 1.2 km of a trader. |
| **Hardcore** | 70% of the towns, more and harder wilderness POIs, and twice the craters. |
| **Rugged** | Plains 1, hills 3 and mountains 6. Adds lakes on mountains and three times the canyons. |
| **Flatlands** | Plains 7, hills 3 and no mountains. Half the canyons. |
| **Waterways** | Long rivers of up to 12 stamps, twice the lakes and rivers, and causeways up to 100 m. |

### Good to know: Presets

- **Protected built-in presets:** Built-in presets cannot be replaced or deleted. A new preset needs a different name from any built-in preset, and upper-case and lower-case letters count as the same.
- **Matching names:** A saved preset with the name of a built-in preset gets ` (saved)` added to its name.

## Use stages and tools together

Stages and map tools change the same world, in any mix.

For example, you can:

- Generate terrain, then use **Raise** and **Smooth** on one area.
- Draw a city with [**Town**](tools-roads-bridges-towns.md), then run [Stage 4: Highways](stage-4-highways.md) to connect it.
- Place a trader, then run [Stage 6: Spawn points](stage-6-spawn-points.md) so spawns use it.
- Draw a road, then run [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) so its gravel roads join your road.
- Open a world from the game and run only Stage 6 for new spawns.

You can run a stage again later without losing other stages or your own work. [Stage 1: Terrain](stage-1-terrain.md) is different: new terrain removes what stands on it, except in a [Keep area](#keep-areas).
