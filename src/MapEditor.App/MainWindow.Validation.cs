using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.App.Editing;
using MapEditor.Core.Edit;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Tours;
using MapEditor.Core.Validate;
using Microsoft.Win32;

namespace MapEditor.App;

public partial class MainWindow
{
    // ---- validation --------------------------------------------------------

    private async void Validate_Executed(object sender, ExecutedRoutedEventArgs e)
    {
        StepThroughList.SelectedValue = TourList.Issues;
        await ValidateAsync(showPanel: true);
    }

    /// <summary>
    /// Issues fixed with a Fix button while this world is open, for the teleport list (#59). A fix that is undone drops out
    /// there, because Validate offers it again.
    /// </summary>
    private readonly List<FixedIssue> _fixedIssues = [];

    /// <summary>An issue's Fix button (#40): applies the fix as one undo step, then validates again so the list is current.</summary>
    private async void IssueFix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: ValidationIssue { Fix: { } fix } issue } || _world is not { } world
            || RefuseWhileBusy()) return;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return;
        string? done = null;
        IssueFix? target = null;
        var reached = GridRect.Empty;
        if (!_edits.Run(world, fix.Label, session =>
            {
                target = IssueFixer.FindTarget(world, fix);
                if (target is null) return;
                done = IssueFixer.Apply(world, _vm.Prefabs, target, session);
                reached = session.Bounds;
            }))
            return;
        if (done is not null && target is not null)
        {
            // Fixed again after an undo: the newest record replaces the old one.
            _fixedIssues.RemoveAll(f => f.SameFixAs(target));
            _fixedIssues.Add(FixedIssue.Of(world, issue with { Fix = target }, done));
            _vm.HasFixedIssues = true;
        }
        Map.InvalidateRegion(reached);
        Map.InvalidateVisual();
        if (await ValidateAsync(showPanel: false) is null || !CanResumeWorldWork(world)) return;
        _vm.Status = done ?? "Nothing to fix there any more: it may have changed since Validate ran.";
    }

    /// <summary>
    /// Saves a Markdown teleport list of Validate's issues and the issues fixed since the world was opened (#59). It
    /// validates again first, so the list matches the world as it is.
    /// </summary>
    private async void ExportTeleportList_Click(object sender, RoutedEventArgs e)
    {
        if (ShowingGameTour || _world is not { } world || RefuseWhileBusy()) return;
        // While Check in game's rows show, save those rows: validating would replace them (#216).
        var (listWorld, spots, source) = _poiCheckList is { } check
            ? (check.View, check.Spots, "Check in game")
            : (world, (IReadOnlyList<TeleportSpot>?)null, "Validate");
        if (spots is null)
        {
            var issues = await ValidateAsync(showPanel: false);
            if (issues is null || !CanResumeWorldWork(world)) return;
            spots = TeleportList.Build(world, issues, _vm.Prefabs, _fixedIssues);
        }
        if (spots.Count == 0)
        {
            _vm.Status = "No issues, so there is no teleport list to save.";
            return;
        }
        var save = new SaveFileDialog
        {
            Title = "Save teleport list",
            Filter = "Markdown (*.md)|*.md|Text (*.txt)|*.txt",
            FileName = world.Name + "_teleports",
            DefaultExt = ".md",
        };
        if (save.ShowDialog(this) != true) return;
        try
        {
            File.WriteAllText(save.FileName, TeleportList.Markdown(listWorld, spots, source));
            int count = spots.Count(s => s.Command is not null);
            _vm.Status = $"Saved {count} teleport{(count == 1 ? "" : "s")} to {Path.GetFileName(save.FileName)}";
        }
        catch (Exception ex) when (IsWriteError(ex))
        {
            _vm.Report("Teleport list not saved", MessageKind.Error);
            ThemedMessageBox.Show(this, ex.Message, "Save Teleport List", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task<IReadOnlyList<ValidationIssue>?> ValidateAsync(bool showPanel)
    {
        if (_world is not { } world || !CanResumeWorldWork(world)) return null;
        await _gameDataLoad;
        if (!CanResumeWorldWork(world)) return null;
        _validationRun++;
        var library = _vm.Prefabs;
        bool incompatibleLevel = LevelFile.NeedsCompatibleTemplate(world.ExtraFiles.GetValueOrDefault(WorldFiles.Level), _install);
        bool template = _install is { MajorVersion: 2 } ||
            (!incompatibleLevel && world.ExtraFiles.ContainsKey(WorldFiles.Level)) ||
            LevelFile.FindTemplate(_install) is not null;
        _vm.IsBusy = true;
        _vm.Status = "Checking the world...";
        List<ValidationIssue> issues;
        IReadOnlyList<TeleportSpot> issueStops;
        try
        {
            // Edits can carry on while the checks run, so they get their own copy of the lists (the layers are only read).
            var view = new World
            {
                Name = world.Name, Size = world.Size, Height = world.Height, Biomes = world.Biomes, Roads = world.Roads,
                Water = world.Water, Radiation = world.Radiation,
            };
            view.Prefabs.AddRange(world.Prefabs.Select(p => p.Clone()));
            view.Spawns.AddRange(world.Spawns.Select(sp => sp.Clone()));
            foreach (var (k, v) in world.ExtraFiles) view.ExtraFiles[k] = v;
            if (incompatibleLevel) view.ExtraFiles.Remove(WorldFiles.Level);
            foreach (var (k, v) in world.PassthroughImages) view.PassthroughImages[k] = v;
            // Each copy, with the prefab or spawn it came from, so a fix (#40) acts on the world, not on the copy.
            var prefabOf = new Dictionary<PrefabInstance, PrefabInstance>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < view.Prefabs.Count; i++) prefabOf[view.Prefabs[i]] = world.Prefabs[i];
            var spawnOf = new Dictionary<SpawnPoint, SpawnPoint>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < view.Spawns.Count; i++) spawnOf[view.Spawns[i]] = world.Spawns[i];
            var biomes = _vm.Biomes;
            (issues, issueStops) = await Task.Run(() =>
            {
                var validated = ValidationIssue.InCheckOrder(WorldValidator.Validate(view, library, template, biomes)).Select(i => i.Fix is not { } fix ? i : i with
                {
                    Fix = fix with
                    {
                        Prefab = fix.Prefab is { } p ? prefabOf.GetValueOrDefault(p) : null,
                        Spawn = fix.Spawn is { } s ? spawnOf.GetValueOrDefault(s) : null,
                    },
                }).ToList();
                return (validated, TeleportList.Build(view, validated, library));
            });
        }
        finally
        {
            _vm.IsBusy = false;
            CloseIfWaiting();
        }
        if (!CanResumeWorldWork(world)) return null;
        var selectedIssue = IssuesList.SelectedItem as ValidationIssue;
        _poiCheckList = null;
        _vm.Issues.Clear();
        foreach (var issue in issues) _vm.Issues.Add(issue);
        RebuildIssueSteps(issueStops);
        if (selectedIssue is not null) SelectIssueRow(selectedIssue);
        int errors = issues.Count(i => i.Severity == IssueSeverity.Error);
        int warnings = issues.Count(i => i.Severity == IssueSeverity.Warning);
        static string Count(int n, string word) => n == 1 ? $"1 {word}" : $"{n} {word}s";
        _vm.IssuesText = issues.Count == 0 ? "No problems found." : $"{Count(errors, "error")}, {Count(warnings, "warning")}.";
        _vm.Status = "Validated: " + _vm.IssuesText;
        if (showPanel)
        {
            _vm.SidePanelTab = MainViewModel.IssuesTab;
            _vm.ShowSidePanel = true;
        }
        RecordTourAction(TourCondition.Validated);
        return issues;
    }

    private void Placed_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || PlacedRowFromMouse(e) is not { } row) return;
        _vm.SelectedPlaced = row;
        JumpToPlaced();
    }

    private void Placed_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is Button) return;
        JumpToPlaced();
        e.Handled = true;
    }

    /// <summary>A click on a row zooms the map to that prefab; it changes neither the tool nor the map selection.</summary>
    private void Placed_Click(object sender, MouseButtonEventArgs e)
    {
        if (PlacedRowFromMouse(e) is { } row && _world is { } world) ZoomToPlaced(world, row);
    }

    private PlacedPrefabRow? PlacedRowFromMouse(MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(PlacedList, source) is not ListBoxItem { DataContext: PlacedPrefabRow row } item) return null;

        // The locate button handles its own input, including hits on its template or icon.
        for (DependencyObject? element = source; element is not null && element != item;
             element = element is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is Button) return null;
        }
        return row;
    }

    private void Placed_Locate(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: PlacedPrefabRow row }) return;
        _vm.SelectedPlaced = row;
        JumpToPlaced();
    }

    /// <summary>Centres the map on the prefab picked in the Placed list and selects it, with the Select tool if need be.</summary>
    private void JumpToPlaced()
    {
        if (_vm.SelectedPlaced is not { } row || _world is not { } world || RefuseWhileBusy()) return;
        if (!world.Prefabs.Contains(row.Instance))
        {
            _vm.RefreshPlaced();
            return;
        }
        if (!_vm.IsPrefabTool && !_vm.IsSelectTool) _vm.SelectedTool = EditorTool.Select;
        ZoomToPlaced(world, row);
        _prefabTools.SelectPlaced(row.Instance);
    }

    /// <summary>
    /// Zooms in until the prefab is a good size on screen (never out) and centres the map on it. The view shows about
    /// eight times the prefab's size, at least 500 m, so the area around it shows too.
    /// </summary>
    private void ZoomToPlaced(World world, PlacedPrefabRow row)
    {
        var (sx, sz) = row.Info?.Footprint(row.Instance.Rotation) ?? (1, 1);
        double target = Math.Min(Map.ActualWidth, Map.ActualHeight) / Math.Clamp(Math.Max(sx, sz) * 8, 500, 2500);
        if (Map.Scale < target) Map.ZoomTo(target);
        Map.CenterOn(new Point(world.WorldToGrid(row.Instance.Position.X) + sx / 2.0, world.Size - world.WorldToGrid(row.Instance.Position.Z) - sz / 2.0));
    }

    private void Issue_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || IssueAtMouse(e) is not { } issue || !ReferenceEquals(issue, IssuesList.SelectedItem)) return;
        IssueRowClosed = false;
        JumpToIssue();
    }

    private void Issue_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is Button || IssuesList.SelectedItem is not ValidationIssue) return;
        if (e.Key == Key.Enter) JumpToIssue();
        else if (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None)
        {
            if (!e.IsRepeat) IssueRowClosed = !IssueRowClosed;
        }
        else return;
        e.Handled = true;
    }

    /// <summary>Centres the map on the selected issue and zooms in to about a street tile across.</summary>
    private void JumpToIssue()
    {
        if (IssuesList.SelectedItem is ValidationIssue { X: int x, Z: int z }) JumpToListCell(x, z);
    }

    private void JumpToListCell(int x, int z)
    {
        if (_world is not { } world) return;
        double target = Math.Min(Map.ActualWidth, Map.ActualHeight) / 300;
        if (Map.Scale < target) Map.ZoomTo(target);
        Map.CenterOn(new Point(x + 0.5, world.Size - z - 0.5));
    }
}
