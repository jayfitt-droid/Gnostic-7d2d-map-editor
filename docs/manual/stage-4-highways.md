# Stage 4: Highways

This stage connects built towns with asphalt highways and gravel roads. It uses built towns from [Stage 2: Town sites](stage-2-town-sites.md), the **Town** tool, or an opened world. Without a built town, it shows: "There are no towns to join. Build towns first."

The editor follows the game's rules. A gateway is a street tile at the edge of a town, made for highways. From each gateway, a highway goes to one of the three nearest towns, the one with the shortest route.

Big cities also get ring roads between gateways. A town without a gateway, or a gateway that found no town, gets a gravel road to a highway.

First the editor draws a plan on the map. Nothing in the world changes yet. Then you build the plan.

<img src="../images/manual/stage-4-road-plan.png" alt="Planned roads between the towns, drawn as red lines on the map" width="1000">

**A:** The **Highways** stage. **B:** **Build roads**. Before you plan, this button is **Plan roads**.

## Plan and build roads

1. Select **Highways** in the **Generate** panel.
2. Click **Plan roads**. Planned routes appear as red lines.
3. Check the plan and change it if you want.
4. Click **Build roads**. Planned roads and bridges build as one undo step. The plan is used up, and the button is **Plan roads** again.

The panel shows **Plan roads** before you plan, or **Build roads** and **Replan** once you have a plan. **Re-roll** and **More actions** (**...**) are always there. Your plan stays visible across tabs and saves in your project.

## Change the plan

You can undo any change to the plan with **Ctrl+Z**.

- **Select a road:** Click a planned road to turn it blue. Press **Esc** or click empty ground to clear selection.
- **Remove a road:** Select a road and press **Del**. Removing a bridge also removes its approaches, the roads leading onto it.
- **Move a route:** Point to a road and drag its round handle. On a bridge, the editor looks for a straight crossing through that point.
- **Add a road:** Drag between two towns, or from a town to a planned road.

The map shows the new route while you drag. Release to keep it, or press **Esc** to cancel. If no route reaches your pointer, an orange dashed line shows instead.

<img src="../images/manual/edit-road-plan.png" alt="Two views of a road plan: a selected road with its handle, and the same road while it is dragged to a place it cannot reach" width="800">

**A:** The selected road. **B:** Its round handle. **C:** The orange dashed line shows when no route reaches your pointer.

### Plan again or clear roads

| Action | What it does |
| --- | --- |
| **Replan** | Plans again with the same seed and the current settings. Drops roads you added or changed. |
| **Re-roll** | Plans again with a new seed. Keeps roads you added or changed, and the roads they end on. |
| **More actions > Clear plan** | Discards the plan. Built roads stay. |
| **More actions > Remove all roads** | Removes this stage's roads and bridges, puts back the ground, and removes generated wilderness POIs and spawn points. What is in a [Keep area](generate.md#keep-areas) stays. |

If you plan again after a build, the editor removes the generated highways, wilderness POIs and spawn points. It asks you first. **Ctrl+Z** puts them back. Existing roads inside a [Keep area](generate.md#keep-areas) stay. New roads join them at the edge of the area.

If a town in a Keep area has no road out, **Plan roads** looks for a way through the area from each blocked street. **Build roads** uses the same ways through. If you run **Highways** without a plan, it looks for the same ways out. If a road cannot reach the town, check **Messages**. If **Build roads** says a town could get a road, make a new road plan.

When highways are removed, a POI that you placed or moved beside one keeps its level ground. The ground around the POI slopes to the restored ground. Other roads and ground you shaped yourself do not change, so a step can stay there. You can smooth it by hand.

## Settings

**Connections** is always visible. **Route settings** is a closed group that you click to open. Changed settings apply on your next plan, except **Car wrecks on bridges**, which counts when you build.

| Setting | What it does | Default |
| --- | --- | --- |
| **Join every town** | After the game's own rules, connects any group of towns with no road to the rest. | On |
| **Bridge islands** | Connects towns on different islands with bridges and highways to each end. Needs **Join every town**. | On |
| **Shortcut bridges** | Adds a direct bridge between connected islands if the way round crosses three or more bridges. | Off |
| **Car wrecks on bridges** | Places a car wreck on the deck every 100 to 150 m. | On |
| **Longest bridge** | Widest water a bridge may cross, from 20 to 4000 m. | 1500 m |
| **Route wiggle** | How much the seed bends routes, from 0 to 200%. Setting 0 turns bends off. | 15% |
| **Longest causeway** | Widest water for a causeway, a low bank of ground over water, from 0 to 1000 m. Highways go around wider water. | 120 m |
| **Allow a second road** | Allows two highways between the same two towns instead of one. | Off |

**Shortcut bridges**, **Car wrecks on bridges** and **Longest bridge** show when **Bridge islands** is on.

Presets can change defaults. **Road trip** uses 30% **Route wiggle**, **Allow a second road** and **Shortcut bridges**. **Waterways** sets **Longest causeway** to 100 m.

## Good to know

### Towns that are planned but not built

If a planned town or POI group is not built yet, the editor asks "Build the towns first?" when you plan, re-roll or build roads. A POI group is a set of prefabs placed as one piece. If no town is built, only **Build towns, then plan roads** and **Cancel** show.

| Answer | What happens |
| --- | --- |
| **Build towns, then plan roads** | Builds towns and groups, then plans roads. After **Re-roll**, it uses a new seed. Clears any existing plan with your edits, and removes generated highways, wilderness POIs and spawn points. |
| **Plan roads anyway** | Plans only for built towns and groups. |
| **Build roads anyway** | Replaces **Plan roads anyway** when you clicked **Build roads**, and builds the current plan. |
| **Cancel** | Does nothing. |

After **Build towns, then plan roads**, check the new plan, then click **Build roads**.

### Warnings: towns without a road and open ends

- **What you see:** A warning shows above the buttons and a yellow mark appears on the map at any town with no road, or any road ending in the open. The warning says what **Build roads** will do and how to fix the plan.
- **Why it happens:** Open ends appear when you move or remove the planned road another road ended on, or erase the built road it met. A town also counts as having no road if its planned roads end in the open and reach no other town or built road.
- **If you build anyway:** A town without a road stays without a highway. A road with an open end becomes a dead end.
- **How to solve it:** Drag from the town to a planned road, delete the open-ended road with **Del**, or press **Ctrl+Z**. The mark goes away when the end meets a road again.

### Editing tips and limits

- **Returning to the plan:** After another tool, choose **Select** and click a planned road away from any prefab or spawn point.
- **Road surface:** Dragging from a town to a planned road gives it that road's surface, asphalt or gravel.
- **Near bridges:** You cannot join a road to a bridge deck, or to the part of its approach near the deck. No road joins a highway within 80 m of a bridge.
- **Bridges when dragging:** If you join two towns and no road can reach, the editor tries a bridge. This needs **Bridge islands**.
- **Kept roads on Re-roll:** **Re-roll** drops a kept road that no longer reaches its town exit. One ending in the open stays marked.

### What clears the plan

These actions clear the plan:

- [Stage 1 (Terrain)](stage-1-terrain.md) or [stage 3 (Water & landforms)](stage-3-water-and-landforms.md).
- Placing or removing a water feature or landform.
- Building or removing towns.
- **File > Import Heightmap**, or **Erode Whole Map** if it changes ground.
- Using the **Bridge** tool to build, move or resize a bridge, change **Deck height**, or run **Rebuild all**. Deleting a bridge does not clear the plan.

Click **Plan roads** again, or undo to bring the plan back. **Generate all** builds an existing plan unless an earlier stage clears it.

**Mountain range** keeps your plan. Its preview warns you if the ground under a planned road rises or falls by at least 1 m. **Build roads** lays the routes over the new ground.

### Existing roads

A highway following an existing road shares that part. Where new and existing roads meet, cross or share ground, the existing road keeps its height. The new road slopes to match, even on a causeway.

Roads leave room for shoulders and ground sloping back to the land around them. They meet towns at street exits.

### Gravel roads on hills

Gravel roads avoid steep hills, or cut and fill to rise at most 1 m in 4 m (25%).

Where there is no way around, the road goes over the hill so the town keeps its road, with cuts and fills there too. The status line counts gravel roads over steep hills.

Near a town, POI or another road, a gravel road keeps their height, so it can be steeper than 25%.

### Steps on highways

Highways have no 25% limit and keep game-rule heights. A highway turning sharply on a slope, or two highways meeting at different heights, can get a step across the road.

Steps over one block become short ramps. One block is 1 m high.

Within 60 m of a street exit, this starts at half a block. Ground at the edge of a street tile keeps its height.

### Bridges

Bridges run straight north-south or east-west using the game's bridge sections. Their underside sits 5 m above water for boats, on underwater footings under each pillar row.

Islands without a straight crossing within **Longest bridge** stay unconnected. The status line notes this.

<img src="../images/manual/bridge-between-islands.png" alt="A long straight bridge over the sea between two islands" width="800">

**A:** The road to the bridge, called an approach. **B:** The bridge deck.

### POI groups and airports

- A placed POI group with street tiles counts as one town.
- Roads first use outer gateway tiles. If no gateway there has an open exit, roads use other open outer street exits. If none exist, no road connects, and the status line reports this when you plan roads between other towns.
- If a group's street meets a neighbouring town's street, both count as connected and get no road between them.
- If a planned road or bridge crosses a placed POI group, **Build roads** refuses it with a warning explaining why and what to do.
- Roads never go to airport tiles, runways or taxiways. A gateway tile next to an airport works as a normal street tile.
