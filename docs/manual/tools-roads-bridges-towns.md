# Roads, bridges and towns

Use the **Road** (**O**), **Bridge** (**U**) and **Town** (**G**) tools to draw roads, bridges and towns directly on the map. Their panels are unavailable while the editor is busy running a stage, saving or exporting.

## Roads

The **Road** tool draws asphalt and gravel roads on the map.

<img src="../images/manual/road-tool.png" alt="A road being drawn on the map with five points, and the Road panel on the left" width="900">

**A:** The **Road** panel. **B:** The points of the new road.

1. Click on the map to add points along the road.
2. Press **Enter** or double-click to finish the road.

While drawing, press **Backspace** to remove the last point. Press **Esc** to cancel the road, and press **Esc** again to return to [**Select**](tools-select-and-place.md).

### Road settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Preset** | Picks a ready-made surface and width. Asphalt presets are **Highway** (18 m), **Main street** (12 m), **Town street** (9 m) and **Residential** (6 m). Gravel presets are **Country road** (9 m) and **Track** (4.5 m). **Highway** and **Country road** are the game's own sizes. | **Highway** |
| **Surface** | Sets the road material to **Asphalt road** or **Gravel road**. | **Asphalt road** (from **Highway**) |
| **Size** | Sets the width of the road. | 18 m (from **Highway**) |
| **Grade the terrain under the road** | Changes the ground to fit the road. | On |

### Snapping

- A road segment within 5 degrees of north, south, east or west becomes straight.
- Click near the end of an existing road to continue it with the same surface and width.
- Click near the end of a bridge to start or finish the road there at deck height.
- Hold **Alt** while drawing to draw without snapping.

### Erase roads

- Hold **Shift** and drag to erase roads. The outline on the map shows the eraser.
- Set **Size** and **Shape** in the **Eraser** section. **Size** starts at 24 m, and you can also press **[** and **]** to change it.
- Other brushes keep their own size when you change the eraser size.
- Press **Q** or **E** to turn a square eraser.

### Good to know: Roads

- **Slopes beside graded roads:** With **Grade the terrain under the road** selected, the ground beside the road slopes gently. The slope is wider where the ground is steep.
- **Near street tiles:** A street tile is a square piece of a town's street layout. Near a street tile, the slope beside the road ends at the tile's edge and meets its ground.
- **Whole-metre heights:** Flat parts of a road are level at whole metres. A prefab is a ready-made building or structure, and a POI (point of interest) is a building or place in the game. Prefabs sit at whole metres too, so a POI beside a road meets it without a step.

## Bridges

The **Bridge** tool builds straight bridges over water or land, together with their footings and ramp roads.

<img src="../images/manual/bridge-tool.png" alt="A bridge preview over a lake, with its length, deck height and ramps" width="800">

**A:** The **Bridge** panel. **B:** The deck. **C:** A ramp road. There is one at each end.

1. Click where the bridge starts, then click where it ends. The bridge locks to north-south or east-west, whichever is nearer, in whole 9 m pieces with at least two pieces.
2. Look at the preview. It shows the number of pieces, length, deck height, and a ramp road at each end with its length and grade (average slope in percent).
3. Change **Deck height** if you like.
4. Press **Enter** to build the bridge, its footings and its ramps as one undo step. Press **Esc** to cancel.

An orange ramp in the preview is steeper than 6% or does not reach the ground. If a ramp stops at a town or a POI, the preview names it. The ramp then ends at its edge, level with its ground.

### Bridge settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Deck height** | Sets the height of the bridge deck. | Underside 5 m above water. Over land, level with the ground at the higher end. |
| **Car wrecks** | Places a car wreck on the deck about every 100 to 150 m. | On |

### Change or remove a bridge

- **Select a bridge:** Click the deck or a ramp. An outline appears around the bridge.
- **Move a bridge:** Drag the middle of the deck to move the bridge along its line.
- **Change length:** Drag a ramp or a deck end.
- **Change height:** Change **Deck height** to rebuild the bridge at that height.
- **Remove a bridge:** Press **Del** to remove the bridge, its footings and its ramps, and put back the ground.

Click **Rebuild all** to build every bridge again with the current rules as one undo step. The editor asks first because it works out each deck height again, so heights you set are lost. A bridge beside a tunnel keeps its height and ramp lengths if the tunnel leaves no room for new ones. **Rebuild all** also removes any bridge that no longer fits.

### Good to know: Bridges

- **Ground changes made later:** If you changed the ground after building a bridge, for example with a road, those changes stay when the bridge is removed. For bridges from older versions of the editor, this only applies after the editor has rebuilt them.
- **POIs beside a ramp:** When you remove or move a bridge, a POI beside its ramp keeps its level ground. The ground around the POI slopes to the restored ground. Other roads and ground you shaped yourself do not change, so a step can stay there. You can smooth it by hand.
- **Road plan in Stage 4:** Building, moving or changing a bridge clears the road plan of [Stage 4: Highways](stage-4-highways.md). Deleting a bridge does not clear the plan.
- **Separate bridge lists:** The **Bridge** tool lists only its own bridges. Stage 4 has its own bridges and leaves yours alone.
- **When Generate stages run:** Stages in [The Generate panel](generate.md) keep roads and POIs off your bridges and ramps. [Stage 2: Town sites](stage-2-town-sites.md) to [Stage 5: Wilderness POIs](stage-5-wilderness-pois.md) build your bridges again when they run. New terrain from [Stage 1: Terrain](stage-1-terrain.md) or **Build World** removes your bridges because the shores change.
- **Grooves and pits in the game:** In the game, there is a small groove where the ground meets the deck and a small pit around each pillar. The game makes these for every bridge, and other heights do not remove them. They only look odd. Vehicles and players do not catch on them.

## Towns

The **Town** tool makes a whole town with streets, districts, POIs, traders and flat ground.

<img src="../images/manual/town-tool.png" alt="A town rectangle on the map with coloured district tiles, the Town panel on the left and the Districts legend" width="1000">

**A:** The **Town** panel, with **Build** at the bottom. **B:** The map card, with the counts for this plan. **C:** The planned town. **D:** A green link road. **E:** The **Districts** legend.

1. Drag a rectangle on the map that is at least 150 m each way. It snaps to the world's 150 m grid, which [Stage 2: Town sites](stage-2-town-sites.md) uses too, so towns line up. Select **Layers > World grid** to see the grid.
2. Select a town type in **Township**.
3. Change the plan if you want.
4. Click **Build** or press **Enter**. Press **Esc** to cancel.

The **Districts** legend shows district colours and tile counts. The map card shows the number of tiles, POIs and traders, the ground height, and how many prefabs the town replaces (in red).

You can change the plan before building:

- **Resize:** Drag an edge or a corner of the rectangle.
- **Link roads:** Click a green link road to remove it. Click the dashed line to bring it back.
- **Another plan:** Change **Seed** (which controls random choices) or click **Re-roll** for another plan.

### Town settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Replace prefabs in the way** | Removes single POIs and other prefabs that are in the way of the new town. It never removes another town. | On |
| **Street furniture and props** | Places street furniture and props in the town. | On |
| **Avoid repeat POIs** | When off, a POI can be in the town more than once, as in the game. When on, the town uses a POI again only when no other POI fits. The copy then goes as far as possible from the others. | Off |
| **Traders** | Places from 0 to 5 traders, if enough lots are big enough. The first trader goes nearest the middle, and the rest spread out. | 1 |
| **Join exits to the nearest road** | Connects town exits to the nearest road. | On |
| **Match** | Sets whose surface and width the joining roads take: **The road they join** or **The town's streets**. | **The road they join** |

### Good to know: Towns

- **Automatic town type:** Until you select a type in **Township**, the editor picks one that suits the biome and the size of the rectangle. If you change the world before you build, for example with **Repaint biomes** or **Erode Whole Map**, the editor plans the town again and can pick another type. A type that you select stays.
- **Plan warnings:** A warning about the plan appears above **Build**. If no town fits the rectangle, **Build** is grey.
- **POIs beside the town:** A POI that stays beside the town keeps its own ground. The slope around the town ends at the POI. If the POI is close and its ground is much higher or lower than the town, the slope between them is a steep bank. The warning above **Build** then names the POI, with its distance and height difference, and the map shows it with a red outline. You can still build the town.
- **To avoid a steep bank:** Move or delete the POI before you build the town. Press **Esc** to cancel the plan, change the POI, then draw the rectangle again. If the town is already built, press **Ctrl+Z**, move the POI, then build the town again. If the POI goes after the build, its old ground stays as a hollow or a mound in the slope. This also happens when you generate the wilderness POIs again.
- **Another town or an asphalt road in the way:** You cannot draw a town over another town or an asphalt road. **Build** is grey, and the warning says what is in the way. Resize the rectangle, or draw a new one, so that it is clear of them. Gravel roads do not block a town.
- **Road warnings:** Both warnings mean that no link road joins the town to a road. "No road within 2 km of the town" means that there is no road near enough to join. "No town exit faces a road within 2 km" means that there is a road near the town, but no exit points toward it. Click **Re-roll** to try other exits. For both warnings, you can draw a new rectangle, or build the town and draw a road to it with the **Road** tool.
- **Streets out of town:** Every town has at least one street that leads out of it, so that a road can join the town there. Some towns, such as Old West, have only one. It leaves the town on the side nearest a road. If the town does not join a road, it leaves on the side nearest the next town, where the ground allows it.
- **Repeated POIs:** With **Avoid repeat POIs** selected, the map card and the status text say how many POIs repeat. For example, a POI that is in the town three times counts as 2. In an organic town, the centre and the POIs around it count together. Traders and POIs in other towns do not count.
- **Aligning against a road:** Hold **Alt** at the start of the drag to start the grid at the pointer. Use this to place a town close against a road.
- **Space around street tiles and bridges:** The tool leaves at least 150 m between the new town and street tiles outside the rectangle. It also leaves out cells under a bridge from the **Bridge** tool. Both rules still apply with **Replace prefabs in the way** selected. The ramps of a bridge are asphalt roads, so a ramp in the rectangle makes **Build** grey.
- **Mod street tiles:** Some street tiles from mods have a street that does not meet the middle of the tile's edge, so they cannot join the next tile. The editor does not use them in towns it makes. You can place them by hand.

## Organic towns

Selecting **Organic town** in the **Township** list creates a centre of street tiles with curved streets around it. POIs outside the centre stand along these curved streets on flat ground. Each outer POI gets a short road from its own drive or car park to the street.

<img src="../images/manual/organic-town.png" alt="An organic town with street tiles in the middle and curved streets around them" width="640">

**A:** A curved street. **B:** The centre of street tiles. **C:** POIs along the curved streets.

1. Drag a rectangle of at least 6 by 6 tiles (900 by 900 m). The centre uses the tiles in the middle.
2. Select **Organic town** in **Township**.
3. Click **Re-roll** if you want another street pattern. The seed sets the street pattern.
4. Click **Build** or press **Enter**.

The districts and POI rules come from a game town type that fits the biome (the environment type in that area) and the size of the town.

### Good to know: Organic towns

- **Planning time:** The street tiles show first, and the curved streets and POIs around them appear when ready. This takes a few seconds for a large town. If you click **Build** earlier, the town is built when the plan is ready.
- **Steep ground and water:** On steep ground or beside water, an organic town gets fewer streets and POIs.
- **Land of an organic town:** An organic town you drew takes up its whole rectangle, also where there are no streets. An organic town from [Stage 2: Town sites](stage-2-town-sites.md) also takes up the land around its centre. You cannot draw another town on that land.
- **Replacing an organic town:** Remove the old town before you draw a new one there. If you have just built it, press **Ctrl+Z**. If not, select its street tiles and POIs with **Multi-select** (**M**) and press **Del**. The curved streets and the level ground stay. To erase the streets, select the **Road** tool (**O**), hold **Shift** and drag over them.
- **Generate stages:** The stages in [The Generate panel](generate.md) do not build on an organic town's area. New highways from [Stage 4: Highways](stage-4-highways.md) start at the ends of its main streets.
