# Stage 2: Town sites

This stage plans towns and cities, then builds them using the game's town types and counts for your world size. It does not make roads between towns. [Stage 4: Highways](stage-4-highways.md) connects towns with roads.

<img src="../images/manual/stage-2-town-plan.png" alt="Planned towns on the map, coloured by district, with the Districts legend" width="1000">

**A:** The **Districts** legend. **B:** **Build towns**. Before you plan, this button is **Plan towns**.

## Plan and build towns

1. Set the town table if you want different counts, sizes or rules.
2. Click **Plan towns**. Planned towns appear on the map on every tab. The world does not change yet, and planning is one undo step.
3. Review the plan. Click **Replan** to plan again, or **Re-roll** to plan with a new seed. A seed is a number that controls random choices.
4. Click **Build towns**. The editor builds streets, districts, POIs, traders and flat ground in one undo step. A POI (point of interest) is a building or place in the game.

The **Districts** legend at the top right shows what each colour means. Click **More actions > Clear plan** to drop planned towns and POI groups (sets of prefabs placed as one piece) while keeping built ones. A saved project (`.7dmap`) keeps the plan.

To place a town at an exact spot, use the **Town** tool (**G**). See [Roads, bridges and towns](tools-roads-bridges-towns.md).

## Settings

The town table has one row for each town type, such as **Big city** or **Roadside stop**. Point at a town type name to see its description. The table has two views:

- **Count & size:**
  - **Count:** How many towns of this type to place, from 0 to 999.
  - **Min** and **Max:** Size of one town in street tiles of 150 m.
  - **Width:** About how wide the town is. In a narrow panel, this shows under the name.
- **Spacing & biomes:**
  - **Edge margin:** Distance from the map edge as a percentage of the map, from 0 to 40. The game uses 10.
  - **Apart:** Fewest street tiles between this town and another town, from 1 to 50.
  - **Biomes:** Where a town may start. Leave empty to use the game's list.

| Setting | What it does | Default |
| --- | --- | --- |
| **One trader per town** | When off, follows the game's rule: each biome has its own trader, with 2 to 4 of each placed in the biggest towns of that biome. When on, every town gets a trader. | Off |
| **Let towns cross biome borders** | When off, all tiles of a town stay in one biome, as in the game. When on, a town can sit on two biomes, and each lot gets POIs and traders for the biome under it. | Off |
| **Organic towns** | When off, towns use only street tiles, as in the game. When on, each town has an even chance to be an organic town, with a smaller centre and curved streets with POIs around it. | Off |
| **Avoid repeat POIs** | When off, a POI can be in a town more than once, as in the game. When on, a town uses a POI again only when no other POI fits. The copy then goes as far as possible from the others. | Off |

With **Organic towns**, Old West towns and roadside stops do not change. If there is not enough free land, the editor makes a normal town instead. See [Roads, bridges and towns](tools-roads-bridges-towns.md) for more on organic towns.

For **POI groups**, see [POI groups in the town plan](#poi-groups-in-the-town-plan) below. The estimate at the bottom shows how many towns and groups you asked for, about how many tiles they use, and about what area they cover.

Click **Reset to game values** to restore the game's values for your world size. Your **POI groups** list stays unchanged.

### Good to know: Settings

- **Organic towns preview:** With **Organic towns** on, the plan first shows white squares for the curved streets. The streets and POIs replace them when ready, which takes a few seconds on a large map.
- **Repeated POIs:** With **Avoid repeat POIs** on, the plan and the result say how many POIs repeat. For example, a POI that is in a town three times counts as 2. Each town counts by itself, so the same POI can be in two towns. Traders do not count. A large town has more repeats, because there are not enough different POIs for all its lots.
- **150 m grid:** All towns use the world's 150 m grid, with at least one free 150 m cell between towns. Turn on **Layers > World grid** and zoom in to see the grid.
- **Streets out of town:** Every planned town has at least one street that leads out of it, so that a road can join the town there.

### Good to know: POIs beside a planned town

- **Ground:** A POI that you placed keeps its own ground when a town is built beside it. The slope around the town ends at the POI.
- **Steep bank warning:** If a POI is close to a planned town and its ground is much higher or lower, the slope between them is a steep bank. A warning below the plan's totals then names the POI, with its distance and height difference. The map shows the POI with a red outline. You can still build the towns.
- **To avoid a steep bank:** Move or delete the POI before you click **Build towns**. The plan stays on the map, and the warning changes when you move the POI. You can also click **Re-roll** to plan the towns in other places.
- **After the build:** Press **Ctrl+Z**, move the POI, then click **Build towns** again. If you move the POI while the town stands, its old ground stays as a hollow or a mound in the slope.

## Town presets

Select a preset from the **Town preset** list and click **Use**. A preset sets the town table, the four check boxes below it, edge margin, spacing and biomes. The town seed, **POI groups** and other stages stay unchanged.

The box shows **Choose a preset** when you make or open a world, and **Use** is off until you select a preset. The box also goes back to **Choose a preset** when you click **Reset to game values**, or when you use a world preset, because the town table then no longer comes from a town preset.

The editor includes 12 starter presets:

- For 6K, 8K and 10K maps: **Many towns** (the counts the game uses when towns are set to Many), **Countryside** (more villages, fewer cities) and **Cities** (more and bigger cities).
- **12K Large** and **16K Huge**.
- **Sparse (any size)**, which places few towns.

You can replace or delete starter presets.

Click **Town preset actions** (**...**) to manage presets:

- **Save as new preset...**
- **Replace saved preset**
- **Delete preset**

Presets are stored in the editor's settings and are available for all worlds.

### Good to know: Town presets

- **Map sizes:** Preset numbers are used as saved at any map size, so save a separate preset for each map size you use.
- **Missing town types:** Town types that your game does not have are skipped. Town types missing from the preset keep their current values or use the game's values.

## Plan again after a build

If you click **Plan towns** or **Re-roll** after building towns, the editor asks you first. It then takes down:

- Built towns and POI groups that this stage placed.
- Generated lakes, rivers, canyons and craters.
- Highways, wilderness POIs and spawn points (where players start) from [The Generate panel](generate.md).

Features you placed by hand stay, and so does everything in a [Keep area](generate.md#keep-areas). Press **Ctrl+Z** to put everything back.

### Good to know: Plan again after a build

- **Re-roll with no built towns:** **Re-roll** also asks and removes later stages when there is no built town.
- **Placed POIs:** If a town skipped a cell because of a POI you placed, that POI stays when the town is taken down. A street tile that you placed on free land in the outskirts of an organic town also stays, with everything that stands on it. A POI or street tile that stays keeps its level ground, and the ground around it slopes to the restored ground.

## POI groups in the town plan

Some mods include large POI groups, such as an airport or a shopping mall. This stage can find sites for mod groups and for groups you saved.

1. Open **POI groups** below the town table.
2. Set **Count** for each group, from 0 to 20. Setting 0 turns the group off.
3. Click **Plan towns**. Outlines of the planned groups appear on the map.
4. Click **Build towns**. This places both groups and towns in one undo step.

If you set all town counts to 0, you can place only POI groups.

### How sites and biomes are chosen

POI groups are placed before towns. The editor picks one of the flattest free sites and chooses how to turn the group. **Re-roll** can choose other sites. A group site is always:

- Off water, mountains and radiation.
- Inside the edge margin.
- Clear of prefabs, bridges and features you placed.
- Separated from towns and other groups by at least one free 150 m cell.

Each group's biome shows in the list after its size. The editor determines the biome in this order:

1. The group's name, such as **Mall snow**.
2. Its trader, because the game ties each trader to a biome, such as Trader Rekt to the forest.
3. The biomes listed in the mod's file.

If none of these gives a biome, the group can go in any biome.

### Good to know: POI groups

- **Biome borders:** With **Let towns cross biome borders** off, the whole site stays inside its biome. With it on, up to half of the site may lie outside, only if no level site fits wholly inside.
- **Mod spacing rules:** Some mods specify how far a group must be from other prefabs. The editor obeys those rules.
- **Changed biomes:** If you change biomes after planning, **Build towns** skips any group that is no longer in its biome.
- **Steep sites:** If every free site needs more than 30 m of cut or fill, the group is not placed. The status line explains the reason.
- **Traders in groups:** With **One trader per town** off, traders inside POI groups count toward the trader total for each biome.
- **Not installed:** A group marked **Not installed** means the mod is missing, or you renamed or deleted the saved group. Its count is kept, and the group works again when the mod is back.
- **Missing prefabs:** If some prefabs in a group are missing, the editor shows a warning and places the group without them.
- **Moving or editing placed groups:** You can move, turn, raise or lower a group that this stage placed. **Plan towns** and **Re-roll** still take it down, and the ground goes back to how it was.
- **Groups you own:** Groups you placed from the **Prefabs** tab stay when you plan again. After you use **Ungroup**, or for a pasted copy, the pieces belong to you and stay too.
- **Importing a heightmap:** **File > Import Heightmap** takes down built towns and groups, but keeps their sites. Click **Build towns** again to rebuild them. See [Terrain and paint tools](tools-terrain-and-paint.md).
