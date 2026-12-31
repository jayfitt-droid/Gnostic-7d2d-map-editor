using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;

namespace MapEditor.App;

public partial class MainWindow
{
    // ---- project history --------------------------------------------------

    private void BeginHistory(string text)
    {
        var history = new ProjectHistory(_undo, _projectSettings.History);
        history.RecordEvent(HistoryEntry.Event(text));
        _vm.History = history;
    }

    private void RecordHistoryEvent(string text) => RecordHistoryEvent(HistoryEntry.Event(text));

    private void RecordHistoryEvent(HistoryEntry entry)
    {
        _vm.History?.RecordEvent(entry);
        _vm.RefreshHistory();
    }

    private void History_Click(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(HistoryList, (DependencyObject)e.OriginalSource) is ListBoxItem { DataContext: HistoryEntry entry })
            JumpToHistory(entry);
    }

    private void History_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is Button || HistoryList.SelectedItem is not HistoryEntry entry) return;
        JumpToHistory(entry);
        e.Handled = true;
    }

    private void JumpToHistory(HistoryEntry entry)
    {
        if (_world is not { } world || entry.Bounds is not { } area) return;
        area = area.Clamp(world.Size, world.Size);
        if (area.IsEmpty) return;
        ShowArea(new Rect(area.X0, world.Size - area.Z1, area.X1 - area.X0, area.Z1 - area.Z0));
    }

    /// <summary>Centres the map on an area in north-up map metres, and zooms in or out to fit it.</summary>
    private void ShowArea(Rect area)
    {
        double span = Math.Max(500, 1.15 * Math.Max(area.Width, area.Height));
        Map.ZoomTo(Math.Min(Map.ActualWidth, Map.ActualHeight) / span);
        Map.CenterOn(new Point(area.X + area.Width / 2, area.Y + area.Height / 2));
    }

    private void HistoryMove_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = !_vm.IsLandMode && CanChangeUndoHistory && e.Parameter is HistoryEntry entry
            && _vm.History?.ActionFor(entry) is HistoryAction.Undo or HistoryAction.Redo;

    private void HistoryMove_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode || !CanChangeUndoHistory || e.Parameter is not HistoryEntry entry || _vm.History is not { } history) return;
        var action = history.ActionFor(entry);
        if (action is HistoryAction.Undo or HistoryAction.Redo) _mountainRangeTools.Cancel();
        if (history.MoveTo(entry, action) is { } move)
            AfterUndoRedo(move.Bounds, move.LastStep.Name, redo: action == HistoryAction.Redo, move.LastStep.BuildsWorld);
    }

    // ---- undo --------------------------------------------------------------

    private bool CanChangeUndoHistory => !_vm.IsBusy
        && _mapTools?.Any(tool => tool.BlocksWorldUndo && tool.HasGesture()) == false;

    private void Undo_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _vm.IsLandMode ? _landTools is not null && CanUndoLand(redo: false) : _undo.CanUndo && CanChangeUndoHistory;

    private void Redo_CanExecute(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = _vm.IsLandMode ? _landTools is not null && (CanUndoLand(redo: true) || CanRedoBuildWorld) : _undo.CanRedo && CanChangeUndoHistory;

    private void Undo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode) { UndoLand(redo: false); return; }
        if (CanChangeUndoHistory) UndoWorldEdit();
    }

    private void UndoWorldEdit()
    {
        _mountainRangeTools.Cancel();
        if (_vm.History?.Undo() is { } step) AfterUndoRedo(step.Bounds, step.Name, redo: false, step.BuildsWorld);
    }

    private void Redo_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        if (_vm.IsLandMode)
        {
            if (!CanRedoBuildWorld) { UndoLand(redo: true); return; }
        }
        else if (!CanChangeUndoHistory) return;
        _mountainRangeTools.Cancel();
        if (_vm.History?.Redo() is { } step) AfterUndoRedo(step.Bounds, step.Name, redo: true, step.BuildsWorld);
    }

    /// <summary>
    /// In Land mode, Redo builds the world again when Land mode has nothing of its own to undo or redo and the next
    /// step in the history is the Build World that was undone.
    /// </summary>
    private bool CanRedoBuildWorld => _vm.IsLandMode && !_vm.IsBusy && !_landTools.IsDraggingOrTracing
        && _landTools.UndoName is null && _landTools.RedoName is null && _undo.RedoBuildsWorld;

    /// <param name="buildsWorld">The step was Build World: undo goes back to Land mode, redo leaves it.</param>
    private void AfterUndoRedo(GridRect bounds, string editName, bool redo, bool buildsWorld = false)
    {
        RefreshRestoredWorld(bounds);
        _vm.RefreshHistory();
        UpdateTitle();
        // Planning reads the prefab positions and the town cells, so it starts only when both are final.
        if (_world is not null && _projectSettings.Generator is { } gen)
        {
            if (gen.Sites.Count > 0) TownSiteStage.MarkBuilt(_world, _vm.Prefabs, gen.Sites);
            _ = ReplanTownsAsync();
        }
        if (buildsWorld)
        {
            if (!redo) EnterLandMode(newWorld: false);
            else if (_vm.IsLandMode) ExitLandMode();
        }
        _vm.Status = $"{(redo ? "Redid" : "Undid")} {editName}";
    }

    private void UpdateUndoText()
    {
        _vm.UndoText = (_vm.IsLandMode ? _landTools.UndoName : _undo.UndoName) is { } u ? $"Undo {u}" : "Undo";
        _vm.RedoText = (_vm.IsLandMode ? _landTools.RedoName : _undo.RedoName) is { } r ? $"Redo {r}" : "Redo";
        CommandManager.InvalidateRequerySuggested();
    }

    /// <summary>Refreshes what the window and tools hold of the world after undo, redo or a rollback put its state back.</summary>
    private void RefreshRestoredWorld(GridRect bounds, EditSession? rolledBack = null)
    {
        UpdateTunnels();
        // Bridge selections used to refresh at the history swap, before the other previews.
        _bridgeTools.Refresh();
        _roadPlanTools.InvalidateGround();
        _townCells = null;
        _vm.Generate.RefreshFeatures();
        _vm.Generate.RefreshHighways();
        _vm.Generate.RefreshWilderness();
        _vm.Generate.RefreshSpawns();
        // The restored land determines the available Biomes choices.
        _vm.Generate.ShapeChanged();
        _vm.Generate.Seeds.Refresh();
        // A snapshot can predate the game-folder change that converted these prefabs.
        AddTunnelPieces();
        if (_world is { } world) GroundLevel.Resolve(world, _vm.Prefabs);
        Map.InvalidateRegion(bounds);
        Map.InvalidateVisual();
        foreach (var tool in _mapTools!) tool.Restore?.Invoke(rolledBack);
        _poiGroupTools.InvalidatePlan();
        _clipboard.Cancel();
        UpdateLandOutline();
        QueueWorldStats();
        QueueGameTour();
        // Road warnings read the restored plan before the other world overlays redraw.
        _roadPlanTools.Refresh();
        RefreshWorldOverlays();
    }

    private void OnWorldEdited()
    {
        AddTunnelPieces();
        UpdateTunnels();
        _poiGroupTools.InvalidatePlan();
        _bridgeTools.Refresh();
        _mountainRangeTools.Cancel();
        _clipboard.Cancel();
        UpdateLandOutline();
        QueueWorldStats();
        QueueGameTour();
        _townCells = null;
        // Edits, undo and redo move the history; the document's IsDirty compares it with the save point.
        if (!ReferenceEquals(_vm.Generate.PlannedRoads, _vm.Generate.Settings.RoadPlan))
            _vm.Generate.RefreshHighways();
        // A POI beside a planned town can have moved.
        _genTools.Refresh();
        _roadPlanTools.RefreshWarnings();
        UpdateTitle();
        RefreshWorldOverlays();
    }

    private void RefreshWorldOverlays()
    {
        _vm.RefreshPlaced();
        // Multi-select and camera refresh on either side of the map's overlay refresh.
        _multiSelect.Refresh();
        Map.RefreshWorldOverlays();
        _cameraPathTools.Refresh();
        if (Map.Renderer is { } renderer) Overview.SetRenderer(renderer, _vm.Layers);
    }

    /// <summary>An edit threw partway and was rolled back: redraw where it reached, and say so. A refusal is not a crash (#860).</summary>
    private void OnEditFailed(EditFailedEventArgs e)
    {
        RefreshRestoredWorld(e.Session.Bounds, e.Session);
        if (e.Error is OperationCanceledException)
        {
            _vm.Status = $"{e.Session.Name} cancelled; nothing was changed.";
            return;
        }
        MessageBoxContent message;
        var image = MessageBoxImage.Error;
        if (e.Error is EditRefusedException)
        {
            string refused = $"{e.Session.Name} was not done; nothing was changed.";
            _vm.Report($"{refused} {e.Error.Message}", MessageKind.Warning);
            message = new($"{e.Session.Name} wasn't done", "Nothing was changed.") { Box = e.Error.Message };
            image = MessageBoxImage.Warning;
        }
        else
        {
            App.LogError(e.Error);
            _vm.Report($"{e.Session.Name} failed; nothing was changed.", MessageKind.Error);
            message = new($"{e.Session.Name} failed", "It was undone and the world is as it was.")
            {
                Box = e.Error.Message,
                Body = $"Details were written to {App.CrashLogPath}.",
            };
        }
        // Shown after the input event that ran the edit, so a stroke's mouse handling isn't cut off by a dialog.
        _ = Dispatcher.BeginInvoke(() =>
            ThemedMessageBox.Show(this, message, App.ProductName, MessageBoxButton.OK, image));
    }

    private void UpdateTitle() =>
        Title = _world is null ? App.ProductName : $"{(_document.IsDirty ? "*" : "")}{_world.Name} - {App.ProductName}";
}
