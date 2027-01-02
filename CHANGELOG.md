# Changelog

What changed in each release of Gnostic - 7D2D Map Editor, newest first. Downloads are on the [releases page](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases). Installed copies update from **Help > Check for Updates**.

## v2.11.0 (2027-01-02)

This full release has all the changes since v2.10.0, with the changes from the release candidates ([rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.11.0-rc.1) and [rc.2](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.11.0-rc.2)). Copies of v2.10.0 update to this version from **Help > Check for Updates**.

**Projects that you save in this version do not open in v2.10.0 or older.** Projects from older versions open in this version. Keep a copy of a project if you want to go back.

**Gnostic Game Link did not change.** It is still 1.6.0. If you have that version, you do not have to install it again.

### New

- **Mountain tunnels.** The **Mountain range** tool can now put a mountain over a road, with a tunnel for the road. Trace an area that a built road crosses. Then set **Where a road goes through** to **Tunnel**. The preview shows each tunnel, and the panel says why a road gets a road cut and not a tunnel. When you delete a tunnel, you can keep the road in an open valley or close the mountain. Use **Package Maps** to share a map with tunnels, because the tunnel files are not in the world folder. In a long, straight tunnel, the game shows a wall of rock ahead. It moves back when you come near, so you can drive on. ([#584](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/584), [#1005](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1005), [#1049](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1049))
- **Keep areas.** Draw a rectangle or an outline around a part of the map that you like. No **Generate** stage changes the ground, water, biomes, roads, POIs or spawn points in it. New ground blends into the edge, and new roads join the roads in the area. Open **Keep areas** at the top of the **Generate** panel to draw one. ([#1006](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1006))
- **Avoid repeat POIs.** With this new check box in the **Town** tool and in Town sites, a town uses a POI again only when no other POI fits. It is off by default. Large towns can still have some repeats. ([#1061](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1061))
- **See repeat POIs.** When you place or drag a POI, the map marks its copies in the same town in pink. **Layers > Repeat POIs** marks all repeats on the map. The info card of a POI also gives the number. ([#1055](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1055))
- **Side slope for mountain ranges.** The new **Side slope** slider sets how steep the ground beside a built road can be, from 33° to 75°. A higher value gives a narrower pass. ([#986](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/986))
- **Language setting.** **Settings > Appearance** has a **Language** list. Only English is available now. Other languages come in later versions. ([#995](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/995))

### Changes

- You cannot draw a town over another town or an asphalt road. **Build** is grey, and a warning says what is in the way. The manual tells you how to replace an organic town. ([#1036](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1036))
- When a town would make a steep bank beside a POI, a warning names the POI. The map shows the POI with a red outline before you build. ([#1082](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1082))
- **Mountain range** warns you when the range changes the ground under a planned road. ([#987](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/987))
- When you select a path in the **Camera path** tool, the map moves to show the whole path. ([#989](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/989))
- When you make or open a world, the **Generate** panel opens on **Terrain**. ([#990](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/990))
- **New World**, **Draw your own land...** and **Quick world** always start with the **Game defaults** preset. A preset box shows **Choose a preset** when the editor does not know the preset. ([#991](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/991))
- **Replace** removes the POIs whose centre the new POI covers, and the status bar names them. It refuses a POI that would cross the edge of the map or overlap a bridge or a POI group. ([#998](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/998))
- Previews of organic towns use much less memory on large maps. In our test on a 16k map, five previews used about 0.9 GB. Before, they used 4.7 GB. ([#962](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/962))

### Fixes

- The **Prefabs** list could stop when you scrolled, and the editor then used the CPU all the time. The **Placed** and **History** lists had the same problem. This problem was also in v2.9.0 and v2.10.0. ([#1115](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1115))
- A new town buried or exposed POIs that stood beside it. These POIs now keep their own ground. ([#1082](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1082))
- After you removed features and wilderness POIs, a hollow or a step could stay beside a town at a lake, river, canyon or crater. In rare cases, a small step can still stay. ([#1037](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1037))
- After you removed highways or a bridge, a POI that you turned or moved could lose its level ground. ([#975](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/975))
- Some towns had no street that a road could join. Each new town now has at least one street that leads out. Towns that are already built do not change. ([#1056](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1056), [#1063](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1063))
- The **Town** tool gave the warning "No road within 2 km" with a road beside the town. ([#1042](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1042))
- After **Erode Whole Map**, **Repaint biomes** or a biome **Re-roll**, a town that you drew but did not build kept its old plan. ([#999](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/999))
- After you changed a POI or street tile and loaded the game data again, new towns used its old entrances and streets. ([#959](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/959))
- After **Import Heightmap**, a bridge ramp on a street of an organic town could lose its road. ([#977](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/977))
- The editor used a POI with "bridge" in its name as a bridge, for example a pub with the name St Bridget's. It corrects older projects when you open them. ([#976](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/976))
- On airport tiles from a mod, the map showed streets that are not there. ([#1000](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1000))
- During the wait for the game, **Change...** in Settings did nothing and **Shift+Esc** could stop working. **Shift+Esc** now always stops the wait. When the game closes, the wait ends after about 10 seconds. ([#988](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/988))
- **Home**, **+** and **-** did nothing on the map after a click on a tool. ([#961](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/961))
- The question about a new version could open on top of another dialog. ([#960](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/960))
- In **Settings > Game**, the **Enter** key did not select a game folder in the list. ([#1017](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1017))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- A road can start with a step of 1 m at the edge of a town on sloping ground. To repair it, smooth the ground there. ([#973](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/973))
- A street tile less than about 4 m from a bridge ramp can leave a step of 1.5 to 3 m between them. Leave more space between a town and a ramp. ([#972](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/972))
- Tunnels on diagonal roads: in a very steep mountain, a tunnel entrance can cut away a large part of the mountain. This is rare, and happens mostly when the road is at about 45°. To repair it, undo, move the road a little or set a lower **Side slope**, and build the range again. ([#1124](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1124))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.11.0-rc.2 (2026-12-31)

The second release candidate for v2.11.0. It has all the changes in [v2.11.0-rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.11.0-rc.1), and these changes. Only copies of a test version update to it. To try it, download it from the releases page.

**Projects that you save in this version do not open in v2.10.0 or older.** They open in v2.11.0-rc.1.

**Gnostic Game Link did not change.** It is still 1.6.0. If you have that version, you do not have to install it again.

### Changes

- In the **Mountain range** tool, the two choices for **Where a road goes through** have new names: **Road cut** and **Tunnel**. Before, they were **Keep a gap** and **Make a tunnel**. ([#584](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/584))

### Fixes

- A town in a Keep area got no roads if it had no road out of the area. Now **Plan roads** and **Highways** make a way through the area from each blocked street, if there is room. The new roads go around everything that stands in the area. If a town still gets no road, **Messages** tells you why. ([#1112](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1112))
- The **Prefabs** list could stop when you scrolled, and the editor then used the CPU all the time. The **Placed** and **History** lists had the same problem. This problem was also in v2.9.0 and v2.10.0. ([#1115](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1115))
- A mountain tunnel at an angle to the map grid could have a long cut in the rock beside its entrance. The cut is now short. ([#584](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/584))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- A road can start with a step of 1 m at the edge of a town on sloping ground. To repair it, smooth the ground there. ([#973](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/973))
- A street tile less than about 4 m from a bridge ramp can leave a step of 1.5 to 3 m between them. Leave more space between a town and a ramp. ([#972](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/972))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.11.0-rc.1 (2026-12-31)

A release candidate for v2.11.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**Projects that you save in this version do not open in v2.10.0 or older.** Projects from older versions open in this version. Keep a copy of a project if you want to go back.

**Gnostic Game Link did not change.** It is still 1.6.0. If you have that version, you do not have to install it again.

### New

- **Mountain tunnels.** The **Mountain range** tool can now put a mountain over a road, with a tunnel for the road. Trace an area that a built road crosses. Then set **Where a road goes through** to **Tunnel**. The preview shows each tunnel, and the panel says why a road gets a road cut and not a tunnel. When you delete a tunnel, you can keep the road in an open valley or close the mountain. Use **Package Maps** to share a map with tunnels, because the tunnel files are not in the world folder. In a long, straight tunnel, the game shows a wall of rock ahead. It moves back when you come near, so you can drive on. ([#584](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/584), [#1005](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1005), [#1049](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1049))
- **Keep areas.** Draw a rectangle or an outline around a part of the map that you like. No **Generate** stage changes the ground, water, biomes, roads, POIs or spawn points in it. New ground blends into the edge, and new roads join the roads in the area. Open **Keep areas** at the top of the **Generate** panel to draw one. ([#1006](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1006))
- **Avoid repeat POIs.** With this new check box in the **Town** tool and in Town sites, a town uses a POI again only when no other POI fits. It is off by default. Large towns can still have some repeats. ([#1061](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1061))
- **See repeat POIs.** When you place or drag a POI, the map marks its copies in the same town in pink. **Layers > Repeat POIs** marks all repeats on the map. The info card of a POI also gives the number. ([#1055](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1055))
- **Side slope for mountain ranges.** The new **Side slope** slider sets how steep the ground beside a built road can be, from 33° to 75°. A higher value gives a narrower pass. ([#986](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/986))
- **Language setting.** **Settings > Appearance** has a **Language** list. Only English is available now. Other languages come in later versions. ([#995](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/995))

### Changes

- You cannot draw a town over another town or an asphalt road. **Build** is grey, and a warning says what is in the way. The manual tells you how to replace an organic town. ([#1036](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1036))
- When a town would make a steep bank beside a POI, a warning names the POI. The map shows the POI with a red outline before you build. ([#1082](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1082))
- **Mountain range** warns you when the range changes the ground under a planned road. ([#987](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/987))
- When you select a path in the **Camera path** tool, the map moves to show the whole path. ([#989](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/989))
- When you make or open a world, the **Generate** panel opens on **Terrain**. ([#990](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/990))
- **New World**, **Draw your own land...** and **Quick world** always start with the **Game defaults** preset. A preset box shows **Choose a preset** when the editor does not know the preset. ([#991](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/991))
- **Replace** removes the POIs whose centre the new POI covers, and the status bar names them. It refuses a POI that would cross the edge of the map or overlap a bridge or a POI group. ([#998](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/998))
- Previews of organic towns use much less memory on large maps. In our test on a 16k map, five previews used about 0.9 GB. Before, they used 4.7 GB. ([#962](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/962))

### Fixes

- A new town buried or exposed POIs that stood beside it. These POIs now keep their own ground. ([#1082](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1082))
- After you removed features and wilderness POIs, a hollow or a step could stay beside a town at a lake, river, canyon or crater. In rare cases, a small step can still stay. ([#1037](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1037))
- After you removed highways or a bridge, a POI that you turned or moved could lose its level ground. ([#975](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/975))
- Some towns had no street that a road could join. Each new town now has at least one street that leads out. Towns that are already built do not change. ([#1056](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1056), [#1063](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1063))
- The **Town** tool gave the warning "No road within 2 km" with a road beside the town. ([#1042](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1042))
- After **Erode Whole Map**, **Repaint biomes** or a biome **Re-roll**, a town that you drew but did not build kept its old plan. ([#999](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/999))
- After you changed a POI or street tile and loaded the game data again, new towns used its old entrances and streets. ([#959](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/959))
- After **Import Heightmap**, a bridge ramp on a street of an organic town could lose its road. ([#977](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/977))
- The editor used a POI with "bridge" in its name as a bridge, for example a pub with the name St Bridget's. It corrects older projects when you open them. ([#976](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/976))
- On airport tiles from a mod, the map showed streets that are not there. ([#1000](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1000))
- During the wait for the game, **Change...** in Settings did nothing and **Shift+Esc** could stop working. **Shift+Esc** now always stops the wait. When the game closes, the wait ends after about 10 seconds. ([#988](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/988))
- **Home**, **+** and **-** did nothing on the map after a click on a tool. ([#961](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/961))
- The question about a new version could open on top of another dialog. ([#960](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/960))
- In **Settings > Game**, the **Enter** key did not select a game folder in the list. ([#1017](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/1017))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- A road can start with a step of 1 m at the edge of a town on sloping ground. To repair it, smooth the ground there. ([#973](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/973))
- A street tile less than about 4 m from a bridge ramp can leave a step of 1.5 to 3 m between them. Leave more space between a town and a ramp. ([#972](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/972))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.10.0 (2026-12-27)

This full release has all the changes since v2.9.0, with the changes from the release candidate ([rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.10.0-rc.1)). Copies of v2.9.0 update to this version from **Help > Check for Updates**.

**Projects that you save in this version do not open in v2.9.0 or older.** Projects from older versions open in this version. Keep a copy of a project if you want to go back.

**Gnostic Game Link did not change.** It is still 1.6.0. If you have that version, you do not have to install it again.

### New

- **Organic towns.** A town can now have a small centre of street tiles, with curved streets and more POIs around it. The streets follow the ground. Each POI outside the centre gets level ground and a road to its drive or car park. To draw one, select **Organic town** in the **Township** list of the **Town** tool. To get them from the generator, turn on **Organic towns** in the Town sites stage. Each town with enough free land then has an even chance to be organic. The option is off by default. ([#699](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/699))
- **More than one camera path.** A project can have several camera paths, each with its own points, height and speed. Use **New**, **Rename** and **Delete** beside the **Path** list. **Play in game** flies the selected path. Click a grey line on the map to select that path. ([#680](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/680))
- **Fix the missing prefabs of a POI group.** When a placed group has prefabs that are not in the game folder, its info card lists them. **Replace missing...** lets you pick a prefab for each one. **Remove missing pieces** removes only those pieces. The group and its level ground stay. ([#859](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/859))
- **New user manual.** The manual is now a set of short pages in plain English, with 40 pictures. It has pages for the common workflows, each tool and each Generate stage. ([#874](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/874))
- **Quick tips and What's new.** A **Quick tip** shows when the editor starts. To turn it off, clear **Show tips at startup**. **What's new** shows one time after an install or an update with new features. You can open the two from the **Help** menu. ([#857](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/857), [#782](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/782))
- **Backup button.** The toolbar has a **Backup** button in the two themes. It opens the same window as **File > Back Up World...**. ([#852](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/852))
- **Search in Keyboard Shortcuts.** In the **Keyboard Shortcuts** window (**F1**), you can search by action or key, and show one category at a time. ([#916](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/916))

### Changes

- The dialogs, the messages, the **Land** panel and the cards on the map have one new design in the two themes. Buttons say what they do, for example **Generate terrain** and not **OK**. ([#850](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/850), [#858](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/858), [#862](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/862), [#863](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/863), [#867](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/867), [#868](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/868), [#911](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/911), [#915](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/915), [#917](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/917))
- In the Flat theme, the six side tabs stay in one row, each with an icon. The ribbon palette is gone: the **Paint biome** and **Road** tool panels have the same lists. ([#865](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/865))
- The toolbar always shows as much as fits in the window. The **View > Ribbon** and **Tool names** settings are gone. ([#881](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/881))
- **View > Map Card** turns the map card off and on. ([#920](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/920))
- The text in the side panel is larger, and the tool panels are wider. ([#899](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/899), [#963](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/963))
- All biome lists and charts show the colours of the map. ([#864](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/864))
- All sliders have the same design. The button beside **World seed** is now called **Re-roll**. ([#866](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/866))
- In the Modern theme with light colours, buttons and lists do not look disabled any more. Dates and times use the format of your Windows region settings. ([#869](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/869))
- The **Placed** list has sections for **LocalPrefabs**, each mod and **Game**. In the **Issues** list, you can open and close each category. ([#875](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/875), [#873](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/873))
- **Place or remove features** is now in the **More actions** menu of the Water & landforms stage. The **Edit on the map** button of the Spawn points stage is gone: use the **Spawn points** tool (**H**). ([#822](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/822), [#823](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/823))
- When you raise or lower a selection or a POI group, a message shows the new height. ([#856](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/856))
- The line of the **Mountain range** tool is easier to see. ([#913](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/913))
- The terrain brushes do not freeze the editor at large sizes. On an 8k world with a 1600 m brush, the longest pause went from 2.6 seconds to 0.02 seconds. ([#738](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/738))
- The editor gives memory back to Windows when you close a world. On maps with long rivers, the undo history keeps many more steps. ([#885](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/885), [#831](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/831))
- Towns do not use a street tile when its street is more than 4 m from the middle of an open edge. The roads of such tiles do not meet. You can still place such a tile by hand. ([#932](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/932))
- Screen readers say a short name for each row in the **Placed** and **Issues** lists. ([#892](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/892))

### Fixes

- A new world had no ground in the game if the game had never generated a world. The player fell through the map. To repair such a world, export it again. ([#943](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/943))
- A narrow gravel road from a wilderness POI could stop up to 3 m before the road that it joins. With the same seed, some gravel roads now go a different way. ([#840](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/840))
- After new terrain on a **Selected area** removed a lake or crater that you placed by hand, a POI on it could be buried. It now keeps its level ground. ([#820](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/820))
- After you removed a road, wilderness POI or bridge that crossed a lake or river, a dry strip stayed in the water. A project that already has a dry strip is not repaired: remove the lake and place it again. ([#825](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/825))
- A lake or crater that you placed by hand could come back through a town that you built there after new terrain. ([#953](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/953))
- After you removed the wilderness POIs, a POI that you turned or moved by hand could lose its level ground. ([#951](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/951))
- After you removed wilderness POIs, highways or bridges, a spike or a pit could stay under a town on the same place. ([#841](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/841))
- After you removed a highway or wilderness road below a bridge, a ramp could lose part of its road. When you then deleted the bridge, parts of the old road came back. ([#842](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/842), [#905](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/905))
- **Mountain range** and **Erode** changed the ground between the parts of a placed POI group. ([#837](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/837))
- When you pasted or moved a POI group, the preview did not show all the prefabs that it replaced. Red boxes now show them. ([#954](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/954))
- After you restored a world, **Rebuild changed chunks in the open save** did not include the chunks that the restore changed. ([#838](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/838))
- Map shortcuts worked while a menu or a list was open. For example, **Alt+F**, then **E** turned the selected POI. **Page Up** and **Page Down** now scroll the lists in the side panel. ([#958](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/958))
- The editor showed a crash message when it refused an action on purpose. It now shows a warning with the reason. ([#860](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/860))
- Some **Generate** buttons stayed on during a heightmap import or export. ([#845](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/845))
- After you changed the game folder, the selected stamp, trader and prefab were lost. ([#843](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/843), [#910](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/910))
- After a **Fix** in Validate, the selection text showed the old position. ([#844](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/844))
- With **Show player** on, the message after a teleport went away after about one second. ([#846](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/846))
- In the Modern theme, the preview of a POI group had no card. ([#839](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/839))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- A road can start with a step of 1 m at the edge of a town on sloping ground. To repair it, smooth the ground there. ([#973](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/973))
- A street tile less than about 4 m from a bridge ramp can leave a step of 1.5 to 3 m between them. Leave more space between a town and a ramp. ([#972](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/972))
- After you start a playtest, **Change...** in Settings can do nothing for up to 5 minutes while the editor waits for the game, and **Shift+Esc** can stop working. To change the folder, open **Export World** and cancel it first. ([#988](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/988))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.10.0-rc.1 (2026-12-27)

A release candidate for v2.10.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**Projects that you save in this version do not open in v2.9.0 or older.** Projects from older versions open in this version. Keep a copy of a project if you want to go back.

**Gnostic Game Link did not change.** It is still 1.6.0. If you have that version, you do not have to install it again.

### New

- **Organic towns.** A town can now have a small centre of street tiles, with curved streets and more POIs around it. The streets follow the ground. Each POI outside the centre gets level ground and a road to its drive or car park. To draw one, select **Organic town** in the **Township** list of the **Town** tool. To get them from the generator, turn on **Organic towns** in the Town sites stage. Each town with enough free land then has an even chance to be organic. The option is off by default. ([#699](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/699))
- **More than one camera path.** A project can have several camera paths, each with its own points, height and speed. Use **New**, **Rename** and **Delete** beside the **Path** list. **Play in game** flies the selected path. Click a grey line on the map to select that path. ([#680](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/680))
- **Fix the missing prefabs of a POI group.** When a placed group has prefabs that are not in the game folder, its info card lists them. **Replace missing...** lets you pick a prefab for each one. **Remove missing pieces** removes only those pieces. The group and its level ground stay. ([#859](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/859))
- **New user manual.** The manual is now a set of short pages in plain English, with 40 pictures. It has pages for the common workflows, each tool and each Generate stage. ([#874](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/874))
- **Quick tips and What's new.** A **Quick tip** shows when the editor starts. To turn it off, clear **Show tips at startup**. **What's new** shows one time after an install or an update with new features. You can open the two from the **Help** menu. ([#857](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/857), [#782](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/782))
- **Backup button.** The toolbar has a **Backup** button in the two themes. It opens the same window as **File > Back Up World...**. ([#852](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/852))
- **Search in Keyboard Shortcuts.** In the **Keyboard Shortcuts** window (**F1**), you can search by action or key, and show one category at a time. ([#916](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/916))

### Changes

- The dialogs, the messages, the **Land** panel and the cards on the map have one new design in the two themes. Buttons say what they do, for example **Generate terrain** and not **OK**. ([#850](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/850), [#858](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/858), [#862](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/862), [#863](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/863), [#867](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/867), [#868](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/868), [#911](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/911), [#915](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/915), [#917](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/917))
- In the Flat theme, the six side tabs stay in one row, each with an icon. The ribbon palette is gone: the **Paint biome** and **Road** tool panels have the same lists. ([#865](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/865))
- The toolbar always shows as much as fits in the window. The **View > Ribbon** and **Tool names** settings are gone. ([#881](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/881))
- **View > Map Card** turns the map card off and on. ([#920](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/920))
- The text in the side panel is larger, and the tool panels are wider. ([#899](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/899), [#963](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/963))
- All biome lists and charts show the colours of the map. ([#864](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/864))
- All sliders have the same design. The button beside **World seed** is now called **Re-roll**. ([#866](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/866))
- In the Modern theme with light colours, buttons and lists do not look disabled any more. Dates and times use the format of your Windows region settings. ([#869](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/869))
- The **Placed** list has sections for **LocalPrefabs**, each mod and **Game**. In the **Issues** list, you can open and close each category. ([#875](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/875), [#873](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/873))
- **Place or remove features** is now in the **More actions** menu of the Water & landforms stage. The **Edit on the map** button of the Spawn points stage is gone: use the **Spawn points** tool (**H**). ([#822](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/822), [#823](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/823))
- When you raise or lower a selection or a POI group, a message shows the new height. ([#856](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/856))
- The line of the **Mountain range** tool is easier to see. ([#913](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/913))
- The terrain brushes do not freeze the editor at large sizes. On an 8k world with a 1600 m brush, the longest pause went from 2.6 seconds to 0.02 seconds. ([#738](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/738))
- The editor gives memory back to Windows when you close a world. On maps with long rivers, the undo history keeps many more steps. ([#885](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/885), [#831](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/831))
- Towns do not use a street tile when its street is more than 4 m from the middle of an open edge. The roads of such tiles do not meet. You can still place such a tile by hand. ([#932](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/932))
- Screen readers say a short name for each row in the **Placed** and **Issues** lists. ([#892](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/892))

### Fixes

- A new world had no ground in the game if the game had never generated a world. The player fell through the map. To repair such a world, export it again. ([#943](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/943))
- A narrow gravel road from a wilderness POI could stop up to 3 m before the road that it joins. With the same seed, some gravel roads now go a different way. ([#840](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/840))
- After new terrain on a **Selected area** removed a lake or crater that you placed by hand, a POI on it could be buried. It now keeps its level ground. ([#820](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/820))
- After you removed a road, wilderness POI or bridge that crossed a lake or river, a dry strip stayed in the water. A project that already has a dry strip is not repaired: remove the lake and place it again. ([#825](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/825))
- A lake or crater that you placed by hand could come back through a town that you built there after new terrain. ([#953](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/953))
- After you removed the wilderness POIs, a POI that you turned or moved by hand could lose its level ground. ([#951](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/951))
- After you removed wilderness POIs, highways or bridges, a spike or a pit could stay under a town on the same place. ([#841](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/841))
- After you removed a highway or wilderness road below a bridge, a ramp could lose part of its road. When you then deleted the bridge, parts of the old road came back. ([#842](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/842), [#905](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/905))
- **Mountain range** and **Erode** changed the ground between the parts of a placed POI group. ([#837](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/837))
- When you pasted or moved a POI group, the preview did not show all the prefabs that it replaced. Red boxes now show them. ([#954](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/954))
- After you restored a world, **Rebuild changed chunks in the open save** did not include the chunks that the restore changed. ([#838](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/838))
- Map shortcuts worked while a menu or a list was open. For example, **Alt+F**, then **E** turned the selected POI. **Page Up** and **Page Down** now scroll the lists in the side panel. ([#958](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/958))
- The editor showed a crash message when it refused an action on purpose. It now shows a warning with the reason. ([#860](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/860))
- Some **Generate** buttons stayed on during a heightmap import or export. ([#845](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/845))
- After you changed the game folder, the selected stamp, trader and prefab were lost. ([#843](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/843), [#910](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/910))
- After a **Fix** in Validate, the selection text showed the old position. ([#844](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/844))
- With **Show player** on, the message after a teleport went away after about one second. ([#846](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/846))
- In the Modern theme, the preview of a POI group had no card. ([#839](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/839))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- A road can start with a step of 1 m at the edge of a town on sloping ground. To repair it, smooth the ground there. ([#973](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/973))
- A street tile less than about 4 m from a bridge ramp can leave a step of 1.5 to 3 m between them. Leave more space between a town and a ramp. ([#972](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/972))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.9.0 (2026-12-23)

This full release has all the changes since v2.8.1, with the changes from the release candidate ([rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.9.0-rc.1)). Copies of v2.8.1 update to this version from **Help > Check for Updates**.

**Gnostic Game Link is now 1.6.0.** You need it to protect the player during camera flights, and to set the number of save backups that a rebuild keeps. The other Game Link features also work with Game Link 1.5.0. For game 3.x, download `GnosticGameLink-1.6.0.zip`. For game 2.6, download `GnosticGameLink-1.6.0-game2.zip`. Extract it into the `Mods` folder of the game's user data folder (by default `%AppData%\7DaysToDie\Mods`).

### New

- **POI groups.** Place a large group of POIs from a mod, such as an airport or a mall, with one click. Open the **Prefabs** tab, select **Groups** and pick a group. The editor levels the ground and blends the edges. A placed group is one item: you can move, turn, raise, copy or delete all of it. When you move or delete it, the old ground comes back. **Ungroup** turns it into normal prefabs. **Load group from file...** opens a group file from any folder. ([#799](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/799), [#800](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/800))
- **Save your own groups.** Select two or more prefabs with **Multi-select** and click **Save as group...**. You can use the group in every project. The group is an XML file in `Documents\Gnostic Groups`, so you can share it. ([#802](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/802))
- **POI groups in Generate.** The Town sites stage can find sites for POI groups and place them. Open **POI groups** below the town table and set a count for each group. Each group goes on flat, free land in its own biome. The Highways stage joins each group to the roads as one town. ([#805](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/805), [#801](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/801))
- **Tool panels.** Each tool with settings now has its own panel beside the map, in the Flat and Modern themes. The options row under the ribbon is gone. A card on the map tells you what to do and shows facts, for example about the town plan or the bridge. To move the panel to the other side of the map, use **View > Tool Panel on the Right**. ([#697](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/697), [#773](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/773), [#774](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/774), [#776](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/776))
- **Back up and restore worlds.** **File > Back Up World...** copies worlds from GeneratedWorlds to zip files, and can include their saves. **Restore...** in the same window puts a world, or its saves, back from a zip. Before it replaces files, the editor makes a backup of the current ones. Close the game before you back up saves or restore. ([#737](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/737), [#783](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/783), [#789](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/789))
- **Game Link settings.** **Edit > Settings... > Game Link** is a new section. You can set these options:
  - stop the teleport after an export
  - show the player when the game connects
  - bring the editor to the front when you type `editor` in the game
  - set how many save backups to keep, from 1 to 10
  - protect the player from enemies during camera flights

  If Game Link is not installed, **Get Game Link** opens the download page. ([#696](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/696), [#777](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/777), [#784](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/784))
- **Repaint biomes under towns.** The Terrain stage has a new option, **Also repaint under towns**. With it on, **Repaint biomes** and **Re-roll** also change the biome under built towns. The towns keep their POIs, streets and traders. It is off by default. ([#733](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/733))
- **Side panel on the left in the Flat theme.** Clear **View > Side Panel on the Right**. Each theme remembers its own side. ([#698](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/698))

### Changes

- **Bridge islands** in the Highways stage is on by default, so a new map with islands gets bridges between them. Your saved projects and presets keep their own setting. ([#734](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/734))
- **Export World**, **Package maps** and the map legends have a new design. In **Export World**, the option to rebuild chunks is now called **Rebuild changed chunks in the open save**. ([#764](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/764), [#742](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/742), [#790](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/790))
- **Package maps** and the backup windows show a small shaded map of each world. ([#796](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/796))
- The prefab list has a section for **LocalPrefabs**, one for each mod and one for **Game**. Only **Game** starts open. A search opens the sections with matches. ([#804](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/804), [#824](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/824))
- Validate shows one row for each copy of a prefab that is not in the game folder, with its position. You can go to it on the map, teleport to it in the game, replace it or delete it. ([#760](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/760))
- **Import Heightmap** and **Export Heightmap** run in the background, so the window does not freeze on large worlds. ([#713](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/713))
- A **Multi-select** box also selects parts that stand on their own, such as a billboard. ([#803](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/803))
- The road eraser (**Shift**+drag) has its own size, and the map shows its outline. ([#774](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/774))
- **Rebuild all** for bridges asks first. ([#776](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/776))
- **Blend borders** is much faster on worlds from the game's own generator. On an 8k world, a repaint with a 256 m blend went from 64 seconds to 2 seconds. ([#719](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/719))
- The editor uses less memory. A 16k world opens with a peak of about 1.5 GB, not 3.4 GB. The Highways stage releases its memory when it ends. ([#714](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/714), [#715](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/715))
- The undo history now counts all the memory that it uses. On maps with long rivers, it can keep fewer steps than before. ([#417](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/417))
- The editor opens PNG images with 1, 2 or 4 bits per pixel. ([#716](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/716))
- In the Modern theme, screen readers can find the controls in the side bar panel. ([#668](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/668))
- Command line: `new`, `export` and `generate --export` add a spawn point when the world has none. `compare` no longer shows false differences for prefab heights and the world ID. ([#706](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/706), [#718](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/718), [#762](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/762))

### Fixes

- In the Modern theme, the tools at the right end of the toolbar were cut off or hidden at some window widths. Now every tool shows at every width. ([#861](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/861))
- In the Modern theme, two tool names on the toolbar were cut off. They are now **Camera** and **Mountain**. ([#851](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/851))
- **Save** and **Export** used the old value of a number box while you typed in it. ([#710](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/710))
- After you removed a lake, river, canyon or crater, a prefab on it could be buried or float. The prefab now keeps its height and level ground. ([#814](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/814))
- You placed a crater, lake, river or canyon by hand on a road, then removed the two. Ground and paint stayed behind. In a project from an earlier version, remove the feature before the roads. ([#811](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/811))
- The Highways stage planned roads to airport taxiways and runways. ([#813](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/813))
- The **Town** tool could remove parts of a bridge when **Replace prefabs in the way** was on. It now leaves out the cells with a bridge. ([#709](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/709))
- After an undo or a cancelled run, a tool could keep a selected item that was no longer in the world. If you then deleted a bridge, its record stayed in the project. ([#708](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/708))
- After you cancelled a **Re-roll**, the new seed stayed. A new **World seed** did not change the seeds that the stages showed. ([#748](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/748), [#711](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/711))
- After an undo or a cancelled run, the first click on **Move spawn** or **Level road** in Validate did nothing. ([#754](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/754))
- An issue that you fixed went out of the teleport list when you undid a different edit. ([#765](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/765))
- 16-bit PNG heightmaps with colour or alpha lost precision, which made 1 m steps in the ground. ([#712](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/712))
- After you changed the game folder, the **Stamp** tool and **Long rivers** could use stamps from the old folder. ([#750](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/750))
- Some gateway tiles showed no street lines on the map. ([#749](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/749))
- A run of Wilderness POIs or Highways that ended early did not save all the ground under the POIs that stayed. ([#717](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/717))
- Command line: `generate --stages highways` ignored the saved road plan and cleared it. ([#707](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/707))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- You put a POI on a lake or crater that you placed by hand. If you then generate terrain for a **Selected area** that touches the feature, the POI can end up under the ground. **Generate features** puts the feature and the level ground back. ([#820](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/820))
- You place a lake or river by hand on a road, then remove the roads. A dry strip can stay in the water. To fix it, remove the lake or river and place it again. ([#825](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/825))
- A narrow gravel road from a wilderness POI can stop up to 3 m before the highway. To close the gap, paint it with the **Road** tool. ([#840](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/840))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.9.0-rc.1 (2026-12-23)

A release candidate for v2.9.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**Gnostic Game Link is now 1.6.0.** You need it to protect the player during camera flights, and to set the number of save backups that a rebuild keeps. The other Game Link features also work with Game Link 1.5.0. For game 3.x, download `GnosticGameLink-1.6.0.zip`. For game 2.6, download `GnosticGameLink-1.6.0-game2.zip`. Extract it into the `Mods` folder of the game's user data folder (by default `%AppData%\7DaysToDie\Mods`).

### New

- **POI groups.** Place a large group of POIs from a mod, such as an airport or a mall, with one click. Open the **Prefabs** tab, select **Groups** and pick a group. The editor levels the ground and blends the edges. A placed group is one item: you can move, turn, raise, copy or delete all of it. When you move or delete it, the old ground comes back. **Ungroup** turns it into normal prefabs. **Load group from file...** opens a group file from any folder. ([#799](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/799), [#800](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/800))
- **Save your own groups.** Select two or more prefabs with **Multi-select** and click **Save as group...**. You can use the group in every project. The group is an XML file in `Documents\Gnostic Groups`, so you can share it. ([#802](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/802))
- **POI groups in Generate.** The Town sites stage can find sites for POI groups and place them. Open **POI groups** below the town table and set a count for each group. Each group goes on flat, free land in its own biome. The Highways stage joins each group to the roads as one town. ([#805](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/805), [#801](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/801))
- **Tool panels.** Each tool with settings now has its own panel beside the map, in the Flat and Modern themes. The options row under the ribbon is gone. A card on the map tells you what to do and shows facts, for example about the town plan or the bridge. To move the panel to the other side of the map, use **View > Tool Panel on the Right**. To hide it, use **View > Tool Panel**. ([#697](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/697), [#773](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/773), [#774](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/774), [#776](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/776))
- **Back up and restore worlds.** **File > Back Up World...** copies worlds from GeneratedWorlds to zip files, and can include their saves. **Restore...** in the same window puts a world, or its saves, back from a zip. Before it replaces files, the editor makes a backup of the current ones. Close the game before you back up saves or restore. ([#737](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/737), [#783](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/783), [#789](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/789))
- **Game Link settings.** **Edit > Settings... > Game Link** is a new section. You can set these options:
  - stop the teleport after an export
  - show the player when the game connects
  - bring the editor to the front when you type `editor` in the game
  - set how many save backups to keep, from 1 to 10
  - protect the player from enemies during camera flights

  If Game Link is not installed, **Get Game Link** opens the download page. ([#696](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/696), [#777](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/777), [#784](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/784))
- **Repaint biomes under towns.** The Terrain stage has a new option, **Also repaint under towns**. With it on, **Repaint biomes** and **Re-roll** also change the biome under built towns. The towns keep their POIs, streets and traders. It is off by default. ([#733](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/733))
- **Side panel on the left in the Flat theme.** Clear **View > Side Panel on the Right**. Each theme remembers its own side. ([#698](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/698))

### Changes

- **Bridge islands** in the Highways stage is on by default, so a new map with islands gets bridges between them. Your saved projects and presets keep their own setting. ([#734](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/734))
- **Export World**, **Package maps** and the map legends have a new design. In **Export World**, the option to rebuild chunks is now called **Rebuild changed chunks in the open save**. ([#764](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/764), [#742](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/742), [#790](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/790))
- **Package maps** and the backup windows show a small shaded map of each world. ([#796](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/796))
- The prefab list has a section for **LocalPrefabs**, one for each mod and one for **Game**. Only **Game** starts open. A search opens the sections with matches. ([#804](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/804), [#824](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/824))
- Validate shows one row for each copy of a prefab that is not in the game folder, with its position. You can go to it on the map, teleport to it in the game, replace it or delete it. ([#760](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/760))
- **Import Heightmap** and **Export Heightmap** run in the background, so the window does not freeze on large worlds. ([#713](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/713))
- A **Multi-select** box also selects parts that stand on their own, such as a billboard. ([#803](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/803))
- The road eraser (**Shift**+drag) has its own size, and the map shows its outline. ([#774](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/774))
- **Rebuild all** for bridges asks first. ([#776](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/776))
- **Blend borders** is much faster on worlds from the game's own generator. On an 8k world, a repaint with a 256 m blend went from 64 seconds to 2 seconds. ([#719](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/719))
- The editor uses less memory. A 16k world opens with a peak of about 1.5 GB, not 3.4 GB. The Highways stage releases its memory when it ends. ([#714](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/714), [#715](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/715))
- The undo history now counts all the memory that it uses. On maps with long rivers, it can keep fewer steps than before. ([#417](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/417))
- The editor opens PNG images with 1, 2 or 4 bits per pixel. ([#716](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/716))
- In the Modern theme, screen readers can find the controls in the side bar panel. ([#668](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/668))
- Command line: `new`, `export` and `generate --export` add a spawn point when the world has none. `compare` no longer shows false differences for prefab heights and the world ID. ([#706](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/706), [#718](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/718), [#762](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/762))

### Fixes

- **Save** and **Export** used the old value of a number box while you typed in it. ([#710](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/710))
- After you removed a lake, river, canyon or crater, a prefab on it could be buried or float. The prefab now keeps its height and level ground. ([#814](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/814))
- You placed a crater, lake, river or canyon by hand on a road, then removed the two. Ground and paint stayed behind. In a project from an earlier version, remove the feature before the roads. ([#811](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/811))
- The Highways stage planned roads to airport taxiways and runways. ([#813](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/813))
- The **Town** tool could remove parts of a bridge when **Replace prefabs in the way** was on. It now leaves out the cells with a bridge. ([#709](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/709))
- After an undo or a cancelled run, a tool could keep a selected item that was no longer in the world. If you then deleted a bridge, its record stayed in the project. ([#708](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/708))
- After you cancelled a **Re-roll**, the new seed stayed. A new **World seed** did not change the seeds that the stages showed. ([#748](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/748), [#711](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/711))
- After an undo or a cancelled run, the first click on **Move spawn** or **Level road** in Validate did nothing. ([#754](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/754))
- An issue that you fixed went out of the teleport list when you undid a different edit. ([#765](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/765))
- 16-bit PNG heightmaps with colour or alpha lost precision, which made 1 m steps in the ground. ([#712](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/712))
- After you changed the game folder, the **Stamp** tool and **Long rivers** could use stamps from the old folder. ([#750](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/750))
- Some gateway tiles showed no street lines on the map. ([#749](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/749))
- A run of Wilderness POIs or Highways that ended early did not save all the ground under the POIs that stayed. ([#717](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/717))
- Command line: `generate --stages highways` ignored the saved road plan and cleared it. ([#707](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/707))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- You put a POI on a lake or crater that you placed by hand. If you then generate terrain for a **Selected area** that touches the feature, the POI can end up under the ground. **Generate features** puts the feature and the level ground back. ([#820](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/820))
- You place a lake or river by hand on a road, then remove the roads. A dry strip can stay in the water. To fix it, remove the lake or river and place it again. ([#825](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/825))
- A narrow gravel road from a wilderness POI can stop up to 3 m before the highway. To close the gap, paint it with the **Road** tool. ([#840](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/840))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.8.1 (2026-12-21)

A small fix release. Copies of v2.8.0 update to this version from **Help > Check for Updates**. Gnostic Game Link does not change: it stays at 1.5.0.

### Changes

- **Package maps:** tighter controls to make sure that no custom prefabs from mods are packaged with your custom maps. ([#743](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/743))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.8.0 (2026-12-20)

This full release has all the changes since v2.7.1, with the changes from the release candidate ([rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.8.0-rc.1)). Copies of v2.7.1 update to this version from **Help > Check for Updates**.

**Gnostic Game Link is now 1.5.0.** You need it for the camera path and **Check in game**. For game 3.x, download `GnosticGameLink-1.5.0.zip`. For game 2.6, download `GnosticGameLink-1.5.0-game2.zip`. Extract it into the `Mods` folder of the game's user data folder (by default `%AppData%\7DaysToDie\Mods`).

### New

- **New side panel.** The side panel has a new look in the Flat and Modern themes. The **Generate** tab is one panel. **Generate all** and **Generate remaining** are at the top, and a stage selector shows the state of each stage. The main buttons of the selected stage are in an action bar at the bottom. The settings of each stage are in named groups. A closed group shows a summary. The **Placed** tab shows one heading for each prefab, with a line for each copy. The **Issues** tab groups the problems by check, with one short row for each problem. Click a row to see the full text. The **World** tab shows the land and water, the biomes, the placed features and the POIs by tier as charts. ([#617](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/617), [#615](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/615), [#664](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/664), [#686](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/686), [#687](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/687), [#689](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/689), [#690](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/690), [#693](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/693))
- **Camera path.** The new **Camera path** tool (key **J**) draws a route for the game camera. Click two or more points on the map, then set the height above the ground and the speed. When the game has the exported world open, click **Play in game**: the game camera flies along the path. Press **Esc** in the game to stop. The project keeps the path. You need Game Link 1.5.0. ([#181](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/181))
- **Check in game.** Open the exported world in the game, then click **Check in game** on the **Issues** tab. The editor compares the POIs that the game loaded with the POIs in the export. It lists the POIs that are missing, extra, or at a different position, rotation or height. Double-click a row to go to it on the map, or teleport to it in the game. You need Game Link 1.5.0. ([#216](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/216))
- **Blend biome borders.** **New World** and the **Biomes** settings of the Terrain stage have **Blend borders** (0-256 m). It mixes patches of the neighbouring biome into a band along each border. The **Paint biome** tool has a **Blend** slider that fades the edge of the brush into patches. Its **Jitter** slider makes the edge of the brush wavy. All of them are off by default. `mapeditor-cli new` has `--blend-borders`. ([#633](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/633), [#634](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/634), [#636](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/636))
- **Settings dialog.** **Edit > Settings...** (**Ctrl+,**) opens one dialog with the sections **General**, **Game**, **Prefabs** and **Appearance**. Type in **Find a setting** to search all the sections. On the **Prefabs** page, you can stop the editor from using the prefabs from `Mods` or `LocalPrefabs`. In **General**, you can stop the update check at start. The **Settings** menu is gone. To change the game folder quickly, use **Edit > Game Folder**. ([#655](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/655), [#656](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/656), [#662](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/662), [#663](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/663), [#670](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/670))
- **Town districts and POI tiers layers.** The **Layers** menu has two new layers. **Town districts** colours the street tiles of built towns by district. **POI tiers** colours each POI by its difficulty tier, from tier 0 (green) to tier 5 (violet). A legend in the map corner shows the colours and the counts. ([#581](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/581), [#652](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/652))
- **User manual in the editor.** **Help > User manual** opens the manual for your version of the editor. The start screen has a **User manual** link, and the help text of each Generate stage has a link to its section. ([#653](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/653))
- **Validate: blocked street exits.** **Validate** and the **Dead ends** layer also show a street tile exit that faces the closed side of the next street tile. ([#536](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/536))

### Changes

- World generation is faster on large maps: a 16k world generates in less than half the time. ([#599](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/pull/599))
- **File > Import Heightmap** now removes the generated features and their water. It takes down the built towns, but keeps their sites. It removes the spawn points that Generate placed, and moves the other spawn points to the new ground. Highways, wilderness POIs and bridges stay. If you remove them later, the imported ground stays. **Undo** puts back all of it. ([#704](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/704), [#725](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/725), [#726](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/726))
- A world folder cannot keep some changes, for example a camera path, Generate plans or bridges. When you save a world folder with such changes, the editor asks first. You can save a project (.7dmap) instead. ([#701](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/701))
- When a planned town is not built yet, **Plan roads**, **Re-roll** and **Build roads** ask first. You can build the towns and plan the roads in one step. ([#580](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/580))
- In **Edit road plan**, **Del** removes the selected planned road. A bridge and its approaches go together. **Undo** puts them back. ([#643](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/643))
- The **Mountain range** options have a new look, with picture buttons for **Type** and **Foothills**. A mark on the **Height** slider shows 0 m. ([#682](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/682))
- The editor asks before it uses a user data folder that looks wrong, for example a `Mods` folder or a game folder. ([#619](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/619))
- The **Messages** panel does not show on the start screen. ([#638](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/638))

### Fixes

- A road that went past a street tile at a different height left a cliff at the edge of the tile. ([#684](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/684))
- When you planned towns again, the editor removed POIs that you placed by hand in cells that the town did not use. ([#700](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/700))
- After you opened a project again, a new terrain run did not put back the old biomes where it removed mountains. ([#702](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/702))
- After you changed the land drawing, Build World and then Undo marked the project as saved. The new drawing could be lost. ([#703](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/703))
- The spawn point that Export World adds to a world with no spawn points could not be undone. Now it is a normal edit. ([#705](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/705))
- **Re-roll** dropped a kept road that ends in the open. ([#583](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/583))
- Undo of a Generate stage could set the **Biome seed** to 0. ([#596](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/596))
- An export back to the original world, after an export of a copy, gave the original the world ID of the copy. Its saves then did not match it. ([#593](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/593))
- At export, the editor could offer a trader as the replacement for a missing POI. ([#595](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/595))
- The Spawn points stage said "Run Wilderness POIs first" after Wilderness POIs ran with no gravel roads. ([#632](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/632))
- Game Link: after an export failed, a later rebuild could reset chunks that did not change. ([#594](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/594))
- Game Link: a rebuild of a large save on a slow disk could time out while the game still loaded the save. ([#598](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/598))
- The **Export World** dialog showed the general error when it could not read the destination folder. ([#597](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/597))
- While a stage ran in the background, the map could read the biome colours as the stage changed them. ([#538](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/538))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.8.0-rc.1 (2026-12-19)

A release candidate for v2.8.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**Gnostic Game Link is now 1.5.0.** You need it for the camera path and **Check in game**. For game 3.x, download `GnosticGameLink-1.5.0.zip`. For game 2.6, download `GnosticGameLink-1.5.0-game2.zip`. Extract it into the `Mods` folder of the game's user data folder (by default `%AppData%\7DaysToDie\Mods`).

### New

- **New side panel.** The side panel has a new look in the Flat and Modern themes. The **Generate** tab is one panel. **Generate all** and **Generate remaining** are at the top, and a stage selector shows the state of each stage. The main buttons of the selected stage are in an action bar at the bottom. The settings of each stage are in named groups. A closed group shows a summary. The **Placed** tab shows one heading for each prefab, with a line for each copy. The **Issues** tab groups the problems by check, with one short row for each problem. Click a row to see the full text. The **World** tab shows the land and water, the biomes, the placed features and the POIs by tier as charts. ([#617](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/617), [#615](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/615), [#664](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/664), [#686](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/686), [#687](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/687), [#689](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/689), [#690](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/690), [#693](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/693))
- **Camera path.** The new **Camera path** tool (key **J**) draws a route for the game camera. Click two or more points on the map, then set the height above the ground and the speed. When the game has the exported world open, click **Play in game**: the game camera flies along the path. Press **Esc** in the game to stop. The project keeps the path. You need Game Link 1.5.0. ([#181](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/181))
- **Check in game.** Open the exported world in the game, then click **Check in game** on the **Issues** tab. The editor compares the POIs that the game loaded with the POIs in the export. It lists the POIs that are missing, extra, or at a different position, rotation or height. Double-click a row to go to it on the map, or teleport to it in the game. You need Game Link 1.5.0. ([#216](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/216))
- **Blend biome borders.** **New World** and the **Biomes** settings of the Terrain stage have **Blend borders** (0-256 m). It mixes patches of the neighbouring biome into a band along each border. The **Paint biome** tool has a **Blend** slider that fades the edge of the brush into patches. Its **Jitter** slider makes the edge of the brush wavy. All of them are off by default. `mapeditor-cli new` has `--blend-borders`. ([#633](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/633), [#634](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/634), [#636](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/636))
- **Settings dialog.** **Edit > Settings...** (**Ctrl+,**) opens one dialog with the sections **General**, **Game**, **Prefabs** and **Appearance**. Type in **Find a setting** to search all the sections. On the **Prefabs** page, you can stop the editor from using the prefabs from `Mods` or `LocalPrefabs`. In **General**, you can stop the update check at start. The **Settings** menu is gone. To change the game folder quickly, use **Edit > Game Folder**. ([#655](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/655), [#656](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/656), [#662](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/662), [#663](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/663), [#670](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/670))
- **Town districts and POI tiers layers.** The **Layers** menu has two new layers. **Town districts** colours the street tiles of built towns by district. **POI tiers** colours each POI by its difficulty tier, from tier 0 (green) to tier 5 (violet). A legend in the map corner shows the colours and the counts. ([#581](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/581), [#652](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/652))
- **User manual in the editor.** **Help > User manual** opens the manual for your version of the editor. The start screen has a **User manual** link, and the help text of each Generate stage has a link to its section. ([#653](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/653))
- **Validate: blocked street exits.** **Validate** and the **Dead ends** layer also show a street tile exit that faces the closed side of the next street tile. ([#536](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/536))

### Changes

- World generation is faster on large maps: a 16k world generates in less than half the time. ([#599](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/pull/599))
- **File > Import Heightmap** now removes the generated features and their water. It takes down the built towns, but keeps their sites. It removes the spawn points that Generate placed, and moves the other spawn points to the new ground. Highways, wilderness POIs and bridges stay. If you remove them later, the imported ground stays. **Undo** puts back all of it. ([#704](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/704), [#725](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/725), [#726](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/726))
- A world folder cannot keep some changes, for example a camera path, Generate plans or bridges. When you save a world folder with such changes, the editor asks first. You can save a project (.7dmap) instead. ([#701](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/701))
- When a planned town is not built yet, **Plan roads**, **Re-roll** and **Build roads** ask first. You can build the towns and plan the roads in one step. ([#580](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/580))
- In **Edit road plan**, **Del** removes the selected planned road. A bridge and its approaches go together. **Undo** puts them back. ([#643](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/643))
- The **Mountain range** options have a new look, with picture buttons for **Type** and **Foothills**. A mark on the **Height** slider shows 0 m. ([#682](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/682))
- The editor asks before it uses a user data folder that looks wrong, for example a `Mods` folder or a game folder. ([#619](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/619))
- The **Messages** panel does not show on the start screen. ([#638](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/638))

### Fixes

- A road that went past a street tile at a different height left a cliff at the edge of the tile. ([#684](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/684))
- When you planned towns again, the editor removed POIs that you placed by hand in cells that the town did not use. ([#700](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/700))
- After you opened a project again, a new terrain run did not put back the old biomes where it removed mountains. ([#702](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/702))
- After you changed the land drawing, Build World and then Undo marked the project as saved. The new drawing could be lost. ([#703](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/703))
- The spawn point that Export World adds to a world with no spawn points could not be undone. Now it is a normal edit. ([#705](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/705))
- **Re-roll** dropped a kept road that ends in the open. ([#583](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/583))
- Undo of a Generate stage could set the **Biome seed** to 0. ([#596](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/596))
- An export back to the original world, after an export of a copy, gave the original the world ID of the copy. Its saves then did not match it. ([#593](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/593))
- At export, the editor could offer a trader as the replacement for a missing POI. ([#595](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/595))
- The Spawn points stage said "Run Wilderness POIs first" after Wilderness POIs ran with no gravel roads. ([#632](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/632))
- Game Link: after an export failed, a later rebuild could reset chunks that did not change. ([#594](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/594))
- Game Link: a rebuild of a large save on a slow disk could time out while the game still loaded the save. ([#598](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/598))
- The **Export World** dialog showed the general error when it could not read the destination folder. ([#597](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/597))
- While a stage ran in the background, the map could read the biome colours as the stage changed them. ([#538](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/538))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.7.1 (2026-12-13)

This release brings Gnostic Game Link to game 2.x. Copies of v2.7.0 update to this version from **Help > Check for Updates**.

**Gnostic Game Link is now 1.3.1, in two builds.** For game 3.x, download `GnosticGameLink-1.3.1.zip`. For game 2.6, download `GnosticGameLink-1.3.1-game2.zip`. Extract it into the `Mods` folder of the game's user data folder (by default `%AppData%\7DaysToDie\Mods`). For game 3.x, the editor also works with Game Link 1.2.0 and 1.3.0.

### New

- **Game Link for game 2.6.** Game Link now works with game 2.6, also with Undead Legacy. You can see your player and trail on the map, teleport, add waypoints, drop `pin` notes, use the `editor` command and take pictures. You can also start or open the playtest save from **Export World**, and rebuild the changed chunks in the open save. The backups of the playtest save and of a rebuild go into the user data folder of the selected game. An Undead Legacy install thus keeps its own backups. If the installed Game Link is for the other game version, the editor tells you which file to install. ([#544](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/544))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.7.0 (2026-12-13)

This full release has all the changes since v2.6.0, with all the changes from the release candidates ([rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.7.0-rc.1), [rc.2](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.7.0-rc.2)). Copies of v2.6.0 update to this version from **Help > Check for Updates**.

**Gnostic Game Link is still 1.3.0.** This release does not change the mod. If you have Game Link 1.3.0, keep it. To get it, download `GnosticGameLink-1.3.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`.

### New

- **Plan roads first.** The **Highways** stage now plans first, as **Town sites** does. Click **Plan roads** to see the planned highways, gravel roads and bridges on the map. The world does not change yet. To delete a planned road, click it and press **Del**. To join two towns, or a town and a road, drag from the town. To change the route of a road, drag its handle. A warning shows when a town has no road or a road has an open end. **Re-roll** plans again and keeps the roads that you changed. **Build**, **Generate remaining** and **Generate all** build the plan as you left it. The project keeps the plan. A change to the ground (for example a Terrain run, **Import Heightmap** or a new bridge) clears the plan, and Undo puts it back. ([#565](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/565), [#571](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/571), [#572](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/572), [#575](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/575), [#587](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/587), [#588](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/588), [#589](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/589), [#590](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/590))
- **Game 2.x and Undead Legacy.** Select a game 2.0 to 2.6 install under **Settings > Game Folder...**, and the editor makes worlds that this game loads. The **World** tab shows the game version and its user data folder. With Undead Legacy, the editor uses its `GeneratedWorlds` and `Saves` folders and its POI names. With a game 2.x folder, the **Towns** stage and the Town tool lay out districts with the rules of game 2.x. Game Link does not work with game 2.x yet ([#544](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/544)). ([#471](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/471), [#543](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/543))
- **Projects remember the game folder.** A project keeps the game folder and the game version that you saved it with. If you open it with a different game folder, the editor asks if you want to change to that folder. **Settings > Game Folder** lists the game folders that you used. At export, the editor lists the POIs that the selected game does not have. **Replace with similar POIs** puts in POIs with the same zoning and tier that fit the old space. ([#542](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/542))
- **Biomes by height.** The new **By height** choice for **Biomes** paints the biomes in bands above sea level. Desert is on the coast, then come forest, burnt forest, and snow on the tops. Wasteland is an extra band that you can turn on. You can set the start height of each band. ([#501](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/501))
- **Biome layout on the Terrain card.** The **Biomes** section of stage 1 now has all the choices of **New World**. You can also set the pattern, the share of each biome and the biome seed. **Repaint biomes** paints the layout again on the current land, with no new terrain. ([#539](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/539), [#547](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/547), [#551](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/551))
- **Sea level.** **New World > Advanced** and the Terrain card's **More settings** have **Sea level**, from 10 m to 150 m (30 m by default). The ground, lakes, rivers, bridges and biome bands follow it. Select **Keep ground where it is** to move only the water: a higher sea then floods the low ground. The CLI `new` and `generate` commands have `--sea-level` and `--keep-ground`. ([#531](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/531))
- **Erosion.** The new **Erode** brush (key **P**) wears the ground as water and weather do: water cuts gullies, and steep slopes slump. Stage 1 has an **Erosion** setting under **More settings** (off by default). **World > Erode Whole Map...** wears a finished world. Erosion does not change the ground under roads, bridges, POIs or water. ([#456](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/456))
- **Mountain range tool.** The new **Mountain range** tool (key **X**) makes mountains, hills or highland in an area that you draw. Set the height, slopes, ridges and roughness, and look at the preview. Press **Enter** to build the range, or **Esc** to cancel. A negative height makes a basin. ([#527](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/527))
- **Recent list.** Each world in the **Recent** list on the start screen shows a small picture of its map. Right-click a world and click **Pin to Recent** to keep it at the top of the list. ([#484](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/484), [#485](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/485))
- **Save in Land mode.** **Save** and **Save As** now keep the drawing in Land mode. When you open the project again, it opens in Land mode with your drawing. ([#506](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/506))
- **Validate: dead ends.** **Validate** lists each street tile exit that has no road and no street tile in front of it. The new **Dead ends** layer shows these exits on the map. ([#526](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/526))
- **Validate: water over dry ground.** From about 30 m away, the game can show water over dry ground that is lower than the water near it. **Validate** now finds this ground. **Raise ground** lifts it just above the water and blends it into the ground around it. ([#525](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/525))
- **Districts legend.** When the map shows a town plan, a legend in the top-right corner shows the colour of each district. ([#549](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/549))

### Changes

- **Draw your own land** on the start screen asks only for the map size, then opens Land mode. ([#510](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/510))
- The **World** tab shows the biome shares as a pie chart. ([#500](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/500))
- The Game Link trail is a thicker yellow line with a black edge. It has the same width at all zoom levels. ([#509](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/509))
- Guided tour tips have the opposite colours to the editor, so you can see them better. ([#502](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/502))
- The export option **Rebuild the area around the player** is now **Rebuild the changed chunks in the open save**. ([#513](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/513))
- **Pinned** is gone from the **Place on the map** tool of the **Features** stage. Features and wilderness POIs that you place by hand still stay when you run the stage again. ([#503](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/503))
- In Land mode, a message box tells you when the editor does not add land because it is too small. ([#504](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/504))
- When no world is open, **Import Heightmap...**, **Export Heightmap...** and **Export Map Image...** in the **File** menu are not available. ([#508](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/508))

### Fixes

- Where a long river went through higher ground, the hills showed through the water. ([#561](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/561))
- A long river that you placed by hand kept its old water levels after the ground changed, and could be dry. ([#554](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/554))
- When no river fit where you clicked, an empty **Place river** step went into History. ([#562](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/562))
- A change to the Bridge or Town tool options while a stage, a save or an export ran could change the world. ([#591](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/591))
- A save or an export over a world deleted all the `.bak` files in its folder. Now it deletes only `main.ttw.bak`. ([#592](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/592))
- **Teleport Here**, **Take Picture** and the **Teleport** buttons on the **Issues** tab were available before the game could use them. ([#560](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/560), [#569](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/569))
- After a change between Light and Dark, the issue marks and the favourite stars kept the old colours. ([#493](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/493))
- A world tour that you started in Land mode pointed at hidden controls. A tour step for a stage that placed nothing did not complete. ([#491](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/491), [#492](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/492))
- The CLI `new` and `export` commands wrote prefabs without ground level. ([#468](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/468))
- With more than one game folder, the **Export World** dialog suggested the `GeneratedWorlds` folder of the last game that you exported to. This also occurred after you selected another game folder. The world could go to the wrong game. Now the dialog suggests the `GeneratedWorlds` folder of the selected game. A custom location stays the same. ([#609](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/609))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.7.0-rc.2 (2026-12-11)

The second release candidate for v2.7.0. It has all the changes in [v2.7.0-rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.7.0-rc.1), and this fix. Only copies of a test version update to it. To try it, download it from the releases page.

**Gnostic Game Link is still 1.3.0**, the same as v2.7.0-rc.1. If you have Game Link 1.3.0, keep it.

### Fixes

- With more than one game folder, the **Export World** dialog suggested the `GeneratedWorlds` folder of the last game that you exported to. This also occurred after you selected another game folder. The world could go to the wrong game. Now the dialog suggests the `GeneratedWorlds` folder of the selected game. A custom location stays the same. ([#609](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/609))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.7.0-rc.1 (2026-12-11)

A release candidate for v2.7.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**Gnostic Game Link is still 1.3.0.** This release does not change the mod. If you have Game Link 1.3.0, keep it. To get it, download `GnosticGameLink-1.3.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`.

### New

- **Plan roads first.** The **Highways** stage now plans first, as **Town sites** does. Click **Plan roads** to see the planned highways, gravel roads and bridges on the map. The world does not change yet. To delete a planned road, click it and press **Del**. To join two towns, or a town and a road, drag from the town. To change the route of a road, drag its handle. A warning shows when a town has no road or a road has an open end. **Re-roll** plans again and keeps the roads that you changed. **Build**, **Generate remaining** and **Generate all** build the plan as you left it. The project keeps the plan. A change to the ground (for example a Terrain run, **Import Heightmap** or a new bridge) clears the plan, and Undo puts it back. ([#565](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/565), [#571](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/571), [#572](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/572), [#575](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/575), [#587](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/587), [#588](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/588), [#589](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/589), [#590](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/590))
- **Game 2.x and Undead Legacy.** Select a game 2.0 to 2.6 install under **Settings > Game Folder...**, and the editor makes worlds that this game loads. The **World** tab shows the game version and its user data folder. With Undead Legacy, the editor uses its `GeneratedWorlds` and `Saves` folders and its POI names. With a game 2.x folder, the **Towns** stage and the Town tool lay out districts with the rules of game 2.x. Game Link does not work with game 2.x yet ([#544](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/544)). ([#471](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/471), [#543](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/543))
- **Projects remember the game folder.** A project keeps the game folder and the game version that you saved it with. If you open it with a different game folder, the editor asks if you want to change to that folder. **Settings > Game Folder** lists the game folders that you used. At export, the editor lists the POIs that the selected game does not have. **Replace with similar POIs** puts in POIs with the same zoning and tier that fit the old space. ([#542](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/542))
- **Biomes by height.** The new **By height** choice for **Biomes** paints the biomes in bands above sea level. Desert is on the coast, then come forest, burnt forest, and snow on the tops. Wasteland is an extra band that you can turn on. You can set the start height of each band. ([#501](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/501))
- **Biome layout on the Terrain card.** The **Biomes** section of stage 1 now has all the choices of **New World**. You can also set the pattern, the share of each biome and the biome seed. **Repaint biomes** paints the layout again on the current land, with no new terrain. ([#539](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/539), [#547](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/547), [#551](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/551))
- **Sea level.** **New World > Advanced** and the Terrain card's **More settings** have **Sea level**, from 10 m to 150 m (30 m by default). The ground, lakes, rivers, bridges and biome bands follow it. Select **Keep ground where it is** to move only the water: a higher sea then floods the low ground. The CLI `new` and `generate` commands have `--sea-level` and `--keep-ground`. ([#531](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/531))
- **Erosion.** The new **Erode** brush (key **P**) wears the ground as water and weather do: water cuts gullies, and steep slopes slump. Stage 1 has an **Erosion** setting under **More settings** (off by default). **World > Erode Whole Map...** wears a finished world. Erosion does not change the ground under roads, bridges, POIs or water. ([#456](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/456))
- **Mountain range tool.** The new **Mountain range** tool (key **X**) makes mountains, hills or highland in an area that you draw. Set the height, slopes, ridges and roughness, and look at the preview. Press **Enter** to build the range, or **Esc** to cancel. A negative height makes a basin. ([#527](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/527))
- **Recent list.** Each world in the **Recent** list on the start screen shows a small picture of its map. Right-click a world and click **Pin to Recent** to keep it at the top of the list. ([#484](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/484), [#485](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/485))
- **Save in Land mode.** **Save** and **Save As** now keep the drawing in Land mode. When you open the project again, it opens in Land mode with your drawing. ([#506](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/506))
- **Validate: dead ends.** **Validate** lists each street tile exit that has no road and no street tile in front of it. The new **Dead ends** layer shows these exits on the map. ([#526](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/526))
- **Validate: water over dry ground.** From about 30 m away, the game can show water over dry ground that is lower than the water near it. **Validate** now finds this ground. **Raise ground** lifts it just above the water and blends it into the ground around it. ([#525](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/525))
- **Districts legend.** When the map shows a town plan, a legend in the top-right corner shows the colour of each district. ([#549](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/549))

### Changes

- **Draw your own land** on the start screen asks only for the map size, then opens Land mode. ([#510](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/510))
- The **World** tab shows the biome shares as a pie chart. ([#500](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/500))
- The Game Link trail is a thicker yellow line with a black edge. It has the same width at all zoom levels. ([#509](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/509))
- Guided tour tips have the opposite colours to the editor, so you can see them better. ([#502](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/502))
- The export option **Rebuild the area around the player** is now **Rebuild the changed chunks in the open save**. ([#513](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/513))
- **Pinned** is gone from the **Place on the map** tool of the **Features** stage. Features and wilderness POIs that you place by hand still stay when you run the stage again. ([#503](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/503))
- In Land mode, a message box tells you when the editor does not add land because it is too small. ([#504](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/504))
- When no world is open, **Import Heightmap...**, **Export Heightmap...** and **Export Map Image...** in the **File** menu are not available. ([#508](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/508))

### Fixes

- Where a long river went through higher ground, the hills showed through the water. ([#561](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/561))
- A long river that you placed by hand kept its old water levels after the ground changed, and could be dry. ([#554](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/554))
- When no river fit where you clicked, an empty **Place river** step went into History. ([#562](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/562))
- A change to the Bridge or Town tool options while a stage, a save or an export ran could change the world. ([#591](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/591))
- A save or an export over a world deleted all the `.bak` files in its folder. Now it deletes only `main.ttw.bak`. ([#592](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/592))
- **Teleport Here**, **Take Picture** and the **Teleport** buttons on the **Issues** tab were available before the game could use them. ([#560](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/560), [#569](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/569))
- After a change between Light and Dark, the issue marks and the favourite stars kept the old colours. ([#493](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/493))
- A world tour that you started in Land mode pointed at hidden controls. A tour step for a stage that placed nothing did not complete. ([#491](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/491), [#492](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/492))
- The CLI `new` and `export` commands wrote prefabs without ground level. ([#468](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/468))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.6.0 (2026-12-06)

This full release has all the changes since v2.5.0. Copies of v2.5.0 update to this version from **Help > Check for Updates**.

**Gnostic Game Link 1.3.0 comes with this release.** Download `GnosticGameLink-1.3.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods` in place of the old version. The editor also works with Game Link 1.2.0, but then you do not get the Game Link changes below.

### New

- **New start screen.** The start screen has new art and a faint map of the biomes in the background. **Quick world** makes a playable world in one click: select a **Size** and a **Preset**, then click **Make world**. The editor makes a world with land to the edges and runs **Generate all**. Four cards open **New world...**, **Open...**, **Draw your own land** and **Guided tours...**. The **Recent** list shows the name, type, size and date of each world: click one to open it. Until a world is open, the editing panels are hidden. ([#457](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/457), [#460](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/460), [#474](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/474), [#505](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/505))
- **Simpler New World dialog.** The dialog shows the main choices first: name, size, **Land shape**, **Biomes**, a **Preset** for the Generate stages, and **Seed**. Ground height, edges, coast and biome shares are under **Advanced**. **Create & Generate** makes the world and runs **Generate all**. **Create blank** makes the world for you to run each stage yourself. The dialog remembers your choices for the next world. ([#459](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/459), [#469](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/469))
- **Generate all.** Click **Generate all** at the top of the **Generate** panel to run every stage, from the terrain to the spawn points. One progress bar and one **Cancel** cover the run. When some stages are complete, the button becomes **Generate remaining** and runs only the stages that still need to run. Each stage is its own undo step. A stage that ran and placed nothing shows **Nothing placed**. ([#458](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/458), [#464](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/464), [#479](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/479))
- **More Land mode tools.** **Outline** fills a coast that you trace with land. Hold **Alt** to cut out water. **Brush** and **Erase** paint land and water: **[** and **]** change the brush size. **Import picture...** puts a PNG or JPEG map on the map as a guide. **Trace...** finds the land in the picture, also from a heightmap with a **Sea level**. The `.7dmap` project keeps the guide picture. The exported world does not get it. ([#111](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/111))
- **New Generate presets.** There are now eleven built-in presets. New: **Many cities**, **Many small towns**, **Road trip** and **Hardcore**. **Big cities** and **Rugged** are stronger, **Easy start** puts a trader in each town, and **Waterways** builds bridges. **Border towns** and **Wasteland heavy** are gone. If you saved a preset with the name of a new built-in preset, the editor adds ` (saved)` to its name. ([#476](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/476), [#490](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/490))
- **New guided tours.** **Trace a picture** shows how to trace a map picture or a heightmap in Land mode. **Change a world you have** shows how to move and replace POIs, make spawn points, then **Validate** and **Export**. The drawing tours start at **New World** when the open world is not a drawn world. ([#477](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/477), [#489](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/489), [#495](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/495), [#498](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/498))
- **Step through the map in the game.** On the **Issues** tab, **Step through** lists **Issues**, **Traders**, **Spawn points**, **Tier 5 POIs** or **Towns**, in an order that goes round the map. Click **Teleport** on a row to go there in the game. With **Enable in-game shortcuts**, press **Ctrl+Alt+Right** or **Ctrl+Alt+Left** in the game to go to the next or previous stop. ([#215](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/215))
- **Player trail.** While **Show player** is on, the editor draws a purple trail where the player goes. **Show player**, **Follow player**, **Show trail** and **Clear trail** are now buttons in the bottom-right corner of the map, not in the **Layers** menu. ([#218](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/218), [#445](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/445), [#455](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/455))
- **Light or Dark theme.** **Settings > Theme** now has **System**, **Light** and **Dark**. The change applies at once, with no restart. ([#447](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/447))
- **CLI: generate.** `mapeditor-cli generate <project.7dmap> --stages <list>` runs Generate stages again on a saved project, with the settings and seeds in the project. `--seed`, `--out` and `--export` are optional. ([#182](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/182))

#### Gnostic Game Link 1.3.0

- **Show in editor.** In the game, press **F1** and enter `editor`. The editor centres its map on your place and selects the POI you stand in. Open the project of that world in the editor first. ([#217](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/217))
- **Vehicles.** While you ride a vehicle, the player arrow in the editor turns with you, as the game's compass does. A pin that you make with the `pin` command while you ride gets the same direction. ([#411](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/411))
- **Backups.** Before a rebuild, Game Link always keeps the backup it just made. Before, it could delete the new backup when older backups had later times, for example after a change to the computer's clock. ([#402](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/402))
- **Pictures.** When one picture of **Take pictures of selection** does not draw in time, the editor tries it one more time. If it still fails, the game's `Player.log` lists the chunks that did not draw. ([#295](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/295))

### Changes

- **Only the right mouse button moves the map.** With **Select**, a left drag on empty ground no longer moves the map. ([#388](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/388))
- **Re-roll** in stage 2 (**Town sites**) starts stage 2 again. If the world has built towns or items from later stages, the editor asks first. Then it removes the towns, features, highways, wilderness POIs and spawn points that are not pinned, and plans new towns. One **Ctrl+Z** puts everything back. **Plan towns** after **Build** works the same way. ([#406](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/406))
- **Export World** has three sections: **Destination**, **After export** and **Validation**. The issues list is under **Show the issues**, and opens when the world has errors. ([#392](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/392))
- The warning before **Rebuild the area around the player** is shorter, in the same style. The button is now **Rebuild**. The details are under **Show details**. ([#389](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/389))
- **Help > Keyboard Shortcuts** shows each group as a card, with each key in its own box. ([#449](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/449))

### Fixes

- **Two editor windows** no longer share one recovery copy, and no longer lose each other's town presets, Generate presets or favourite prefabs. At start, the editor offers the most recent recovery copy of a window that is no longer open. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- An export could leave changed chunks out of the next **Rebuild the area around the player**, for example when the editor stopped during the export. ([#396](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/396))
- A `null` town preset in `settings.json` stopped the editor at start. ([#397](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/397))
- **Validate** warned about road steps under POIs that are not in the prefab library, for example modded POIs. ([#398](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/398))
- A wide side panel could leave little room for the map in a narrow window. ([#401](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/401))
- A change of the game folder while a Generate stage ran could damage the edit. ([#412](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/412))
- Work that waited for the game data to load could run on another world. ([#413](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/413))
- **Cancel** on **1 Terrain** did nothing after the progress bar was full. ([#438](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/438))
- When you deleted a Generate preset and the editor could not save its settings, the status bar told you that the delete was complete. ([#454](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/454))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Game Link: you move or delete the POI of an active quest, then rebuild. The game can then show an error when you load the save again. We found this in the game code, but not in a game yet. To be safe, finish or drop the quest before you rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.5.0 (2026-12-01)

This full release has all the changes since v2.4.0, with all the changes from the [release candidate](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.5.0-rc.1). Copies of v2.4.0 update to this version from **Help > Check for Updates**.

**This editor needs Gnostic Game Link 1.2.0.** Download `GnosticGameLink-1.2.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods` in place of the old version. With an older Game Link, the editor shows a red Game Link plug and stops the Game Link features. ([#290](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/290))

### New

- **Messages panel.** The **Messages** panel under the map keeps all the status messages of the session, with their times. Errors and warnings have an icon, and routine messages are dim. A Generate stage adds the full text of each stage card that changed. **Copy** copies the selected lines, or all lines, as text that you can paste into an issue. **Clear** empties the list. To show or hide the panel, use **View > Messages**, the button in the status bar, or **Ctrl+M**. When you click a line, the keys scroll the panel and do not change the map. The panel always leaves room for the map, and gets its height back when the window grows. ([#225](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/225), [#360](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/360), [#393](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/393), [#394](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/394))

#### Gnostic Game Link 1.2.0

- **Save backup before a rebuild.** Game Link makes a backup of the save before **Rebuild the area around the player** changes it. The backup goes in `%APPDATA%\7DaysToDie\GnosticGameLink\Backups\<world>`. It keeps the last 3 backups of each save. If the backup fails, the game does not rebuild. If the save is not the playtest save, the warning tells you, and **Cancel** is the default button. The manual tells you how to restore a backup. ([#290](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/290))
- **Rebuild only the changed chunks.** **Rebuild the area around the player** now rebuilds only the chunks that your map changes touch, at all places on the map. It rebuilds all of each POI on these chunks. Chunks that you did not change keep their player buildings, loot, bedrolls and land claims. The **Radius** box is gone. The editor also keeps the changes from an export with **Do nothing**, and the next rebuild includes them. The warning gives the number of chunks and areas, and tells you when the rebuild covers most of the map. ([#311](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/311))
- **Start a new playtest save.** In **Export World**, select **After export > Start a new playtest save in the game**. The editor makes a backup of the old `<world> Playtest` save and deletes it. Then the game makes a new playtest save from the exported world, with new ground, POIs, trees and enemy spawn points. **Open the playtest save in the game** continues the save, and it is unavailable until a playtest save exists. While the editor makes the backup, **Shift-Esc** cancels: the old save does not change, and the game does not open it. ([#373](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/373), [#395](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/395))
- **A rebuild makes the trees and rocks again.** In the rebuilt chunks, the game makes the trees and rocks again from the exported world. They stand on the new ground and keep off new roads and POIs. Trees that you cut down in these chunks come back. On a large map, the game can stop for some seconds while it makes them. ([#374](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/374))
- **A rebuild resets the POIs.** A rebuild clears the sleeping enemies, triggers and walls of the old POIs in the rebuilt chunks. Then the game makes them again from the new POIs. A POI that you moved or deleted leaves no sleeping enemies or triggers at its old place. Each POI in the rebuilt chunks starts new. ([#380](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/380))
- **The game stops its chunk loading during a rebuild**, so it cannot load an old chunk from the save during the rebuild. The game starts the chunk loading again after the rebuild, also when the rebuild fails. If the chunk loading does not stop in time, the rebuild changes nothing and the editor tells you that it failed. ([#387](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/387))
- **Pictures.** With **Layers > Show player** on, the player arrow now follows the player while the editor takes pictures. **Take pictures of selection** and **Take pictures...** now stop only with **Shift-Esc**, as the other Game Link waits do. Before, a plain **Esc** stopped them. ([#294](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/294), [#357](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/357))

### Changes

- **A click on a POI in the Prefabs tab always starts the Prefabs tool** with that POI under the pointer. Before, when the map had a selected POI, the click replaced that POI. **To replace a POI**, select it on the map and click **Replace…** on its card. Then click the new POI in the **Prefabs** tab, and click **Replace**. **Back** (**Esc**) cancels. ([#386](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/386))
- **Roads have no steps.** After the **Highways** stage draws each road, it changes the steps across the road into short ramps. Where a new road meets, crosses or goes on an older road, the older road keeps its height. The new road slopes to it, also on a causeway. **Validate** warns about a step of more than one block across a road. Run **Highways** again on an existing world to get the new roads. ([#312](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/312), [#313](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/313), [#327](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/327))
- **Gravel roads are not too steep to drive.** The gravel roads of the **Highways** and **Wilderness** stages go around a steep hill when they can. Where a road is still too steep, the stage cuts into the hill and fills the dips. Then the road goes up no more than 1 m in 4 m (25%). A wilderness POI with no drivable route to a road gets no gravel road. Asphalt highways do not change. Run **Highways** and **Wilderness** again on an existing world to get the new roads. ([#332](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/332), [#336](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/336))
- **Generate terrain** for **Only an area** takes down the stage 2 towns in and near the area, built and planned. It does not plan them again. To put a town there, use the **Town** tool. The question before the run gives the number of towns and their types. The **Town sites** card shows how many towns the run took down. Undo puts the towns back. ([#348](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/348), [#250](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/250), [#321](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/321))
- **Page Up** and **Page Down** do nothing while you drag a POI in **Select** or the **Prefabs** tool. Before, the drop lost the change. To change the height, release the mouse button first. ([#355](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/355))

### Fixes

- **Save** could write a project that was too large to open again. Now the save fails with a message, and the old file does not change. ([#315](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/315))
- **One incorrect value in `settings.json` reset all the settings**, also your presets, favourite prefabs and recent files. Now only that value goes back to its default. The editor keeps a copy of the old file. ([#246](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/246))
- **Open World Folder** lost the POIs and spawn points with negative positions in some worlds that v2.3.0 or older exported. This occurred with a Swedish, Finnish, Norwegian, Lithuanian, Arabic, Hebrew or Persian region format. ([#316](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/316))
- An export to the same folder marked a saved project as unsaved when the project had edits since the last export. Now the project stays saved. An export still marks a project as unsaved if it goes to a different folder or makes a new world ID. It also does if it adds a spawn point or a `main.ttw` file. If you export unsaved edits and then undo them, the project stays unsaved until you save it. ([#407](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/407))
- **Ctrl+O** or **Ctrl+N** during a terrain stroke could skip the save question. Now the editor ends the stroke first, and then asks. **Alt+F4** during a stroke or a drag now closes the window. ([#322](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/322))
- **Move spawn** on a Validate issue could stop the editor for some seconds when the spawn point was in a large town. ([#284](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/284))
- On a turned street tile, a POI that is smaller than its lot stood at the back of the lot, away from the street. Now it stands at the street side. **Towns built with v2.4.0 on turned street tiles can have POIs at the back of their lots: run Generate stage 2 again.** ([#282](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/282), [#384](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/384))
- A town that stage 2 built over a drawn canyon or crater went down to the floor of the canyon or crater. Now the stage takes out the feature first. ([#283](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/283))
- **Generate terrain** for **Only an area** took down a POI or a street tile but left its cars, props and POIs. ([#320](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/320))
- When you deleted, moved or resized one of two bridges that touch, the ground of the bridge could stay in the terrain. A deleted bridge could also take away the paint of a later road. ([#317](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/317), [#318](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/318))
- A move or a turn in **Multi-select** put each POI on the ground. Now each POI keeps its height above or below the ground. ([#292](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/292))
- **Delete** during a drag of a spawn point or a POI changed the ground at the drag position. A lost drag could bring back the deleted spawn point. ([#323](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/323))
- After **Undo** or **Redo**, the planned towns could be different from the world. ([#251](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/251))
- The **Highways** stage planned bridges on or beside roads that you drew across water. A street tile that goes across the map edge got no highway. ([#194](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/194), [#252](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/252))
- **Validate** offered **Level road** for a car wreck on a bridge deck. ([#319](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/319))
- In **Select**, a pointer move during a **Generate terrain** run could show an error. ([#324](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/324))
- An export said "Export failed" when the editor could not find the saves of the game for the world. But the export was complete. ([#377](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/377))
- When the world has no project file, **Take Picture** now tells you to click **File > Save Project As...** and keep the name that it gives. ([#356](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/356))
- During a Generate run, a refused command said "Wait for the current save or load to finish." Now it says "Wait for the current operation to finish." ([#349](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/349))
- `mapeditor-cli --help` made a world folder with the name `--help`. Now it shows the usage. ([#337](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/337))
- The times in `crash.log` are now local time with the offset from UTC. ([#230](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/230))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- If a rebuild moves or deletes the POI of an active clear quest, the quest can fail when the save loads. Finish or drop the quests in the area before a rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.5.0-rc.1 (2026-11-30)

A release candidate for v2.5.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**This editor needs Gnostic Game Link 1.2.0.** Download `GnosticGameLink-1.2.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods` in place of the old version. With an older Game Link, the editor shows a red Game Link plug and stops the Game Link features. ([#290](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/290))

### New

- **Messages panel.** The **Messages** panel under the map keeps all the status messages of the session, with their times. Errors and warnings have an icon, and routine messages are dim. A Generate stage adds the full text of each stage card that changed. **Copy** copies the selected lines, or all lines, as text that you can paste into an issue. **Clear** empties the list. To show or hide the panel, use **View > Messages**, the button in the status bar, or **Ctrl+M**. When you click a line, the keys scroll the panel and do not change the map. The panel always leaves room for the map, and gets its height back when the window grows. ([#225](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/225), [#360](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/360), [#393](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/393), [#394](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/394))

#### Gnostic Game Link 1.2.0

- **Save backup before a rebuild.** Game Link makes a backup of the save before **Rebuild the area around the player** changes it. The backup goes in `%APPDATA%\7DaysToDie\GnosticGameLink\Backups\<world>`. It keeps the last 3 backups of each save. If the backup fails, the game does not rebuild. If the save is not the playtest save, the warning tells you, and **Cancel** is the default button. The manual tells you how to restore a backup. ([#290](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/290))
- **Rebuild only the changed chunks.** **Rebuild the area around the player** now rebuilds only the chunks that your map changes touch, at all places on the map. It rebuilds all of each POI on these chunks. Chunks that you did not change keep their player buildings, loot, bedrolls and land claims. The **Radius** box is gone. The editor also keeps the changes from an export with **Do nothing**, and the next rebuild includes them. The warning gives the number of chunks and areas, and tells you when the rebuild covers most of the map. ([#311](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/311))
- **Start a new playtest save.** In **Export World**, select **After export > Start a new playtest save in the game**. The editor makes a backup of the old `<world> Playtest` save and deletes it. Then the game makes a new playtest save from the exported world, with new ground, POIs, trees and enemy spawn points. **Open the playtest save in the game** continues the save, and it is unavailable until a playtest save exists. While the editor makes the backup, **Shift-Esc** cancels: the old save does not change, and the game does not open it. ([#373](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/373), [#395](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/395))
- **A rebuild makes the trees and rocks again.** In the rebuilt chunks, the game makes the trees and rocks again from the exported world. They stand on the new ground and keep off new roads and POIs. Trees that you cut down in these chunks come back. On a large map, the game can stop for some seconds while it makes them. ([#374](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/374))
- **A rebuild resets the POIs.** A rebuild clears the sleeping enemies, triggers and walls of the old POIs in the rebuilt chunks. Then the game makes them again from the new POIs. A POI that you moved or deleted leaves no sleeping enemies or triggers at its old place. Each POI in the rebuilt chunks starts new. ([#380](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/380))
- **The game stops its chunk loading during a rebuild**, so it cannot load an old chunk from the save during the rebuild. The game starts the chunk loading again after the rebuild, also when the rebuild fails. If the chunk loading does not stop in time, the rebuild changes nothing and the editor tells you that it failed. ([#387](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/387))
- **Pictures.** With **Layers > Show player** on, the player arrow now follows the player while the editor takes pictures. **Take pictures of selection** and **Take pictures...** now stop only with **Shift-Esc**, as the other Game Link waits do. Before, a plain **Esc** stopped them. ([#294](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/294), [#357](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/357))

### Changes

- **A click on a POI in the Prefabs tab always starts the Prefabs tool** with that POI under the pointer. Before, when the map had a selected POI, the click replaced that POI. **To replace a POI**, select it on the map and click **Replace…** on its card. Then click the new POI in the **Prefabs** tab, and click **Replace**. **Back** (**Esc**) cancels. ([#386](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/386))
- **Roads have no steps.** After the **Highways** stage draws each road, it changes the steps across the road into short ramps. Where a new road meets, crosses or goes on an older road, the older road keeps its height. The new road slopes to it, also on a causeway. **Validate** warns about a step of more than one block across a road. Run **Highways** again on an existing world to get the new roads. ([#312](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/312), [#313](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/313), [#327](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/327))
- **Gravel roads are not too steep to drive.** The gravel roads of the **Highways** and **Wilderness** stages go around a steep hill when they can. Where a road is still too steep, the stage cuts into the hill and fills the dips. Then the road goes up no more than 1 m in 4 m (25%). A wilderness POI with no drivable route to a road gets no gravel road. Asphalt highways do not change. Run **Highways** and **Wilderness** again on an existing world to get the new roads. ([#332](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/332), [#336](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/336))
- **Generate terrain** for **Only an area** takes down the stage 2 towns in and near the area, built and planned. It does not plan them again. To put a town there, use the **Town** tool. The question before the run gives the number of towns and their types. The **Town sites** card shows how many towns the run took down. Undo puts the towns back. ([#348](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/348), [#250](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/250), [#321](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/321))
- **Page Up** and **Page Down** do nothing while you drag a POI in **Select** or the **Prefabs** tool. Before, the drop lost the change. To change the height, release the mouse button first. ([#355](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/355))

### Fixes

- **Save** could write a project that was too large to open again. Now the save fails with a message, and the old file does not change. ([#315](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/315))
- **One incorrect value in `settings.json` reset all the settings**, also your presets, favourite prefabs and recent files. Now only that value goes back to its default. The editor keeps a copy of the old file. ([#246](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/246))
- **Open World Folder** lost the POIs and spawn points with negative positions in some worlds that v2.3.0 or older exported. This occurred with a Swedish, Finnish, Norwegian, Lithuanian, Arabic, Hebrew or Persian region format. ([#316](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/316))
- **Ctrl+O** or **Ctrl+N** during a terrain stroke could skip the save question. Now the editor ends the stroke first, and then asks. **Alt+F4** during a stroke or a drag now closes the window. ([#322](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/322))
- **Move spawn** on a Validate issue could stop the editor for some seconds when the spawn point was in a large town. ([#284](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/284))
- On a turned street tile, a POI that is smaller than its lot stood at the back of the lot, away from the street. Now it stands at the street side. **Towns built with v2.4.0 on turned street tiles can have POIs at the back of their lots: run Generate stage 2 again.** ([#282](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/282), [#384](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/384))
- A town that stage 2 built over a drawn canyon or crater went down to the floor of the canyon or crater. Now the stage takes out the feature first. ([#283](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/283))
- **Generate terrain** for **Only an area** took down a POI or a street tile but left its cars, props and POIs. ([#320](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/320))
- When you deleted, moved or resized one of two bridges that touch, the ground of the bridge could stay in the terrain. A deleted bridge could also take away the paint of a later road. ([#317](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/317), [#318](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/318))
- A move or a turn in **Multi-select** put each POI on the ground. Now each POI keeps its height above or below the ground. ([#292](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/292))
- **Delete** during a drag of a spawn point or a POI changed the ground at the drag position. A lost drag could bring back the deleted spawn point. ([#323](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/323))
- After **Undo** or **Redo**, the planned towns could be different from the world. ([#251](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/251))
- The **Highways** stage planned bridges on or beside roads that you drew across water. A street tile that goes across the map edge got no highway. ([#194](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/194), [#252](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/252))
- **Validate** offered **Level road** for a car wreck on a bridge deck. ([#319](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/319))
- In **Select**, a pointer move during a **Generate terrain** run could show an error. ([#324](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/324))
- An export said "Export failed" when the editor could not find the saves of the game for the world. But the export was complete. ([#377](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/377))
- When the world has no project file, **Take Picture** now tells you to click **File > Save Project As...** and keep the name that it gives. ([#356](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/356))
- During a Generate run, a refused command said "Wait for the current save or load to finish." Now it says "Wait for the current operation to finish." ([#349](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/349))
- `mapeditor-cli --help` made a world folder with the name `--help`. Now it shows the usage. ([#337](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/337))
- The times in `crash.log` are now local time with the offset from UTC. ([#230](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/230))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- If a rebuild moves or deletes the POI of an active clear quest, the quest can fail when the save loads. Finish or drop the quests in the area before a rebuild. ([#383](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/383))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.4.0 (2026-11-27)

This full release has all the changes since v2.3.0, with all the changes from the [release candidates](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.4.0-rc.3). Copies of v2.3.0 update to this version from **Help > Check for Updates**.

**This editor needs Gnostic Game Link 1.1.0.** Download `GnosticGameLink-1.1.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods` in place of the old version. With Game Link 1.0.0, the editor shows a red Game Link plug and stops the Game Link features.

### New

- **Copy and paste.** In **Select**, **Ctrl+C** copies the selected prefab or spawn point. In **Multi-select**, it copies the whole group, with the spacing, directions and heights of the items. **Ctrl+V** puts the copy on the pointer: **Q** and **E** turn it, a click puts it on the map, and **Esc** cancels. You can paste in another editor window or project. Pieces of bridges are not copied. A paste and a Multi-select drag snap to nearby street tiles. Hold **Alt** to stop the snap. ([#173](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/173))
- **Ruler.** The **Ruler** tool (**K**) measures on the map. Click to add points. Each part shows its length, height difference and slope, and the last point shows the total. Drag to measure one straight line. The Ruler does not change the world. ([#174](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/174))
- **World statistics.** The **World** tab shows the biomes, land and water, the height range and an estimate of the road length. It also counts the POIs by tier and by biome, and the street tiles, towns, traders and spawn points. The numbers update shortly after each edit. `mapeditor-cli info` shows the same numbers. ([#175](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/175))
- **Guided tours.** **Help > Guided tours** has two tours: **Draw your own islands** and **Stages and tools together**. Each tip points at the control to use, and the tour moves on when you do the step. After you make a new world, the editor offers the islands tour. ([#123](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/123))
- **Resize a bridge.** In the **Bridge** tool, drag a ramp of a bridge to make the bridge longer or shorter. A selected bridge shows an outline around its deck and ramps. ([#160](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/160))
- **Check for updates at start.** The installed editor looks for a new version when it starts, and asks if you want to install it. To stop the check, clear **Settings > Check for updates at start**. ([#155](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/155))
- **Window position.** The editor opens where you closed it, on the same monitor. ([#150](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/150))

#### Gnostic Game Link 1.1.0

- **Take pictures.** Right-click a POI or a place on the map and click **Take Picture**. The game moves the player there and takes a picture from above, with the HUD hidden. The editor saves the PNG in a `<project name> pictures` folder next to the project. To take a group of pictures, use **Take pictures of selection** in **Multi-select**, or **Take pictures...** on the **Issues** tab. ([#193](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/193), [#196](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/196))
- **Open the world in the game.** In **Export World**, select **After export > Open the playtest save in the game**. The game opens a save named `<world> Playtest`, and the editor teleports you to the centre of the map view. If the game has another save open, the editor asks first. Your other saves do not change. ([#176](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/176), [#220](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/220))
- **Rebuild the area around the player.** In **Export World**, select **After export > Rebuild the area around the player** and set the radius. The game saves, and the editor writes the world. Then the game loads the same save and makes the area around you again from the new world. Player buildings, loot, bedrolls and land claims in that area are lost, so back up your save first. The warning shows how many chunks the game will rebuild. ([#180](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/180), [#222](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/222), [#245](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/245))
- **Pins.** In the game, open the console and type `pin` and a note. The editor collects the pins. They show on the map and in the **Pins** list on the **Issues** tab, with **Teleport** and **Delete**. The project keeps them. ([#179](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/179))
- **Plug colours.** The Game Link plug in the status bar has four colours. Grey: the game does not reply. Yellow: the game is not on this world. Green: the game is on this world. Red: the mod is too old, or the session check fails. Point to the plug to see why. ([#151](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/151), [#233](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/233))
- **Session token.** Game Link accepts requests only from the editor. Each time the game starts, Game Link makes a new token that the editor reads. ([#186](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/186))
- **Shift-Esc** stops the wait for the game before an export, the automatic teleport and the wait for a rebuild. The editor also stops the wait if the game closes. ([#220](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/220), [#234](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/234))

### Changes

- **Highways join roads that go the same way**, at a junction, so you do not get two roads side by side. The ground beside every road slopes gently into the terrain, with no cliffs. This applies to generated roads, town roads, bridge ramps and the **Road** tool. **The same seed now gives different highway routes.** Run **Highways** again on an existing world to get the new roads. ([#163](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/163))
- **Towns have more space between them.** Towns from **Plan towns** keep at least one free 150 m cell between them, and the **Town** tool keeps the same gap from other towns. **The same seed can give a different town layout.** ([#210](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/210))
- **Let towns cross biome borders** is now under **One trader per town** in the Towns stage, not under **More settings**. ([#156](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/156))
- In the Flat theme, the strip under the ribbon has no empty line for the **Select** and **Spawn points** tools. The status bar shows the selected spawn point. ([#158](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/158), [#243](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/243))
- Projects that you save with this version do not open in v2.3.0 or older versions. ([#306](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/306))

### Fixes

- **With a Swedish, Finnish, Norwegian or Lithuanian region format in Windows, an exported world lost most of its POIs** when you opened it again. To fix a world that you exported before, export it again from your project. ([#269](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/269))
- **Build World** and **Generate terrain** kept the towns from the **Town** tool, the POIs, roads, spawn points and bridges at their old height. On the new ground, a town could float above the ground or go into it. Now new terrain removes everything on the new ground, also the items that you put with the tools. For **Only an area**, it removes only the items in the area and near it. The editor asks before it starts, and Undo puts everything back. ([#302](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/302))
- A road that you drew from the end of a **Bridge** tool ramp got a ridge and a drop where it meets the ramp. This occurred after the next Generate run. Now the editor keeps the ground and roads that you changed after you built a bridge. This also applies when you move a bridge or take it down. On an older map, click **Rebuild all** in the **Bridge** tool, then draw each join again with the **Road** tool. ([#306](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/306))
- When two towns stood next to each other at different heights, the game showed a wall at the edge of their street tiles. Worlds made before this fix keep their walls until you build their towns again. ([#210](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/210))
- Highways cut through the street tiles of towns. Now roads meet street tiles only at the street exits. ([#164](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/164))
- An undo of a whole-map **Terrain** run with a land shape left sea water on dry land. ([#271](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/271))
- A **Terrain** run on selected tiles left towns and features beside the tiles floating or buried. Now the run takes them down, and you can build the towns again. ([#279](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/279))
- An undo could put back the old ground but keep the newer town sites. **Plan towns** and **Re-roll** are now one undo step each. ([#139](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/139))
- Planned town outlines went away when you left the **Generate** tab. ([#187](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/187))
- A project with a missing world file opened with no warning. Now the editor shows which files are missing. ([#140](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/140))
- In **Multi-select**, a turn could put a prefab on top of a POI that is not in the selection. Now the turn stops. ([#141](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/141))
- **Esc** or a tool key during a terrain stroke kept the change with no undo step, and **Save**, **Undo** and **Close** stayed unavailable. The same keys during a drag of a spawn point or a prefab kept the move with no undo step. ([#247](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/247), [#270](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/270))
- A bridge drag that lost the mouse built the bridge at the last pointer position. ([#249](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/249))
- **Page Up** and **Page Down** moved a bridge piece that the Highways stage built. ([#248](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/248))
- Validate warned about the road beside a bridge piece, and **Level road** raised the ground into the bridge. ([#280](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/280))
- In a world from the game's RWG, the editor treated river paths as roads. A POI next to a river dropped to the riverbed. ([#281](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/281))
- **Cancel** at the save question when you close the editor discarded your Land mode drawing. ([#273](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/273))
- **Help > Check for Updates** could install while a stage, a save or an export ran, and a failed download could lose your unsaved work. ([#238](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/238), [#272](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/272))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.4.0-rc.3 (2026-11-27)

The third release candidate for v2.4.0. It has all the changes in [v2.4.0-rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.4.0-rc.1) and [v2.4.0-rc.2](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.4.0-rc.2), and this fix. Only copies of a test version update to it. To try it, download it from the releases page.

**This editor needs Gnostic Game Link 1.1.0**, the same as v2.4.0-rc.1 and rc.2. If you do not have it, download `GnosticGameLink-1.1.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`.

### Fixes

- A road that you drew from the end of a **Bridge** tool ramp got a ridge and a drop where it meets the ramp. This occurred after the next Generate run, because Generate builds these bridges again and put back the old ground under the ramps. This also happened in v2.3.0. Now the editor keeps the ground and roads that you changed after you built a bridge. This also applies when you move a bridge or take it down. A bridge from an older version uses the old way one more time. On an older map, click **Rebuild all** in the **Bridge** tool. Then draw each join again with the **Road** tool. ([#306](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/306))

### Changes

- Projects that you save with this version do not open in v2.4.0-rc.2 or older versions. ([#306](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/306))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.4.0-rc.2 (2026-11-27)

The second release candidate for v2.4.0. It has all the changes in [v2.4.0-rc.1](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases/tag/v2.4.0-rc.1), and this fix. Only copies of a test version update to it. To try it, download it from the releases page.

**This editor needs Gnostic Game Link 1.1.0**, the same as v2.4.0-rc.1. If you do not have it, download `GnosticGameLink-1.1.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`.

### Fixes

- **Build World** and **Generate terrain** kept the towns from the **Town** tool, the POIs, roads, spawn points and bridges at their old height. On the new ground, a town could float above the ground or go into it. This also happened in v2.3.0. Now new terrain removes everything on the new ground, also the items that you put with the tools. For **Only an area**, it removes only the items in the area and near it. The editor asks before it starts, and Undo puts everything back. ([#302](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/302))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.4.0-rc.1 (2026-11-26)

A release candidate for v2.4.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

**This editor needs Gnostic Game Link 1.1.0.** Download `GnosticGameLink-1.1.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods` in place of the old version. With Game Link 1.0.0, the editor shows a red Game Link plug and stops the Game Link features.

### New

- **Copy and paste.** In **Select**, **Ctrl+C** copies the selected prefab or spawn point. In **Multi-select**, it copies the whole group, with the spacing, directions and heights of the items. **Ctrl+V** puts the copy on the pointer: **Q** and **E** turn it, a click puts it on the map, and **Esc** cancels. You can paste in another editor window or project. Pieces of bridges are not copied. A paste and a Multi-select drag snap to nearby street tiles. Hold **Alt** to stop the snap. ([#173](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/173))
- **Ruler.** The **Ruler** tool (**K**) measures on the map. Click to add points. Each part shows its length, height difference and slope, and the last point shows the total. Drag to measure one straight line. The Ruler does not change the world. ([#174](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/174))
- **World statistics.** The **World** tab shows the biomes, land and water, the height range and an estimate of the road length. It also counts the POIs by tier and by biome, and the street tiles, towns, traders and spawn points. The numbers update shortly after each edit. `mapeditor-cli info` shows the same numbers. ([#175](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/175))
- **Guided tours.** **Help > Guided tours** has two tours: **Draw your own islands** and **Stages and tools together**. Each tip points at the control to use, and the tour moves on when you do the step. After you make a new world, the editor offers the islands tour. ([#123](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/123))
- **Resize a bridge.** In the **Bridge** tool, drag a ramp of a bridge to make the bridge longer or shorter. A selected bridge shows an outline around its deck and ramps. ([#160](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/160))
- **Check for updates at start.** The installed editor looks for a new version when it starts, and asks if you want to install it. To stop the check, clear **Settings > Check for updates at start**. ([#155](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/155))
- **Window position.** The editor opens where you closed it, on the same monitor. ([#150](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/150))

#### Gnostic Game Link 1.1.0

- **Take pictures.** Right-click a POI or a place on the map and click **Take Picture**. The game moves the player there and takes a picture from above, with the HUD hidden. The editor saves the PNG in a `<project name> pictures` folder next to the project. To take a group of pictures, use **Take pictures of selection** in **Multi-select**, or **Take pictures...** on the **Issues** tab. ([#193](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/193), [#196](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/196))
- **Open the world in the game.** In **Export World**, select **After export > Open the playtest save in the game**. The game opens a save named `<world> Playtest`, and the editor teleports you to the centre of the map view. If the game has another save open, the editor asks first. Your other saves do not change. ([#176](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/176), [#220](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/220))
- **Rebuild the area around the player.** In **Export World**, select **After export > Rebuild the area around the player** and set the radius. The game saves, and the editor writes the world. Then the game loads the same save and makes the area around you again from the new world. Player buildings, loot, bedrolls and land claims in that area are lost, so back up your save first. The warning shows how many chunks the game will rebuild. ([#180](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/180), [#222](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/222), [#245](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/245))
- **Pins.** In the game, open the console and type `pin` and a note. The editor collects the pins. They show on the map and in the **Pins** list on the **Issues** tab, with **Teleport** and **Delete**. The project keeps them. ([#179](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/179))
- **Plug colours.** The Game Link plug in the status bar has four colours. Grey: the game does not reply. Yellow: the game is not on this world. Green: the game is on this world. Red: the mod is too old, or the session check fails. Point to the plug to see why. ([#151](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/151), [#233](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/233))
- **Session token.** Game Link accepts requests only from the editor. Each time the game starts, Game Link makes a new token that the editor reads. ([#186](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/186))
- **Shift-Esc** stops the wait for the game before an export, the automatic teleport and the wait for a rebuild. The editor also stops the wait if the game closes. ([#220](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/220), [#234](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/234))

### Changes

- **Highways join roads that go the same way**, at a junction, so you do not get two roads side by side. The ground beside every road slopes gently into the terrain, with no cliffs. This applies to generated roads, town roads, bridge ramps and the **Road** tool. **The same seed now gives different highway routes.** Run **Highways** again on an existing world to get the new roads. ([#163](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/163))
- **Towns have more space between them.** Towns from **Plan towns** keep at least one free 150 m cell between them, and the **Town** tool keeps the same gap from other towns. **The same seed can give a different town layout.** ([#210](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/210))
- **Let towns cross biome borders** is now under **One trader per town** in the Towns stage, not under **More settings**. ([#156](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/156))
- In the Flat theme, the strip under the ribbon has no empty line for the **Select** and **Spawn points** tools. The status bar shows the selected spawn point. ([#158](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/158), [#243](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/243))

### Fixes

- **With a Swedish, Finnish, Norwegian or Lithuanian region format in Windows, an exported world lost most of its POIs** when you opened it again. ([#269](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/269))
- When two towns stood next to each other at different heights, the game showed a wall at the edge of their street tiles. Worlds made before this fix keep their walls until you build their towns again. ([#210](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/210))
- Highways cut through the street tiles of towns. Now roads meet street tiles only at the street exits. ([#164](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/164))
- An undo of a whole-map **Terrain** run with a land shape left sea water on dry land. ([#271](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/271))
- A **Terrain** run on selected tiles left towns and features beside the tiles floating or buried. Now the run takes them down, and you can build the towns again. ([#279](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/279))
- An undo could put back the old ground but keep the newer town sites. **Plan towns** and **Re-roll** are now one undo step each. ([#139](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/139))
- Planned town outlines went away when you left the **Generate** tab. ([#187](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/187))
- A project with a missing world file opened with no warning. Now the editor shows which files are missing. ([#140](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/140))
- In **Multi-select**, a turn could put a prefab on top of a POI that is not in the selection. Now the turn stops. ([#141](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/141))
- **Esc** or a tool key during a terrain stroke kept the change with no undo step, and **Save**, **Undo** and **Close** stayed unavailable. The same keys during a drag of a spawn point or a prefab kept the move with no undo step. ([#247](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/247), [#270](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/270))
- A bridge drag that lost the mouse built the bridge at the last pointer position. ([#249](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/249))
- **Page Up** and **Page Down** moved a bridge piece that the Highways stage built. ([#248](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/248))
- Validate warned about the road beside a bridge piece, and **Level road** raised the ground into the bridge. ([#280](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/280))
- In a world from the game's RWG, the editor treated river paths as roads. A POI next to a river dropped to the riverbed. ([#281](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/281))
- **Cancel** at the save question when you close the editor discarded your Land mode drawing. ([#273](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/273))
- **Help > Check for Updates** could install while a stage, a save or an export ran, and a failed download could lose your unsaved work. ([#238](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/238), [#272](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/272))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.3.0 (2026-11-21)

This full release has all the changes since v2.2.0, with all the changes from the three release candidates. Copies of v2.2.0 update to this version from **Help > Check for Updates**.

### New

- **Modern theme.** **Settings > Theme** has a new theme, **Modern**. The menus and the window title are in a slim title bar. The tools are in one row with their names. A row of icons opens the side bar, which can go on either side of the map. The Issues icon and the status bar show the number of errors and warnings. **Flat**, the layout you know, stays the default. ([#63](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/63))
- **Draw your own land.** In **New World**, select **Draw your own** to draw the land in Land mode. Drag boxes of land on the map, and hold **Alt** to cut out water. Each box has its own coast seed, fill and roughness. **Build World** makes the terrain from your drawing. The project keeps the drawing, so you can click **Edit land** and build again. ([#91](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/91), [#119](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/119))
- **Gnostic Game Link.** An optional mod for 7 Days to Die 3.4 connects the editor to the game on the same PC. Right-click the map and click **Teleport Here**, or right-click a POI and click **Add Waypoint**. In the Issues tab, click **Teleport** to go to an issue in the game. **Show player** shows where you are. Download `GnosticGameLink-1.0.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`. Play with EAC off, in single-player or as the host. Other programs can use the mod too: [docs/GAME-LINK.md](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/blob/main/docs/GAME-LINK.md) tells how. ([#92](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/92))
- **Multi-select tool.** The **Multi-select** tool (**M**) selects the POIs, traders, street tiles and spawn points in a box. Drag the group to move it. **Q** and **E** turn it, **PgUp** and **PgDn** move it up or down, and **Del** removes it. The status bar tells you what each key did. Each change is one undo step. ([#90](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/90), [#149](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/149))
- **History tab.** The **History** tab shows each edit, Generate stage, save and export, with its date and time. Click an entry to go to its area on the map. Click **Undo to here** or **Redo to here** to go back or forward to an edit. The project keeps the history. ([#57](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/57))
- **Town presets.** The **Town sites** stage has a **Preset** list. Save the town table and the town settings with a name, and use them again in any world. The editor adds 12 starter presets for 6K to 16K maps. ([#116](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/116))
- **World grid in map images.** **File > Export Map Image** has a **World grid** checkbox. The picture then shows the 150 m grid that towns snap to. ([#85](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/85))
- **Project files in File Explorer.** When you install with Setup, `.7dmap` files get their own icon, and a double-click opens the project in the editor. ([#93](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/93))

### Changes

- Water is a slate blue that gets darker as it gets deeper, on the map and in Land mode. ([#119](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/119))
- The **Generate** panel is easier to read. Each stage shows its main settings and its buttons. **More settings** holds the seed and the other settings. **Help** holds the longer text. New worlds use 15% route wiggle and a 120 m longest causeway for highways. ([#114](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/114))
- The editor no longer has **Review on the map** (stage 2) or **Place on the map** (stage 5). Use the **Town** tool and the **Prefabs** tools to put towns and POIs on the map. ([#114](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/114))
- Stage 1 no longer paints tile types or has **Show the last run's tile types**. Use the **Terrain** tools to shape the ground. Old projects still open. ([#115](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/115))

### Fixes

- A click to select a POI or a spawn point could move it a small distance. Now an item moves only when you drag it. In the Flat theme, the map also no longer moves when you select an item. ([#157](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/157))
- After **Save Project As** with a new name, **Export** still suggested the old world name, so an export could replace the old world. Now a project that you save with a new name exports with its new name. ([#165](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/165))
- A project did not open again if the world's original `biomes.png` or `radiation.png` was larger than the world. ([#73](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/73))
- An autosave that was still running when you saved or closed the world could bring back an old recovery copy. ([#74](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/74))
- A failed **Export Map Image** replaced the old PNG with a part of a file. Now the old PNG stays. ([#76](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/76))
- An export to the same folder as before marked the project changed. ([#82](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/82))
- If you saved a project before you built its planned towns, the town sites were gone when you opened it again. ([#127](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/127))
- An export to the same folder, with the folder name in other uppercase and lowercase letters, gave the world a new ID. ([#132](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/132))
- A world with land only near a corner exported with no spawn point. Now export finds dry ground anywhere on the map. If there is no dry ground, the export stops. ([#133](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/133))
- If you closed the editor during a save or an export, it did not close when the work finished. ([#136](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/136))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.3.0-rc.3 (2026-11-21)

The third release candidate for v2.3.0. It has all the changes in v2.3.0-rc.2 below, and these fixes. Only copies of a test version update to it. To try it, download it from the releases page.

### Fixes

- A click to select a POI or a spawn point could move it a small distance. This also happened in v2.2.0. Now an item moves only when you drag it. In the Flat theme, the map also no longer moves when you select an item. ([#157](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/157))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.3.0-rc.2 (2026-11-20)

The second release candidate for v2.3.0. It has all the changes in v2.3.0-rc.1 below, and these fixes. Only copies of a test version update to it. To try it, download it from the releases page.

### Fixes

- In the **Multi-select** tool, **PgUp** and **PgDn** did not show what they did. Now the status bar shows how many prefabs moved up or down. If you select only spawn points, a message tells you to select a prefab. ([#149](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/149))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.3.0-rc.1 (2026-11-20)

A release candidate for v2.3.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

### New

- **Modern theme.** **Settings > Theme** has a new theme, **Modern**. The menus and the window title are in a slim title bar. The tools are in one row with their names. A row of icons opens the side bar, which can go on either side of the map. The Issues icon and the status bar show the number of errors and warnings. **Flat**, the layout you know, stays the default. ([#63](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/63))
- **Draw your own land.** In **New World**, select **Draw your own** to draw the land in Land mode. Drag boxes of land on the map, and hold **Alt** to cut out water. Each box has its own coast seed, fill and roughness. **Build World** makes the terrain from your drawing. The project keeps the drawing, so you can click **Edit land** and build again. ([#91](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/91), [#119](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/119))
- **Gnostic Game Link.** An optional mod for 7 Days to Die 3.4 connects the editor to the game on the same PC. Right-click the map and click **Teleport Here**, or right-click a POI and click **Add Waypoint**. In the Issues tab, click **Teleport** to go to an issue in the game. **Show player** shows where you are. Download `GnosticGameLink-1.0.0.zip` from the release page and extract it into `%AppData%\7DaysToDie\Mods`. Play with EAC off, in single-player or as the host. ([#92](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/92))
- **Multi-select tool.** The **Multi-select** tool (**M**) selects the POIs, traders, street tiles and spawn points in a box. Drag the group to move it. **Q** and **E** turn it, **PgUp** and **PgDn** move it up or down, and **Del** removes it. Each change is one undo step. ([#90](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/90))
- **History tab.** The **History** tab shows each edit, Generate stage, save and export, with its date and time. Click an entry to go to its area on the map. Click **Undo to here** or **Redo to here** to go back or forward to an edit. The project keeps the history. ([#57](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/57))
- **Town presets.** The **Town sites** stage has a **Preset** list. Save the town table and the town settings with a name, and use them again in any world. The editor adds 12 starter presets for 6K to 16K maps. ([#116](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/116))
- **World grid in map images.** **File > Export Map Image** has a **World grid** checkbox. The picture then shows the 150 m grid that towns snap to. ([#85](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/85))
- **Project files in File Explorer.** When you install with Setup, `.7dmap` files get their own icon, and a double-click opens the project in the editor. ([#93](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/93))

### Changes

- Water is a slate blue that gets darker as it gets deeper, on the map and in Land mode. ([#119](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/119))
- The **Generate** panel is easier to read. Each stage shows its main settings and its buttons. **More settings** holds the seed and the other settings. **Help** holds the longer text. New worlds use 15% route wiggle and a 120 m longest causeway for highways. ([#114](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/114))
- The editor no longer has **Review on the map** (stage 2) or **Place on the map** (stage 5). Use the **Town** tool and the **Prefabs** tools to put towns and POIs on the map. ([#114](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/114))
- Stage 1 no longer paints tile types or has **Show the last run's tile types**. Use the **Terrain** tools to shape the ground. Old projects still open. ([#115](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/115))

### Fixes

- A project did not open again if the world's original `biomes.png` or `radiation.png` was larger than the world. ([#73](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/73))
- An autosave that was still running when you saved or closed the world could bring back an old recovery copy. ([#74](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/74))
- A failed **Export Map Image** replaced the old PNG with a part of a file. Now the old PNG stays. ([#76](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/76))
- An export to the same folder as before marked the project changed. ([#82](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/82))
- If you saved a project before you built its planned towns, the town sites were gone when you opened it again. ([#127](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/127))
- An export to the same folder, with the folder name in other uppercase and lowercase letters, gave the world a new ID. ([#132](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/132))
- A world with land only near a corner exported with no spawn point. Now export finds dry ground anywhere on the map. If there is no dry ground, the export stops. ([#133](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/133))
- If you closed the editor during a save or an export, it did not close when the work finished. ([#136](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/136))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- If you open two editor windows, they share one recovery copy and one settings file. Closing one window can remove the other window's recovery copy or its new town presets. ([#137](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/137), [#138](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/138))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.2.0 (2026-11-18)

This full release has all the changes since v2.1.0, with all the changes from the three release candidates. Copies of v2.1.0 update to this version from **Help > Check for Updates**.

### New

- **Package maps.** **Package** (or **World > Package Maps**) puts one or more maps from `GeneratedWorlds` into a mod zip, with the custom prefabs that they use. The game's own prefabs are never in the zip. The files from a stopped export (`.mapeditor-staging` and `.mapeditor-backup`) are also not in the zip. Players unzip it into their `Mods` folder. ([#77](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/77))
- **Teleport commands.** Right-click the map and select **Copy teleport command** to get a command for the game's console (F1) that takes you to that place. A submenu sets the direction that you look in. ([#39](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/39))
- **Teleport list.** **Teleport list...** in the Issues tab saves a Markdown file with one teleport command for each issue. Each command puts you on the ground 15 m from the issue, out of the water and not in a prefab. You look at the issue. ([#41](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/41))
- **Fix buttons.** Some issues in the Issues tab have a **Fix** button. **Level road** sets the road beside a POI to the height of the POI. **Move spawn** moves a spawn point out of the water, or into the world, to the nearest dry ground. Each fix is one undo step, and Validate then runs again. ([#40](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/40))
- **Fixed issues in the teleport list.** The teleport list also shows the issues that you fixed with a **Fix** button while the world is open. Use it to make sure that each fix is good in the game. For a moved spawn point, the command goes to its new position. ([#59](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/59))
- **One biome per island.** For **Several islands**, New World and stage 1 (Terrain) have a new biome layout, **One biome per island**. The forest island is near the middle, and the islands farther out get the harder biomes. ([#46](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/46))
- **World grid layer.** **Layers > World grid** shows the 150 m street-tile grid that towns snap to. It shows when you zoom in. ([#47](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/47))
- **Ctrl+F** puts the cursor in the search box of the Prefabs tab, or of the Placed tab when it is open. ([#44](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/44))

### Changes

- **Esc** cancels what the tool is doing and keeps the tool. Press **Esc** again to go back to **Select**. ([#35](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/35))
- Click a prefab in the Prefabs tab to start the Prefabs tool with that prefab. ([#36](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/36))
- Press **Q** or **E** to turn a POI to any side of its lot. It stays in the lot. ([#37](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/37))
- The size filter in the Prefabs tab uses one size band for each lot size. ([#38](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/38))
- A POI that you turned in its lot keeps its turn when you drag it to a different lot. If it does not fit that lot with the turn, it faces the street. Press **Q** or **E** while you drag a POI to turn it. ([#42](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/42))
- The Bridge tool's preview shows the ramp at each end, with its length and grade. ([#43](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/43))
- In **New World**, **Land shape** and **Edges** are now above **Biomes**. The biome layouts that you can select change with the land shape. ([#67](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/67))
- The side panel tabs, the Generate stages and the ribbon tooltips are easier to read. The open tab is bold and underlined. Each stage is a card with a **Done** label when you completed it. **Per biome**, **Spacing and biomes** and **How the game does it** are links, and their text is easy to read in dark mode. The tool options strip is shorter. ([#48](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/48), [#71](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/71))

### Fixes

- An export keeps the old files of a world in a `.mapeditor-backup` folder while it replaces them. If an earlier export stopped before it finished, that folder can have the only copies of the world's files. The next export deleted it. Now the export stops and shows where the folder is. A failed export also keeps the folder if it cannot put back all the old files. ([#72](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/72))
- A project that does not have one of its layers, or has a layer of the wrong size, does not open. Before, it opened without that layer, and after the next save the layer was gone. A message tells you which layer has the problem. ([#75](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/75))
- Hold **Alt** to put a POI or trader anywhere. Before, a POI still snapped into a street-tile lot. ([#60](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/60))
- A double-click on "There are no spawn points" in the Issues tab no longer goes to the middle of the map.

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.2.0-rc.3 (2026-11-17)

The third release candidate for v2.2.0. It has all the changes in v2.2.0-rc.2 and v2.2.0-rc.1 below, and these fixes. Only copies of a test version update to it. To try it, download it from the releases page.

### Fixes

- In dark mode, the text under **Spacing and biomes**, **Per biome** and **How the game does it** was black on grey. It is now easy to read. ([#71](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/71))
- An export keeps the old files of a world in a `.mapeditor-backup` folder while it replaces them. If an earlier export stopped before it finished, that folder can have the only copies of the world's files. The next export deleted it. Now the export stops and shows where the folder is. A failed export also keeps the folder if it cannot put back all the old files. ([#72](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/72))
- A project that does not have one of its layers, or has a layer of the wrong size, does not open. Before, it opened without that layer, and after the next save the layer was gone. A message tells you which layer has the problem. ([#75](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/75))
- **Package Maps** does not put the files from a stopped export (`.mapeditor-staging` and `.mapeditor-backup`) in the zip, or count them in the size. ([#77](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/77))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.2.0-rc.2 (2026-11-17)

The second release candidate for v2.2.0. It has all the changes in v2.2.0-rc.1 below, and this change. Only copies of a test version update to it. To try it, download it from the releases page.

### Changes

- In **New World**, **Land shape** and **Edges** are now above **Biomes**. The biome layouts that you can select change with the land shape. ([#67](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/67))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.2.0-rc.1 (2026-11-17)

A release candidate for v2.2.0: a test version before the full release. Only copies of a test version update to it. To try it, download it from the releases page.

### New

- **Package maps.** **Package** (or **World > Package Maps**) puts one or more maps from `GeneratedWorlds` into a mod zip, with the custom prefabs that they use. The game's own prefabs are never in the zip. Players unzip it into their `Mods` folder.
- **Teleport commands.** Right-click the map and select **Copy teleport command** to get a command for the game's console (F1) that takes you to that place. A submenu sets the direction that you look in. ([#39](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/39))
- **Teleport list.** **Teleport list...** in the Issues tab saves a Markdown file with one teleport command for each issue. Each command puts you on the ground 15 m from the issue, out of the water and not in a prefab. You look at the issue. ([#41](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/41))
- **Fix buttons.** Some issues in the Issues tab have a **Fix** button. **Level road** sets the road beside a POI to the height of the POI. **Move spawn** moves a spawn point out of the water, or into the world, to the nearest dry ground. Each fix is one undo step, and Validate then runs again. ([#40](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/40))
- **Fixed issues in the teleport list.** The teleport list also shows the issues that you fixed with a **Fix** button while the world is open. Use it to make sure that each fix is good in the game. For a moved spawn point, the command goes to its new position. ([#59](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/59))
- **One biome per island.** For **Several islands**, New World and stage 1 (Terrain) have a new biome layout, **One biome per island**. The forest island is near the middle, and the islands farther out get the harder biomes. ([#46](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/46))
- **World grid layer.** **Layers > World grid** shows the 150 m street-tile grid that towns snap to. It shows when you zoom in. ([#47](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/47))
- **Ctrl+F** puts the cursor in the search box of the Prefabs tab, or of the Placed tab when it is open. ([#44](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/44))

### Changes

- **Esc** cancels what the tool is doing and keeps the tool. Press **Esc** again to go back to **Select**. ([#35](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/35))
- Click a prefab in the Prefabs tab to start the Prefabs tool with that prefab. ([#36](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/36))
- Press **Q** or **E** to turn a POI to any side of its lot. It stays in the lot. ([#37](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/37))
- The size filter in the Prefabs tab uses one size band for each lot size. ([#38](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/38))
- A POI that you turned in its lot keeps its turn when you drag it to a different lot. If it does not fit that lot with the turn, it faces the street. Press **Q** or **E** while you drag a POI to turn it. ([#42](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/42))
- The Bridge tool's preview shows the ramp at each end, with its length and grade. ([#43](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/43))
- The side panel tabs, the Generate stages and the ribbon tooltips are easier to read. The open tab is bold and underlined. Each stage is a card with a **Done** label when you completed it. The tool options strip is shorter. ([#48](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/48))

### Fixes

- Hold **Alt** to put a POI or trader anywhere. Before, a POI still snapped into a street-tile lot. ([#60](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/60))
- A double-click on "There are no spawn points" in the Issues tab no longer goes to the middle of the map.

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.1.0 (2026-11-15)

### New

- **Bridge tool.** Draw your own bridges over the sea between islands, or over a river, canyon or valley inland. Click the start and the end, then press Enter. The editor builds the bridge sections, the footings and a ramp road from each end down to the ground. You can move a bridge, make it longer or shorter, change its deck height, or delete it. The ground comes back as it was. The project keeps your bridges, and the Generate stages keep their roads and POIs off them. ([#3](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/3))
- **Car wrecks on bridges.** Bridges from stage 4 (Highways) and from the Bridge tool get a car wreck about every 100 to 150 m of deck. To get bare decks, clear **Car wrecks on bridges** in stage 4 or **Car wrecks** in the Bridge tool.
- **Export Map Image.** **File > Export Map Image** saves the whole map as a PNG, north at the top, with no windows or tools on it. Select the size and the layers and POIs to show. ([#10](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/10))
- **Friendly names.** The editor shows the game's names, for example **Pine Forest** and **Old West**, for biomes, towns, traders and POIs. Search finds the game name or the file name. ([#8](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/8))
- **Land closer to the sea edges.** Worlds with one island, several islands or a peninsula have less empty sea along the map edges. A single island is now a rounded square, so it also fills more of the corners. ([#4](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/4))
- **The opening quest's trader.** The game's first quest sends each new player to one forest trader. Validate warns if there is no such trader, or if a spawn is 750 m or more from it. Stage 6 (Spawns) has a new setting, **Near the opening quest's trader**, that puts all spawns within 750 m of that trader. ([#30](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/30))
- **Biome seed.** When you tick **Plan the biomes again for this land** in stage 1 (Terrain), a **Biome seed** row with its own **Re-roll** shows. It makes a new biome layout and does not change the terrain. ([#26](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/26))
- **Bridges in Validate.** Validate looks at each bridge. It finds steps at the deck ends, missing roads, steep approaches, ground under the deck, bad footings and too little room under the beams. It also finds the bridges in worlds that the editor did not make.

### Fixes

- Undo and redo:
  - Undo back to the point where you saved no longer asks you to save. ([#25](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/25))
  - Undo after a **Re-roll** puts back the old seed. Before, Generate then made the re-rolled result again. ([#28](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/28))
  - Undo of a stage puts back its Done mark, its status, its plan and its seeds, not only the ground. ([#15](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/15))
  - Changes in the Generate panel mark the project as unsaved. ([#14](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/14))
- Generate:
  - **Generate** is off until a world is open. ([#13](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/13))
  - A new terrain for the whole map deletes the planned towns that are not pinned. ([#12](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/12))
  - After **Build**, **Plan towns** and **Re-roll** take down the towns that are not pinned and plan new towns. Before, they did nothing. ([#23](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/23))
  - Stage 4 (Highways) no longer puts a bridge on a highway that it made before. Before, the guard rails blocked the road. ([#29](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/29))
  - Stage 5 (Wilderness) keeps its POIs and gravel roads off the decks and ramps of the bridges that you drew. ([#31](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/31))
  - A road between a town and a POI near it meets each at its own ground. Before, the road beside the POI had the town's height and made a bank against the POI's fence. ([#32](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/32))
  - Stage 5 keeps POIs farther from a town on higher or lower ground, so a road can go up or down between them. ([#33](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/33))
  - A gravel road that joins a highway meets it at the highway's height and does not lift the highway. ([#34](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/34))
  - Wilderness POIs keep their part markers in file order, as the game does. ([#21](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/21))
- Tools:
  - Lake, river and water stamps always fill with water. After each stamp, the status bar tells you how much the ground and the water changed. ([#24](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/24))
  - The Stamp tool uses the default stamp when a new game folder does not have the stamp that you selected. ([#19](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/19))
  - Double-click an issue in the Export dialog to go to it on the map. ([#27](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/27))
- Damaged files:
  - The editor skips a bad entry in `prefabs.xml` or `spawnpoints.xml` and shows a warning. The rest of the world opens. ([#20](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/20))
  - A `biomes.png` or `radiation.png` of the wrong size stays as it was, with a warning. The map works normally. ([#16](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/16))
  - Game data that the editor cannot read no longer stops later opens and Generate runs. ([#17](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/17))
  - A problem with the editor's own settings file no longer stops an export, save or open. ([#18](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/18))
  - Small fixes from a code review. ([#22](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/22))

### Known issues

- Bridges leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.0.0 (2026-11-13)

The editor has a new name: **Gnostic - 7D2D Map Editor**. Copies of v1.2.1 and of the betas update to this version from **Help > Check for Updates**. They keep your settings, and the Start menu and desktop shortcuts get the new name.

This version contains all the changes in v2.0.0-beta.1, beta.3 and beta.4 below. The most important changes since v1.2.1 are:

- **Generate panel.** Make a complete world in six stages: terrain, town sites, features, highways, wilderness and spawns. Run a stage again with a new seed, and the other stages stay as they are.
- **Land shapes.** A new world can be one island, several islands or a peninsula. Stage 4 (Highways) can connect the islands with bridges.
- **Presets.** Eight built-in presets change the game's numbers for your world size. You can also save your own presets.
- **Your own prefabs.** The editor loads the prefabs in `%APPDATA%\7DaysToDie\LocalPrefabs`.
- **Export writes every prefab at ground level**, in the format that the game's own editor writes.

### Fixes

- Some bridges from stage 4 (Highways) had a step in the road at one end. The step was up to 3 m high. The editor now builds a bridge only where the road can go up or down to the ground at each end of the bridge. ([#9](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/9))
- Setup said "already installed" after you used the portable editor. The portable editor kept its POI pictures in the folder that Setup installs to. The editor now keeps the pictures in `%LOCALAPPDATA%\7D2DMapEditor-Cache` and removes the old folder. ([#11](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/11))
- **Help > About** showed version 1.0.0. It now shows the full version, for example 2.0.0. ([#7](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/7))

### Changes

- The program file is now `Gnostic.exe`. The downloads are `Gnostic-7D2DMapEditor-win-Setup.exe` and `Gnostic-7D2DMapEditor-win-Portable.zip`.
- In stage 6 (Spawns), the card tells you that **At least** is a minimum. Gravel roads from stage 5 (Wilderness) add spawn points first, with no limit, as in the game. A note shows when stage 5 has not put roads on the map. ([#6](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/6))

### Known issues

- Bridges from stage 4 (Highways) leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.0.0-beta.4 (2026-11-13)

### Fixes

- In stage 1 (Terrain), **Plan the biomes again for this land** stays ticked when you run the stage again. Before, each run cleared the tick, and the next run kept the old biome layout. Only you can clear the tick. When you open a world, the tick shows if its biome layout does not fit its land. ([#2](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/2))
- The map shows a plain sea floor under water. Before, the map showed the biome colours under the sea, so the sea between islands had blocky patches of colour.

### Changes

- Tests now open projects from each earlier release, so an update cannot stop your saved projects from opening.

### Known issues

- Bridges from stage 4 (Highways) leave a gap in the ground along the deck, across each end of the deck and around each bridge post. The gaps are cosmetic: vehicles and boats can use the bridges. ([#5](https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/issues/5))
- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v2.0.0-beta.3 (2026-11-11)

### New

- **Land shapes.** A new world can be one island, several islands or a peninsula. Select the shape in **New World** under **Land shape**, or in stage 1 (Terrain). Set the land share, the coast roughness, the number of islands and the peninsula edge. The coast has its own seed. The land goes down from a beach to a sea floor 12 m below the water. The editor fills the sea with water to 30 m.
- **Biome layouts fit the land.** On an island world, the share of each biome is a share of the land. Biomes also grow across the sea to other islands. The project keeps the biome layout. If you change the land shape, stage 1 can make the biome layout again for the new land.
- **Bridges between islands.** In stage 4 (Highways), tick **Bridge islands**. The editor then connects towns on different islands with the game's bridge sections. Each bridge goes straight north–south or east–west. The water stays open under the bridge, so boats can go under it. **Longest bridge** sets the maximum length (1,500 m by default).
- **Shortcut bridges.** This setting adds a direct bridge between two islands if the route between them crosses three or more bridges.
- **Your own prefabs.** The editor now loads the prefabs in `%APPDATA%\7DaysToDie\LocalPrefabs`. The game's prefab editor saves prefabs in this folder. If a prefab in this folder has the same name as a game prefab or a mod prefab, the editor uses your prefab. The game does the same.
- **Placed search on the map.** When the **Placed** tab shows and the search box has text, the map shows a ring around each prefab that matches. Click a row to zoom to its prefab. To also select the prefab, double-click the row or press Enter. Each row shows the biome at the centre of the prefab.

### Changes

- In stage 1 (Terrain), **Show the last run's tile types** is now off by default.
- Stage 1 (Terrain) puts no plains, hills or mountains on sea tiles.
- Stage 3 (Features) does not start a lake, river, canyon or crater in the sea of a land shape.
- No gravel road or country road connects to a highway within 80 m of a bridge.
- **Validate** does not flag a bridge as under water. For the game's bridge sections, it compares the road with the deck, not with the ground.
- The side panel shows by default. The editor remembers if you close it.

A project with bridges does not open in v2.0.0-beta.1 or earlier.

## v2.0.0-beta.1 (2026-11-09)

This is a beta for testers. It is a pre-release, so copies of v1.2.1 do not get it as an update. A beta copy gets each later beta, and then v2.0.0.

### New

- **Generate panel.** The editor can make a complete world the way the game's world generator does. The **Generate** tab has six stages. Do them in sequence. You can run a stage again with a new seed, and the other stages stay as they are. Each stage runs in the background, with progress and Cancel. Each stage is one undo step.
  1. **Terrain.** Each 256 m tile gets plains, hills or mountains. The editor then puts the game's terrain stamps on the tiles. Set the weights for each biome, the land or ocean edges, and the tiles that you paint by hand. You can generate the whole map or an area that you drag.
  2. **Town sites.** The editor plans towns and cities from the game's town types, with the game's counts for the world size. Before you build, you can move a town, re-roll it, remove it or add one. **Build** makes all the towns: streets, districts, POIs, traders and flat ground. Traders follow the game's limits for each biome. A setting gives one trader to each town. Another setting lets towns cross biome borders.
  3. **Features.** The editor puts lakes, rivers, canyons and craters into the ground. Options include long rivers that flow downhill and lakes on mountains.
  4. **Highways.** The editor connects the towns with asphalt highways. By default, one highway connects two towns. A setting allows a second highway.
  5. **Wilderness.** The editor puts POIs outside the towns and connects them to the roads with gravel roads.
  6. **Spawns.** The editor puts player spawn points near traders and roads, as the game does. You can set the minimum and maximum number and the biomes.
- **Presets.** Eight built-in presets change the game's numbers for your world size: Big cities, Frontier, Border towns, Easy start, Rugged, Flatlands, Waterways and Wasteland heavy. You can also save your own presets. The project keeps the Generate settings.
- **The Town tool uses the world's 150 m street-tile grid.** A town that you draw now aligns with the towns from Town sites. Street tiles between towns then fit. Hold **Alt** when you start the drag to start the grid at the mouse position.

### Changes

- **Export writes every prefab at ground level.** The file uses the format that the game's own editor writes. A POI stays on its ground if a game update or a mod changes the POI's height offset. Prefabs that your game folder does not have keep the format that the editor read. The export dialog tells you how many.
- **Autosave does not stop the editor.** Autosave no longer copies the whole world first. On a 16k world, this prevents a pause and saves about 1.5 GB of memory.
- **The minimap does not go blank when you edit.** The old image stays until the new image is ready.
- **A failed edit is undone.** If an edit fails, the editor puts the world back as it was and tells you. A failed road or town keeps its points or plan, so you can try again.
- **The editor skips large extra files in a world folder.** It skips a file over 256 MB, or files over 1 GB in total, and shows a warning. The world still saves as a project that opens again.

### Known issues

- Windows SmartScreen can show "Windows protected your PC" when you start the editor. The editor is not signed. Click **More info**, then **Run anyway**.

## v1.2.1 (2026-10-31)

### Fixes

- **Worlds that you saved in the game's own world editor now open at the right heights.** The game's editor stores the height of each POI differently from the world generator. The map editor read these heights the generator's way. So after a save in the game's editor, Review listed hundreds of POIs that "don't meet the road", on a map that nobody changed. A POI that you moved in such a world could also be buried in the game. This version fixes both problems. Navezgane and the Pregen maps use the same format, so the editor now reads them correctly too. The editor saves each prefab back in the format that it read.
- **Fewer road warnings.** Review now flags a POI or street tile only in one case. The road beside it is more than 1 m (one block) higher or lower than its ground. The world generator leaves many one-block steps, and players and vehicles can cross them. The same limit applies when you place a prefab.

Projects that this version saves do not open in v1.2.0 or earlier.

## v1.2.0 (2026-10-24)

### New

- **Generated biome layouts.** New World can arrange all the biomes the way the game's world generator does. You do not have to paint one biome over the whole map. Choose where the biomes start: forest or wasteland in the middle, a ring, two rings, or a line. Set the share of the map for each biome. The same seed gives the same layout.
- **Placed list.** A **Placed** tab in the side panel lists every POI, street tile and part in your world. Search by name and filter by type. To go to a prefab and select it, double-click its row or press Enter.
- **Favourite prefabs.** Click the ☆ beside a prefab in the browser or on its info card. **Favourites** in the category list shows them. Your favourites stay across worlds, projects and updates.
- **Replace from the browser.** Select a prefab on the map, then pick a different prefab in the browser. The info card shows the new prefab as the replacement. Press **Replace** to use it, or press **Back** (Esc) to keep the old prefab.
- **Tier badge.** The info card shows the tier of the prefab.
- **Compact ribbon.** On short windows, the ribbon becomes one row of icons. **View > Ribbon** keeps it full or compact.

## v1.1.2 (2026-10-20)

### Fixes

- **Safer saving.** The editor writes a world folder in full before it replaces any old file. If something fails, the editor puts the old files back. So a failed export never leaves a mix of old and new files.
- When you close the editor, it waits for a save in progress to finish. The editor pauses edits while a save runs.
- Export no longer writes an old copy of the original image for a layer that you edited.
- If the editor cannot repaint a biome map, it now keeps the map as it was. Before, it painted over the map. The map also stays as it was after an edit and an undo.
- The editor now refuses damaged or unusual project files and PNGs, and shows a message. Before, it crashed.

## v1.1.1 (2026-10-20)

### Fixes

- **No lip where a road meets a prefab.** Drawn roads now level their flat parts to whole metres, the height that prefabs sit at. So a POI, trader or street tile beside the road is level with the road. Slopes do not change. Roads that you drew before do not change.
- **Road warnings.** If you place a prefab where the road beside it is higher or lower than its ground, the editor warns you. The Issues panel lists each prefab that is not level with its road.
- The Flatten tool has a **Whole metres** box, which is on by default. The box rounds the height that you pick from the map.

## v1.1.0 (2026-10-19)

### New

- **Road snapping.** Click near the end of any road to continue it with the same surface and width. A segment within 5° of north, south, east or west snaps straight. Hold Alt to draw freely.
- **Road presets:** Highway (18 m), Main street, Town street, Residential, Country road (9 m gravel) and Track.
- **Select tool** (V) replaces Pan. Click a POI, trader, street tile or spawn point to select it. Drag it to move it. Press Q/E to turn it, PgUp/PgDn to raise or lower it, or Del to remove it. Drag empty ground to pan the map.
- **Trader tool** (A). Pick a trader or press **Random**. Then place it like any prefab.
- **Town edits.** Before you build a town, you can drag the edges or corners of its box. This changes the size of the town in 150 m tiles. Click a link road to disable it. Click it again to enable it.
- **Snapping to street tiles.** POIs and traders snap to the edges of nearby street tiles. Drop a POI over the middle of another POI to replace it. Street tiles snap to the grid of a nearby tile, or stay where you put them. Street tiles cannot overlap.
- **Stamp preview.** The cursor of the Stamp tool shows the stamp from above. The preview has the same angle and size as the stamp that you will apply.
- **Check for Updates** in the Help menu. Copies from this version onwards update themselves.
- Message boxes follow the light or dark theme.

### Changes

- Placing a POI, trader, street tile or town never changes the roads that you drew. If you place one against a road, it takes the height of the road.

## v1.0.0 (2026-10-18)

First release.

- **Open and edit** a world that the game generated, or create a new world. The size can be any multiple of 512 m, with a land or water border.
- **Terrain tools:** Raise, Lower, Flatten, Smooth, Roughen, and stamps from the game's own `Data/Stamps`. The editor blends stamps the way the world generator does. Undo and redo.
- **Paint** biomes (in the game's colours), radiation and water.
- **Roads:** draw asphalt or gravel roads of any width. The editor grades the ground under them.
- **Prefabs:** browse the game's POIs with filters and pictures. Then place, turn and move them. The editor flattens and blends the ground under them. You can also place street tiles, whole towns and spawn points.
- **Projects** (`.7dmap`) save everything in about a second. The editor autosaves every 5 minutes and offers to recover your work after a crash.
- **Validate and export.** Validate (F7) finds problems such as overlapping or flooded POIs, missing spawns or traders, and prefabs outside the world. Export (Ctrl+E) writes a world folder that the game loads directly.
- A Paint-style window with a ribbon, palette, brush sliders, status bar, and light and dark themes.
