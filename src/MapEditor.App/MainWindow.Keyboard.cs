using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MapEditor.App.Editing;
using MapEditor.Core.Shortcuts;

namespace MapEditor.App;

public partial class MainWindow
{
    private void Shortcuts_Click(object sender, RoutedEventArgs e) => ShowShortcuts();

    private ShortcutsWindow? _shortcuts;

    private void ShowShortcuts()
    {
        if (_shortcuts is { } open)
        {
            if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }
        _shortcuts = new ShortcutsWindow(_vm.IsModernTheme, _vm.Tools.Where(t => t.Shortcut.Length > 0)) { Owner = this };
        _shortcuts.Closed += (_, _) => _shortcuts = null;
        _shortcuts.Show();
    }

    /// <summary>
    /// Whether Enter belongs to the focused control: a button or a list row. A check box lets it build. An open menu or
    /// drop-down list has already taken it (<see cref="FocusPlace"/>).
    /// </summary>
    private static bool FocusKeepsEnter() => Keyboard.FocusedElement is (ButtonBase and not CheckBox) or ListBoxItem;

    /// <summary>Where the focus is, for the plain keys that the focused control can keep from the map (#958).</summary>
    private ShortcutFocus FocusPlace()
    {
        // A menu opened with the mouse has the focus itself until one of its items is picked.
        if (Keyboard.FocusedElement is MenuItem or System.Windows.Controls.ContextMenu or ComboBoxItem or ComboBox { IsDropDownOpen: true })
            return ShortcutFocus.OpenMenu;
        if (MessagesPanel.IsKeyboardFocusWithin) return ShortcutFocus.MessagesPanel;
        return IsFocusInSidePanelList() ? ShortcutFocus.SidePanelList : ShortcutFocus.Map;
    }

    /// <summary>
    /// Whether a list in the side panel, or anything in it, has the focus. The toolbar's tool groups and the tool panel's
    /// presets are lists too, but outside the side panel. Generate's stage buttons are a list that doesn't scroll.
    /// </summary>
    private bool IsFocusInSidePanelList()
    {
        if (KeepAreaList.IsKeyboardFocusWithin) return true;
        if (!SidePanel.IsKeyboardFocusWithin || GeneratePanel.IsKeyboardFocusWithin) return false;
        for (var element = Keyboard.FocusedElement as DependencyObject; element is not null && element != SidePanel;
             element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is ListBox) return true;
        }
        return false;
    }

    private static ShortcutKeyKind KindOf(Key key) => key switch
    {
        Key.F1 or Key.F12 => ShortcutKeyKind.Window,
        Key.Home or Key.PageUp or Key.PageDown or Key.Enter => ShortcutKeyKind.ListKey,
        _ => ShortcutKeyKind.Other,
    };

    private bool HandleViewKey(KeyEventArgs e)
    {
        if (e.Handled || e.Key is not (Key.Home or Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract) ||
            !_vm.HasWorld || Keyboard.FocusedElement is TextBoxBase or PasswordBox ||
            FocusPlace().Keeps(KindOf(e.Key))) return false;

        switch (e.Key)
        {
            case Key.Home: Map.FitToView(); break;
            case Key.OemPlus or Key.Add: Map.ZoomIn(); break;
            case Key.OemMinus or Key.Subtract: Map.ZoomOut(); break;
        }
        e.Handled = true;
        return true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        UpdateRoadEraser();
        // Windows ignores Alt+F4 while the map holds the mouse for a stroke or drag, so close here (the close finishes it).
        if (!e.Handled && e.Key == Key.System && e.SystemKey == Key.F4 && Keyboard.Modifiers == ModifierKeys.Alt &&
            ((IDocumentHost)this).GestureUnderWay)
        {
            e.Handled = true;
            Close();
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift && StopGameWait())
        {
            e.Handled = true;
            return;
        }
        if (!e.Handled && e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.Shift && _pictureBatch is { } pictures)
        {
            pictures.Cancel();
            _vm.Status = "Cancelling pictures...";
            e.Handled = true;
            return;
        }
        if (TourTip.IsKeyboardFocusWithin && e.Key is Key.Enter or Key.Space) return;
        if (GeneratePanel.IsKeyboardFocusWithin && Keyboard.FocusedElement is ButtonBase or ListBoxItem &&
            e.Key is Key.Enter or Key.Space or Key.Left or Key.Right or Key.Up or Key.Down) return;
        // Esc in the preset name editor closes it, also from its Save and Cancel buttons.
        if (e.Key == Key.Escape && (PresetNameEditor.IsKeyboardFocusWithin || TownPresetNameEditor.IsKeyboardFocusWithin)) return;
        if (HandleViewKey(e)) return;
        if (_vm.IsLandMode && HandleLandKey(e)) return;
        if (AltTurnsOffSnapping(e)) return;
        // Leave typing in text boxes alone.
        bool rangeSeedKey = _vm.IsMountainRangeTool && MountainRangeSeedBox.IsKeyboardFocused
            && (e.Key == Key.Enter || e.Key == Key.Escape && _mountainRangeTools.HasRange);
        // So do Town's seed box, for Enter and Esc, and the deck height box, for Esc (its Enter applies the height).
        bool townSeedKey = _vm.IsTownTool && TownSeedBox.IsKeyboardFocused
            && (e.Key == Key.Enter || e.Key == Key.Escape && _vm.CanCancelTown);
        bool deckKey = _vm.IsBridgeTool && BridgeDeckBox.IsKeyboardFocused && e.Key == Key.Escape;
        if (e.Handled || !rangeSeedKey && !townSeedKey && !deckKey && Keyboard.FocusedElement is (TextBoxBase or PasswordBox)) return;
        // The map's Ctrl+C and Ctrl+V don't act in the Messages panel: Ctrl+C in its list copies the lines (#393).
        if (Keyboard.Modifiers == ModifierKeys.Control && !MessagesPanel.IsKeyboardFocusWithin && _clipboard.HandleShortcut(e.Key))
        {
            e.Handled = true;
            return;
        }
        // A stroke can start with Shift held, for example to erase a road.
        // Shift also shows the road eraser (#774): the keys that size and turn it work meanwhile.
        if (Keyboard.Modifiers != ModifierKeys.None &&
            !(Keyboard.Modifiers == ModifierKeys.Shift && (e.Key == Key.Escape && _tools.IsStroking ||
                _vm.IsRoadTool && e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets or Key.Q or Key.E))) return;
        // An open menu, the Messages panel (#393) and the side panel's lists (#958) get their own keys, also while busy.
        if (FocusPlace().Keeps(KindOf(e.Key))) return;
        if (_vm.SelectedTool == EditorTool.RoadPlan && e.Key == Key.Escape && _roadPlanTools.IsDragging)
        {
            _roadPlanTools.Escape();
            e.Handled = true;
            return;
        }
        if (e.Key != Key.F1 && RefuseWhileBusy())
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            var box = townSeedKey ? TownSeedBox : deckKey ? BridgeDeckBox : null;
            // What was typed goes, so that it isn't taken up when the box loses the focus.
            box?.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget();
            Escape();
            // Del must not go on to a row of the Keep areas list that is no longer marked.
            if (box is not null || KeepAreaList.IsKeyboardFocusWithin) Map.Focus();
            e.Handled = true;
            return;
        }
        // With any tool: the list's own row, and not what is selected on the map.
        if (e.Key == Key.Delete && KeepAreaList.IsKeyboardFocusWithin)
        {
            if (!e.IsRepeat) DeleteFocusedKeepArea();
            e.Handled = true;
            return;
        }
        // While a paste is on the pointer, these keys must not reach the originals that are still selected.
        if (_clipboard.IsPasting && e.Key is Key.Delete or Key.PageUp or Key.PageDown)
        {
            if (e.Key == Key.Delete && _clipboard.Cancel()) _vm.Status = "Paste canceled.";
            e.Handled = true;
            return;
        }
        // Enter held down in a list or a question, which gives the focus back to the map, must not go on to build (#776).
        if ((_vm.IsTownTool || _vm.IsBridgeTool) && e.Key == Key.Enter && e.IsRepeat && !FocusKeepsEnter())
        {
            e.Handled = true;
            return;
        }
        if (_vm.IsTownTool && e.Key == Key.Enter)
        {
            if (FocusKeepsEnter()) return;
            if (townSeedKey)
            {
                TownSeedBox.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                if (Validation.GetHasError(TownSeedBox))
                {
                    _vm.Status = "Enter a whole number from -2147483648 to 2147483647 for Seed.";
                    e.Handled = true;
                    return;
                }
            }
            if (_townTools.Accept())
            {
                if (townSeedKey) Map.Focus();
                e.Handled = true;
                return;
            }
        }
        if (_vm.IsMountainRangeTool && e.Key == Key.Enter)
        {
            if (FocusKeepsEnter()) return;
            if (BuildMountainRange()) { e.Handled = true; return; }
        }
        if (_vm.IsBridgeTool)
        {
            if (e.Key == Key.Enter && !FocusKeepsEnter() && _bridgeTools.Build()) { e.Handled = true; return; }
            if (e.Key == Key.Delete && _bridgeTools.DeleteSelected()) { e.Handled = true; return; }
        }
        if (_vm.IsMultiSelectTool && e.Key is Key.Delete or Key.PageUp or Key.PageDown)
        {
            if (e.Key == Key.Delete) _multiSelect.Delete();
            else _multiSelect.NudgeHeight(e.Key == Key.PageUp ? 1 : -1);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && _vm.IsKeepAreaTool)
        {
            if (!e.IsRepeat) _keepAreaTools.DeleteSelected();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && _vm.IsCameraPathTool)
        {
            _cameraPathTools.DeleteSelected();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && _vm.SelectedTool == EditorTool.RoadPlan)
        {
            if (!e.IsRepeat) RemoveSelectedPlannedRoad();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && (_vm.IsPrefabTool || _vm.IsSpawnTool || _vm.IsSelectTool)) { _prefabTools.DeleteSelected(); e.Handled = true; return; }
        if (e.Key is Key.PageUp or Key.PageDown && (_vm.IsPrefabTool || _vm.IsSelectTool))
        {
            _prefabTools.NudgeHeight(e.Key == Key.PageUp ? 1 : -1);
            e.Handled = true;
            return;
        }

        if (_tools.IsDrawingRoad)
        {
            switch (e.Key)
            {
                case Key.Enter: _tools.FinishRoad(); e.Handled = true; return;
                case Key.Back: _tools.UndoRoadPoint(); e.Handled = true; return;
            }
        }

        if (_vm.IsRulerTool &&
            (e.Key == Key.Enter && _ruler.Finish() || e.Key == Key.Back && _ruler.RemoveLastPoint()))
        {
            e.Handled = true;
            return;
        }

        var tool = _vm.Tools.FirstOrDefault(t => t.Shortcut == e.Key.ToString());
        if (tool is not null)
        {
            _vm.SelectedTool = tool.Tool;
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.OemOpenBrackets: Resize(1 / 1.2); break;
            case Key.OemCloseBrackets: Resize(1.2); break;
            case Key.Q: Rotate(-15); break;
            case Key.E: Rotate(15); break;
            case Key.F12: SaveSnapshot(); break;
            case Key.F1: ShowShortcuts(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Esc, as in CAD programs (#35), one step at a time. In any other tool a first Esc stops what that tool is doing (a
    /// road, a bridge or a town being drawn, a pick in the browser, its selection) and stays in the tool; an Esc with
    /// nothing to stop goes back to Select and clears the selection. Esc finishes a prefab or spawn drag like a mouse
    /// release. In Select, the next Esc clears the browser's replacement pick or the selection.
    /// </summary>
    private void Escape()
    {
        _tools.EndStroke();
        if (_poiGroupTools.Cancel()) { _vm.Status = "Group placement canceled."; return; }
        if (_clipboard.Cancel()) { _vm.Status = "Paste canceled."; return; }
        if (_vm.IsMountainRangeTool && CancelMountainRange())
        {
            Map.Focus();
            return;
        }
        if (_vm.SelectedTool == EditorTool.RoadPlan && _roadPlanTools.Escape()) return;
        if (_vm.IsSelectTool)
        {
            _prefabTools.Cancel();
            return;
        }
        // Only the active tool's own work counts, so something left selected in another tool doesn't take an extra Esc.
        bool stopped = _vm.IsRoadTool && _tools.CancelRoad()
                       || _vm.IsBridgeTool && _bridgeTools.Cancel()
                       || _vm.IsRulerTool && _ruler.Cancel()
                       || _vm.IsCameraPathTool && _cameraPathTools.Cancel()
                       || _vm.IsTownTool && _townTools.Cancel()
                       || _vm.IsMultiSelectTool && _multiSelect.Cancel()
                       || _vm.IsKeepAreaTool && _keepAreaTools.Cancel()
                       || (_vm.IsPrefabTool || _vm.IsSpawnTool) && _prefabTools.Cancel();
        if (stopped) return;
        _vm.SelectedPrefabInfo = null;
        _vm.SelectedTool = EditorTool.Select;
        while (_prefabTools.Cancel()) { }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        base.OnPreviewKeyUp(e);
        UpdateRoadEraser();
        if (_vm.IsLandMode && e.SystemKey is Key.LeftAlt or Key.RightAlt)
        {
            e.Handled = true;
            return;
        }
        AltTurnsOffSnapping(e);
    }

    /// <summary>
    /// With the road, prefab, trader and town tools, Alt is held to place without snapping, so it redraws the preview and
    /// doesn't open the menu.
    /// </summary>
    private bool AltTurnsOffSnapping(KeyEventArgs e)
    {
        bool draggingPrefab = _prefabTools.IsDragging;
        bool draggingGroup = _multiSelect.IsDragging;
        if (!(_vm.IsRoadTool || _vm.IsPrefabTool || _vm.IsTownTool || draggingPrefab || draggingGroup || _clipboard.IsPasting)
            || e.Key != Key.System || e.SystemKey is not (Key.LeftAlt or Key.RightAlt)) return false;
        if (_vm.IsPrefabTool || draggingPrefab) _prefabTools.SnappingChanged();
        if (draggingGroup) _multiSelect.SnappingChanged();
        _clipboard.UpdatePreview();
        Map.InvalidateVisual();
        e.Handled = true;
        return true;
    }

    private void Rotate(double degrees)
    {
        // Prefabs turn a quarter at a time; positive quarter turns are counter-clockwise, so Q (-) gives +1.
        if (_clipboard.Rotate(degrees < 0 ? 1 : -1)) return;
        if (_poiGroupTools.Rotate(degrees < 0 ? 1 : -1)) return;
        if (_vm.IsPrefabTool) _prefabTools.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.IsSpawnTool) _prefabTools.RotateSpawn(degrees < 0 ? -45 : 45);
        else if (_vm.IsSelectTool && _prefabTools.HasSpawnSelected) _prefabTools.RotateSpawn(degrees < 0 ? -45 : 45);
        else if (_vm.IsSelectTool) _prefabTools.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.IsMultiSelectTool) _multiSelect.Rotate(degrees < 0 ? 1 : -1);
        else if (_vm.SelectedTool == EditorTool.Stamp) _vm.StampRotation = (_vm.StampRotation + degrees + 360) % 360;
        else if (_vm.HasRadius && _vm.IsSquareBrush) _vm.BrushRotation = (_vm.BrushRotation + degrees + 360) % 360;
    }

    private void Resize(double factor)
    {
        if (_vm.SelectedTool == EditorTool.Stamp) _vm.StampSize = Math.Clamp(_vm.StampSize * factor, 32, 4000);
        else if (_vm.IsRoadTool) _vm.RoadEraserSize = Math.Clamp(_vm.RoadEraserSize * factor, MainViewModel.RoadEraserMin, MainViewModel.RoadEraserMax);
        else _vm.BrushRadius = Math.Clamp(_vm.BrushRadius * factor, 2, 800);
    }
}
