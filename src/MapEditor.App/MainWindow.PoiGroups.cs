using System.Windows;
using System.Windows.Controls;
using MapEditor.App.Map;
using MapEditor.Core.GameData;
using MapEditor.Core.Messages;
using MapEditor.Core.Ops;
using Microsoft.Win32;

namespace MapEditor.App;

public partial class MainWindow
{
    private readonly List<PoiGroupFile> _manualGroups = [];
    private bool _loadingGroupFile;
    private long _groupLibraryRevision;
    private Task _groupRowsLoad = Task.CompletedTask;

    private async Task InstallGroupRows(GameInstall? install, PrefabLibrary library)
    {
        long revision = ++_groupLibraryRevision;
        var enabled = EnabledPrefabSources;
        bool modsOff = !enabled.HasFlag(PrefabSources.Mods);
        _vm.SetGroupRows([], modsOff);
        var manual = _manualGroups.ToArray();
        var (rows, skipped) = await Task.Run(() =>
        {
            var scan = install is null ? (Files: (IReadOnlyList<PoiGroupFile>)[], Skipped: 0) : PoiGroupFile.Scan(install, enabled);
            var rows = new List<PoiGroupRow>();
            int skipped = scan.Skipped;
            foreach (var (file, fromFile) in scan.Files.Select(f => (f, false)).Concat(manual
                .Where(m => !scan.Files.Any(f => StringComparer.OrdinalIgnoreCase.Equals(f.Path, m.Path))).Select(f => (f, true))))
            {
                try { rows.Add(new(new PoiGroup(file, library), fromFile)); }
                catch (OverflowException) { skipped++; }
            }
            return (rows, skipped);
        });
        if (revision != _groupLibraryRevision) return;
        _vm.SetGroupRows(rows, modsOff);
        _vm.Generate.SetInstalledGroups([.. rows.Where(r => !r.FromFile)]);
        _genTools.Refresh();
        if (skipped > 0)
            _vm.Report($"{skipped:N0} group {(skipped == 1 ? "file was" : "files were")} left out because they couldn't be read.", MessageKind.Warning);
    }

    private async void LoadGroup_Click(object sender, RoutedEventArgs e)
    {
        if (RefuseWhileBusy() || _loadingGroupFile) return;
        var dialog = new OpenFileDialog { Title = "Load group from file", Filter = "Group files (*.xml)|*.xml|All files (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;

        _loadingGroupFile = true;
        try
        {
            string path = PoiGroupFile.NormalizePath(dialog.FileName);
            var world = _world;
            await _groupRowsLoad;
            _vm.PrefabSearch = "";
            var existing = _vm.GroupResults.FirstOrDefault(r => StringComparer.OrdinalIgnoreCase.Equals(r.Group.File.Path, path));
            if (existing is not null)
            {
                if (world == _world && !_vm.IsLandMode) SelectGroup(existing);
                return;
            }
            var file = _manualGroups.FirstOrDefault(f => StringComparer.OrdinalIgnoreCase.Equals(f.Path, path)) ??
                await Task.Run(() => PoiGroupFile.Read(path));
            PrefabLibrary library;
            PoiGroupRow row;
            do
            {
                await _groupRowsLoad;
                library = _vm.GeneratorPrefabs;
                row = await Task.Run(() => new PoiGroupRow(new PoiGroup(file, library), true));
            }
            while (library != _vm.GeneratorPrefabs);
            if (!_manualGroups.Contains(file)) _manualGroups.Add(file);
            _vm.AddGroupRow(row);
            if (world == _world && !_vm.IsLandMode) SelectGroup(row);
        }
        catch (Exception ex) when (PoiGroupFile.IsReadError(ex) || ex is OverflowException)
        {
            ThemedMessageBox.Show(this, ex.Message, "Couldn't load the group", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { _loadingGroupFile = false; }
    }

    private void SelectGroup(PoiGroupRow row)
    {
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
