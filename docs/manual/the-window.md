# The window

Learn your way around the editor window, how to move around the map, and where to find layers, messages, themes, settings and help.

## The parts of the window

<img src="../images/manual/window-parts.png" alt="The whole editor window with a finished world on the map" width="1000">

**A:** The ribbon. **B:** The tool panel. **C:** The **Messages** panel. **D:** The status bar. **E:** The mini map. **F:** The side panel. Click the picture to see it larger.

- **Ribbon (top):** Holds the tools in four groups (Navigate, Terrain, Paint and Build), then **Layers**, **Generate**, **Validate**, **Export**, **Package** and **Backup**. In a short window, it shows one row of icons.
- **Tool panel (left of the map):** Shows the settings and buttons of the current tool.
- **Side panel (right):** Holds six tabs, each with an icon above its name: **Prefabs**, **Placed**, **Issues**, **World**, **Generate** and **History**.
- **Status bar (bottom):** Shows the position, height, biome and prefab (a building or structure in the game) under the pointer. It also shows the brush size, world size, latest message and zoom.
- **Mini map:** Show or hide it with **View > Mini Map**.
- **Messages** panel: Sits under the map and is off by default.

Drag the side panel's edge next to the map to change its width. The editor remembers the width, and the panel always leaves room for the map. In a narrower window it can shrink, and it gets its width back later.

To put the side panel on the left, clear **View > Side Panel on the Right**.

The start screen hides the tool panel, side panel and mini map. The editor opens where you closed it, if that screen is still connected.

The editor shows the game's names (**Pine Forest**, **Old West**) instead of file names like `pine_forest` and `oldwest`. A POI (point of interest, a building or place in the game) shows its game name with its file name below. Search finds both, and saved files keep the file names.

## Move around the map

- **Zoom:** Use the mouse wheel, or press **+** and **-**.
- **Whole map:** Press **Home**.
- **Move the map:** Hold the right mouse button and drag. This works with every tool.

## Tool panel and map card

<img src="../images/manual/tool-panel-and-map-card.png" alt="The Mountain range tool panel and its map card" width="480">

**A:** The tool name. **B:** The buttons of the tool. **C:** The arrow that folds the map card.

### Tool panel

These tools have a tool panel: the terrain brushes, **Stamp**, **Mountain range**, **Paint biome**, **Paint radiation**, **Water fill**, **Road**, **Bridge**, **Town**, **Prefabs**, **Trader** and **Camera path**. Other world tools have no tool panel.

In [Land mode](land-mode.md), the Land panel takes the place of the side panel.

The tool's name is at the top of the panel. Point at it to read the full hint. Buttons that build or remove are at the bottom. A grey button cannot do anything now.

Select **View > Tool Panel on the Right** to move the tool panel to the right. The editor remembers this choice. If the side panel is on the same side, the tool panel sits between the side panel and the map.

### Map card

The map card sits at the bottom left of the map and says what to do with the current tool. It shows:

- The tool name and what to do now, with mouse actions in bold.
- The keys to use. A **+** between two keys means hold the first key.
- Facts such as the town plan or the bridge, only when there are any.
- **Right-drag to pan**.

Click the arrow at the top right of the map card to make it small, showing only the name and facts, or click it again to show the full card. This setting is the same for all tools and is remembered.

Use **View > Map Card** to turn the map card on or off in both themes. It is on by default and remembered. When it is off, it is off in Land mode too, along with the facts.

### Good to know: Tool panel and map card

- **Working through the card:** You can click, drag and zoom the map through the map card. Only the arrow uses the mouse.
- **Brushes hide the card:** For a brush, the card goes away after the first stroke that changes something. This also applies to **Brush** and **Erase** in Land mode. The card comes back when you start the editor again.
- **Small windows and maps:** With little room, the card shows only the name and facts, without the arrow. On a small map, it shows only the facts.

## Layers

**Layers** on the ribbon chooses what the map shows.

<img src="../images/manual/poi-tiers.png" alt="The map with every POI coloured by its tier and the POI tiers legend" width="1000">

**A:** **Layers** on the ribbon. **B:** The tier legend.

| Layer | What it shows | Default |
| --- | --- | --- |
| **Hillshade** | Shading of slopes. | On |
| **Biomes** | Biomes on the map. | On |
| **Water** | Water on the map. | On |
| **Roads** | Roads on the map. | On |
| **Radiation** | Radiation on the map. | On |
| **Prefabs (POIs)** | Prefabs and POIs on the map. | On |
| **Prefab detail when zoomed in** | Street tiles (the road blocks that make up towns) and POIs drawn from above: roads, pavements and buildings. | On |
| **Spawn points** | Spawn points (places where players start). | On |
| **World grid** | The 150 m grid where towns snap. Shows when you zoom in far enough. | Off |
| **Dead ends** | Unconnected street tile exits. | Off |
| **Town districts** | Street tiles of built towns coloured by district. | Off |
| **POI tiers** | POIs coloured by difficulty tier (0 to 5). | Off |
| **Repeat POIs** | POIs that are in the same town more than once, marked in pink. | Off |
| **Dim the map (prefabs stand out)** | Dims the map so prefabs stand out. | Off |

The editor remembers **Dead ends**, **Town districts**, **POI tiers** and **Repeat POIs**.

**Dead ends** marks exits of street tiles with no road or street tile in front of them, and exits that face the closed side of the next street tile. It does not mark airport tiles, runways, taxiways, or exits inside their own placed POI group (a set of prefabs placed as one piece). It updates after each edit, so you see dead ends before you validate.

**Town districts** uses grey for no known district. The **Districts** legend lists the districts on the map, and districts with the same colour share a row.

**POI tiers** runs from 0 (easiest) to 5 (hardest), with grey for no known tier. The legend shows a bar and a count for each tier, where the longest bar is the most common tier. Its header shows the total.

**Repeat POIs** marks every copy of a POI that its town has more than once. In an organic town, the centre and the POIs around it count together. Traders, street tiles, small parts and pieces of bridges and tunnels do not count. Copies in other towns or outside towns do not count either. The marks also show when **Prefabs (POIs)** is off.

## Read the messages

The status bar shows only the latest message. When a world is open, the **Messages** panel shows all messages of this session, each with its time and the newest at the bottom. It keeps the last 1,000 messages and is not saved in the project (`.7dmap`).

Show or hide the panel with **View > Messages**, the **Messages** button in the status bar, or **Ctrl+M**. Drag its top edge to change its height. Whether it is open and its height are remembered, and it always leaves room for the map.

The header shows the number of lines, and also the warnings and errors if there are any. Progress uses one line that updates. After a Generate stage, the panel shows the status bar message, then the full status of each stage that changed, starting with the stage name.

| Icon | What it means |
| --- | --- |
| Circle with X | Error (for example, autosave failed). |
| Triangle | Warning. |
| Folder | A load starts or a world is made. |
| Tick in a circle | Finished. |
| Disk | Save, write or autosave. |

Autosave lines are dim and do not replace the message in the status bar.

Click **Copy** to copy all lines. To copy only certain lines, select them first with **Ctrl+click** or **Shift+click**, then click **Copy** or press **Ctrl+C**. Click **Clear** to remove all lines.

### Good to know: Read the messages

- **Scrolling up:** If you scroll up, new messages do not move the list.
- **Keyboard focus:** When you click a line, the panel takes the keys. **Page Up**, **Page Down** and the arrow keys scroll it, and the map keys (**Delete**, **Q**, **E** and tool keys) do nothing on the map. Click the map to use them again.

## Themes and colours

The editor has two themes. **Flat** (the default) uses the ribbon and side panel that this manual describes. **Modern** uses a slim title bar, one row of tools and a side bar with icons. Tools and panels do the same work in both themes.

<img src="../images/manual/modern-theme.png" alt="The editor in the Modern theme, with tools in one row at the top and a side bar on the left" width="1000">

**A:** The side bar with icons. **B:** The error and warning counts. **C:** The toolbar. **D:** The **Side bar** and **Layout** buttons.

To change the theme:

1. Open **Edit > Settings... > Appearance**.
2. Choose **Flat** or **Modern** under **Theme**.
3. Click **Restart now**. The editor asks about unsaved changes before restarting.

To change colours, choose **System** (the default, which follows Windows), **Light** or **Dark** under **Colours**. The colours change at once.

The table below shows how **Modern** differs from **Flat**.

| Part | How it works in Modern |
| --- | --- |
| **Title bar** | Holds the menus, a **Side bar** button to show or hide the side bar, and a **Layout** button. **Layout** controls the side bar on the right, the tool panel on the right, the mini map and the map card. **Map card** there also works in Land mode, where the **View** menu is not available. |
| **Toolbar** | Each tool shows its name, and **Layers** to **Backup** sit at the right. A narrow window first hides the words on those buttons, then hides the names below the tools. A short window always hides the tool names. |
| **Side bar** | Click an icon to open a view, and click the open one to close it. Move the side bar with **View > Side Bar on the Right**. |
| **Status bar** | Shows the number of errors and warnings. Click them to open **Issues**. |

## Settings

Open settings with **Edit > Settings...** or **Ctrl+,**. Sections appear on the left, and each change is saved at once.

Type in **Find a setting** to search all sections, and click a result to go to it. Press **Esc** in the search box to clear it, and press **Esc** again to close the dialog. You can also click **Close**.

| Section | Setting | Default |
| --- | --- | --- |
| **General** | **Autosave every 5 minutes** | On |
| **General** | **Check for updates at start** | On |
| **General** | **Show tips at startup** | On |
| **Game** | Game folder (recent list or **Browse...**) | |
| **Game** | **User data folder** (**Change...**) | |
| **Game** | **World backup folder** (**Change...**) | |
| **Game Link** | Explained on [Game Link](game-link.md) | |
| **Prefabs** | **Use prefabs from Mods** (saved for each game folder) | On |
| **Prefabs** | **Use prefabs from LocalPrefabs** (saved for each game folder) | On |
| **Appearance** | **Language** | **Windows language (English)** |
| **Appearance** | Theme and colours | |

### Change the language

Only English is available now. The manual is in English.

1. Open **Edit > Settings... > Appearance**.
2. Under **Language**, choose **Windows language (English)** or **English**.

Your choice is saved at once. If it changes the editor language, choose **Restart now** or **Later**. Gnostic uses the new language the next time it opens.

### Good to know: Settings

- **Turning a prefab source off:** When a prefab source is off, the generator does not place those prefabs in towns or wilderness, and the prefab and trader lists hide them. With Mods off, **Groups** hides groups from mods.
- **What stays available:** Prefabs that also come with the game stay available. Prefabs already on the map stay on the map.

## Tips, What's new and help

**Quick tip** shows on the start screen when the editor starts. Click **Next tip** for another tip, or click **Close**.

Clear **Show tips at startup** to stop it showing at start. You can open it again with **Help > Quick tips**.

**What's new in Gnostic** shows once after the first installation or an update with new features. When it shows, the quick tip waits for the next start, and **Show tips at startup** does not change this.

It has **Open Back Up World...**, **Full release notes** (which opens the browser) and **Continue**. Open it again with **Help > What's new**.

Use **Help > User manual** to open this manual for your version of the editor. Use **Help > About** to see the version, and press **Ctrl+C** there to copy it.
