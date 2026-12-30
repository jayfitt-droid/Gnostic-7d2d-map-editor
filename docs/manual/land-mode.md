# Draw land in Land mode

Land mode is a drawing board for the coast. You draw land and water shapes, and **Build World** turns them into terrain with beaches, sea floor, ocean and biomes (the game's land types).

The map card shows what to do with each Land tool. The Land panel holds the settings.

You can open Land mode in three ways:

- Click **Draw your own land...** on the start screen. See [Worlds and projects](worlds-and-projects.md).
- Click **New world...** and set **Land shape** to **Draw your own**.
- For a world already built this way, open the **Generate** tab (see [The Generate panel](generate.md)), select [Stage 1: Terrain](stage-1-terrain.md) and click **Edit land**.

## Draw the coast

Use boxes, outlines and brushes to shape islands, bays and coastlines.

<img src="../images/manual/land-mode-coast.png" alt="Land mode with three boxes of land, one of them selected, and a small island drawn by hand" width="1000">

**A:** A selected box with its handles. The coast inside it is a preview. **B:** **Grid layer** is on. **C:** An island drawn with **Outline**.

- **Rectangle:** Drag a box on the map to preview its coast while you draw. Several boxes make islands, and where coasts meet, the land joins. Drag to the map edge to let land run off the map.
- **Water box:** Hold **Alt** while dragging with **Rectangle** to draw a water box, for a bay or an inland sea.
- **Select boxes:** Click a box, or choose it in the **Box** list. Drag inside to move it, or drag a corner or side handle to resize it. Click **Delete box** or press **Del** to remove it.
- **Outline:** Hold the mouse button and trace around the land, then release to close the loop and fill it. Hold **Alt** at the start to cut out water. Press **Ctrl+Z** to remove the outline.
- **Brush** and **Erase:** **Brush** paints land and **Erase** paints water. Change **Brush size** in the panel, or press **[** and **]**.

Turn on **Grid layer** in the toolbar to show a 150 m grid. That is the size of a street tile, one tile of a town's streets.

### Selected box settings

When a box is selected, these settings appear in the Land panel.

| Setting | What it does | Default |
| --- | --- | --- |
| **Fill** | Sets how much of the box is land, from 10 to 80%. | 60% |
| **Roughness** | Sets how ragged the coast is, from 0 to 100. | 50 |
| **Coast seed** | A number that sets the coast shape for this box. Click **Re-roll** for another coast. | A new number for each box |

### Save or build

- Press **Ctrl+S** to save the drawing in a project (`.7dmap`), along with any guide picture and applied traces. When you open that project again, it opens in Land mode. Autosave includes the drawing.
- Click **Build World** when you are ready. The normal tools open, and water has the same blue as in the preview.

## Trace a picture

You can load an image and trace its coast into Land mode.

<img src="../images/manual/land-mode-trace.png" alt="A picture of three islands traced in Land mode, with land in green and sea in blue" width="1000">

**A:** The preview over the picture, with land in green and sea in blue. **B:** **Find land by**. **C:** The **Coastline** settings. **D:** **Apply trace**.

1. Click **Import picture...** in the **Picture** section and choose a PNG or JPEG image. Click **Import...** later to replace it.
2. Select **Picture** in the toolbar to position the image. Drag to move it, drag a corner to resize it, or click **Fit to map** to fit it to the map.
3. Adjust **Opacity** so you can see both the picture and the map. Use **Show picture** to hide or show it, and **Remove picture** to remove it.
4. Click **Trace...** and select a method under **Find land by**:
   - **Sea colour:** Click **Pick sea colour**, then click the sea in the picture. When **Tolerance** is shown, adjust it to set how different a colour may be.
   - **Heightmap:** Set **Sea level** so that only low ground joined to the picture's edge becomes sea. Select **Keep inland lakes** to make all low ground water.
5. Adjust **Clean up** and **Smooth** under **Coastline**.
6. Click any wrong area in the preview to fix it. All connected cells of that kind switch between land and sea.
7. Click **Apply trace** to add the trace to the drawing as one undo step, or click **Cancel trace** to leave the preview.
8. Correct the coast with **Brush** and **Erase**.

When you trace a **Heightmap**, the heights are used only to find the coast.

The picture and its settings stay with the project, even after you click **Cancel** in Land mode. The exported world has no picture.

## Change the land later

You can return to Land mode after building a world to adjust its coast.

1. Open the **Generate** tab. See [The Generate panel](generate.md).
2. Select [Stage 1: Terrain](stage-1-terrain.md) and click **Edit land**.
3. Change the drawing.
4. Click **Build World**.

**Important:** **Build World** makes the terrain again for the whole map and removes everything on it, including towns and bridges you drew with the tools. You must run the later stages again and draw your own things again. The ground and everything in a [Keep area](generate.md#keep-areas) stay.

Click **Cancel** to discard your changes and return to the world. For a new world that was never saved, **Cancel** closes it and shows the start screen.

After **Build World**, press **Ctrl+Z** to bring back the ground and return to Land mode with your drawing. Press **Ctrl+Y** to build again.

## Good to know

### Drawing order and small islands

- **What goes on top:** The newest box or outline goes on top, but a water box is always above a land box.
- **Brush strokes and outlines:** The newest brush stroke goes above everything drawn earlier. Outlines stay where they are when you move a box.
- **Small islands:** An island with less than about 360 by 360 m of land can disappear, so make the box larger or raise **Fill**. The editor does not add an outline or stroke smaller than that if it touches no other land, and it shows why.

### Undo, menus and leaving Land mode

- **Undo and redo:** **Ctrl+Z** and **Ctrl+Y** work on the drawing.
- **Dashed lines after Cancel:** After you click **Cancel**, dashed lines on the map show the saved boxes and strokes until you build.
- **Available File menu items:** In Land mode, the **File** menu has only **New World...**, **Open...**, **Open World Folder...**, **Open Recent**, **Save**, **Save Project As...**, **Close** and **Exit**. The rest are unavailable until **Build World** or **Cancel**.
- **Unsaved changes:** If you open or start another world, or close the editor, the editor asks about unsaved changes. Click **Save** to keep the drawing, or **Cancel** in that message to stay in Land mode. The question about a new version of the editor waits until you leave Land mode.
