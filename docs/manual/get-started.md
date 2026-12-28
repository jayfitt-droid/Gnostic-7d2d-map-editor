# Get started

Install the editor, connect it to 7 Days to Die, and make your first world.

## What you need

- Windows 10 or 11, 64-bit.
- 7 Days to Die 3.x. Game versions 2.0 to 2.6 work too. See [Game 2.x and Undead Legacy](#game-2x-and-undead-legacy) at the end of this page.

## Install the editor

1. Download the editor from https://github.com/jayfitt-droid/Gnostic-7d2d-map-editor/releases.
2. Choose one of the two files:
   - `Gnostic-7D2DMapEditor-win-Setup.exe` installs the editor for your Windows user. You do not need administrator rights.
   - `Gnostic-7D2DMapEditor-win-Portable.zip` needs no installation. Unzip the file and run `Gnostic - 7D2D Map Editor.exe`.

### Good to know: Install the editor

- **Windows SmartScreen:** Windows can show "Windows protected your PC" because the editor is not signed. Click **More info**, then click **Run anyway**.
- **Opening project files:** Double-clicking a project (`.7dmap`) opens it in the installed editor. The portable copy does not register this file type.

## Updates

The installed editor checks for a new version when it starts. If a new version is available, a dialog opens. If another dialog is open, if you are in Land mode, or if the editor is working, the question waits until that is finished.

In the dialog:

- Click **Install** to download the update and restart the editor. It asks about unsaved changes before the download starts.
- Click **Later** to close the dialog.

You can still use some dialogs during the download, such as **World > Package Maps...**. If a dialog is open when the download ends, the editor restarts after you close it. If you close the editor before it restarts, it closes and does not start again.

If the download fails, the editor stays open and keeps your work.

To turn off automatic checks, open **Edit > Settings... > General** and clear **Check for updates at start**. To check for updates yourself, use **Help > Check for Updates...**. This option is unavailable in Land mode, while the editor is busy, and while an update question is waiting.

## Set the game folder

The editor reads terrain stamps, prefabs and biome colours from your own copy of the game. A terrain stamp is a ground shape, and a prefab is a building or structure from the game. The editor contains no game files of its own.

The editor normally finds the game through Steam. If the start screen shows a message about the game folder:

1. Click **Set game folder...**.
2. Select your 7 Days to Die installation folder. This is the folder that contains the `Data` folder.

To switch folders later, open **Edit > Game Folder**. It lists the folders you have used, with the newest at the top and a tick on the current one.

Select a folder in the list to switch to it, or select **Browse...** to add another folder. Clicking **Change...** on the **World** tab does the same thing.

### Good to know: Set the game folder

- **Changing folders while busy:** Wait until the current operation ends before you change the game folder. You can edit and save again when the editor has loaded the game data.
- **Extra prefabs:** The first time a game folder has extra prefabs in `Mods` or `LocalPrefabs`, the editor asks if it can use them. Click **Use them** or **Don't use them**. The editor remembers your answer for that folder, and you can change it later in **Edit > Settings... > Prefabs**.

## Make your first world

The quickest way to make a complete world is the **Quick world** card on the start screen.

<img src="../images/manual/start-screen.png" alt="The cards on the start screen: Quick world, New world, Draw your own land, Open and Guided tours" width="800">

**A:** The **Quick world** card, with **Size**, **Preset** and **Make world**. **B:** **New world...** lets you choose all the settings.

1. Choose a **Size** and a **Preset** on the **Quick world** card if you want to change them. The defaults are 6k and **Game defaults**. **Preset** goes back to **Game defaults** each time the start screen shows.
2. Click **Make world**. The editor makes the world with a random seed, land up to all four map edges, and the game's biome layout, and shows the progress. A seed controls random choices in a world. Click **Cancel** to discard the quick world and go back to the start screen.
3. Press **Ctrl+S** to save the world as a project.
4. Press **F7** to check the world for problems.
5. Press **Ctrl+E** to start exporting the world.
6. Click **Use the game's GeneratedWorlds folder**.
7. Click **Export**. The world then appears in the game under **New Game**.

For more choices when creating a world, use **New world...**. See [A complete generated world](workflow-complete-generated-world.md).

## Guided tours

Guided tours show the main steps in the editor itself, one tip at a time. Start a tour with **Guided tours...** on the start screen, or use **Help > Guided tours**.

There are four tours:

- **Draw your own islands:** Draw land, set it up, and build the world.
- **Stages and tools together:** Use the generator and your own edits on one world.
- **Trace a picture:** Turn a map picture or a heightmap (an image that shows ground height) into land.
- **Change a world you have:** Open a world from the game, move and replace a POI, make new spawn points, and export. A POI (point of interest) is a building or place in the game, and spawn points are places where players start.

During a tour, do what the tip says, or click **Next** to move on. Click **Back** to see the step before, or click **Close** to end the tour.

The tips use the opposite colours of the editor, such as dark tips in the light editor, so they stand out.

### Good to know: Guided tours

- **Starting a tour with a world open:** **Draw your own islands** and **Trace a picture** start with **New World** if the open world was not drawn. If you are in [Land mode](land-mode.md), the other two tours first ask you to click **Build World** or **Cancel**.
- **Generate steps:** For a Generate step, the tour also moves on when the stage ran and shows **Nothing placed**.
- **Tracing and finishing:** In **Trace a picture**, **Apply trace** adds the trace to the drawing, and the map card shows how to use the trace preview. **Draw your own islands** ends with a tip after **Build World**.
- **Islands tour offer:** After **Create blank** or **Start drawing land**, the editor can offer the islands tour. Click **Start tour** to start it. To stop the offer, select **Don't show again**, then click **Close**.
- **When the offer does not show:** There is no offer after **Create & Generate** or **Quick world**. If an offer is open, it closes when a Generate run starts.

## Game 2.x and Undead Legacy

For game versions 2.0 to 2.6, choose that installation in **Edit > Game Folder**. The **World** tab shows the game version and the user data folder (where the game keeps saves and generated worlds).

The default user data folder is `%APPDATA%\7DaysToDie`. A Mod Launcher installation usually uses its own game folder.

With a 2.x game folder selected, the editor arranges town districts as game 2.x does.

To change the user data folder for this installation:

1. Open **Edit > Settings... > Game**.
2. Click **Change...** under **User data folder**.
3. Select the folder that the game uses.

To go back to automatic detection, select the folder the editor detected.

With Undead Legacy installed, the editor looks for worlds in `UndeadLegacy\GeneratedWorlds` and for saves in `UndeadLegacy\Saves`. Both folders are inside the user data folder.

### Good to know: Game 2.x and Undead Legacy

- **Folder warnings:** The editor asks first if you choose a folder named `Mods`, a game folder, or a folder inside a game folder. If a saved folder has this problem, the **World** tab shows a warning below the user data folder.
