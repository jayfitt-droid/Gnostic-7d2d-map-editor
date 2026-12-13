# Gnostic - 7D2D Map Editor

**A Windows map editor for 7 Days to Die. Edit a world the game generated, build one by hand, or generate a complete world in six stages and change any part of it.**

## New in v2.7.1

**Game Link for game 2.x.** Gnostic Game Link 1.3.1 now works with game 2.6, also with Undead Legacy: teleport, pictures, pins, the playtest save and rebuilds. Download the `-game2` file for game 2.6.

## New in v2.7.0

**Plan your roads.** The Highways stage now shows the planned highways, gravel roads and bridges before it builds them. Delete a road, drag a new one from a town or move its route, then click **Build**.

**Game 2.x and Undead Legacy.** Make worlds for game 2.0 to 2.6, with the town layouts of game 2.x. To start, click **Settings > Game Folder > Browse...** and select the folder of your game 2.x install (the folder that contains `Data`). If Undead Legacy is installed in that game, the editor uses its POIs and folders.

**Shape the land.** The new **Mountain range** tool makes mountains, hills or a basin in an area that you draw. The **Erode** brush cuts gullies and slumps steep slopes, or erodes the whole map.

**Biomes by height, and your own sea level.** Paint desert on the coast, forest and burnt forest above it, and snow on the peaks. Set the sea level from 10 m to 150 m.

Also a biome layout you can change on the Terrain card, pictures and pins in the Recent list, projects that remember their game folder, two new **Validate** checks and a districts legend. The [changelog](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/main/CHANGELOG.md) lists every change.

## Features

**Generate**
- Make a complete world in six stages: terrain, town sites, lakes and rivers, highways, wilderness POIs and spawns. Run them all with **Generate all**, or re-roll any stage and keep the rest.
- **Quick world** on the start screen: a playable world in one click.
- One island, a chain of islands or a peninsula, with highway bridges between the islands.
- Or draw your own land with boxes, outlines and a brush, or trace it from a map picture or a heightmap. Then build the terrain from the drawing.
- Plan the roads before you build them: delete, add or reroute any highway or gravel road.
- Eleven presets, or save your own. Town presets, with 12 starters for 6K to 16K maps.

**Terrain**
- Raise, Lower, Flatten, Smooth, Roughen, Erode.
- **Mountain range**: mountains, hills, highland or a basin in an area that you draw.
- Stamps from the game's own `Data/Stamps`, blended the way the world generator does.

**Paint**
- Biomes in the game's colours, radiation and water.
- New worlds can start with one biome or a generated layout of all biomes (forest or wasteland in the middle, rings or a line), or bands by height. Change the layout later on the Terrain card.
- Set the sea level from 10 m to 150 m.
- New worlds can be land to the edges, one island, several islands or a peninsula.

**Roads**
- Asphalt or gravel, any width. The ground under them is graded.
- Roads snap to each other and to straight lines. Presets match the game's highways and country roads.
- Draw your own bridges, with ramps to the ground and car wrecks on the deck.

**Prefabs, towns and spawns**
- Browse the game's POIs, mod POIs and your own `LocalPrefabs` with pictures, tiers and filters. Mark favourites.
- Search the POIs in your world. Each match gets a ring on the map, and a click zooms to it.
- Place, move, turn, raise and replace POIs, traders and street tiles. They snap to street tiles and sit level with the road.
- Select a group of POIs, traders, street tiles and spawns in a box, and move, turn, raise or delete them together.
- Copy and paste a POI, a spawn or a whole group, also into another project.
- Draw a whole town on the 150 m street-tile grid.
- Place player spawn points.

**Play-test in the game**
- Install the optional Gnostic Game Link 1.3.1 mod. Then start or open the playtest save from Export, teleport to any spot or issue, step through the traders, spawns or towns, add a waypoint to a POI, take pictures of POIs from above, drop `pin` notes in the game, and see your player and trail on the map.
- **Rebuild the changed chunks in the open save** changes your save. Game Link makes a backup of the save first. The Game Link page explains how to restore it. Use the playtest save when you can.

**Safe to use**
- Undo and redo for every edit.
- A History tab with every edit, save and export. Click an entry to go to it, or undo back to it.
- Projects (`.7dmap`) save in about a second. Autosave every 5 minutes, with recovery after a crash.
- **Validate** (F7) finds overlapping or flooded POIs, missing traders or spawns, prefabs off the map, POIs that don't meet their road, bridge problems, street tiles with no road, water that shows over dry ground, and spawns far from the first trader.
- Export writes all files first and only then replaces the old ones, so a failed export never breaks a world.

**Easy to learn**
- Two layouts: Flat (ribbon, palette, brush sliders and status bar) and Modern (one row of tools and a side bar). Both have light and dark modes: follow Windows, or pick one.
- Guided tours in the Help menu, a Ruler (K) for length and slope, and world statistics on the World tab.
- Export the whole map as a PNG picture.
- Package your maps and their custom prefabs as a mod zip to share.
- A Messages panel (Ctrl+M) with all the status messages of the session.
- A full [user manual](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/v2.7.1/docs/USER-MANUAL.md).

---

## Requirements

- Windows 10 or 11 (64-bit)
- 7 Days to Die, version 3.x or 2.x (also Undead Legacy). Game Link works with version 3.4 and 2.6.

The editor reads stamps, prefabs and biome colours from your own copy of the game. It does not include game files.

---

## Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If a rebuild moves or deletes the POI of an active clear quest, the quest can fail when the save loads. Finish or drop the quests in the area before a rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## Install

Download one of these files from GitHub. The links always get the latest version.

- **[Gnostic-7D2DMapEditor-win-Setup.exe](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest/download/Gnostic-7D2DMapEditor-win-Setup.exe)** – installs for your Windows user. It does not need administrator rights.
- **[Gnostic-7D2DMapEditor-win-Portable.zip](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/latest/download/Gnostic-7D2DMapEditor-win-Portable.zip)** – does not install. Unzip it and run `Gnostic - 7D2D Map Editor.exe`.

Older versions and the release notes are on the [releases page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases).

The installed version updates itself from **Help > Check for Updates**.

The editor finds the game through Steam. If it can't, use **Settings > Game Folder** and pick the folder that contains `Data`.

**Windows SmartScreen** can show "Windows protected your PC", because the editor is not signed. Click **More info**, then **Run anyway**.

---

## Quick start

1. On the start screen, click **Make world** for a quick world, **New world...** (Ctrl+N), or **Open...** (Ctrl+O) for an existing world's `map_info.xml` or `dtm.raw`.
2. Use the tools, the **Generate** panel, or both.
3. **Save** (Ctrl+S) as a `.7dmap` project while you work.
4. **Export** (Ctrl+E) into the game's `GeneratedWorlds` folder.
5. Start a **new game** on the world.

Press **F1** in the editor for the keyboard shortcuts. The [user manual](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/v2.7.1/docs/USER-MANUAL.md) explains every tool, with example workflows.

---

## Bugs and feedback

To report a bug, use the [bug report form](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/new?template=bug_report.yml) on GitHub. The form asks for the details we need to find the problem. For an idea, use the [feature request form](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/new?template=feature_request.yml).

No GitHub account? Post in the comments with the editor version (**Help > About**), the world size, the tool or stage that you used, and what happened. We copy each report to GitHub and reply with its link. If the editor crashed, attach `crash.log` from `%APPDATA%\7D2DMapEditor`.

## Support my work

The editor is free, and I build it in my spare time. If it saves you time or helps you make a world you like, you can buy me a coffee on [Ko-fi](https://ko-fi.com/jayfitt). Thank you!

---

*This is a fan-made tool. It is not made by or affiliated with The Fun Pimps.*
