# Reference

## Keyboard shortcuts

Press **F1** in the editor to open the **Keyboard Shortcuts** window. Type an action or a key in its search box, for example `save` or `ctrl+s`. Click a category, such as **Brushes**, to see one group.

### Tools

| Key | Tool |
| --- | --- |
| **V** | **Select** |
| **M** | **Multi-select** |
| **J** | **Camera path** |
| **K** | **Ruler** |
| **R** | **Raise** |
| **L** | **Lower** |
| **F** | **Flatten** |
| **S** | **Smooth** |
| **N** | **Roughen** |
| **P** | **Erode** |
| **T** | **Stamp** |
| **X** | **Mountain range** |
| **B** | **Paint biome** |
| **D** | **Paint radiation** |
| **W** | **Water fill** |
| **O** | **Road** |
| **U** | **Bridge** |
| **I** | **Prefabs** |
| **A** | **Trader** |
| **G** | **Town** |
| **H** | **Spawn points** |

### Brushes

| Shortcut | What it does |
| --- | --- |
| **[** and **]** | Make the brush or road eraser smaller or larger. Also works with **Brush** and **Erase** in [Land mode](land-mode.md). |
| **Q** and **E** | Turn the square brush, stamp, prefab or spawn point. |
| **Ctrl+click** | Take the height (**Flatten**) or water level (**Water fill**) from the map. |
| **Shift+drag** | Remove roads or radiation. |
| **Shift+click** | Drain water when using **Water fill**. |

### Placing

| Shortcut | What it does |
| --- | --- |
| **Alt+click** | Place a road point, POI, trader or street tile without snapping. |
| **Alt+drag** | Draw a town off the shared street-tile grid. |

### While you use a tool

| Shortcut | What it does |
| --- | --- |
| **Enter** | Finish a road or ruler path, or build a planned town, bridge or mountain range. |
| **Backspace** | Remove the last point of a road or ruler path. |
| **Del** | Remove the selected item, or the selected point of a camera path. |
| **PgUp** and **PgDn** | Move the selected prefab one block up or down. In a side panel list, they scroll the list instead. |
| **Esc** | Cancel what the tool is doing or clear the ruler. Press it again to go back to **Select**. In **Select**, it clears the selection. |
| **Ctrl+C** and **Ctrl+V** | Copy and paste in **Select** and **Multi-select**. |

### View

| Shortcut | What it does |
| --- | --- |
| **Mouse wheel**, **+** and **-** | Zoom in or out. |
| **Home** | Show the whole map. In a side panel list, it goes to the top of the list instead. |
| **Right-drag** | Move the map with any tool. |
| **Right-click** | Open the map menu (with **Copy teleport command**). |
| **Ctrl+M** | Show or hide the **Messages** panel. |
| **Ctrl+,** | Open **Edit > Settings...**. |

### File

| Shortcut | What it does |
| --- | --- |
| **Ctrl+N** | New world. |
| **Ctrl+O** | Open. |
| **Ctrl+S** | Save. |
| **Ctrl+Shift+S** | Save project as. |
| **Ctrl+E** | Export. |
| **Ctrl+W** | Close the world. |
| **F7** | Validate. |
| **Ctrl+Z** | Undo. |
| **Ctrl+Y** | Redo. |
| **Ctrl+F** | Search the prefabs. When the **Placed** tab is open, it searches the prefabs in your world. |

### Game Link

These shortcuts work with [Game Link](game-link.md).

| Shortcut | What it does |
| --- | --- |
| **Ctrl+Alt+Left** and **Ctrl+Alt+Right** | Teleport to the previous or next stop, when **Enable in-game shortcuts** is on in the **Issues** tab. |
| **Shift+Esc** | Stop a group of pictures, or stop waiting for the game (for the save, the automatic teleport or the rebuild). |

## Words in this manual

| Word | Meaning |
| --- | --- |
| Biome | An area of one type: forest, burnt forest, desert, snow or wasteland. |
| Chunk | A square of 16 by 16 m. The game makes and saves the world in chunks. |
| Deck | The road surface of a bridge. |
| Footing | Ground that the editor raises under the pillars of a bridge. |
| Land shape | The outline of the land: land to the edges, one island, several islands, a peninsula or your own drawing. |
| POI | Point of interest. A building or place that a player can visit. |
| POI group | Several prefabs that you place, move and turn as one piece. |
| Prefab | An object from the game that you can put on the map, such as a POI, a street tile or a part. |
| Project | A `.7dmap` file with the world and all your settings. |
| Ramp | The road from the end of a bridge deck down to the ground. |
| Seed | A number that controls the random choices. The same seed with the same settings gives the same result. |
| Stage | One step in [the Generate panel](generate.md). |
| Stamp | A height map from the game that the editor presses into the ground. |
| Street tile | A 150 m square of town streets. Towns consist of them. |
| Tier | How difficult a POI is, from 0 (easiest) to 5 (hardest). |
| World folder | The folder of files that the game loads. |

## Run stages from the command line

This tool is for developers. `mapeditor-cli` is not in the release download. Build it from the source code in `src/MapEditor.Cli`. Add `--help` after a command to see its options.

`mapeditor-cli generate` runs stages on a saved project that has **Generate** settings. It uses the settings and seeds in the project, and it needs a game install.

```text
mapeditor-cli generate MyMap.7dmap --stages highways,wilderness --out MyMap-New.7dmap
```

| Option | What it does |
| --- | --- |
| `--stages` | Stage names separated by commas: `terrain`, `towns`, `features`, `highways`, `wilderness`, `spawns` or `all`. They run in the order of [the Generate panel](generate.md), whatever order you type. |
| `--seed <number>` | Changes the seed. This works only when you run one stage. With `highways`, it lays new highways and drops the saved road plan. |
| `--out <file.7dmap>` | Saves to another file. Without it, the command replaces the input file. |
| `--export <worldFolder>` | Also exports the world after saving. The folder must be new or empty. |

### Good to know: command line

- **Saved road plans:** `highways` builds the saved road plan if there is one. If `terrain`, `towns` or `features` runs first, that stage clears the plan and `highways` lays new roads.
- **Removed items and bridges:** The command reports which generated items it removes and how many bridges from the **Bridge** tool it can build again. Run any later stages again that you want back.
- **Missing spawn points:** If the world has no spawn points, `new`, `export` and `generate --export` add one on the dry ground nearest the centre. Without dry ground, they show an error and do not write the world folder.
- **Changed chunks on export:** The `export` command does not add to the list of changed chunks that the editor keeps for a rebuild. See [Playtest and rebuild](playtest-and-rebuild.md).

## Report a bug

Open an issue at [https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues). Include the world size, the stage or tool, what happened and what you expected. A screenshot helps.

To add the messages, open the **Messages** panel (**Ctrl+M**), click **Copy**, and paste them into the issue.

If the editor crashed, attach `crash.log` from `%APPDATA%\7D2DMapEditor`.

*This is a fan-made tool. It is not made by or affiliated with The Fun Pimps.*
