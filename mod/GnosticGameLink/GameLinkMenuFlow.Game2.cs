#if GAME2
using MapEditor.Core.GameLink;
using Platform;
using Step = MapEditor.Core.GameLink.GameLinkMenuTimeout.Step;

namespace GnosticGameLink;

internal sealed partial class GameLinkMenuFlow
{
    private readonly struct SaveLocation
    {
        private readonly string path;

        private SaveLocation(string path) => this.path = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        public static SaveLocation Current => new(GameIO.GetSaveGameDir());
        public bool IsCurrent => Same(path, Current.path);
        public string DirectoryFor(string world, string save) => path;
    }

    private bool continuing;

    private static bool IsMenuPage(string modal) => modal == XUiC_MainMenu.ID || modal == XUiC_NewContinueGame.ID;

    private void OpenPage(GameLinkOpenRequest request)
    {
        if (UsableMenu() is not { } ui ||
            PlatformApplicationManager.GetLoadSaveGameState() != EPlatformLoadSaveGameState.Done)
            return;

        if (!ui.windowManager.IsWindowOpen(XUiC_MainMenu.ID))
        {
            ui.windowManager.Open(XUiC_MainMenu.ID, true);
            return;
        }

        var buttons = ui.xui.FindWindowGroupByName(XUiC_MainMenu.ID)?.GetChildByType<XUiC_MainMenuButtons>();
        if (buttons == null) return;

        bool found = false;
        bool archived = false;
        GameIO.GetPlayerSaves((save, world, _, _, isArchived) =>
        {
            if (!Same(world, request.World) || !Same(save, request.Save)) return;
            found = true;
            archived = isArchived;
        }, includeArchived: true);
        if (archived)
        {
            Finish("blocked", "save_unplayable");
            return;
        }
        if (!found)
        {
            if (!request.Create || Directory.Exists(GameIO.GetSaveGameDir(request.World, request.Save)))
            {
                Finish("failed", "save_not_found");
                return;
            }
            if (!GameIO.DoesWorldExist(request.World))
            {
                Finish("failed", "world_not_found");
                return;
            }
        }

        continuing = found;
        Enter(Step.SelectTarget);
        if (continuing)
            buttons.btnContinueGame_OnPressed(buttons.btnContinueGame, -1);
        else
            buttons.btnNewGame_OnPressed(buttons.btnNewGame, -1);
    }

    private XUiC_NewContinueGame? TargetPage()
    {
        if (UsableMenu() is not { } ui || ui.windowManager.GetModalWindow().Id != XUiC_NewContinueGame.ID)
            return null;
        var page = ui.xui.FindWindowGroupByName(XUiC_NewContinueGame.ID)?.GetChildByType<XUiC_NewContinueGame>();
        return page?.isContinueGame == continuing ? page : null;
    }

    private void SelectTarget(GameLinkOpenRequest request)
    {
        if (TargetPage() is not { } page) return;
        if (continuing)
        {
            var saves = page.savesList;
            saves.RebuildList(_resetFilter: true);
            saves.SelectEntry(request.World, request.Save);
            var entry = saves.SelectedEntry?.GetEntry();
            if (entry == null || !Same(entry.worldName, request.World) || !Same(entry.saveName, request.Save))
            {
                Finish("failed", "save_not_found");
                return;
            }
            selected = entry;
        }
        else
        {
            var previousWorld = page.cbxWorldName.Value;
            page.SelectWorld(request.World);
            var world = page.cbxWorldName.Value;
            if (!Same(world.RealName, request.World))
            {
                Finish("failed", "world_not_found");
                return;
            }
            page.CbxWorldName_OnValueChanged(page.cbxWorldName, previousWorld, world);
            if (page.txtGameName.Text == request.Save)
                page.TxtGameName_OnChangeHandler(page.txtGameName, request.Save, true);
            else
                page.txtGameName.Text = request.Save;
        }
        Enter(Step.PressStart);
    }

    private void PressStart(GameLinkOpenRequest request)
    {
        if (TargetPage() is not { } page) return;
        if (selected is { } entry)
        {
            if (page.savesList.SelectedEntry?.GetEntry() != entry)
            {
                Finish("failed", "save_not_found");
                return;
            }
            if (BlockReason(entry, page) is { } blocked)
            {
                blockedEntry = entry;
                Finish("blocked", blocked);
                return;
            }
        }
        else if (!Same(page.cbxWorldName.Value.RealName, request.World) ||
            !GameIO.DoesWorldExist(request.World) || Directory.Exists(GameIO.GetSaveGameDir(request.World, request.Save)))
        {
            Finish("failed", "not_ready");
            return;
        }

        if (!page.btnStart.Enabled || !Same(GamePrefs.GetString(EnumGamePrefs.GameWorld), request.World) ||
            !Same(GamePrefs.GetString(EnumGamePrefs.GameName), request.Save))
        {
            Finish("failed", "not_ready");
            return;
        }
        Enter(Step.WaitForSave);
        page.BtnStart_OnPressed(page.btnStart, -1);
    }

    public object? GetBlockedSave()
    {
        var ui = LocalPlayerUI.primaryUI;
        if (ui?.windowManager == null || !ui.windowManager.IsWindowOpen(XUiC_NewContinueGame.ID))
            return null;
        var page = ui.xui?.FindWindowGroupByName(XUiC_NewContinueGame.ID)?.GetChildByType<XUiC_NewContinueGame>();
        if (page is not { isContinueGame: true } || page.btnStart.Enabled ||
            page.savesList.SelectedEntry?.GetEntry() is not { } entry || entry != blockedEntry && !IsNativeLaunchTarget(entry))
            return null;
        return new { world = entry.worldName, save = entry.saveName, reason = BlockReason(entry, page) ?? "start_disabled" };
    }

    private static bool IsNativeLaunchTarget(XUiC_SavegamesList.ListEntry entry) =>
        LaunchPrefs.LoadSaveGame.Value &&
        PlatformApplicationManager.GetLoadSaveGameState() == EPlatformLoadSaveGameState.Done &&
        Same(entry.worldName, GamePrefs.GetString(EnumGamePrefs.GameWorld)) &&
        Same(entry.saveName, GamePrefs.GetString(EnumGamePrefs.GameName));

    private static string? BlockReason(XUiC_SavegamesList.ListEntry entry, XUiC_NewContinueGame page)
    {
        if (entry.AbstractedLocation.Type == PathAbstractions.EAbstractedLocationType.None)
            return "world_not_found";
        if (entry.versionComparison == VersionInformation.EVersionComparisonResult.DifferentMajor)
            return entry.worldState.gameVersion.Major < Constants.cVersionInformation.Major ? "older_version" : "newer_version";
        return page.btnStart.Enabled ? null : "start_disabled";
    }
}
#endif
