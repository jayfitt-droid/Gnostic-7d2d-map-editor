#if !GAME2
using MapEditor.Core.GameLink;
using Platform;
using Step = MapEditor.Core.GameLink.GameLinkMenuTimeout.Step;

namespace GnosticGameLink;

internal sealed partial class GameLinkMenuFlow
{
    private readonly struct SaveLocation
    {
        public readonly UserDataStorageType Storage;

        private SaveLocation(UserDataStorageType storage) => Storage = storage;

        public static SaveLocation Current => new((UserDataStorageType)GamePrefs.GetInt(EnumGamePrefs.GameSaveStorageType));
        public bool IsCurrent => Storage == Current.Storage;
        public string DirectoryFor(string world, string save) => GameIO.GetSaveGameDir(world, save, Storage);
    }

    private UserDataStorageType? saveStorage;

    private static bool IsMenuPage(string modal) => modal == XUiC_MainMenu.ID || modal == XUiC_PlayGameMenu.ID ||
        modal == XUiC_NewGame.ID || modal == XUiC_ContinueGame.ID;

    private void OpenPage(GameLinkOpenRequest request)
    {
        if (UsableMenu() is not { } ui ||
            PlatformApplicationManager.LoadSaveGame.GetState() != EPlatformLoadSaveGameState.Done)
            return;

        if (!ui.windowManager.IsWindowOpen(XUiC_MainMenu.ID))
        {
            // Enter through Play Game so New Game refreshes its world list after export.
            ui.windowManager.Open(XUiC_MainMenu.ID, true);
            return;
        }

        UserDataStorageType? storage = SaveStorage(request);
        if (storage == null && (!request.Create || Directory.Exists(
            GameIO.GetSaveGameDir(request.World, request.Save, UserDataStorageType.DeviceLocal))))
        {
            Finish("failed", "save_not_found");
            return;
        }
        if (storage == null && !WorldExists(request.World))
        {
            Finish("failed", "world_not_found");
            return;
        }

        var buttons = ui.xui.FindWindowGroupByName(XUiC_MainMenu.ID)?.GetChildByType<XUiC_MainMenuButtons>();
        if (buttons != null && buttons.TryGoToPlayGameWindow(storage != null ? "continueGame" : "newGame"))
        {
            saveStorage = storage;
            Enter(Step.SelectTarget);
        }
    }

    private void SelectTarget(GameLinkOpenRequest request)
    {
        if (UsableMenu() is not { } ui) return;
        if (saveStorage is { } storage)
        {
            var page = ui.xui.GetChildByType<XUiC_ContinueGame>();
            if (ui.windowManager.GetModalWindow().Id != XUiC_ContinueGame.ID) return;
            var saves = page.GetChildByType<XUiC_SavegamesList>();
            saves.RebuildList();
            if (!saves.TrySelectEntry(request.World, request.Save, storage) ||
                saves.SelectedEntryData is not { } entry)
            {
                Finish("failed", "save_not_found");
                return;
            }
            selected = entry;
        }
        else
        {
            if (ui.windowManager.GetModalWindow().Id != XUiC_NewGame.ID) return;
            var page = ui.xui.GetChildByType<XUiC_NewGame>();
            page.selectWorld(request.World);
            if (!SelectedWorldMatches(page, request.World))
            {
                Finish("failed", "world_not_found");
                return;
            }
            ((XUiC_TextInput)page.GetChildById("txtGameName")).Text = request.Save;
        }
        Enter(Step.PressStart);
    }

    private void PressStart(GameLinkOpenRequest request)
    {
        if (UsableMenu() is not { } ui) return;
        XUiC_NewContinueBase page;
        if (selected is { } entry)
        {
            if (ui.windowManager.GetModalWindow().Id != XUiC_ContinueGame.ID) return;
            page = ui.xui.GetChildByType<XUiC_ContinueGame>();
            if (page.GetChildByType<XUiC_SavegamesList>().SelectedEntryData != entry)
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
            if (!Same(GamePrefs.GetString(EnumGamePrefs.GameWorld), entry.WorldName) ||
                !Same(GamePrefs.GetString(EnumGamePrefs.GameName), entry.SaveName) ||
                GamePrefs.GetInt(EnumGamePrefs.GameSaveStorageType) != (int)entry.StorageType)
            {
                Finish("failed", "save_not_found");
                return;
            }
        }
        else
        {
            if (ui.windowManager.GetModalWindow().Id != XUiC_NewGame.ID) return;
            var newGame = ui.xui.GetChildByType<XUiC_NewGame>();
            if (!SelectedWorldMatches(newGame, request.World) || !WorldExists(request.World) ||
                !Same(GamePrefs.GetString(EnumGamePrefs.GameName), request.Save) || SaveStorage(request) != null)
            {
                Finish("failed", "not_ready");
                return;
            }
            page = newGame;
        }

        if (!StartView(page).Enabled)
        {
            Finish("failed", "not_ready");
            return;
        }
        Enter(Step.WaitForSave);
        page.BtnStart_OnPressed(page, -1);
    }

    /// <summary>Reports the selected blocked save for an OPEN request or the game's launch automation.</summary>
    public object? GetBlockedSave()
    {
        var ui = LocalPlayerUI.primaryUI;
        if (ui == null || ui.windowManager == null || !ui.windowManager.IsWindowOpen(XUiC_ContinueGame.ID))
            return null;

        var page = ui.xui.GetChildByType<XUiC_ContinueGame>();
        var entry = page.GetChildByType<XUiC_SavegamesList>().SelectedEntryData;
        if (entry == null || StartView(page).Enabled || entry != blockedEntry && !IsNativeLaunchTarget(entry))
            return null;

        return new { world = entry.WorldName, save = entry.SaveName, reason = BlockReason(entry, page) ?? "start_disabled" };
    }

    private static bool IsNativeLaunchTarget(XUiC_SavegamesList.ListEntry entry) =>
        Same(entry.SaveName, PlatformApplicationManager.LoadSaveGame.GameName) &&
        Same(entry.WorldName, PlatformApplicationManager.LoadSaveGame.GameWorld) &&
        entry.StorageType == PlatformApplicationManager.LoadSaveGame.SaveStorageType &&
        PlatformApplicationManager.LoadSaveGame.GetState() == EPlatformLoadSaveGameState.Done;

    private static string? BlockReason(XUiC_SavegamesList.ListEntry entry, XUiC_NewContinueBase page)
    {
        if (!entry.WorldExists) return "world_not_found";
        if (!entry.Playable)
            return entry.VersionComparison switch
            {
                XUiC_SavegamesList.ListEntry.ESaveCompatibility.OldVersion => "older_version",
                XUiC_SavegamesList.ListEntry.ESaveCompatibility.FutureVersion => "newer_version",
                _ => "save_unplayable",
            };
        return StartView(page).Enabled ? null : "start_disabled";
    }

    private UserDataStorageType? SaveStorage(GameLinkOpenRequest request)
    {
        UserDataStorageType? storage = null;
        GameIO.GetPlayerSaves((foundStorage, save, world, _, _, _) =>
        {
            if (Same(world, request.World) && Same(save, request.Save) &&
                (rebuild == null || foundStorage == leftSave!.Value.Location.Storage) &&
                (storage == null || foundStorage == UserDataStorageType.DeviceLocal))
                storage = foundStorage;
        }, includeArchived: true);
        return storage;
    }

    private static bool WorldExists(string world) =>
        PathAbstractions.WorldsSearchPaths.GetAvailablePathsList().Any(path => Same(path.Name, world));

    private static bool SelectedWorldMatches(XUiC_NewGame page, string world) =>
        Same(page.SelectedWorld?.RealName, world);

    private static XUiView StartView(XUiC_NewContinueBase page) => page.GetChildById("btnStart").ViewComponent;

}
#endif
