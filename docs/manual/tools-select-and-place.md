# Select and place things

These tools let you select, move, measure and place items on your map. A POI (point of interest) is a building or place in the game, made from a prefab. Towns are built from street tiles, and spawn points mark where players start.

| Tool | Key | What it does |
| --- | --- | --- |
| **Select** | **V** | Selects, moves, turns, copies and removes one item or a placed POI group. |
| **Multi-select** | **M** | Selects and edits several items at once. |
| **Ruler** | **K** | Measures horizontal distance, height change and slope. |
| **Prefabs** | **I** | Opens the **Prefabs** tab to place prefabs and POI groups. |
| **Trader** | **A** | Places a trader on the map. |
| **Spawn points** | **H** | Adds, moves, turns and removes player spawn points. |

## Select and move

With **Select** (**V**), you can inspect and edit a single POI, trader, street tile or spawn point.

<img src="../images/manual/poi-card.png" alt="A selected POI on the map with its info card, which has a picture, facts and the Replace and Delete buttons" width="800">

**A:** The way the front faces. **B:** The **Replace...** button. **C:** The selected POI on the map. Its arrow points to the front.

- **Select:** Click an item. Clicking selects it without moving it.
- **Move:** Drag the item on the map.
- **Turn:** Press **Q** or **E**.
- **Change height:** Press **PgUp** or **PgDn** to move it one block higher or lower.
- **Remove:** Press **Del**.
- **Copy:** Press **Ctrl+C**.

When you select a POI, its info card shows its picture, tier, footprint, facing (the icon points where the front faces), position, tags and zoning. The buttons on the card let you turn, raise, lower, replace and delete the POI. If the town has more than one of the POI, the card says how many, for example **This town has 3 of this POI.**

When you select a spawn point, the status bar shows its position and direction.

Clicking a bridge deck or ramp selects the bridge and switches to the **Bridge** tool (see [Roads, bridges and towns](tools-roads-bridges-towns.md)).

### Paste copied items

1. Press **Ctrl+V** after copying with **Ctrl+C**.
2. Move the pointer to the place on the map where you want the copy. Red boxes mark prefabs that will be replaced.
3. Press **Q** or **E** to turn it.
4. Click to place it, or press **Esc** to cancel.

You can paste into another project or editor window. Prefabs that are not in the library are skipped. After pasting, the status bar reports how many items were placed, how many were skipped and how many prefabs were replaced.

A copy of a placed POI group clears its whole site, not only the ground under its buildings. The site includes the small gaps between the buildings, and the places where missing pieces were removed. If the site touches another placed group, that whole group is replaced.

### Good to know: Select and move

- **Stopping a drag:** Pressing **Esc** or changing the tool during a drag finishes the move where the item is. Press **Ctrl+Z** to undo it. If another window takes the mouse during a drag, the item goes back to its old place.
- **Height while dragging:** While you drag a prefab, **PgUp** and **PgDn** do nothing. The prefab lands on the ground where you release it. Release the mouse first, then change its height.

## Replace a prefab

You can swap a placed prefab for another one while keeping its direction.

1. Select the prefab and click **Replace…** on its info card.
2. Select the new prefab in the **Prefabs** tab. The info card updates to show it.
3. Click **Replace**. The new prefab faces the same direction as the old one.

Click **Back** or press **Esc** to cancel. Changing the tool or selecting another prefab on the map also cancels.

### Good to know: Replace a prefab

- **Missing old prefab:** If the old prefab is not in the game folder, the editor uses the size saved in the project to centre the new one.
- **Bigger new POI:** The new POI can be bigger than the old one. It then removes every POI whose centre it covers, and the parts on those POIs. The status bar names the POIs it removed. Press **Ctrl+Z** to bring everything back.
- **New street tile:** The POIs on the old street tile stay.
- **Partly overlapping a POI:** If the new POI overlaps another POI but does not cover its centre, that POI stays. The status bar shows a warning.
- **When you cannot replace:** The editor does not replace a prefab if the new one would go past the edge of the map. It also stops if a new POI would overlap a bridge or a building in a placed POI group. If the old POI already overlapped one of these, a new POI that is no bigger is still allowed, unless it covers the centre of that building or bridge piece. A new street tile cannot partly overlap another street tile or overlap a street tile in a placed POI group. The status bar tells you the reason, and nothing changes.
- **Clicking the Prefabs tab directly:** Without clicking **Replace…** first, clicking a prefab in the **Prefabs** tab starts the **Prefabs** tool instead of replacing the selected prefab.

## Multi-select

**Multi-select** (**M**) lets you select and edit several items at the same time. Each group edit is one undo step.

<img src="../images/manual/multi-select.png" alt="Part of a town selected in blue, with a card that says 84 prefabs selected" width="800">

**A:** **Save as group...** on the selection card. **B:** The selected items.

### Select items

- Drag a box around the items you want to select. Each item must be wholly inside the box. For a placed POI group (a set of prefabs placed as one piece), every piece must be inside the box.
- Parts that stand on their own are selected too. A part sitting on a street tile or POI moves with it.
- Hold **Shift** and drag to add more items to the selection.
- Hold **Shift** and click to add or remove one item.
- Click any piece of a placed POI group to pick the whole group.
- Click empty ground to clear the selection.

### Edit or copy the selection

- **Move:** Drag any selected item to move all of them.
- **Turn:** Press **Q** or **E** to turn the selection around its centre. Pressing the other key puts it back.
- **Change height:** Press **PgUp** or **PgDn** to move the prefabs by one block. The status bar shows the new height, or the lowest and highest heights.
- **Remove:** Press **Del**.

To copy and paste the selection, press **Ctrl+C**, then **Ctrl+V**. The copy keeps the spacing, directions and height offsets. Hold **Alt** while placing to turn off snapping to street tiles. The newly placed items stay selected.

### Save a selection as a group

1. Select two or more prefabs.
2. Click **Save as group...** on the selection card.
3. Type a name and click **Save**.

You can find the saved group under **Prefabs > Groups** in any project. Saving a group does not change the map.

### Good to know: Multi-select

- **Heights for street tiles and groups:** Street tiles stay level, and the POIs on them move along with them. A placed POI group keeps its shape and brings its ground with it.
- **Heights for other POIs and spawn points:** Other POIs stay the same number of blocks above or below the ground, also after a turn. Spawn points go on the ground.
- **Map edges and overlaps:** The editor stops a move or turn if a prefab would go outside the map. It also stops a turn if a prefab would overlap a POI outside the selection.
- **Replacing and bridges:** Dropping items replaces the prefabs they cover. A placed POI group clears its whole site, not only the ground under its buildings. While you drag or paste, red boxes mark the prefabs that will be replaced. If a drop is not allowed there, no red boxes show. A drop is stopped if a street tile would partly overlap another street tile, or if the items overlap a bridge. Bridges from the **Bridge** tool (see [Roads, bridges and towns](tools-roads-bridges-towns.md)) or [Stage 4: Highways](stage-4-highways.md) stay in place.
- **Rules when copying and pasting:** The same move and overlap rules apply to a paste. Copying skips pieces of bridges from the **Bridge** tool or Stage 4.

## Ruler

**Ruler** (**K**) measures distance, height change and slope on the map. Using it does not change the map.

<img src="../images/manual/ruler.png" alt="A path measured with Ruler in three parts, each with a label" width="640">

**A:** The length, height change and slope of one part. **B:** The total length.

- Click on the map to add points along a path.
- Double-click or press **Enter** to finish. The path stays on the map until you click again or press **Esc**.
- To measure one straight line, press the mouse button, drag and release.
- Press **Backspace** to remove the last point.
- Press **Esc** to clear the path. Press **Esc** again to return to **Select**.

Each line shows its length, height change and slope. **Total** shows the sum of the lengths.

Lengths are horizontal. Heights come from the nearest terrain cell. Slope is height change divided by length, shown in percent.

## Place prefabs

Use the **Prefabs** tab to browse, filter and place prefabs on your map.

<img src="../images/manual/place-prefab.png" alt="A house ready to be placed in an empty lot of a town, with the Prefabs tab on the right" width="1000">

**A:** The prefab fits itself into the empty lot and faces the street. **B:** The search box, with the filters below it. **C:** The heading of a source section.

1. Open the **Prefabs** tab, or press **I**.
2. Find a prefab. Press **Ctrl+F** to search by name, tag or zone, or filter by category, tier or size.
3. Select the prefab in the list.
4. Move the pointer over the map and press **Q** or **E** to turn the prefab.
5. Click on the map to place it. Press **Esc** to stop placing.

The category list starts on POIs, and also contains **Favourites** and **Groups**. Click the star (**☆**) next to a prefab to make it a favourite.

The tool panel has two settings:

| Setting | What it does | Default |
| --- | --- | --- |
| **Flatten the ground under it** | Flattens the ground beneath the prefab when you place it. | On |
| **Add street furniture to street tiles** | Adds street furniture when you place street tiles. | On |

### Snapping, turning and replacing

- A street tile snaps to the 150 m grid of a nearby street tile.
- A POI or trader snaps to the edges of nearby street tiles.
- Hold **Alt** to place freely, including placing a POI inside a street-tile lot.
- Drop a street tile on the middle of another street tile to replace it. Street tiles cannot overlap.
- To replace a POI, drag a new one over it until the old one turns red, then drop it.
- A POI placed in a street-tile lot faces the street. Press **Q** or **E** to turn it to another side, including while you drag. It stays in the lot and keeps its turn if you drag it to another lot.
- If the POI does not fit after a turn, the status bar says so. If it does not fit a new lot with its current turn, it turns to face the street there.
- A prefab placed next to a road takes the height of the road. The road does not change.
- If the town already has the POI, the map marks its copies there in pink with a white ring, and a label below the POI and the map card say how many there are, for example **Already in this town: 2**. This also works while you drag a POI. It is only a warning, so you can still place the POI. Traders, street tiles and small parts do not count.

### Sections in the prefab list

The prefab list groups prefabs into sections by source: **LocalPrefabs** (your own prefabs, saved by the game's prefab editor in the user data folder), one section for each mod, and **Game**.

- Only **Game** starts open. Each section heading shows how many prefabs match.
- A search opens every section that has matches. Clearing the search brings back the sections that were open before.
- A filter alone does not open a section. Sections with no matches are hidden.
- Click a heading to open or close a section.
- With the keyboard, press **Tab** to move to a heading, **Space** to open it, and **Down** to move to its prefabs.

### Good to know: Place prefabs

- **Placing a building on a hill next to a road:** On a hill, a flat building cannot meet a sloping road level, and **Validate** warns about it. Flatten the site before you place the building. Use the **Flatten** tool (see [Terrain and paint tools](tools-terrain-and-paint.md)) with **Whole metres** on. Drag a large brush along the road and the building site.
- **Same prefab name in several places:** If the same prefab name exists in more than one source, it shows once, in the section of the file that the editor uses. **LocalPrefabs** wins over mods. Mods win over the game. Among mods, the mod that the game loads last wins.
- **Mod sources:** The editor reads mods that have a `ModInfo.xml` file. If you turn off a source in the settings, its section is hidden, and any game prefab that a mod replaced appears under **Game**.

## Traders and spawn points

- **Trader** (**A**): Select a trader in the tool panel or click **Random**, then click on the map to place it.
- With **Spawn points** (**H**), point at an open spot on the map. A preview shows where the player will spawn.

  1. Press **Q** to turn the preview left or **E** to turn it right. Each press turns it by 45 degrees.
  2. Click to add the spawn point. The preview keeps that direction for the next spawn point.

  Drag a placed spawn point to move it. Press **Q** or **E** without a preview to turn the selected spawn point. Press **Del** to remove the selected spawn point.

## Find a placed prefab

The **Placed** tab lists every POI, street tile and part already in your world. Each prefab has a heading showing its name, file name and tier. Under each heading, every copy has a line showing its coordinates and the biome at its centre.

1. Open the **Placed** tab.
2. Type in the search box (or press **Ctrl+F**), and select a category if you want to narrow the list. The map puts a ring around every match, including copies in closed sections.
3. Click a copy to zoom to it. Double-click a copy, or press **Enter**, to select it. Click the crosshair button to zoom to and select it together.

The **Placed** tab uses the same source sections as the prefab list, plus **Not in the game folder** for prefabs that are not installed, for example after you removed a mod. A prefab stays in its mod's section even when you turn that source off.

### Good to know: Find a placed prefab

- Opening and closing sections and keyboard navigation work the same way as in the prefab list. Each heading shows the number of copies that match.
- Point at the biome in a line to see its colour code from `biomes.xml`.
- Closing a section keeps the current copy.
- After you click in the list, **PgUp** and **PgDn** scroll it. Click the map to change the height of the selected prefab with them again. **Del**, **Q** and **E** still act on the prefab selected on the map.

## POI groups

A POI group is a set of prefabs that you place, move and turn as one piece. This includes groups you saved yourself and groups from mods, for example an airport.

### Place a group

<img src="../images/manual/place-poi-group.png" alt="A POI group ready to be placed on the map, with one prefab marked in red" width="800">

**A:** The map card, with ground height, cut and fill. **B:** The group. **C:** A red box marks a prefab that will be replaced.

1. Open the **Prefabs** tab and select **Groups** in the category list.
2. Select a group in the list, or click **Load group from file...** to open an XML file.
3. Move the pointer over the map. The group is centred on the pointer. Press **Q** or **E** to turn it.
4. Check the map card for the ground height, cut and fill (how much ground the group digs away and adds), and how much is under water. Red boxes mark prefabs that will be replaced.
5. Click on the map to place the group.

Press **Esc** to cancel before placing. Press **Ctrl+Z** afterwards to undo the whole placement.

When you place a group, the editor levels the land under it, closes small gaps between pieces and blends the edges. Pieces keep their heights relative to each other. Roads inside the site keep their paint.

### Change a placed group

With **Select**, click any piece of a placed group to select the whole group.

- Dragging, **Q** and **E**, **PgUp** and **PgDn**, and **Del** act on the whole group, together with any prefabs standing on its pieces.
- The info card shows the group's name, size, ground height and number of pieces.
- Click **Ungroup** to separate the pieces into individual prefabs. The land stays level. Press **Ctrl+Z** to put the group back together.
- Press **Ctrl+C** and **Ctrl+V** to copy the group.

### Fix missing pieces

If a placed group has missing pieces, its info card shows how many are missing, along with their names and copy counts.

To replace missing pieces:

1. Click **Replace missing...** on the info card. Each missing prefab gets a row with a list of prefabs of the same type that fit in the space. The most similar one is already selected.
2. Choose a replacement in each list. Type the start of a name to find a prefab, or choose **Leave as it is** to keep the missing one.
3. Click **Replace** to replace all copies in this group.

To remove missing pieces instead, click **Remove missing pieces**. This deletes only the missing pieces and any separate parts standing on them. The group's own parts stay. If every piece in the group is missing, this button is off. Use **Del** instead.

Both actions keep the group's site and level ground. Each action is one undo step.

### Save and share a group

Click **Save as group...** on the card of a placed group, or after selecting two or more prefabs with **Multi-select**.

Bridge pieces, unknown prefabs and spawn points are left out when you save a group.

- A loose POI keeps its height relative to its ground.
- Street tiles stay level.
- Parts on a prefab go with it.
- Pieces of a placed group keep their heights relative to each other.

Right-click a saved group in the list (or press **Shift+F10**) for these actions:

- **Rename...** changes the group's name.
- **Delete...** moves the file to the Recycle Bin. Copies already on the map stay.
- **Show in folder** opens the folder with the XML file so you can share it. The other person needs the same prefabs and can load it with **Load group from file...**.

### Good to know: POI groups

- **Red outline when placing:** If the outline is red, read the reason on the map card or status bar. The group must fit inside the map and stay clear of bridges. To replace a street tile, one of the group's street tiles must cover its centre.
- **Loading from a file:** **Load group from file...** saves a copy in **Documents > Gnostic Groups**. If the group is already in the list, the editor selects it.
- **Missing or turned off prefabs in the list:** Missing or turned off prefabs are listed below the group list and left out when placing. A group with no available pieces cannot be placed.
- **Moving and turning a placed group:** Moving a placed group puts back the old ground and water and uses the ground height at the new place. Turning it in place keeps its height. A moved group clears its whole new site, and red boxes mark the prefabs that will be replaced while you drag it.
- **Turning when something is in the way:** If something blocks a turn in place, drag the group and press **Q** or **E** before you drop it. Press **Esc** during a drag to cancel the move.
- **Hand-edited land and roads beside a group:** Land you changed by hand beside a group, and roads you drew there, follow the ground when you move, raise, lower or delete the group.
- **Replacing a group or one piece:** A new group can replace a whole placed group. To replace one piece with a separate prefab, ungroup or delete the group first.
- **Projects and world folders:** Save a project (`.7dmap`) to keep a group as a group (see [Worlds and projects](worlds-and-projects.md)). In a world folder, and in groups from earlier editor versions, the pieces are separate prefabs.
- **Towns and highways:** [Stage 4: Highways](stage-4-highways.md) treats a placed POI group as one town. The **Town** tool (see [Roads, bridges and towns](tools-roads-bridges-towns.md)) and the stages in [The Generate panel](generate.md) keep clear of group sites.
- **Terrain and town sites:** New terrain from [Stage 1: Terrain](stage-1-terrain.md) leaves a group you placed at its place and height, and blends the ground into its site. [Stage 2: Town sites](stage-2-town-sites.md) can find sites for groups by itself.
