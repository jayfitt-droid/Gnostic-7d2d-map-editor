# Stage 3: Water & landforms

This stage presses lakes, rivers, canyons and craters into the ground, using the game's counts for your world size.

<img src="../images/manual/stage-3-water.png" alt="Lakes, winding rivers and canyons on the map after stage 3" width="1000">

**A:** The **Features** table. **B:** **Generate features**.

## Make lakes, rivers, canyons and craters

1. Set the **Features** table if you want different counts or sizes.
2. Click **Generate features**.

Click **Re-roll** to generate again with a new seed. A seed is a number that controls random choices.

Generating features removes generated highways, wilderness POIs (points of interest: buildings or places in the game) and spawn points (where players start), because the ground changes. It also clears any road plan. What is in a [Keep area](generate.md#keep-areas) stays. Run [Stage 4: Highways](stage-4-highways.md), [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) and [Stage 6: Spawn points](stage-6-spawn-points.md) again afterwards.

## Settings

The **Features** table has one row each for lakes, rivers, canyons and craters:

- **Count:** How many to place, from 0 to 999. A feature that does not fit is left out.
- **Min scale** and **Max scale:** Size range, from 0.1 to 10. Scale 1 is about 700 m wide.

Click **Reset to game values** to restore the game's values. **Game counts for this world size** below the table shows the game's few and many counts. If they differ, they appear next to the names.

The water settings are under **Lakes & rivers**:

| Setting | What it does | Default |
| --- | --- | --- |
| **Mountain lakes** | When on, lets lakes fill to the height of their rim so they can hold water in the mountains. | Off |
| **Long rivers** | When on, each river goes downhill, stamp after stamp, until it reaches water or the map edge. It cuts a channel through higher ground. A river that stops on dry land ends in a lake. | Off |
| **River stamps** | Most stamps in one long river, from 1 to 40. Shows when **Long rivers** is on. | 8 |

## Place features by hand

1. Click **More actions > Place or remove features**. The panel switches to **Place by hand**.
2. Choose a feature in **Place**.
3. Click empty ground on the map to place it.

You can't place a feature on a tunnel, its entrance or a placed POI group. The editor shows a message instead.

To remove a feature, click it and then click **Drop**. Removing a long river removes all of it.

Features you placed by hand stay when you click **Generate features** or **Re-roll**. To remove them too, click **More actions > Remove all, including placed by hand**. Features in a [Keep area](generate.md#keep-areas) stay.

A feature also stays while the entrance of a tunnel, or the road that leads to it, is on its ground. **Drop** then shows a message. To remove the feature, delete the tunnel first.

## Good to know

- **POIs inside removed features:** When a feature is removed, a POI on level ground inside it keeps its height and level ground. The ground around it slopes to the restored ground, with a wider slope for a larger height difference. This also happens when new terrain removes a feature you placed by hand. The next **Generate features** puts the feature back around the POI.
- **Roads, POIs and bridges on water:** When you remove a road, POI or bridge that crosses a lake or river, the water fills the place where its bank stood. The same happens when an organic town goes, for example when you plan the towns again. If you drained the lake or changed its water level by hand, that place stays dry.
- **Long rivers after new terrain:** If new terrain removes a long river you placed by hand, the next run puts it back. Its water follows the new ground.
- **Towns built over a waiting feature:** After new terrain or a heightmap import, a feature you placed by hand waits for the next **Generate features**. If you build a town over its place before that, with **Build towns** or the **Town** tool, the editor removes the waiting feature. It does not come back under the town. A long river goes as a whole.
- **Features at a tunnel:** If the editor removed a feature under a tunnel entrance, the old ground would block the entrance. So the feature stays when you remove features, generate them again, or plan or build towns. A long river stays as a whole. No town is built on a feature that stays: a planned town there becomes smaller or is left out. The text of the stage says how many features stayed. A feature that is only above the middle of a tunnel does not stay. A tunnel that goes together with its generated road does not keep a feature. New terrain still removes the features on it.
- **Waiting features at a tunnel:** A feature you placed by hand that waits for the next **Generate features** goes on waiting while a tunnel is in its place. Delete the tunnel and click **Generate features** to put the feature back.
- **Craters and canyons touching water:** A crater or canyon that touches water fills with water, as in the game.
- **Sea tiles:** No feature starts in the sea of an island or peninsula.
- **Heightmap import:** Importing a heightmap clears features and their water. Features you placed by hand wait for the next **Generate features**. See [Terrain and paint tools](tools-terrain-and-paint.md).
