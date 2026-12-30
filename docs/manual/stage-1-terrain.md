# Stage 1: Terrain

This stage creates plains, hills and mountains. It divides the map into tiles of 256 m, gives each tile plains, hills or mountains, and places the game's terrain stamps there. It needs a biome map. If your world has no biome map yet, paint biomes first.

**Important:** Generating new terrain removes what is built on the new ground. See [What new terrain removes](#what-new-terrain-removes) below. To keep a part of the map, draw a [Keep area](generate.md#keep-areas) first.

<img src="../images/manual/stage-1-terrain.png" alt="A new world after stage 1, with plains, hills and mountains in five biomes" width="1000">

**A:** **Terrain mix**. **B:** **Generate terrain**.

## Make the terrain

1. Set **Terrain mix** to choose the balance of plains, hills and mountains.
2. Choose **Land shape** and **Biomes** if you want them different.
3. Under **Generate on**, select **Whole map** or **Selected area**. If you choose **Selected area**, click **Select area** and drag on the map. New tiles blend into the surrounding land. A [Keep area](generate.md#keep-areas) stays as it is with both choices.
4. Click **Generate terrain**. If anything would be removed, the editor asks you first. Undo puts everything back.

## Settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Terrain mix** | Relative weights for **Plains**, **Hills** and **Mountains**, each from 0 to 99. Uses the game's defaults. | **Plains** 4, **Hills** 4, **Mountains** 2 |
| **Sea level** | Height of the sea, from 10 to 150 m. Used at the next run. | 30 m |
| **Keep ground where it is** | When off, the ground moves with the sea. When on, the ground keeps its heights. A higher sea floods low ground joined to the sea, and a lower sea can expose ground. | Off |
| **Erosion** | Wears down the ground after the terrain takes shape. Uses its own **Seed**, which also changes when you set a new world seed. | Off |
| **Strength** | How strongly erosion wears the ground. | 50% |

**Sea level**, **Keep ground where it is**, **Erosion** and **Strength** are under **Sea level & erosion**. Run **Whole map** to rebuild all ground and water at the new sea level. Later stages use the new sea level when they run. A seed is a number that controls random choices.

### Biome overrides

When you use a biome layout, you can select a biome under **Biome overrides** to give it its own **Terrain mix**. Without its own override, Wasteland gets no mountains, as in the game. When you use **By height**, one **Terrain mix** applies to the whole map.

### Land shape

**Land shape** uses the same shapes as **New World**. See [Worlds and projects](worlds-and-projects.md) for the shapes.

The controls include **Land**, **Rough coast**, **Islands** and **Joined to**. **Coast seed** and **Re-roll** change the coast while the terrain seed stays the same. Click **Edit land** to open a drawn world in [Draw land in Land mode](land-mode.md).

For **Land to the edges**, set **North**, **East**, **South** and **West** to one of these choices:

- **Land:** Rough raised land.
- **Water:** Ocean.
- **None:** No change.

The edges are made again only when you generate on **Whole map**.

### Good to know: Settings

- **Presets and erosion:** Changing the preset keeps your erosion settings.
- **Erosion on a selected area:** When you generate on a **Selected area**, erosion fades at the edges of the area.
- **Sea tiles:** On an island or peninsula, sea tiles get no plains, hills or mountains.
- **Coast Re-roll and biomes:** If the coast **Re-roll** changes your biome choice, cancelling or undoing restores it. A biome choice you make after the run stays when you undo.

## Choose the biomes

After **New World**, the biome choice is **Current layout**, because **New World** already painted the biomes. If you chose **By height** in **New World**, it starts on **By height** instead.

You can choose from these options:

- **Current layout:** Keeps the biomes on the map, including biomes you painted.
- **One biome:** Fills the whole map with one biome.
- **All biomes:** Generates a layout using **Pattern** (where biomes start), **Share of the map** sliders and **Biome seed**.
- **One biome per island:** Available when **Land shape** or the land on the map is **Several islands**. The shares guide which island gets which biome.
- **By height:** Paints height bands after the terrain is made.

Under **All biomes**, click **Game defaults** to reset the pattern and shares. Click **Re-roll** beside **Biome seed** to paint with a new seed on the current ground.

**Generate terrain** with **Whole map** applies your biome choice and makes the terrain. A new layout replaces biomes you painted.

**Repaint biomes** applies your biome choice to the whole map without changing the ground. The biomes in a [Keep area](generate.md#keep-areas) stay. It is not available for **Current layout**. Undo works for both **Generate terrain** and **Repaint biomes**.

| Setting | What it does | Default |
| --- | --- | --- |
| **Blend borders** | How far patches of neighbouring biomes mix on each side of a border, from 0 m (sharp) to 256 m. | 0 m |
| **Also repaint under towns** | When off, **Repaint biomes** and **Re-roll** keep the biome under built towns and street tiles. When on, they paint there too, including under towns you placed. POIs, streets and traders stay, but can end up in another biome. | Off |
| **Only paint the bands that are on** | Available for **By height**. When on, keeps the current biome where a band is off. When cleared, fills the gap with a band that is on. | Off |

A POI (point of interest) is a building or place in the game.

For **By height**, each band starts at a set height above sea level. Below sea level, the biome stays unchanged.

| Biome | Default start above sea level |
| --- | --- |
| Desert | 0 m |
| Forest | 6 m |
| Burnt forest | 42 m |
| Wasteland | 56 m (off by default) |
| Snow | 70 m |

### Good to know: Choose the biomes

- **Coloured biome dots:** The coloured dots match the colours on the map. Point at a dot to see its code in `biomes.xml`.
- **Mountain stamps:** Mountain stamps can change the biome they cover when you use a biome layout.
- **Unbuilt towns:** **Repaint biomes** plans unbuilt towns again.
- **Repainting under towns:** When **Also repaint under towns** is on, border blending also applies under towns. A town can then stand on more than one biome, even with **Let towns cross biome borders** off. The status line says how many towns now have another main biome.
- **Generate terrain and towns:** **Generate terrain** ignores **Also repaint under towns**.
- **Changing Land shape:** If you change **Land shape** while **Current layout** is chosen, the choice switches to the layout from **New World** so the next run fits the biomes to the new land. Choose **Current layout** again if you want to keep your biomes. If you change a land drawing and click **Build World**, the saved layout is fitted to the new land.
- **Land on the map vs Land shape:** **Repaint biomes** and **Re-roll** paint for the land that is currently on the map. A new **Land shape** counts only when you click **Generate terrain**.
- **One biome per island hint:** With **One biome per island**, a hint appears if either **Land shape** or the land on the map is **Several islands**, but not both. The hint says which button paints one biome per island and which button puts forest in the middle.
- **Selected area biomes:** With **Selected area**, the existing biome layout stays, except with **By height**. **By height** paints the selected area and the strip where new ground blends into old ground.
- **Selected area blending:** With **Selected area**, **Blend borders** mixes only the edges of new mountain biome paint inside the area. With **By height**, it also mixes the blending strip. With **Current layout**, **Generate terrain** mixes only the edges of new mountain biome paint.

## What new terrain removes

Because the ground under them changes, new terrain removes towns, separate POIs, bridges, roads and spawn points (where players start) on the new ground. This includes ones you made with the tools. Everything in a [Keep area](generate.md#keep-areas) stays.

POI groups (sets of prefabs placed as one piece) that you placed stay at their height with the prefabs on them, and the land blends into their sites. POI groups placed by [Stage 2: Town sites](stage-2-town-sites.md) are removed with the towns.

**Whole map** also clears planned towns and planned POI groups.

With **Selected area**, the editor removes things inside the area and near it. It also removes all spawn points from [Stage 6: Spawn points](stage-6-spawn-points.md) across the whole map.

- A removed street tile or POI takes along the POIs and parts on it, such as cars, even if they sit outside the area.
- Built and planned towns and groups from stage 2 in or near the area are removed. The confirmation question tells you how many and which types.
- The editor does not plan towns in the area again. Use the **Town** tool (see [Roads, bridges and towns](tools-roads-bridges-towns.md)) or the **Prefabs** tab to add towns or prefabs there.
- Towns farther away stay.

Undo puts back everything that was removed, including planned towns and groups.
