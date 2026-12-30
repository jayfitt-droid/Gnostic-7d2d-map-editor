# Change a world that you have

Change a world that you already have, from the game's generator or from someone else. You can move or replace POIs, add new roads, reshape the ground and add new spawn points. A POI (point of interest) is a building or place in the game, and spawn points are where players start.

You need 7 Days to Die installed and the world folder you want to change. A world folder is the folder of files that the game loads.

## Back up and open the world

1. Click **File > Back Up World...** to make a backup first. See [Backups, pictures and packages](backups-and-sharing.md).
2. Click **Open...** and choose `map_info.xml` in the world folder, or click **File > Open World Folder...**. The game's worlds are in `GeneratedWorlds` in the user data folder.
3. Click **File > Save Project As...** to save a [project](worlds-and-projects.md) (`.7dmap`). A project keeps everything you do, and the original world stays as it is until you export to its folder.

## Change things

Choose only the changes you need.

### Move, turn or remove a POI

- Select **Select** (**V**) from [Select and place things](tools-select-and-place.md) and drag the POI to move it.
- Press **Q** or **E** to turn it.
- Press **Del** to remove it.

### Replace a POI

1. Click the POI on the map.
2. Click **Replace…** on its card.
3. Choose another prefab in **Prefabs**. A prefab is an object from the game that you can put on the map, such as a POI or street tile.
4. Click **Replace**.

<img src="../images/manual/poi-card.png" alt="A selected POI on the map with its info card, which has a picture, facts and the Replace and Delete buttons" width="800">

**A:** The way the front faces. **B:** The **Replace...** button. **C:** The selected POI on the map. Its arrow points to the front.

### Add a POI

1. Open the **Prefabs** tab and click a prefab.
2. Click on the map to place it.

### Change the ground

Use **Raise**, **Lower** and **Smooth** from [Terrain and paint tools](tools-terrain-and-paint.md) to shape the ground.

### Add a road

1. Select **Road** (**O**) from [Roads, bridges and towns](tools-roads-bridges-towns.md).
2. Click points along the map.
3. Press **Enter** to finish the road.

### Add new spawn points

1. Open the **Generate** tab and select **6 Spawn points**. See [Stage 6: Spawn points](stage-6-spawn-points.md).
2. Check the settings and click **Generate spawns**.

The spawn points that were already in the world stay and count toward the minimum. To remove old spawn points, select them with **Select** and press **Del**.

## Save, check and play

1. Press **Ctrl+S** to save your project, then press **F7** to validate the world.
2. Press **Ctrl+E** to export, click **Use the game's GeneratedWorlds folder**, and click **Export**. Start the game and open **New Game** to play your world. See [Validate and export](validate-and-export.md) for the full steps.

## Want something different?

- **Test beside the original world:** Change the **World name** when you export so it becomes a new world. Keep the original name and folder if you want to update the original world.
- **Update a save you already play:** See [Playtest and rebuild](playtest-and-rebuild.md) to bring your changes into an existing save instead of starting a new game.

## Good to know

- **Existing saves keep old chunks:** A save keeps the chunks it already made, so a new game shows all your changes. A chunk is a square of 16 by 16 m that the game uses to make and save the world.
- **Do not run stage 1 on the whole map:** Running [Stage 1: Terrain](stage-1-terrain.md) on the whole map removes everything on it, except in a [Keep area](generate.md#keep-areas). A stage is one step in the **Generate** panel.
- **Missing prefabs:** Prefabs that are missing in your game folder show in **Validate**.
