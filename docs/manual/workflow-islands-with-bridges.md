# Islands with bridges

Create islands that you drew yourself, with towns on them, joined by bridges high enough for boats.

You need 7 Days to Die installed.

## Draw your islands

1. Click **New world...**.
2. Set **Land shape** to **Draw your own** and choose the biomes. Land shape is the outline of the land. A biome is an area of one type, such as forest, desert or snow.
3. Click **Start drawing land** to open [Draw land in Land mode](land-mode.md). You can also click **Draw your own land...** on the start screen, which asks only for the size.
4. Select **Rectangle** and drag a box for each island. Make them large enough for towns. One street tile (a square of town streets) is 150 m across.
5. Leave water between the islands. Put islands beside or above each other, not only diagonally, because bridges run straight north-south or east-west. The longest bridge is 1500 m by default.
6. Hold **Alt** and drag to make a bay or an inland sea.
7. Select **Select boxes** and click a box to change **Fill** and **Roughness**.
8. Use **Brush** and **Erase** for the details.

<!-- Picture: Island boxes drawn in Land mode seen from above, pointing to **Rectangle**, **Select boxes** and **Build World**. -->

9. Press **Ctrl+S** to save the drawing.
10. Click **Build World** to build the ground, beaches, ocean and biomes. This finishes [Stage 1: Terrain](stage-1-terrain.md). A stage is one step in [the Generate panel](generate.md).

## Add towns, bridges and the rest

11. Open [Stage 2: Town sites](stage-2-town-sites.md) and click **Plan towns**. Check that the islands you want joined have a town, because an island without a town gets no bridge.
12. Click **Build towns**. Add a town with the **Town** tool (**G**) from [Roads, bridges and towns](tools-roads-bridges-towns.md) if an island still needs one.
13. Run [Stage 3: Water & landforms](stage-3-water-and-landforms.md) if you want water features or landforms.
14. Open [Stage 4: Highways](stage-4-highways.md) and check that **Join every town** and **Bridge islands** are on. Both are on by default.
15. Click **Plan roads**. The plan shows the bridges between islands.
16. Change the plan if you like, then click **Build roads**.

<!-- Picture: Planned roads and straight bridges joining islands in stage 4 seen from above. -->

17. Run [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) and [Stage 6: Spawn points](stage-6-spawn-points.md). A POI (point of interest) is a building or place in the game, and spawn points are where players start.

## Save, check and play

18. Press **Ctrl+S** to save your [project](worlds-and-projects.md) (a `.7dmap` file with your world and settings), then press **F7** to validate the world.
19. Press **Ctrl+E** to export, click **Use the game's GeneratedWorlds folder**, and click **Export**. Start the game and open **New Game** to play your world. See [Validate and export](validate-and-export.md) for the full steps.

## Want something different?

- **Let the editor make the islands:** Choose **Several islands** as **Land shape** to generate the islands for you. With **Create & Generate**, the editor makes the whole world.
- **Adjust bridges in stage 4:** Change **Shortcut bridges** and **Longest bridge** in [Stage 4: Highways](stage-4-highways.md).
- **Build your own bridge anywhere:** Select the **Bridge** tool (**U**) from [Roads, bridges and towns](tools-roads-bridges-towns.md), click the start, click the end, and press **Enter**.
- **Trace a map picture:** You can trace a picture in [Draw land in Land mode](land-mode.md).

## Good to know

- **Unconnected islands:** Two islands with no straight crossing within **Longest bridge** stay unconnected, and the status line says so. Move or widen the land, raise the limit, or drag from a town to a town on the other island in the road plan.
- **Finish the land first:** Using **Edit land** and **Build World** later removes everything on the map.
- **Small islands can disappear:** An island smaller than about 360 by 360 m can disappear.
