# Gnostic - 7D2D Map Editor

A Windows editor for 7 Days to Die worlds. You can open a world the game generated and change it, or build a new one from scratch. The editor writes a world folder the game loads directly, with no mod needed: `dtm.raw`, `biomes.png`, `splat3.png`, `splat4.png`, `radiation.png`, `prefabs.xml`, `spawnpoints.xml`, `map_info.xml` and `main.ttw`.

Game assets (stamps, prefabs, biome colours, `rwgmixer.xml`) are read from your own install and never shipped with the editor. This is a fan-made tool and is not made by or affiliated with The Fun Pimps.

## Install

Download `Gnostic-7D2DMapEditor-win-Setup.exe` from the [latest release](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest) and run it. It installs for your Windows user only, so it needs no administrator rights. Setup adds Start menu and desktop shortcuts and lets you open `.7dmap` projects from File Explorer. To run without installing, unzip `Gnostic-7D2DMapEditor-win-Portable.zip` instead. Installed copies can update themselves from **Help > Check for Updates**.

It needs Windows 10 or 11 (64-bit) and a copy of 7 Days to Die (v3.x).

What changed in each version is in the [changelog](CHANGELOG.md).

Use **Generate all** to make a world in one run, or run each stage yourself. The [user manual](docs/USER-MANUAL.md) explains every tool and each stage of the Generate panel.

## Gnostic Game Link (optional)

Gnostic Game Link connects the editor to 7 Days to Die 3.4 or 2.6 on the same PC. It also works with Undead Legacy on 2.6. Use it to teleport, check validation issues one by one, show your player on the editor map, jump the editor map to your place from the game, add a temporary waypoint to a POI, take raised overview pictures of POIs, map spots, and validation issues, or collect playtest pins from the game. This editor works with Gnostic Game Link 1.2.0 or later. Install 1.6.0 for all features on both game versions, including camera flights and the comparison of loaded POIs with the exported world.

After export, start or continue the playtest save at the centre of the editor map view. You can also rebuild the changed chunks in the open save. [Open the world in the game](docs/manual/playtest-and-rebuild.md#open-the-world-in-the-game) · [Rebuild changed chunks in the open save](docs/manual/playtest-and-rebuild.md#rebuild-changed-chunks-in-the-open-save)

1. Close the game. Download `GnosticGameLink-1.6.0.zip` for game 3.4 or `GnosticGameLink-1.6.0-game2.zip` for game 2.6 from the editor's [release page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest).
2. Extract the `GnosticGameLink` folder into `%AppData%\7DaysToDie\Mods`. Create the `Mods` folder if you need it.
3. Start the game with Easy Anti-Cheat (EAC) off. Play in single-player or host the game on this PC.

Keep the same world open in the game and the editor. [Use Gnostic Game Link](docs/manual/game-link.md).

Your own tools can use Game Link too. The [developer guide](docs/GAME-LINK.md) describes the protocol.

## First run

The editor looks for the game through Steam. If it can't find it, use **Edit > Game Folder** and pick the folder that contains `Data`. Biome colours, prefabs and stamps load from there.

## Using it

The window is laid out like Microsoft Paint:

| Area | What it holds |
|---|---|
| **Ribbon** | Tools in groups (Navigate, Terrain, Paint and Build), **Layers** (what the map shows), and the **Generate**, **Validate**, **Export**, **Package** and **Backup** buttons. In a short window, the Flat ribbon becomes one row of icons. |
| **Tool panel** | The settings and buttons of the tool that you use, at the left of the map (**View > Tool Panel on the Right** moves it): brushes, **Mountain range**, **Road**, **Bridge** (**Rebuild all** asks first), **Town**, **Prefabs**, **Trader** and **Camera path** |
| **Map card** | What to do now, the keys for it, and facts about the plan or the pick, at the bottom left of the map. Its arrow makes it smaller, and **View > Map Card** turns it off. For a brush, it goes away after your first stroke. For the other tools, it stays |
| **Side panel** | The **Prefabs** browser, the **Placed** list (search the prefabs in your world; double-click one to find and select it), validation **Issues** (double-click one to jump to it) and live **World** statistics for terrain, roads, POIs and more. At the right of the map (**View > Side Panel on the Right** moves it) |
| **Status bar** | Cursor position (game coordinates, height, biome, prefab), brush size, world size, messages and zoom |

**Edit > Settings... > Appearance** switches between **Flat**, the layout above, and **Modern**, with the menus in a slim title bar, one row of named tools and a side bar you can put on either side.
Both layouts offer **System**, **Light**, and **Dark** colours.

The usual workflow:

1. **New World** (Ctrl+N) or **Open** (Ctrl+O) a project, or a world's `dtm.raw` or `map_info.xml`. **File > Open World Folder** opens a folder directly.
   To keep a project or world at the top of **Recent**, right-click its entry on the start screen and choose **Pin to Recent**.
2. For a new world, choose a **Preset** and click **Create & Generate** to run the generation stages, or click **Create blank** to run them yourself. Shape the terrain with Raise, Lower, Flatten, Smooth, Roughen, Erode, Stamp and Mountain range. Paint biomes, radiation and water. Draw roads and bridges. Place POIs, street tiles, whole towns and spawn points. Or let the **Generate** panel make the whole world, and change any part of it with the tools.
3. **Save** (Ctrl+S) your work as a `.7dmap` project. A project keeps everything and saves in about a second. Each editor window also autosaves every 5 minutes. At startup, the editor offers to recover unsaved work from a window that is no longer open.
4. **Export** (Ctrl+E) checks the world, then writes a world folder. Export to the game's `GeneratedWorlds` folder and the world shows up under New Game. **File > Export Map Image** saves a PNG of the whole map, north up, with no UI, for sharing your world. Some issues have a **Fix** button (level the road beside a POI, move a spawn out of the water), as one undo step. **Teleport list** in the Issues tab saves a teleport command for each issue Validate finds and each issue you fixed, so you can check them in the game one by one. **Package** zips one or more exported maps and the prefabs they use from LocalPrefabs as a mod, ready to share.

To draw your own coast, choose **Draw your own** under **New World > Land shape**. Click **Start drawing land**. Drag rectangles to place land, or hold **Alt** and drag to cut out water. Import a guide picture and click **Trace...** to find its land automatically. Press **Ctrl+S** to save the drawing as a project. Reopen that project to continue in Land mode. Click **Build World** to make the terrain and biomes.

The **Select** tool (V) picks up POIs, traders, street tiles and spawn points: click one to select it and see its details, drag it to move it, Q/E to turn it, PgUp/PgDn to raise or lower it, Del to remove it. Right drag to pan the map. The Prefabs and Spawn tools can still select things too.

The info card shows the selected prefab's picture, tier and details. To swap it for another prefab, press **Replace…** on the card and pick the new one in the browser: the card shows it as the replacement. Press **Replace** to swap it in, or **Back** (Esc) to return. Click the ☆ beside a prefab in the browser, or on the card, to make it a favourite; **Favourites** in the browser's category list shows them.

**New World** can paint one biome over the whole map, or generate a layout of all biomes the way the game's world generator does: pick where they start (forest or wasteland in the middle, a ring, two rings, or a line) and each biome's share of the map. A world with several islands can also have **one biome per island**: forest at the start, harder biomes farther out, for a sense of progression, with each biome's land close to its share. The same seed gives the same layout. As in the game, a biome in the middle keeps off the map's edges, so it can end up a little under its share. You can repaint biomes afterwards as usual. Select **By height** to paint biome bands when you generate the terrain.

The **Generate** panel makes a complete world in six stages, the way the game's world generator does: terrain, town sites, lakes and rivers, highways, wilderness POIs and spawns. Re-roll any stage with a new seed and the rest stay as they are; each run is one undo step. Draw a **Keep area** around the parts you like, and no stage changes anything there. A new world can be land to the edges, one island, a chain of islands or a peninsula, and the Highways stage can join islands with bridges. Eleven built-in presets (Big cities, Frontier, Rugged, Waterways and more) change the game's numbers for your world size, or save your own. The [user manual](docs/manual/generate.md) explains each stage.

The editor shows the game's own names, such as Pine Forest and Old West, for biomes, towns, traders and POIs. Search finds a POI by its game name or its file name.

**Roads** snap as you draw. Click near the end of any road to carry it on: the new road starts there with the same surface and width, and its first segment snaps to the old road's heading. A segment within 5° of north, south, east or west snaps straight. Hold Alt to draw freely. The **Preset** list in the Road tool panel sets common sizes: Highway (18 m) and Country road (9 m gravel) match RWG's roads.

The **Bridge** tool (U) builds your own bridge over the sea, a river or a valley: click the start and the end, then press Enter. The preview shows where each ramp will run, with its length and grade, in orange if it's steeper than 6% or doesn't reach the ground, and names the town or POI a ramp stops at. You get the game's bridge sections, footings, car wrecks on the deck, and a ramp road from each end down to the ground. Select a bridge to move it, make it longer or shorter, change its deck height or delete it; the ground comes back as it was. Validate checks every bridge for steps, steep approaches and the room underneath.

**Towns** can be adjusted before you build them. Drag the box's edges or corners to resize it in 150 m tiles, and click a green link road to turn it off (click the dashed line to bring it back).

**POI groups** from installed mods appear under **Prefabs > Groups**. You can also open a group XML file. Turn the layout with Q/E and click to place its pieces and level the site in one undo step.

**Street tiles** snap to the 150 m grid of a street tile nearby (**Layers > World grid** shows the world's grid, where towns go), so their streets line up. Away from other tiles they go where you put them. Hold Alt to place one freely beside a tile. Tiles can't overlap: drop one over another tile's middle to replace it (and what's on it), or anywhere else clear of tiles.

**Layers > Town districts** colours the street tiles in built towns by district and shows a legend. The layer is off by default. While the Town tool has a plan, the legend also shows the number of tiles in each district.

**POIs** and traders snap to the edges of street tiles: against a tile's side, flush with it from inside, or lined up with its sides. Drag a POI over another until the ghost covers its middle and that POI turns red: dropping there replaces it. A POI dropped in a street tile's lot faces the street; Q/E turns it to any other side and it stays in the lot, and it keeps that turn when dragged to another lot.

Placing a POI, trader or street tile never changes the roads you drew. One placed against a road takes the road's height, so they meet level; the ground around it still blends in, easing off beside roads.

Drawn roads level their flat stretches to whole metres, the height prefabs sit at, so a POI beside the road meets it with no lip. On hilly ground a flat building can't meet a sloping road level, and placing one there warns you. To fix it, **flatten first**: with the Flatten tool (Whole metres on), drag a large brush along the road and the ground on both sides where the building will go, then place it. The road and the building end up at the same whole metre, with a gentle ramp at the edge of the flattened area. The Issues panel lists any POI, trader or street tile that doesn't meet its road level.

The **Trader** tool (A) places a trader: pick one in the tool panel or click **Random**.

A world opened from a folder saves straight back to that folder with Ctrl+S, as before. Saved games keep the chunks they've already generated, so start a **new game** to see your changes everywhere.

### Keyboard shortcuts

| Key | Action |
|---|---|
| V, R, L, F, S, N, P, T, X | Select, Raise, Lower, Flatten, Smooth, Roughen, Erode, Stamp, Mountain range |
| K | Ruler (distance, height change, and slope) |
| B, D, W | Paint biome, Paint radiation, Water fill |
| O, U, I, A, G, H | Road, Bridge, Prefabs, Trader, Town, Spawn points |
| [ and ] | Smaller or larger brush |
| Q and E | Turn (square brush, stamp, prefab, spawn) |
| Ctrl+click | Sample height (Flatten) or water level (Water) |
| Shift+drag | Erase roads or radiation |
| Alt+click | Place a road point, POI, trader or street tile without snapping |
| Enter, Backspace | Finish, or undo a point (roads, towns, ruler) |
| Esc | Cancel what the tool is doing; press again to go back to Select; in Select, clear the selection |
| Del, PgUp, PgDn | Delete the selected prefab, or raise or lower it one block |
| Wheel, + and -, Home | Zoom, fit to window |
| Right drag | Pan with any tool |
| Right-click | Map menu: copy a teleport command for that spot, for the game's console |
| Ctrl+Z, Ctrl+Y | Undo, redo |
| Ctrl+C, Ctrl+V | Copy or paste items in Select and Multi-select |
| Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S, Ctrl+E | New, open, save, save project as, export |
| Ctrl+F | Search the Prefabs browser, or the Placed list when it's open |
| F7, F1 | Validate, show shortcuts |

## How it works

A 7D2D world is a folder of files the game reads on first load. The editor writes those files itself and reimplements the generator's behaviour, such as stamp blending, road grading, prefab heights and town layout. It does not copy game code.

## Build from source

The full source is in this repository, and each release has a tag, such as `v2.2.0`. You don't need the game to build the editor. To change the code, read [CONTRIBUTING.md](CONTRIBUTING.md) first.

### What you need

- Windows 10 or 11 (64-bit)
- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), version 10.0.100 or later
- [Git](https://git-scm.com/)
- An internet connection for the first build, which downloads the NuGet packages

### Get the source

Open a terminal and run these commands. Use the tag of the version you want, or leave out `git checkout` to build the latest code.

```
git clone https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor.git
cd Gnostic-7d2d-map-editor
git checkout v2.3.0
```

### Build the editor

```
dotnet build src/MapEditor.App -c Release
```

The program is `src\MapEditor.App\bin\Release\net10.0-windows\Gnostic.exe`.

To run the tests:

```
dotnet test MapEditor.slnx -c Release
```

### Make a standalone copy

This copy includes .NET, so it runs on a PC that doesn't have .NET installed.

```
dotnet publish src/MapEditor.App -c Release -r win-x64 --self-contained -p:Version=2.2.0 -o out/publish
```

The program is `out\publish\Gnostic.exe`.

### Make the installer and portable zip

This is the script that builds the files on the releases page. It runs the tests first.

```
powershell -ExecutionPolicy Bypass -File build/release.ps1 -Version 2.2.0
```

The files are in `out\releases`.

### Build the Game Link mod

Use Windows with the .NET Framework 4.8 Developer Pack. To build both packages, install 7 Days to Die 3.4 and vanilla 2.6 in separate folders. Run the script once for each game folder. You can keep your usual game folder in `mod/GnosticGameLink/game-path.local.txt`, a file Git ignores.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File mod/GnosticGameLink/build.ps1 -GamePath "<game 3.4 install folder>"
powershell -NoProfile -ExecutionPolicy Bypass -File mod/GnosticGameLink/build.ps1 -GamePath "<vanilla game 2.6 install folder>"
```

The script writes `GnosticGameLink-<version>.zip` for game 3.x and `GnosticGameLink-<version>-game2.zip` for game 2.6 to `mod/GnosticGameLink/dist`. To copy one build to `%AppData%\7DaysToDie\Mods`, close the game and add `-Install` to its build command.

If you play both versions, give game 2.6 a separate user data folder (for example, with a Mod Launcher install) and extract its build into that folder's `Mods` folder.

### Where the code is

`src/MapEditor.App` is the editor, `src/MapEditor.Core` the world model, files and generator, and `src/MapEditor.Cli` a command-line tool for testing and scripting.

## License

Gnostic - 7D2D Map Editor is free software under the [GNU General Public License v3.0](LICENSE). You may use, change and share it; if you share a changed version, it must be under the same license, with its source.

## Feedback

Found a bug or have an idea? Open an [issue](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues).

## Support my work

The editor is free, and I build it in my spare time. If it saves you time or helps you make a world you like, you can buy me a coffee on [Ko-fi](https://ko-fi.com/jayfitt). Thank you!
