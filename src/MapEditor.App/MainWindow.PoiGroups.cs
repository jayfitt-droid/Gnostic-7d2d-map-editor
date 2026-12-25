using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using MapEditor.App.Map;
using MapEditor.Core.GameData;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;

namespace MapEditor.App;

public partial class MainWindow
{
    private bool _groupFileBusy;
    private long _groupLibraryRevision;
    private Task _groupRowsLoad = Task.CompletedTask;

    private async Task InstallGroupRows(GameInstall? install, PrefabLibrary library, bool keepCurrentRows = false)
    {
        long revision = ++_groupLibraryRevision;
        var enabled = EnabledPrefabSources;
        bool modsOff = !enabled.HasFlag(PrefabSources.Mods);
        if (!keepCurrentRows) _vm.SetGroupRows([], modsOff);
        var (rows, skipped) = await Task.Run(() =>
        {
            var scan = SavedPoiGroups.Default.ScanInstalled(install, enabled);
            var rows = new List<PoiGroupRow>();
            int skipped = scan.Skipped;
            foreach (var file in scan.Files)
            {
                try { rows.Add(new(new PoiGroup(file, library))); }
                catch (OverflowException) { skipped++; }
            }
            return (rows, skipped);
        });
        if (revision != _groupLibraryRevision) return;
        _vm.SetGroupRows(rows, modsOff);
        _vm.Generate.SetInstalledGroups(rows);
        _genTools.Refresh();
        if (skipped > 0)
            _vm.Report($"{skipped:N0} group {(skipped == 1 ? "file was" : "files were")} left out because they couldn't be read.", MessageKind.Warning);
    }

    private async Task WaitForGroupRows()
    {
        Task pending;
        do
        {
            pending = _groupRowsLoad;
            await pending;
        }
        while (pending != _groupRowsLoad);
    }

    private Task ReloadGroupRows()
    {
        _groupRowsLoad = InstallGroupRows(_vm.GameFolderLoadSucceeded ? _install : null, _vm.GeneratorPrefabs, keepCurrentRows: true);
        return WaitForGroupRows();
    }

    private async Task RunGroupFileAction(string title, Func<Task> action)
    {
        if (RefuseWhileBusy() || _groupFileBusy) return;
        _groupFileBusy = true;
        // No stage may start until the rows are read again.
        _vm.IsBusy = true;
        try { await action(); }
        catch (Exception ex) when (IsGroupFileError(ex))
        {
            if (!IsLoaded) return;
            ThemedMessageBox.Show(this, new(title, "There was a problem with the group file.") { Box = ex.Message }, title,
                MessageBoxButton.OK, MessageBoxImage.Error);
            // The file may be gone or changed outside the editor.
            await ReloadGroupRows();
        }
        finally
        {
            _groupFileBusy = false;
            _vm.IsBusy = false;
        }
    }

    internal static bool IsGroupFileError(Exception ex) =>
        PoiGroupFile.IsReadError(ex) || ex is OverflowException or Win32Exception;

    private async void LoadGroup_Click(object sender, RoutedEventArgs e) =>
        await RunGroupFileAction("Couldn't load the group", async () =>
        {
            var world = _world;
            var dialog = new OpenFileDialog { Title = "Load Group from File", Filter = "Group files (*.xml)|*.xml|All files (*.*)|*.*" };
            if (dialog.ShowDialog(this) != true) return;

            await WaitForGroupRows();
            if (!CanResumeWorldWork(world, ownsBusyState: true)) return;
            var modPaths = _vm.GroupRows.Where(r => !r.IsSaved).Select(r => r.Group.File.Path).ToArray();
            string source = dialog.FileName;
            string path = await Task.Run(() => SavedPoiGroups.Default.Import(source, modPaths));
            if (!IsLoaded) return;
            // A saved file can have new contents since the rows were read.
            if (modPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) await WaitForGroupRows();
            else await ReloadGroupRows();
            if (!CanResumeWorldWork(world, ownsBusyState: true) || _vm.IsLandMode) return;
            var row = _vm.GroupRows.FirstOrDefault(r => StringComparer.OrdinalIgnoreCase.Equals(r.Group.File.Path, path));
            if (row is not null) SelectGroup(row);
        });

    private async void SaveGroup_Click(object sender, RoutedEventArgs e) =>
        await RunGroupFileAction("Couldn't save the group", async () =>
        {
            if (_world is not { } world || _multiSelect.IsDragging) return;
            var selected = _prefabTools.SelectedPrefab;
            bool multi = _vm.IsMultiSelectTool;
            var prefabs = multi ? _multiSelect.SelectedPrefabs : selected?.Group is not null ? [selected] : [];
            var capture = PoiGroupCapture.Capture(world, _vm.Prefabs, prefabs,
                multi ? _multiSelect.SelectedSpawns : [], new BridgeOwners(_projectSettings.Bridges, _projectSettings.Generator?.PlacedRoads).IsBridgePiece);
            if (capture.Refusal is { } refusal)
            {
                _vm.Report(refusal + OmittedPieces(capture), MessageKind.Warning);
                return;
            }

            var dialog = new GroupNameDialog("Save as Group", "Save", multi ? "" : selected?.Group?.Name ?? "",
                name => Task.Run(() => SavedPoiGroups.Default.Save(name, capture.Pieces, capture.Ground)), _vm.IsModernTheme) { Owner = this };
            if (dialog.ShowDialog() != true || !IsLoaded) return;
            await ReloadGroupRows();
            if (IsLoaded && world == _world) _vm.Status = $"Saved the group {dialog.GroupName}." + OmittedPieces(capture);
        });

    private static string OmittedPieces(PoiGroupCapture capture)
    {
        var omitted = new List<string>();
        if (capture.Bridges > 0) omitted.Add($"{capture.Bridges} bridge {(capture.Bridges == 1 ? "piece" : "pieces")}");
        if (capture.Unknown > 0) omitted.Add($"{capture.Unknown} unknown {(capture.Unknown == 1 ? "prefab" : "prefabs")}");
        if (capture.Riders > 0) omitted.Add($"{capture.Riders} {(capture.Riders == 1 ? "prefab" : "prefabs")} on pieces left out");
        if (capture.Spawns > 0) omitted.Add($"{capture.Spawns} spawn {(capture.Spawns == 1 ? "point" : "points")}");
        return omitted.Count == 0 ? "" : " Left out " + string.Join(", ", omitted) + ".";
    }

    /// <summary>Keeps a right-click from selecting the group: that would change the tool and clear the map selection.</summary>
    private void GroupRow_RightDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: PoiGroupRow { IsSaved: true } }) e.Handled = true;
    }

    private void GroupRow_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (OpenGroupMenu(sender, PlacementMode.MousePoint)) e.Handled = true;
    }

    private void GroupRow_KeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if ((key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift || key == Key.Apps) &&
            OpenGroupMenu(sender, PlacementMode.Bottom)) e.Handled = true;
    }

    private bool OpenGroupMenu(object sender, PlacementMode placement)
    {
        if (sender is not ListBoxItem { DataContext: PoiGroupRow { IsSaved: true } row } item) return false;
        var menu = new ContextMenu { PlacementTarget = item, Placement = placement };
        AutomationProperties.SetName(menu, "Saved group actions");
        Add("Rename...", () => RenameGroup(row));
        Add("Delete...", () => DeleteGroup(row));
        Add("Show in folder", () => ShowGroupInFolder(row));
        menu.IsOpen = true;
        return true;

        void Add(string label, Func<Task> action)
        {
            var entry = new MenuItem { Header = label };
            AutomationProperties.SetName(entry, label);
            entry.Click += async (_, _) => await action();
            menu.Items.Add(entry);
        }
    }

    private Task RenameGroup(PoiGroupRow row) => RunGroupFileAction("Couldn't rename the group", async () =>
    {
        string path = row.Group.File.Path;
        var dialog = new GroupNameDialog("Rename Group", "Rename", row.Name,
            name => Task.Run(() => SavedPoiGroups.Default.Rename(path, name)), _vm.IsModernTheme) { Owner = this };
        if (dialog.ShowDialog() == true && IsLoaded) await ReloadGroupRows();
    });

    private Task DeleteGroup(PoiGroupRow row) => RunGroupFileAction("Couldn't delete the group", async () =>
    {
        var answer = ThemedMessageBox.Show(this, new("Delete this saved group?", "", row.Name, " leaves the list of saved groups.")
            {
                BoxTitle = "Its file moves to the Recycle Bin.",
                Box = "Copies on the map stay.",
            },
            "Delete Saved Group", MessageBoxButton.OKCancel, MessageBoxImage.Warning, ["Delete", "Cancel"],
            defaultResult: MessageBoxResult.Cancel, dismissResult: MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK) return;
        string path = row.Group.File.Path;
        try
        {
            await Task.Run(() => FileSystem.DeleteFile(SavedPoiGroups.Default.ExistingFile(path),
                UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin));
        }
        catch (OperationCanceledException) { return; }
        if (IsLoaded) await ReloadGroupRows();
    });

    private Task ShowGroupInFolder(PoiGroupRow row) => RunGroupFileAction("Couldn't show the group in its folder", async () =>
    {
        string path = row.Group.File.Path;
        await Task.Run(() =>
        {
            string file = SavedPoiGroups.Default.ExistingFile(path);
            using var explorer = Process.Start("explorer.exe", $"/select,\"{file}\"");
        });
    });

    private void SelectGroup(PoiGroupRow row)
    {
        _vm.PrefabSearch = "";
        _vm.PrefabCategory = "Groups";
        _vm.SelectedGroup = row;
        GroupList.ScrollIntoView(row);
    }

    private async void GroupThumbnail_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PoiGroupRow row }) await row.LoadThumbnail();
    }

    private async void GroupThumbnail_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement { IsLoaded: true } && e.NewValue is PoiGroupRow row) await row.LoadThumbnail();
    }
}
