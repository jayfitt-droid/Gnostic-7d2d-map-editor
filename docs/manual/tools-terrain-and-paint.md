# Terrain and paint tools

These tools shape the ground, add water, and paint biomes and radiation on your map. Click a tool on the ribbon or press its key. Each stroke is one undo step.

| Tool | Key | What it does |
| --- | --- | --- |
| **Raise** | **R** | Makes the ground higher. |
| **Lower** | **L** | Makes the ground lower. |
| **Flatten** | **F** | Brings the ground to one height. |
| **Smooth** | **S** | Softens bumps and steps. |
| **Roughen** | **N** | Adds natural-looking bumps. |
| **Erode** | **P** | Moves soil downhill. |
| **Stamp** | **T** | Presses one of the game's terrain stamps into the ground. |
| **Mountain range** | **X** | Adds a mountain range, hills or a highland inside an area you trace. |
| **Paint biome** | **B** | Paints a biome onto the map. |
| **Paint radiation** | **D** | Paints or removes radiation. |
| **Water fill** | **W** | Fills low ground with water or drains it. |

## Terrain brushes

Drag on the map with **Raise** (**R**), **Lower** (**L**), **Flatten** (**F**), **Smooth** (**S**), **Roughen** (**N**) or **Erode** (**P**) to shape the ground.

### Common brush controls

All terrain brushes share the **Brush** section. It has controls for size, **Strength**, **Shape** and **Edge**.

- Press **[** or **]** to make the brush smaller or larger.
- When you use a square brush, press **Q** or **E** to turn it.

### Flatten settings

With **Flatten**, you can press **Ctrl+click** on the map to pick a target height from the ground there.

| Setting | What it does | Default |
| --- | --- | --- |
| **Target height (m)** | The height the brush brings the ground to. | 40 |
| **Lock height** | Keeps the current target height across strokes. When off, each stroke uses the height where the stroke starts. | Off |
| **Whole metres** | Rounds any height taken from the map to a whole metre. This is the height at which prefabs (buildings and objects) and level roads sit. | On |

### Roughen settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Feature size** | Size of the bumps, from 4 to 400. | 48 |

### Erode settings

| Setting | What it does | Default |
| --- | --- | --- |
| **Water** | Cuts gullies and drops soil downhill. | On |
| **Weather** | Softens steep slopes. | On |
| **Strength** | How much soil moves in each pass. | 50% |

### Good to know: Terrain brushes

Erosion keeps the ground under roads, bridges, prefabs and water. It also keeps the whole site of a placed POI group, including the ground between its parts. A POI group is a set of prefabs placed as one piece (see [Select and place things](tools-select-and-place.md)). The eroded ground fades into the ground around these areas.

## Erode the whole map

You can run erosion across the entire map at once instead of brushing by hand.

1. Click **World > Erode Whole Map...** to open the dialog.
2. Set **Strength**.
3. Next to **Erosion**, choose **Water**, **Weather** or both.
4. Set **Seed**. A seed controls random choices, so the same seed gives the same result.
5. Click **Erode**.

The ground in a [Keep area](generate.md#keep-areas) stays as it is.

The editor shows the progress while it runs. Click **Cancel** during the run to restore the old ground. After it finishes, press **Ctrl+Z** to undo it.

The dialog keeps your choices until you close the editor.

## Stamp

**Stamp** (**T**) presses one of the game's terrain stamps into the ground.

<img src="../images/manual/stamp-tool.png" alt="A mountain pressed into the ground with the Stamp tool, and the Stamp panel on the left" width="900">

**A:** The **Stamp** list. **B:** The stamp on the map. The line inside it shows its rotation.

1. Click **Stamp** or press **T**.
2. Select a stamp in the **Stamp** list.
3. Turn the stamp with **Q** and **E**, or use **Rotation**.
4. Change its size with **[** and **]**.
5. Click on the map to press the stamp into the ground.

After each stamp, the status bar reports how much the ground went up or down and how much new water it made.

| Setting | What it does | Default |
| --- | --- | --- |
| **Additive** | Adds the stamp's height to the existing ground. | Off |
| **Fill water** | Fills the low ground of the stamp with water. | Off |

### Good to know: Stamp

- **Water stamps:** Lake, river and water stamps always fill with water.
- **Water border stamps:** Water border stamps fill up to the project's sea level.
- **Other stamps and sea level:** Other stamps fill to the level that their ground is made for. That is the project's sea level, unless **Keep ground where it is** is on. Stamps that set a ground height follow the project's sea level and that setting.

## Mountain range

**Mountain range** (**X**) adds a mountain range, hills or a highland inside an area you trace on the map.

<img src="../images/manual/mountain-range.png" alt="A traced outline on the map with a preview of the new mountains and a road tunnel inside it" width="1000">

**A:** The **Type** list, with the other settings below it. **B:** **Build**. **C:** Your outline, with the preview inside. The dashed lines show a tunnel.

1. Click **Mountain range** or press **X**.
2. Hold the left mouse button and trace the area you want on the map.
3. Release the mouse button. The outline closes and a preview appears.
4. Set the options. The preview updates as you change them.
5. Click **Build** or press **Enter** to apply the result.

Click **Cancel** or press **Esc** to drop the preview. To change the outline, cancel and trace again. Building a range is one undo step.

| Setting | What it does | Default |
| --- | --- | --- |
| **Type** | Choose **Mountains** for ridges and peaks, **Hills** for low round slopes, or **Highland** for a high, almost flat top. | **Mountains** |
| **Foothills** | Choose **Gentle** for long low slopes, **Steep** for short steep slopes, **Rock steps** for cliffs and ledges, or **Mixed** to vary along the edge. | **Gentle** |
| **Height** | How far the highest point rises above the old ground, from -200 to 250 m. The mark on the slider is 0. Values below 0 create a basin. | 150 m |
| **Slope width** | Typical distance that the foothills reach inwards, from 50 to 1000 m. It varies along the outline. | 250 m |
| **Ridge spacing** | Distance between ridges in a mountain range, from 100 to 2000 m. | 400 m |
| **Roughness** | Amount of small detail, from 0 to 100. | 35 |
| **Craggy peaks** | How sharp the peaks are, from 0 to 100. | 35 |
| **Where a road goes through** | Shows only when a road on the map crosses the traced area and **Height** is above 0. **Road cut** leaves an open pass through the mountain, with the road open to the sky. **Tunnel** puts the mountain over the road, with a tunnel through it. See [Mountain tunnels](#mountain-tunnels). | **Road cut** |
| **Side slope** | How steep the ground can be beside built roads, from 33° to 75°. Choose a higher value for a narrower pass. | 33° |
| **Seed** and **Re-roll** | Controls random variation. Click **Re-roll** for a new seed. | 1 |

### Good to know: Mountain range

- **Outline:** The range adds to the existing ground and leaves the traced outline at its old height.
- **Protected ground:** Ground under roads, bridges, prefabs and water keeps its height, and so does the whole site of a placed POI group. Only a road with a tunnel goes under the range. A range slopes down to that ground, while a basin slopes up to it.
- **Planned roads:** The preview warns you if the range raises or lowers the ground under a planned road by at least 1 m. Your plan stays as it is, and **Build roads** lays the routes over the new ground. To get a road cut or a tunnel for the roads, use **Build roads** before you build the range.
- **Side slope:** This setting applies only beside roads that are already built. Ground beside bridges, prefabs, group sites and water always has a gentle slope, also when a road is near.
- **Basin depth limit:** A basin does not go below 5 m. Its bottom rounds off near that height.

## Mountain tunnels

The **Mountain range** tool can put a mountain over a road and make a tunnel for the road. The tunnel has rock walls, a concrete frame at each end and 5 m of room above the road. It has no lights.

<img src="../images/manual/mountain-tunnel.png" alt="A finished tunnel under a mountain, selected on the map, with its size on the map card" width="1000">

**A:** The size, surface and steepest slope of the selected tunnel. **B:** One end of the tunnel. **C:** The label of the selected tunnel. A tunnel that isn't selected has white lines.

1. Make sure that the road is already built. A planned road can't get a tunnel.
2. Click **Mountain range** or press **X**.
3. Trace an area that the road crosses from one side to the other. The preview appears.
4. Under **Where a road goes through**, choose **Tunnel**. Dashed lines show each tunnel, and the panel shows how many there are.
5. Click **Build** or press **Enter**. The editor makes the range and its tunnels as one undo step.

To see the size of a finished tunnel, click it with **Select** (**V**).

To delete a tunnel:

1. Click the tunnel with **Select** (**V**).
2. Press **Del**. The editor asks what to do with the mountain.
3. Click one of these buttons:
   - **Open Cutting** removes the rock above the road and leaves a valley with sloping sides. The road stays whole.
   - **Solid Ground** closes the mountain. The road ends there.
   - **Cancel** keeps the tunnel.

**Undo** (**Ctrl+Z**) brings the tunnel and the mountain back.

### Good to know: Mountain tunnels

- **Places that get a road cut:** The panel and **Messages** show how many places get a road cut and not a tunnel, and why. For example, the tunnel would be too short, or the road ends, joins another road or changes its surface inside the area.
- **One surface:** A tunnel is all asphalt or all gravel. If the road changes from one to the other inside the area, draw it again with one surface using the **Road** tool. You can also trace an area that leaves out the place where it changes.
- **Room for a tunnel:** A tunnel needs at least 9 m of mountain above the road. Other roads, POIs and street tiles must be at least 10 m from it. Roads wider than 24 m can't get a tunnel.
- **Tunnel entrances:** The ground beside an entrance is always cut back at 55 degrees. **Side slope** does not change this angle, but it changes how steeply the mountain rises around and above the entrance. For a natural look, set **Side slope** to about 55°.
- **Diagonal roads:** A tunnel entrance always follows the map grid (north to south, or east to west). On a diagonal road, it stands at an angle to the road and its opening is wider than the road. For an entrance that is square to the road, let the road enter the mountain straight north, south, east or west.
- **After Open Cutting:** The valley is normal ground. If you remove the road later, the valley stays.
- **When Open Cutting isn't possible:** The valley is much wider than the tunnel under a high mountain. If a POI, a bridge, a town, another road or another tunnel is in the way, or water would run in, the editor tells you what it is. You can still click **Solid Ground**.
- **Long tunnels:** In a straight tunnel of about 100 m or more, the game shows a wall of rock ahead. It moves back as you get closer, so you can drive on.
- **Share a map with tunnels:** An export puts the tunnel files in `LocalPrefabs`, outside the world folder. Use [Package maps](backups-and-sharing.md#package-maps-as-a-mod) to share the map, so that players get these files too.

## Paint biome

**Paint biome** (**B**) paints biomes onto the map. A biome sets the landscape type of an area in the game. The tool paints in cells of 8 m.

<img src="../images/manual/paint-biome.png" alt="Three strips of forest painted on snow, each with a different edge" width="900">

**A:** The **Biome** list. **B:** A sharp edge. **C:** An edge with **Blend**. **D:** An edge with **Jitter**.

1. Click **Paint biome** or press **B**.
2. Select a biome in the **Biome** list. Scroll if the list is long.
3. Drag on the map to paint.

The **Biome** list shows each biome's name and map colour. Point at a biome to see its colour code in `biomes.xml`, which the editor writes to `biomes.png`. Mods can add biomes with their own colour codes.

| Setting | What it does | Default |
| --- | --- | --- |
| **Blend** | Percentage of the brush radius that fades from the edge inwards, from 0% to 100%. The rest paints solid. At 100%, the mix reaches the centre. | 0% (sharp edge) |
| **Jitter** | Makes the edge wavy, from 0% to 100%. At 100%, the edge moves up to about half the radius, so paint can go outside the brush outline. | 0% (smooth edge) |

### Good to know: Paint biome

- **Painting over an edge:** A new stroke over the same place paints more of the mixed edge.
- **Repeatable waves:** The waves stay in the same place when you paint again with the same brush size.
- **Combining settings:** Use **Blend** and **Jitter** together to get mixed patches along a wavy edge.
- **Small brushes:** A brush smaller than 16 m always paints with a sharp, smooth edge.

## Paint radiation

**Paint radiation** (**D**) paints radiation onto the map in cells of 32 m.

- Drag on the map to paint radiation.
- Hold **Shift** and drag to remove radiation.

## Water fill

**Water fill** (**W**) fills low ground with water or drains existing water.

- Click low ground to fill the area up to the water level.
- Hold **Shift** and click to drain the water there.
- Hold **Ctrl** and click to take the water level from the map.

| Setting | What it does | Default |
| --- | --- | --- |
| **Water level** | Height to fill water to, from 1 to 255 m. | Project's sea level |

When you open a world or change its sea level, **Water level** starts at the project's sea level. When you open a world from a game folder, it starts at 30 m.

## Import and export a heightmap

A heightmap is an image that stores ground height in its pixels. You can export the map's ground to edit it in another program, or import a heightmap into your open world.

- **Export:** Click **File > Export Heightmap...** to save the ground as a 16-bit PNG (with north at the top) or in the game's RAW format.
- **Import:** Click **File > Import Heightmap...** to replace the ground of the open world. The image must match the exact size of the world, with one pixel for each metre.

Supported PNG bit depths behave as follows:

- A 16-bit PNG keeps full height precision. This also works with colour or transparency: the editor reads heights from the red channel and ignores transparency.
- An 8-bit PNG has height steps of 1 m.
- Greyscale and indexed PNGs with 1, 2 or 4 bits also work. Fewer bits give larger height steps.

### Good to know: Import and export a heightmap

Importing a heightmap into a world that already has things on it changes them in specific ways:

- **Towns and POI groups:** The editor takes down towns and POI groups that [The Generate panel](generate.md) built, but keeps their sites. You can then run **Build towns** in [Stage 2: Town sites](stage-2-town-sites.md) to build them again on the new ground.
- **Water features and landforms:** The editor clears lakes, rivers, canyons and craters along with their water. Features you placed by hand wait for the next **Generate features** in [Stage 3: Water & landforms](stage-3-water-and-landforms.md).
- **Road plans:** Any road plan from [Stage 4: Highways](stage-4-highways.md) is cleared.
- **Spawn points:** Spawn points placed by [Stage 6: Spawn points](stage-6-spawn-points.md) are removed. All other spawn points stay, including ones you moved or turned, and they adjust to the height of the new ground.
- **Highways, wilderness POIs and bridges:** Highways, wilderness POIs and bridges stay. If you remove them later, the imported ground stays.
- **Keep areas:** An import also replaces the ground in a [Keep area](generate.md#keep-areas). If the project has one, the editor asks you first.
- **Undo:** **Undo** brings everything back.
