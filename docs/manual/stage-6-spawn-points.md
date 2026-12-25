# Stage 6: Spawn points

This stage puts player spawn points (where players start in the game) on the map, the game's way. A POI (point of interest) is a building or place in the game.

First, it places spawn points along the gravel roads from [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md). They go beside POIs of tier 0 and tier 1, near a trader of the same biome, at least 60 m apart.

Then it places more in the free cells nearest a trader until there are enough.

<!-- Picture: Spawn points placed along gravel roads near a forest trader, seen from above, pointing to **Generate spawns**. -->

## Place the spawn points

1. Run [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) first, so there are gravel roads on the map.
2. Check the settings.
3. Click **Generate spawns**.

Choose **More actions > Remove all** to take out the spawn points placed by this stage.

To place or move spawn points by hand, use the **Spawn points** tool (**H**). A spawn point that you add or move stays when you run this stage again.

This stage uses every trader in the world. This includes traders from [Stage 2: Town sites](stage-2-town-sites.md), the **Trader** tool or an opened world.

## Settings

The settings are grouped under **Allowed biomes**, **Spawn count** and **Trader requirements**.

| Setting | What it does | Default |
| --- | --- | --- |
| **Allowed biomes** | Chooses which biomes can get spawn points. Clear all five check boxes to allow any biome and any trader. | Forest only (as in the game) |
| **Minimum** | Fewest spawn points to place, using the game's value. Spawn points already in the world count towards this number. | 12 |
| **Maximum** | Most spawn points to place. Set 0 for no limit, as in the game. | 0 (no limit) |
| **Max trader distance** | How far a spawn point on a gravel road may be from a trader, using the game's value. Spawns that fill up the minimum are not checked. | 900 m |
| **Near the opening quest's trader** | Keeps all spawn points near the one forest trader that the game's first quest sends every new player to. | On for new projects |

The gravel roads often give more spawn points than **Minimum**. Set **Maximum** to limit them.

When **Near the opening quest's trader** is on, all spawn points stay within **Max trader distance** of that trader, and never more than 750 m away. When it is off, spawn points can use any trader of their biome, as in the game.

Click **Reset to game values** to restore the default settings. This keeps the seed.

## Good to know

- **The opening quest's trader:** This is the forest trader with the most tier 1 POIs within 500 m.
- **No traders or usable gravel roads:** Without traders, or without gravel roads that spawn points can use, no spawn points go along roads. The stage only fills up to **Minimum**.
- **No gravel roads yet:** If **No gravel roads yet** appears above the buttons, [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) has not run. Run it first.
- **No gravel roads:** If **No gravel roads** appears above the buttons, stage 5 ran but gave no gravel roads that spawn points can use. Turn on **Gravel roads** in stage 5 and run it again.
- **Heightmap import:** A heightmap import removes this stage's spawn points. Click **Generate spawns** for new ones. See [Terrain and paint tools](tools-terrain-and-paint.md).
