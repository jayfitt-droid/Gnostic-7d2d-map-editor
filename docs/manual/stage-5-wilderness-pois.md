# Stage 5: Wilderness POIs

This stage puts POIs outside the towns and connects them to the roads with gravel roads. A POI (point of interest) is a building or place in the game.

In each biome, the stage first uses free 150 m cells far from towns. Each cell gets the wilderness POI that fits best. The ground must be dry, flat enough and in one biome.

## Place the POIs

1. Set how many POIs you want and how hard they should be in **Settings**.
2. Click **Generate POIs**.

Click **Re-roll** to place POIs again with a new seed. Choose **More actions > Remove all** to take out the POIs and gravel roads and put back the ground. What is in a [Keep area](generate.md#keep-areas) stays.

To put a POI at an exact spot, use the **Prefabs** tool (**I**).

## Settings

The settings are grouped under **POI count**, **POI difficulty** and **Placement**.

| Setting | What it does | Default |
| --- | --- | --- |
| **Game count** | Sets the base number of wilderness POIs: **Few**, **Default** or **Many**. | **Default** |
| **Multiplier** | Percentage of **Game count** to place, from 0 to 500%. | 100% |
| **POI difficulty** | Slider from **Easier** to **Harder**, with **Game mix** in the middle. | **Game mix** |
| **Gap from towns and roads** | Minimum distance from towns and roads, from 0 to 500 m. | 20 m |
| **Gravel roads** | Builds a gravel road from each POI's road exit to the nearest road, including roads that you drew. | On |
| **Longest gravel road** | Maximum length of a gravel road, from 50 to 20,000 m. A POI farther from a road gets no gravel road. | 1000 m |

Under **POI count**, the chart shows the total number of POIs and each biome's count in map colours. **Longest gravel road** shows when **Gravel roads** is on.

Click **Reset to game values** to restore the default settings. This keeps the seed.

## Good to know

- **Fewer POIs than asked for:** If some POIs do not fit, there are fewer than you asked for.
- **Height difference near towns:** A POI higher or lower than a town stays farther away. It keeps an extra 4 m for each metre of height difference, plus 6 m. This gives a road room to climb between them.
- **Gravel roads on steep hills:** A gravel road goes around a steep hill when it can. Where it is still too steep, the stage cuts into the hill and fills the dips, so the road rises at most 1 m in 4 m (25%).
- **POIs you changed:** A POI that you turned, moved or put in the place of another one stays when the stage's POIs are removed. It keeps its level ground, and the ground around it slopes to the restored ground.
- **POIs with no road:** If every route is too steep, the POI gets no road. The status line says how many have none.
- **Steps on gravel roads:** A step across a gravel road becomes a short ramp, as in [Stage 4: Highways](stage-4-highways.md).
