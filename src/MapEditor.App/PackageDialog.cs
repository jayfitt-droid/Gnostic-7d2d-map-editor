using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using Microsoft.Win32;

namespace MapEditor.App;

/// <summary>Picks maps from GeneratedWorlds and packages them with their prefabs from LocalPrefabs.</summary>
public sealed partial class PackageDialog : Window
{
    private readonly PackageSettings _settings = PackageSettings.Load();
    private readonly List<(CheckBox Box, PackageMapRow Row)> _worlds = [];
    private readonly BundlePlanCache _plans;
    private readonly CancellationTokenSource _thumbnails = new();
    private CancellationTokenSource? _cancel;
    private bool _syncingSelection;
    private bool _syncingName;
    private bool _customName;
    private int _selectedCount;
    private BundlePlan _plan = new([], [], 0, []);

    /// <summary>Raised with the zip name after each successful package.</summary>
    public event EventHandler<string>? Packaged;

    public bool IsModernTheme { get; }

    public PackageDialog(GameInstall install, PrefabLibrary library, bool isModernTheme)
    {
        IsModernTheme = isModernTheme;
        DialogAppearance.SetIsModernTheme(this, IsModernTheme);
        _plans = new BundlePlanCache(worlds =>
            MapBundle.Plan(worlds, library, install.PrefabsDir, install.UserData.LocalPrefabsDir, install.ModFolders()));

        InitializeComponent();
        AuthorBox.Text = _settings.Author;
        WebsiteBox.Text = _settings.Website;

        foreach (var world in MapBundle.ListWorlds(install.UserData.GeneratedWorldsDir))
        {
            var row = new PackageMapRow(world, FormatSize(world.Bytes));
            var box = new CheckBox { DataContext = row, Style = (Style)FindResource("MapRow"), ToolTip = world.Name };
            AutomationProperties.SetName(box, world.Name);
            box.Checked += MapRow_Changed;
            box.Unchecked += MapRow_Changed;
            _worlds.Add((box, row));
            WorldRows.Children.Add(box);
        }
        if (_worlds.Count == 0)
        {
            MapTable.Visibility = Visibility.Collapsed;
            EmptyMapsText.Text = "No maps found in " + install.UserData.GeneratedWorldsDir;
            EmptyMapsText.Visibility = Visibility.Visible;
        }

        DisplayNameBox.TextChanged += DisplayName_Changed;
        NameBox.TextChanged += Name_Changed;
        VersionBox.TextChanged += Version_Changed;
        ContentRendered += Dialog_ContentRendered;
        Refresh();
    }

    private async void Dialog_ContentRendered(object? sender, EventArgs e)
    {
        ContentRendered -= Dialog_ContentRendered;
        DisplayNameBox.Focus();

        var rows = _worlds.Select(item => item.Row).ToArray();
        var dispatcher = Dispatcher;
        var token = _thumbnails.Token;
        try
        {
            await Task.Run(async () =>
            {
                foreach (var row in rows)
                {
                    token.ThrowIfCancellationRequested();
                    var thumbnail = LoadThumbnail(row.World.Path);
                    if (thumbnail is null) continue;
                    await dispatcher.InvokeAsync(() => row.Thumbnail = thumbnail, DispatcherPriority.Background, token);
                }
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested || dispatcher.HasShutdownStarted)
        {
            // The dialog or its UI thread closed before the remaining thumbnails could be applied.
        }
    }

    private static BitmapImage? LoadThumbnail(string worldPath)
    {
        string? folder = NormalizeFolder(worldPath);
        if (folder is null) return null;

        string recent = Path.Combine(DocumentController.RecentThumbnailsFolder, RecentThumbnail.FileName(folder));
        return DecodeThumbnail(recent) ?? DecodeThumbnail(Path.Combine(folder, WorldFiles.Biomes));
    }

    private static BitmapImage? DecodeThumbnail(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var image = new BitmapImage();
            image.BeginInit();
            image.StreamSource = stream;
            image.DecodePixelWidth = 96;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or FormatException or COMException)
        {
            return null;
        }
    }

    private static string? NormalizeFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try { return WorldFiles.NormalizeFolder(folder); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.0} GB" : $"{bytes / (double)(1L << 20):0} MB";

    private void DisplayName_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_customName)
        {
            _syncingName = true;
            NameBox.Text = MapBundle.DefaultName(DisplayNameBox.Text);
            _syncingName = false;
        }
        RefreshDetails();
    }

    private void Name_Changed(object sender, TextChangedEventArgs e)
    {
        if (_syncingName) return;
        // An empty Name follows Display name again.
        _customName = NameBox.Text.Length > 0;
        RefreshDetails();
    }

    private void Version_Changed(object sender, TextChangedEventArgs e) => RefreshDetails();

    private void MapRow_Changed(object sender, RoutedEventArgs e)
    {
        if (!_syncingSelection) Refresh();
    }

    private void SelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingSelection || _worlds.Count == 0) return;
        bool select = _selectedCount < _worlds.Count;
        _syncingSelection = true;
        foreach (var (box, _) in _worlds) box.IsChecked = select;
        _syncingSelection = false;
        Refresh();
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Config folder to include" };
        if (dialog.ShowDialog(this) == true) ConfigBox.Text = dialog.FolderName;
    }

    private void InnerScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var scroll = (ScrollViewer)sender;
        if (e.Delta > 0 ? scroll.VerticalOffset > 0 : scroll.VerticalOffset < scroll.ScrollableHeight) return;
        DialogScroll.ScrollToVerticalOffset(DialogScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private List<string> SelectedWorlds() =>
        [.. _worlds.Where(w => w.Box.IsChecked == true).Select(w => w.Row.World.Path)];

    // The game wants a DisplayName; with none typed, the Name stands in.
    private BundleInfo Info() => new(NameBox.Text, DisplayNameBox.Text.Trim() is { Length: > 0 } displayName ? displayName : NameBox.Text,
        DescriptionBox.Text.Trim(), AuthorBox.Text.Trim(), VersionBox.Text.Trim(), WebsiteBox.Text.Trim(), AntiCheatBox.IsChecked == true);

    private void Refresh()
    {
        var worlds = SelectedWorlds();
        _selectedCount = worlds.Count;
        _plan = _plans.GetPlan(worlds);
        _syncingSelection = true;
        SelectAllBox.IsChecked = _selectedCount == 0 ? false : _selectedCount == _worlds.Count ? true : null;
        _syncingSelection = false;
        SelectionCountText.Text = BundlePickerText.SelectionCount(_selectedCount, _worlds.Count);
        PrefabSummaryText.Text = BundlePickerText.PrefabSummary(_selectedCount, _plan);
        RefreshDetails();
    }

    private void RefreshDetails()
    {
        string? error = MapBundle.NameError(NameBox.Text);
        NameNote.Text = error ?? MapBundle.NameWarning(NameBox.Text) ?? "";
        NameNotePanel.Visibility = NameNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = _selectedCount > 0 && error is null && VersionBox.Text.Trim().Length > 0 && _cancel is null;
    }

    private async void Save_Click(object sender, RoutedEventArgs e) => await SaveAsync();

    private void CancelWrite_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;

        e.Handled = true;
        if (_cancel is null) Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_cancel is not null) e.Cancel = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        _thumbnails.Cancel();
        _thumbnails.Dispose();
        ContentRendered -= Dialog_ContentRendered;
        DisplayNameBox.TextChanged -= DisplayName_Changed;
        NameBox.TextChanged -= Name_Changed;
        VersionBox.TextChanged -= Version_Changed;
        foreach (var (box, _) in _worlds)
        {
            box.Checked -= MapRow_Changed;
            box.Unchecked -= MapRow_Changed;
        }
        base.OnClosed(e);
    }

    private async Task SaveAsync()
    {
        // Prefabs may have moved since the maps were picked: plan once more before writing.
        _plans.Invalidate();
        Refresh();
        var worlds = SelectedWorlds();
        var info = Info();
        if (_plan.Missing.Count > 0 && ThemedMessageBox.Show(this,
                $"{_plan.Missing.Count} prefab{(_plan.Missing.Count == 1 ? " is" : "s are")} used by the maps but found nowhere:\n\n"
                + string.Join(", ", _plan.Missing) + "\n\nPackage the maps anyway?",
                "Package maps", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        if (MapBundle.LeftOutWarning(_plan.LeftOut) is { } warning && ThemedMessageBox.Show(this, warning,
                "Package maps", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;

        string? config = ConfigBox.Text.Trim() is { Length: > 0 } c ? c : null;
        string? configFolder = NormalizeFolder(config);
        if (config is not null && !Directory.Exists(configFolder))
        {
            ThemedMessageBox.Show(this, "The Config folder doesn't exist.", "Package maps", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        var picker = new SaveFileDialog
        {
            Filter = "Zip file (*.zip)|*.zip",
            FileName = info.Name + ".zip",
            InitialDirectory = _settings.LastFolder is { } d && Directory.Exists(d) ? d : "",
        };
        if (picker.ShowDialog(this) != true) return;
        string zip = picker.FileName;

        _settings.Author = info.Author;
        _settings.Website = info.Website;
        _settings.LastFolder = Path.GetDirectoryName(zip);
        _settings.Save();

        using var write = new CancellationTokenSource();
        _cancel = write;
        SetBusy(true);
        var plan = _plan;
        try
        {
            await Task.Run(() => MapBundle.Write(zip, info, worlds, plan, configFolder, p => Dispatcher.BeginInvoke(() =>
            {
                if (_cancel != write) return;
                WriteProgress.Maximum = Math.Max(1, p.BytesTotal);
                WriteProgress.Value = p.BytesDone;
                WriteStatus.Text = p.File;
            }), write.Token));
            WriteProgress.Value = WriteProgress.Maximum;
            WriteStatus.Text = $"Wrote {zip} ({FormatSize(new FileInfo(zip).Length)}). Unzip it into a Mods folder.";
            Packaged?.Invoke(this, Path.GetFileName(zip));
        }
        catch (OperationCanceledException)
        {
            WriteProgress.Visibility = Visibility.Collapsed;
            WriteStatus.Text = "Cancelled. Nothing was written.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            WriteProgress.Visibility = Visibility.Collapsed;
            WriteStatus.Text = "Failed: " + e.Message;
        }
        finally
        {
            _cancel = null;
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        Fields.IsEnabled = MapTable.IsEnabled = AntiCheatBox.IsEnabled = !busy;
        CloseButton.IsEnabled = Banner.CanClose = !busy;
        CancelWriteButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            WriteProgress.Visibility = WriteStatus.Visibility = Visibility.Visible;
            WriteProgress.Value = 0;
            WriteStatus.Text = "Writing...";
            CancelWriteButton.Focus();
        }
        RefreshDetails();
    }
}

internal sealed class PackageMapRow(WorldFolder world, string size) : ObservableObject
{
    public WorldFolder World { get; } = world;
    public string Size { get; } = size;
    public string Date => World.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public string Time => World.Modified.ToString("HH:mm", CultureInfo.InvariantCulture);

    private BitmapImage? _thumbnail;

    public BitmapImage? Thumbnail
    {
        get => _thumbnail;
        set => SetProperty(ref _thumbnail, value);
    }
}
