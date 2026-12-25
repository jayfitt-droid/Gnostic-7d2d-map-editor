# A complete generated world

Create a full 7 Days to Die world with terrain, biomes, towns, roads, places to loot and spawn points (where players start). It appears under **New Game**, and needs no mod.

You need 7 Days to Die installed. The editor usually finds it through Steam.

<img src="../images/manual/start-screen.png" alt="The cards on the start screen: Quick world, New world, Draw your own land, Open and Guided tours" width="800">

**A:** The **Quick world** card makes a world in one click. **B:** **New world...** lets you choose the settings.

## Create and generate the world

1. Click **New world...** (or press **Ctrl+N**) to open the **New World** dialog.
2. Type a name in the **Name** box, or keep "My World". It must work as a folder name.
3. Choose **Size (metres)**, from 2k to 16k (such as "6144 (6k)"). The default is 6k, and bigger worlds take longer.
4. Leave **Preset**, **Land shape**, **Biomes** and **Layout** on their defaults. They work well for a first world.

<img src="../images/manual/new-world-dialog.png" alt="The New World dialog with its default settings and the Create &amp; Generate button at the bottom" width="460">

5. Click **Create & Generate**. Six stages run: terrain, town sites, water and landforms, highways, wilderness POIs and spawn points. A POI (point of interest) is a building or place.
6. Wait until all six stages finish. The **Generate** tab shows progress and **Cancel**, and the status bar shows the current stage. A green check means done. An outlined circle means a stage ran and placed nothing.

<img src="../images/manual/world-generated.png" alt="The editor with a finished world on the map and six green checks on the Generate tab" width="1000">

**A:** The six stages, each with a green check when it is done. **B:** The status bar. Click the picture to see it larger.

## Save, check and play

7. Press **Ctrl+S** to save a [project](worlds-and-projects.md) (`.7dmap`) with your world and settings for later. The game cannot open projects, so you must export the world.
8. Press **F7** (or click **Validate**) to list problems on the **Issues** tab. [Validate and export](validate-and-export.md) explains the checks.
9. Check the **Issues** tab if problems appear. Double-click an issue to see it. Some issues have a **Fix** button.
10. Press **Ctrl+E** (or click **Export**) to open the **Export World** dialog.
11. Click **Use the game's GeneratedWorlds folder** so the game finds your world.
12. Check the **World name** box.
13. Click **Export**.

<img src="../images/manual/export-world-dialog.png" alt="The Export World dialog with the folder button, the World name box and the Export button" width="560">

**A:** The button for the game's folder. **B:** The **World name** box. **C:** The **Export** button. Your folder will be different.

14. Start 7 Days to Die and click **New Game** to find your world.

## Want something different?

To change one stage, select it on the **Generate** tab and click **Re-roll** for a new seed. Then click **Generate remaining** to update any affected stages. Press **Ctrl+Z** to undo.

In the **New World** dialog, you can also pick other options:

- **Preset:** Ready-made generator settings. **Game defaults** uses the game's own settings. Others are **Big cities**, **Many small towns**, **Rugged** for more mountains, **Flatlands** for no mountains, and **Easy start** for easier places outside towns with a trader in each town.
- **Land shape:** **Land to the edges** is default. Others are **One island**, **Several islands**, **Peninsula**, and **Draw your own**. With **Draw your own**, you draw the land yourself (see [Islands with bridges](workflow-islands-with-bridges.md)), and the button says **Start drawing land**.
- **Layout:** Under **All biomes (generated layout)**, **Forest in the middle** is default. Others are **Wasteland in the middle**, **Ring**, **Two rings**, **Line**, and **One biome per island** with **Several islands**.

The **Seed** controls random choices, so the same seed and settings give the same world. Click **Re-roll** for another seed.

For a faster start, pick **Size** and **Preset** on the **Quick world** card of the start screen and click **Make world**. If you cancel a quick world while it is being made, the editor discards it.

## Good to know

- **Game folder not found:** If "Set the game folder first" appears, set it under **Edit > Game Folder**.
- **Remembered choices:** The **New World** dialog remembers your last choices, except name and seed.
- **Stopping a run:** **Cancel** stops generation and keeps finished stages. Click **Generate remaining** at the top of the **Generate** tab to continue.
- **Errors on export:** The **Export World** dialog lists errors and changes the button to **Export anyway**.
- **"No main.ttw, and none was found to copy":** Generate any world once in the game, then validate again.
