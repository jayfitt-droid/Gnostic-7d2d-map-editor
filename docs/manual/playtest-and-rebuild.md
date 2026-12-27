# Playtest and rebuild

Three choices under **After export** in **Export World** bring your changes into the game.

A saved game keeps the chunks it has already made. A chunk is a 16 by 16 m square of the map. Because of this, exporting a world alone does not change places that you have already visited in a save.

| Choice under **After export** | When to use it |
| --- | --- |
| **Start a new playtest save in the game** | You want a completely fresh start. |
| **Open the playtest save in the game** | You want to continue your test save. |
| **Rebuild changed chunks in the open save** | You want to update a save that you play, only where the map changed. |

<img src="../images/manual/after-export-choices.png" alt="The After export part of Export World: Do nothing is selected, and two of the three playtest choices have a lock" width="560">

The three choices are below **Do nothing**, which only exports the world. A lock marks a choice that is unavailable now. Point at it to see why.

## Open the world in the game

The editor can open your exported world in the game using a dedicated playtest save. This playtest save is named `<world> Playtest`.

1. Set the game folder.
2. In **Export World**, click **Use the game's GeneratedWorlds folder**, or choose another world folder that the game uses.
3. Under **After export**, select one of these choices:
   - **Start a new playtest save in the game:** Everything starts fresh, including trees, POIs and enemy spawns. A POI (point of interest) is a building or place in the game. The playtest player also starts fresh, so the inventory, skills, quests, day and buildings of the old playtest save are gone.
   - **Open the playtest save in the game:** Continues your playtest save. Chunks that were already made keep the old map. This choice is unavailable until a playtest save exists.
4. Click **Export**.

Point at an unavailable choice to see why it is unavailable.

To keep a save, play it under another name and use **Rebuild changed chunks in the open save** instead. Starting a new playtest save changes no other save.

What happens after you click **Export** depends on whether the game is running and whether [Game Link](game-link.md) is installed. Game Link is a small mod that connects the editor and the game on the same PC.

| Game state | What happens |
| --- | --- |
| Game is not running | The editor starts the game and opens the save. |
| At the main menu with Game Link | The editor writes the world and opens the save. |
| In a save with Game Link | The editor asks you to click **Start new save** or **Open save**. The game saves your current save and goes to the main menu, then the editor writes the world and opens the playtest save. Click **Cancel** to stop the export. The export also stops if other players are connected. |
| Open without Game Link | The editor writes the world and does not delete the playtest save. Open the world yourself from the game's menu. |
| Open with an older Game Link | The plug icon turns red, and the export stops without writing the world. |

With Game Link, the player moves to the centre of your map view as it was when you clicked **Export**. You can turn this off by clearing **Teleport to the map view after export** in **Edit > Settings... > Game Link**. Without Game Link, the status bar shows the coordinates.

Before an old playtest save is deleted, the editor makes a backup of it. It uses the same folder and backup limit as backups made before a rebuild, described in [The save backup](#the-save-backup) below. The **Messages** panel shows the backup folder.

### Good to know: open the world in the game

- **Save name limits:** A save name can have up to 50 characters, and not all characters are allowed. Change the world name if the playtest choices are unavailable for that reason.
- **When the old save is deleted:** The editor deletes the old playtest save only when the game is closed or at the main menu, after it has left the save. If there is no old playtest save, no backup is made.
- **Failed backup:** If the backup fails, nothing is deleted and the game does not open. The **Messages** panel says why, and the exported world stays on disk.
- **Cancelling with Shift+Esc during backup:** Pressing **Shift+Esc** in the editor during "Backing up the playtest save" cancels the export. If the delete has not started yet, the old save and its backups stay unchanged.
- **Cancelling with Shift+Esc while waiting:** Pressing **Shift+Esc** while waiting for the game to save and leave stops the wait, and the world is not written. The same happens if the game closes. **Shift+Esc** works whatever the status bar shows.
- **Cancelling with Shift+Esc during teleport:** Pressing **Shift+Esc** during the automatic teleport cancels the teleport while the game goes on loading. If automatic teleport is turned off in the settings, **Shift+Esc** stops the wait for the game.
- **Closing the game while the editor waits:** If you close the game, the wait ends after about 10 seconds. The status bar tells you that the game closed. This also works without Game Link.
- **Changing the game folder or user data folder:** You cannot change these folders while the editor waits for the game. If you try in **Edit > Settings...**, a message tells you why. Close Settings and press **Shift+Esc** to stop the wait. Then change the folder.
- **Closing the editor early:** If you close the editor during the backup step, it finishes the backup first and then asks about unsaved changes. If you started to close the editor before the game opened the save, the game does not open the save even if you then click **Cancel**.
- **Broken playtest save:** If the game cannot open an old playtest save, a message appears. Export again with **Start a new playtest save in the game**.

## Rebuild changed chunks in the open save

This choice updates only the changed parts of a save that is already open in the game.

**Warning:** In the rebuilt chunks, you lose player buildings, loot, bedrolls and land claims. Move vehicles and pick up dropped backpacks first, because the game can remove them.

1. Start the game with [Game Link](game-link.md).
2. Open a save that uses the world, playing alone.
3. In the editor, open **Export World** and select **Rebuild changed chunks in the open save**. The open save's name appears.
4. Click **Export**. Read the warning, which shows the number of chunks, the save name, the number of areas, and how far the farthest area is from the player.
5. Click **Rebuild** to continue, or click **Cancel** to stop the export and leave the save alone.

<img src="../images/manual/rebuild-warning.png" alt="The warning before a rebuild, which says that player buildings, loot, bedrolls and land claims will be lost" width="555">

**A:** The number of chunks. **B:** The save name. **C:** The number of areas and the distance from the player. **D:** **Rebuild**. The number of backups comes from your settings, so yours can be different.

After you click **Rebuild**, the game saves your progress, goes to the main menu, makes a backup, and opens the save again. The player returns to the same place at the new ground height. Chunks near the player are made at once, and the rest are made when the player goes there.

The rebuild touches only the chunks affected by your changes, anywhere on the map. You do not need to travel to them first. The editor compares the export with the files already in the world folder for ground, paint, water, biomes, radiation, and POIs in both their old and new places. All of a POI is rebuilt, never half of it. Other chunks keep their buildings, loot, bedrolls and land claims.

In rebuilt chunks, trees and rocks are generated fresh on the new ground, so cut trees come back. POIs also start fresh, even ones that did not move, so sleeping enemies and triggers are back.

### Good to know: rebuild

- **Tracking changed chunks:** The editor keeps a list of changed chunks for each export folder that the game uses. This covers `GeneratedWorlds` and mod worlds in `Mods` in the user data folder, no matter what you chose under **After export**. Because of this, you can export with **Do nothing** now and rebuild later.
- **When the list clears:** A finished rebuild removes its chunks from the list. A failed or cancelled rebuild keeps them on the list, and changes exported during a rebuild also stay on it.
- **When the option is unavailable:** The rebuild choice is unavailable only when nothing changed since the last export to that folder, the list is empty, and the world was not restored from a backup since.
- **Multiple saves of one world:** The list belongs to the export folder, not to one save. After you rebuild one save, other saves of the same world can still keep old chunks.
- **Unreadable or missing list:** If the list cannot be read, all chunks count as changed. The same happens if the folder has no earlier export, but the game already has saves of the world.
- **Errors saving the list or exporting:** If the list cannot be saved, the export goes on and the status bar warns you. If an export fails and the world files stay as they were, its chunks leave the list. If the old world files cannot be put back, those chunks stay on the list.
- **Exporting with Do nothing while the game is open:** If you exported with **Do nothing** while the game had the world open, the game still holds the older POIs. The rebuild warning counts those too, so it can show a few more chunks than are actually rebuilt.
- **Extra cautions in the warning:** If a rebuild covers more than half the map, a caution starts with "This rebuilds most of the map". If the open save is not the playtest save, a caution at the top points this out and warns that bases and loot in those chunks will be lost. In both cases **Cancel** is the default button. Otherwise **Rebuild** is the default button.
- **Cancelling and timeouts:** Pressing **Shift+Esc** in the editor stops waiting, though the game can still finish the rebuild. This works whatever the status bar shows. If the game closes, the wait ends after about 10 seconds, and the chunks stay on the list. Each step (backup, loading and chunk reset) may take up to 5 minutes, and all steps together up to 16 minutes.
- **Trees and rocks on large maps:** On a large map, the game can pause for some seconds while it makes trees and rocks. If it cannot make them, the old ones stay in their old places, and the game log explains why after `[Gnostic Game Link]`.

**After restoring a backup:** When you restore a backup (see [Backups, pictures and packages](backups-and-sharing.md)), the editor updates the list of changed chunks. You can then choose to rebuild without making a new edit. This applies to every project (`.7dmap`) that exports to that folder, until the next finished export.

| What you restored | Chunks marked for rebuild |
| --- | --- |
| World and saves | The list saved in the backup. |
| World only | The chunks that differ between the replaced world and the restored world. If they cannot be compared, there was no previous world, or the size of a changed POI is unknown, the whole map is marked. |
| Saves only, or a backup with saves from version 2.9.0 or earlier | The whole map. |
| No save of the world is left | The list is cleared. |

## The save backup

Before each rebuild, [Game Link](game-link.md) backs up your save at the main menu. Click **Show details** in the rebuild warning to see the backup folder. After the rebuild, the status bar shows the full path of the backup.

Backups are stored in `GnosticGameLink\Backups\<world>` inside the user data folder shown on the **World** tab. By default this is `%APPDATA%\7DaysToDie\GnosticGameLink\Backups\<world>`, including for Undead Legacy. Each backup is a folder named with the save name, date and time, such as `My Save 2026-11-29 142530`.

By default, the newest 3 backups are kept for each save. You can change this with **Save backups to keep** (from 1 to 10) in **Edit > Settings... > Game Link**. Using a different number for a rebuild requires Game Link 1.6.0 or later.

### Restore a save backup

1. Close the game, or go to the main menu.
2. Open the user data folder and find `Saves\<world>\<save>`. For Undead Legacy, look in `UndeadLegacy\Saves\<world>\<save>`.
3. Rename the current save folder, for example to `<save> old`.
4. Copy the backup folder into the same `<world>` folder.
5. Rename the copied folder to `<save>`.
6. Continue the save in the game. If everything looks right, delete `<save> old`.

### Good to know: save backups

- **Which backups stay:** The backup that was just made always stays, even if its date is earlier than older ones. Older backups are deleted only after the new backup is complete. Save backups do not appear on the game's **Continue** page.
- **Failed backup:** If the backup fails, for example because the disk is full, nothing is rebuilt and your save does not change. The game stays at the main menu so you can continue from there. Check the game log for the cause.
