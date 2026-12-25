# Backups, pictures and packages

You can back up and restore worlds, export a PNG picture of your map, and package exported maps as a mod to share.

## Back up a world

This tool copies worlds from `GeneratedWorlds` into zip files, one zip file for each world. It includes all files of each world, and all of its saves if you choose. You do not need to have a world open in the editor.

The backup copies the files that are already on disk. Export your world first if the editor has newer changes.

<!-- Picture: The backup window, pointing to **Worlds in GeneratedWorlds**, **Include game saves**, **Backup folder** and **Back up**. -->

1. Close the game if you want to include saves.
2. Click **File > Back Up World...**. When a world is open, you can also click **Backup** on the ribbon.
3. Select the worlds you want under **Worlds in GeneratedWorlds**. The list shows each world's size, the number and size of its saves, and when it was last modified.
4. Select **Include game saves** if you want to back up the saves too. This is unavailable while the game is running.
5. Check **Backup folder** and the size before compression.
6. Click **Back up**.
7. Click **Open folder** to see the zip files.

Each backup file is named with the world name, date and time, for example `My World 2026-11-29 142530.zip`. The editor never deletes or replaces these backups, so delete old ones yourself when you no longer need them.

By default, backups go into `Gnostic World Backups` in your Documents folder. To choose another folder, click **Change...** in the backup window. You can also go to **Edit > Settings... > Game** and click **Change...** under **World backup folder**. The backup folder cannot be inside `GeneratedWorlds` or `Saves`.

### Good to know: backups

- **Free disk space:** The editor checks free disk space before it starts backing up.
- **Cancelling a backup:** Clicking **Cancel** stops the backup and leaves no incomplete zip file. Zip files that were already finished stay, and the window lists which ones completed.
- **Rebuild chunk list:** A backup zip that includes saves also stores the list of changed chunks for a rebuild (see [Playtest and rebuild](playtest-and-rebuild.md)), unless the list is too long. A chunk is a square of 16 by 16 m.
- **Dates and thumbnails:** Dates follow your Windows region settings. The list can show plain biome colours while shaded pictures are still being made. This also applies in the restore and package windows.

## Restore a backup

Restore replaces a world on disk with the files from a backup zip.

1. Close the game and keep it closed until the restore finishes.
2. Click **File > Back Up World...**, then click **Restore...**.
3. Select a backup from the list, or click **Browse...** to choose a zip file from another folder.
4. Select **Also restore the saves** if you want to replace all current saves of the world with the saves in the backup. This box is selected for you if the backup contains only saves.
5. Click **Restore** and read which files will be replaced.
6. Click **Restore** again to confirm.
7. If the world was open in the editor, open it again.

Before replacing any files, the editor saves the current files into a new zip with `before restore` in its name. To undo a restore, restore that zip file.

### Good to know: restore

- **Linked folders on another drive:** If `Saves` or `GeneratedWorlds` is a link to another drive, Restore cannot replace the files in it.
- **Rebuild chunk list after restore:** Restoring a backup also updates the list of changed chunks, so a later rebuild in [Playtest and rebuild](playtest-and-rebuild.md) includes parts that no longer match. If you restore only saves, or restore a backup with saves from version 2.9.0 or earlier that has no list, the next rebuild covers the whole map.
- **Saving the list and cancelling:** If the editor cannot save the updated list, the restore still finishes, and the window warns you that a later rebuild can miss chunks. A cancelled restore changes nothing.

## Export a picture of the map

This saves a PNG image of the whole map, with north at the top and without editor windows or tools.

1. Click **File > Export Map Image...**.
2. Choose **Image size**: 1024, 2048, 4096, or one pixel for each metre. One pixel for each metre takes longer.
3. Under **Layers**, select which layers to draw: hillshade, biomes, water, roads, radiation, POIs and world grid. A POI (point of interest) is a building or place in the game.
4. Click **Save PNG**.

### Good to know: map pictures

- **Cancelled or failed export:** If saving fails or you cancel, any existing file stays untouched.

## Package maps as a mod

Packaging puts one or more exported maps into a mod zip file so you can share them. It includes the prefabs and parts that those maps use from `LocalPrefabs`. A prefab is a ready-made building or object placed in a world. Players install the mod by unzipping it into the game's `Mods` folder.

<!-- Picture: The package window, pointing to **Maps in GeneratedWorlds**, the **Prefabs** list, **Display name** and **Save as...**. -->

1. Set the game folder.
2. Click **Package** or **World > Package Maps...**. You do not need to have a world open.
3. Select the maps you want under **Maps in GeneratedWorlds**. The list shows each map's picture, size and date, and the check box in the header selects all maps.
4. Read the **Prefabs** list.
5. Type a **Display name**. The editor creates the folder **Name** from it, which you can change.
6. Check **Version**, and fill in **Description**, **Author** and **Website** if you want.
7. To add a **Config folder**, click **Browse...**. This is optional.
8. Click **Save as...**. If a prefab warning appears, check the **Prefabs** list first.

The package includes your own prefabs from `LocalPrefabs`. It never includes the game's prefabs or prefabs from mod folders. Prefabs from mod folders are listed by mod, and players must install those mods separately. The list also shows prefabs of unknown source and prefabs that the editor cannot find.

| Setting | What it does | Default |
| --- | --- | --- |
| **Skip with anti-cheat** | Marks the mod so that the game skips it when anti-cheat is on. | On |

**Important:** Share other authors' prefabs only with their permission. The editor cannot tell if a mod's prefab was copied into `LocalPrefabs`.

### Good to know: packages

- **Remembered details:** The editor remembers your **Author** and **Website** entries for next time.
- **Playing an updated map:** In an old save, the game keeps chunks it has already made. Players should start a new game to see all changes.
