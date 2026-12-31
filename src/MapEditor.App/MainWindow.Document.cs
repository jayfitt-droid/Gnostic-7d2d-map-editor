using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Tours;
using MapEditor.Core.Validate;

namespace MapEditor.App;

/// <summary>What the document controller asks of the window. See <see cref="IDocumentHost"/>.</summary>
public partial class MainWindow : IDocumentHost
{
    Task IDocumentHost.GameDataLoad => _gameDataLoad;

    bool IDocumentHost.CanRenderRecentThumbnail => !_vm.IsLandMode && Map.Renderer is not null;

    bool IDocumentHost.CanResumeWorldWork(World? world) => CanResumeWorldWork(world);

    GameInstall? IDocumentHost.Install => _install;

    async Task<bool> IDocumentHost.ChangeGameFolderForProjectAsync(string folder)
    {
        if (!_gameDataLoad.IsCompleted || _gameLinkActionRunning || !_openInGameTask.IsCompleted) return false;
        await ChangeGameFolderAsync(folder, refreshWorld: false);
        return true;
    }

    bool IDocumentHost.ReplaceMissingPois(World world, IReadOnlyList<MissingPoi> missing)
    {
        if (!PoiCompatibility.Replace(world, _vm.Prefabs, _edits, missing)) return false;
        _prefabTools.Refresh();
        _townTools.Refresh();
        return true;
    }

    // Null-safe: the commands' CanExecute handlers ask this while InitializeComponent builds the window.
    bool IDocumentHost.GestureUnderWay => _mapTools?.Any(tool => tool.HasGesture()) == true;

    // The map sends a capture-lost release: each tool ends or drops its gesture.
    void IDocumentHost.FinishGesture()
    {
        if (_roadPlanTools.IsDragging) _roadPlanTools.InvalidateGround();
        Map.ReleaseMouseCapture();
        if (_vm.IsLandMode && Mouse.Captured is Thumb thumb) thumb.CancelDrag();
    }

    void IDocumentHost.CommitFocusedField()
    {
        // A menu or toolbar can take keyboard focus while the field keeps logical focus in the window.
        if (FocusManager.GetFocusedElement(this) is TextBox box &&
            box.GetBindingExpression(TextBox.TextProperty) is { IsDirty: true } binding)
            binding.UpdateSource();
    }

    bool IDocumentHost.IsNewLandWorld => IsNewLandWorld;
    bool IDocumentHost.PlaytestSaveStepRunning => _gameWait.ReplacingSave;

    // Windows disables the main window while a modal dialog is open, also for file pickers and a dialog opened by a
    // dialog. There is no handle yet while InitializeComponent builds the window.
    bool IDocumentHost.DialogOpen => new WindowInteropHelper(this).Handle is var handle && handle != 0 && !IsWindowEnabled(handle);

    bool IDocumentHost.GameLinkRunning => _gameLinkActionRunning || !_openInGameTask.IsCompleted;

    GameLinkLoadedLayouts IDocumentHost.LoadedLayouts => _loadedLayouts;

    GameLinkRebuildPending IDocumentHost.RebuildPending => _rebuildPending;

    Task IDocumentHost.OpenInGameTask => _openInGameTask;

    (GameLinkPlayerMarker? Marker, string? Status) IDocumentHost.PlayerMarker => (PlayerOverlay.LiveMarker, _playerStatusText.Current);

    void IDocumentHost.SetWorld(World world, string? sourcePath, bool dirty, string? recoveryPath, bool creating) =>
        SetWorld(world, sourcePath, dirty, recoveryPath, creating);

    void IDocumentHost.ShowProject(ProjectStore.ProjectSettings settings, bool recovered, string historyText)
    {
        if (!recovered) SetSavedPinAcks(settings.PendingPinAcks);
        RefreshPins();
        BeginHistory(historyText);
        AddTunnelPieces(readFolder: true);
        UpdateTunnels();
        _vm.RefreshPlaced(); // It was filled before the tunnels were known.
        _bridgeTools.Refresh();
        LoadGeneratorSettings();
        if (settings.LandDraft is { } draft) EnterLandMode(newWorld: false, draft: draft);
    }

    /// <summary>
    /// Lets the library know the project's tunnels, whose prefab files are only written by an export. For every change of the
    /// library or of the list of tunnels.
    /// </summary>
    /// <param name="readFolder">Also look for files of tunnels that the open world has without a record.</param>
    private void AddTunnelPieces(bool readFolder = false)
    {
        if (_world is { } world) TunnelExport.AddPieces(_vm.Prefabs, world, _projectSettings.Tunnels, readFolder);
    }

    /// <summary>
    /// Matches the project's tunnels to the world again, for the map, the tools and the Placed list, and drops the index of the
    /// towns' POIs. Call it whenever the prefabs or the list of tunnels can have changed, before anything else reads them.
    /// </summary>
    private void UpdateTunnels()
    {
        _townPois = null;
        _vm.Tunnels = Map.Tunnels = TunnelOwners.Of(_world, _projectSettings.Tunnels);
        _prefabTools.RefreshTunnel();
    }

    private (PrefabLibrary Library, TownPois Index)? _townPois;

    /// <summary>
    /// The POIs of the world's towns, found again when they are first asked for after a change. While a background edit runs it
    /// can be changing the generator's records, so only what was found before it is used.
    /// </summary>
    private TownPois CurrentTownPois()
    {
        if (_townPois is { } known && ReferenceEquals(known.Library, _vm.Prefabs)) return known.Index;
        if (_world is not { IsHeld: false } world) return TownPois.None;
        var index = TownPois.Of(world, _vm.Prefabs, _projectSettings.Generator);
        _townPois = (_vm.Prefabs, index);
        return index;
    }

    void IDocumentHost.ProjectSaved() => _newLandWorld = false;

    void IDocumentHost.BeginHistory(string text) => BeginHistory(text);

    void IDocumentHost.RecordHistoryEvent(HistoryEntry entry) => RecordHistoryEvent(entry);

    void IDocumentHost.LoadGeneratorSettings(GeneratorPreset? preset) => LoadGeneratorSettings(preset);

    bool IDocumentHost.GenerationGameDataReady(string title) => GenerationGameDataReady(title);

    Task<GenerateAllResult> IDocumentHost.GenerateAllAsync() => GenerateAllAsync();

    void IDocumentHost.EnterLandModeForNewWorld() => EnterLandMode(newWorld: true);

    void IDocumentHost.TourWorldReady(bool offerTour) => TourWorldReady(offerTour);

    void IDocumentHost.RecordTourAction(TourCondition action) => RecordTourAction(action);

    Task IDocumentHost.ReplanTownsAsync() => ReplanTownsAsync();

    void IDocumentHost.ClearWorld() => ClearWorld();

    void IDocumentHost.UpdateTitle() => UpdateTitle();

    void IDocumentHost.QueueWorldStats() => QueueWorldStats();

    void IDocumentHost.UndoIfCurrent(object position)
    {
        if (_undo.CanUndo && ReferenceEquals(_undo.Position, position)) UndoWorldEdit();
    }

    void IDocumentHost.SetSavedPinAcks(IReadOnlyDictionary<string, Guid> saved) => SetSavedPinAcks(saved);

    void IDocumentHost.ClearPlayerMarker() => ClearPlayerMarker();

    void IDocumentHost.RestorePlayerMarker((GameLinkPlayerMarker? Marker, string? Status) marker)
    {
        PlayerOverlay.SetMarker(marker.Marker);
        ReportPlayerTrackingStatus(marker.Status);
    }

    bool IDocumentHost.CancelOpenInGameWait(string reason) => CancelOpenInGameWait(reason);

    Task<IReadOnlyList<ValidationIssue>?> IDocumentHost.ValidateAsync() => ValidateAsync(showPanel: false);

    Task<(GameLinkStatus? Status, GameLinkError Error)> IDocumentHost.ReadExportGameStatusAsync() => ReadExportGameStatusAsync();

    (int X, int Z)? IDocumentHost.PlaytestDestination(World world) => PlaytestDestination(world);

    void IDocumentHost.ShowIssue(ValidationIssue issue)
    {
        StepThroughList.SelectedValue = TourList.Issues;
        _vm.SidePanelTab = MainViewModel.IssuesTab;
        _vm.ShowSidePanel = true;
        SelectIssueRow(issue);
        // After the panel has opened, so the zoom fits the map's new size.
        _ = Dispatcher.BeginInvoke(JumpToIssue, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    Task<RebuildExport?> IDocumentHost.PrepareRebuildExportAsync(string folder, World world, GameInstall install,
        GameLinkStatus initial) => PrepareRebuildExportAsync(folder, world, install, initial);

    void IDocumentHost.KeepRebuildResultStatus() => _rebuildResultStatus = _vm.Status;

    Task<bool?> IDocumentHost.PreparePlaytestExportAsync(string save, bool startNew) => PreparePlaytestExportAsync(save, startNew);

    void IDocumentHost.StartRebuild(RebuildExport rebuild, string exportFolder) => StartRebuild(rebuild, exportFolder);

    void IDocumentHost.StartOpenInGame(GameInstall install, string world, string save, bool startNew, bool movePlayer,
        (int X, int Z)? destination, string exportFolder) =>
        StartOpenInGame(install, world, save, startNew, movePlayer, destination, exportFolder);

    bool IDocumentHost.CancelGenerator()
    {
        if (_generateCancel is not { } generating) return false;
        generating.Cancel();
        return true;
    }

    void IDocumentHost.SaveStateForExit(string reason) => SaveStateForExit(reason);
}
