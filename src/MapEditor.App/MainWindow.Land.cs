using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MapEditor.App.Editing;
using MapEditor.App.Map;
using MapEditor.Core.IO;
using MapEditor.Core.Ops;
using Microsoft.Win32;

namespace MapEditor.App;

public partial class MainWindow
{
    private readonly LandToolController _landTools;
    private bool _newLandWorld;
    private ProjectDocument.LandSession? _landSession;
    private bool IsNewLandWorld => _newLandWorld && _projectSettings.LandDraft is not { IsEmpty: false }
        && _projectSettings.LandGuide is null;

    private void EnterLandMode(bool newWorld, LandDrawing? draft = null)
    {
        if (_world is not { } world || _projectSettings.Generator?.Terrain.Shape is not { Kind: LandShapeKind.Drawn } shape) return;
        _tools.CancelRoad();
        _vm.SelectedTool = EditorTool.Select;
        _newLandWorld = newWorld;
        _vm.IsLandMode = true;
        UpdateLandOutline();
        _vm.Status = "Draw the land, then click Build World.";
        _landTools.Begin(world.Size, draft ?? shape.Drawing, _projectSettings.LandGuide);
        LandPanelScroll.ScrollToTop();
        _projectSettings.LandDraft = _landTools.Snapshot();
        _landSession = _document.BeginLandSession();
        UpdateUndoText();
        UpdateToolState();
        Map.Focus();
    }

    private void ExitLandMode()
    {
        _landTools.End();
        _projectSettings.LandDraft = null;
        if (_landSession is { } session) _document.EndLandSession(session);
        _landSession = null;
        UpdateTitle();
        _vm.IsLandMode = false;
        _newLandWorld = false;
        UpdateLandOutline();
        UpdateUndoText();
        UpdateToolState();
        Map.Focus();
    }

    /// <summary>
    /// Shows the saved drawing on the map outside Land mode while the ground isn't built from it, for example after
    /// Build World is undone. Once the terrain is built, the ground shows the land.
    /// </summary>
    private void UpdateLandOutline()
    {
        if (!_vm.IsLandMode && _world is { } world && !_vm.Generate.TerrainDone
            && _projectSettings.Generator?.Terrain.Shape is { Kind: LandShapeKind.Drawn, Drawing: { } drawing }
            && (drawing.Boxes.Count > 0 || drawing.Strokes.Count > 0))
            Map.LandOutline = new(
                drawing.Boxes.Select(b => (new Rect(b.X0, world.Size - b.Z1, b.X1 - b.X0, b.Z1 - b.Z0), b.CutsWater)).ToArray(),
                drawing.Strokes.Select(stroke => new Map.LandTrace(
                    stroke.Points.Select(p => new Point(p.X, world.Size - p.Z)).ToList(), stroke.CutsWater,
                    Closed: stroke.Radius == 0)).ToArray());
        else
            Map.LandOutline = null;
    }

    private void EditLand_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsBusy) EnterLandMode(newWorld: false);
    }

    private async void BuildLand_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy) return;
        _landTools.CancelPictureTrace();
        if (_landTools.IsDragging || _landTools.Snapshot() is not { } draft) return;
        await GenerateTerrainAsync(draft);
    }

    private void CancelLand_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsBusy)
        {
            _generateCancel?.Cancel();
            return;
        }
        if (ConfirmDiscardLand()) CancelLand();
    }

    private void CancelLand()
    {
        bool closeWorld = _newLandWorld;
        ExitLandMode();
        if (closeWorld) ClearWorld();
        else _vm.Status = "Land edits discarded.";
    }

    private bool ConfirmDiscardLand()
    {
        var builtDrawing = _projectSettings.Generator?.Terrain.Shape.Drawing;
        if (_landTools.UndoName is null && _projectSettings.LandDraft?.SameLand(builtDrawing) != false) return true;
        return ThemedMessageBox.Show(this, new("Discard your land edits?",
                _newLandWorld ? "This closes Land mode and the new world." : "This closes Land mode.")
            {
                BoxTitle = "The changes to the land drawing will be lost.",
            }, "Land Mode", MessageBoxButton.OKCancel, MessageBoxImage.Question, ["Discard edits", "Keep editing"]) == MessageBoxResult.OK;
    }

    private void LandHistoryChanged(object? sender, EventArgs e)
    {
        _projectSettings.LandDraft = _landTools.Snapshot();
        if (_landSession is { } session) _document.MarkLandChanged(session);
        else MarkSettingsChanged();
        UpdateTitle();
        UpdateUndoText();
    }

    private void LandPictureChanged(LandGuide? guide)
    {
        _projectSettings.LandGuide = guide;
        MarkSettingsChanged();
    }

    private async void ImportLandPicture_Click(object sender, RoutedEventArgs e)
    {
        if (_landTools.IsImportingPicture) return;
        var dialog = new OpenFileDialog
        {
            Title = "Import Picture",
            Filter = "PNG and JPEG pictures|*.png;*.jpg;*.jpeg",
        };
        if (dialog.ShowDialog(this) != true) return;
        if (_landTools.HasPicture && !ConfirmPictureChange("Replace the guide picture?", "The new picture takes the place of the current one.", "Replace picture")) return;
        try
        {
            if (await _landTools.ImportPicture(dialog.FileName)) Map.Focus();
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException
            or IOException)
        {
            ThemedMessageBox.Show(this, new("Couldn't import the picture", "There was a problem with ", Path.GetFileName(dialog.FileName), ".")
            {
                Box = ex.Message,
            }, "Import Picture", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) when (LandToolController.IsDecodeError(ex))
        {
            ThemedMessageBox.Show(this, new("Couldn't read the picture", "Choose a valid PNG or JPEG."),
                "Import Picture", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void FitLandPicture_Click(object sender, RoutedEventArgs e) => _landTools.FitPicture();

    private async void TraceLandPicture_Click(object sender, RoutedEventArgs e)
    {
        Map.Focus();
        await _landTools.StartTrace();
    }

    private async void ApplyLandTrace_Click(object sender, RoutedEventArgs e)
    {
        await _landTools.ApplyPictureTrace();
        Map.Focus();
    }

    private void CancelLandTrace_Click(object sender, RoutedEventArgs e)
    {
        _landTools.CancelPictureTrace();
        Map.Focus();
    }

    private void RemoveLandPicture_Click(object sender, RoutedEventArgs e)
    {
        if (ConfirmPictureChange("Remove the guide picture?", "The land you drew stays.", "Remove picture")) _landTools.RemovePicture();
    }

    private bool ConfirmPictureChange(string question, string line, string action) =>
        ThemedMessageBox.Show(this, new(question, line), "Guide Picture", MessageBoxButton.OKCancel,
            MessageBoxImage.Question, [action, "Cancel"]) == MessageBoxResult.OK;

    private void RerollLandBox_Click(object sender, RoutedEventArgs e) => _landTools.Reroll();

    private void DeleteLandBox_Click(object sender, RoutedEventArgs e)
    {
        _landTools.Delete();
        Map.Focus();
    }

    private void LandSlider_DragStarted(object sender, DragStartedEventArgs e) => _landTools.BeginSlider();

    private void LandSlider_DragCompleted(object sender, DragCompletedEventArgs e) =>
        _landTools.EndSlider(ReferenceEquals(sender, LandFill) ? "change fill" : "change roughness", e.Canceled);

    private bool CanUndoLand(bool redo) =>
        !_vm.IsBusy && !_landTools.IsDraggingOrTracing && (redo ? _landTools.RedoName : _landTools.UndoName) is not null;

    private void UndoLand(bool redo)
    {
        if (CanUndoLand(redo)) _landTools.UndoOrRedo(redo);
        else if (redo && CanRedoBuildWorld) Redo_Executed(this, null!);
    }

    private bool HandleLandKey(KeyEventArgs e)
    {
        if (e.Key == Key.F1) return false;
        if (e.Handled) return true;
        if (e.Key == Key.Escape && Keyboard.FocusedElement is ComboBoxItem or MenuItem or ComboBox { IsDropDownOpen: true })
            return true;
        if (_landTools.IsTracing && e.Key == Key.Escape && ReferenceEquals(Keyboard.FocusedElement, Map))
        {
            _landTools.CancelPictureTrace();
            e.Handled = true;
            return true;
        }
        if (e.SystemKey is Key.LeftAlt or Key.RightAlt)
        {
            e.Handled = true;
            return true;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.Z or Key.Y ||
            Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)
        {
            UndoLand(redo: e.Key == Key.Y || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        }
        else if (!_vm.IsBusy && !_landTools.IsTracing && Keyboard.Modifiers == ModifierKeys.None && _landTools.UsesBrush
            && e.Key is Key.OemOpenBrackets or Key.OemCloseBrackets)
        {
            _landTools.BrushSize = (int)Math.Round(_landTools.BrushSize * (e.Key == Key.OemOpenBrackets ? 1 / 1.2 : 1.2));
            e.Handled = true;
        }
        else if (!_vm.IsBusy && Keyboard.Modifiers == ModifierKeys.None && ReferenceEquals(Keyboard.FocusedElement, Map))
        {
            if (e.Key == Key.Delete) _landTools.Delete();
            else if (e.Key == Key.Escape) _landTools.CancelGesture();
            else return true;
            e.Handled = true;
        }
        return true;
    }
}
