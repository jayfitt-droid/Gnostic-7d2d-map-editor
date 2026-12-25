using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;

namespace MapEditor.App;

/// <summary>Zips worlds from GeneratedWorlds, and optionally their saves, into the world backup folder.</summary>
public sealed partial class BackupDialog : Window
{
    private readonly MainWindow _main;
    private readonly GameUserData _userData;
    private readonly List<(CheckBox Box, BackupWorld World)> _worlds = [];
    private readonly CancellationTokenSource _load = new();
    private CancellationTokenSource? _thumbnails;
    private Task _thumbnailTask = Task.CompletedTask;
    private CancellationTokenSource? _cancel;
    private bool _syncingSelection;
    private bool _openingRestore;
    private bool _listStale;
    private int _loadVersion;
    private string _openFolder = "";

    internal BackupDialog(MainWindow main, GameUserData userData, bool isModernTheme)
    {
        _main = main;
        _userData = userData;
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();

        Activated += (_, _) => { CheckGame(); Refresh(); };
        Loaded += async (_, _) => await LoadWorldsAsync();
        Closing += (_, e) => { if (_cancel is not null) e.Cancel = true; };
        Closed += (_, _) =>
        {
            _thumbnails?.Cancel();
            _load.Cancel();
            _load.Dispose();
        };

        ShowFolder();
        CheckGame();
        Refresh();
    }

    private void ShowFolder() => FolderBox.Text = _main.WorldBackupFolder;

    /// <summary>Saves can only be included while the game is closed.</summary>
    private void CheckGame()
    {
        if (_cancel is not null) return;
        bool running = GameWindow.IsRunning();
        if (running) IncludeSavesBox.IsChecked = false;
        IncludeSavesBox.IsEnabled = !running;
        SavesNote.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadWorldsAsync()
    {
        int version = ++_loadVersion;
        _listStale = true;
        string worldsDir = _userData.GeneratedWorldsDir, savesDir = _userData.SavesDir;
        var token = _load.Token;
        await StopThumbnailsAsync();
        if (token.IsCancellationRequested || version != _loadVersion) return;
        IReadOnlyList<BackupWorld> worlds;
        try
        {
            worlds = await Task.Run(() => WorldBackup.List(worldsDir, savesDir, token), token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e) when (IsFileError(e))
        {
            if (!token.IsCancellationRequested && version == _loadVersion)
            {
                WorldMessage.Text = "Couldn't read the worlds: " + e.Message;
                WorldMessage.Visibility = Visibility.Visible;
            }
            return;
        }
        if (token.IsCancellationRequested || version != _loadVersion) return;

        var selected = Selected().Select(world => world.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _listStale = false;
        WorldRows.Children.Clear();
        _worlds.Clear();
        if (worlds.Count == 0)
        {
            WorldMessage.Text = "No worlds found in " + worldsDir;
            WorldMessage.Visibility = Visibility.Visible;
            WorldTable.Visibility = Visibility.Collapsed;
            Refresh();
            return;
        }

        foreach (var world in worlds)
        {
            var row = new BackupWorldRow(world);
            var box = new CheckBox
            {
                Content = row, ContentTemplate = (DataTemplate)FindResource("BackupWorldRow"),
                Style = (Style)FindResource("BackupRow"), ToolTip = world.Path,
                IsChecked = selected.Contains(world.Path),
            };
            AutomationProperties.SetName(box, $"{row.Name}, {row.Size}, {row.Saves}, {row.Date} {row.Time}");
            box.Checked += WorldRow_Changed;
            box.Unchecked += WorldRow_Changed;
            _worlds.Add((box, world));
            WorldRows.Children.Add(box);
        }

        WorldMessage.Visibility = Visibility.Collapsed;
        WorldTable.Visibility = Visibility.Visible;
        Refresh();
        await StartThumbnailsAsync();
    }

    private async Task StartThumbnailsAsync()
    {
        using var cancel = new CancellationTokenSource();
        _thumbnails = cancel;
        _thumbnailTask = WorldPickerRow.LoadThumbnailsAsync(
            _worlds.Select(item => (BackupWorldRow)item.Box.Content), Dispatcher, cancel.Token);
        try { await _thumbnailTask; }
        finally
        {
            if (_thumbnails == cancel) _thumbnails = null;
        }
    }

    private Task StopThumbnailsAsync()
    {
        _thumbnails?.Cancel();
        return _thumbnailTask;
    }

    private void WorldRow_Changed(object sender, RoutedEventArgs e)
    {
        if (!_syncingSelection) Refresh();
    }

    private void SelectAll_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncingSelection || _worlds.Count == 0) return;
        bool select = _worlds.Any(item => item.Box.IsChecked != true);
        _syncingSelection = true;
        foreach (var (box, _) in _worlds) box.IsChecked = select;
        _syncingSelection = false;
        Refresh();
    }

    private void IncludeSaves_Changed(object sender, RoutedEventArgs e)
    {
        if (IncludeSavesBox.IsChecked == true) CheckGame();
        Refresh();
    }

    private void Change_Click(object sender, RoutedEventArgs e)
    {
        _main.ChooseWorldBackupFolder(this);
        ShowFolder();
    }

    private void InnerScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e) =>
        DialogAppearance.ScrollOuterAtBoundary((ScrollViewer)sender, DialogScroll, e);

    private List<BackupWorld> Selected() => [.. _worlds.Where(w => w.Box.IsChecked == true).Select(w => w.World)];

    private void Refresh()
    {
        var selected = Selected();
        bool saves = IncludeSavesBox.IsChecked == true;
        var summary = BackupPickerText.Summarize(selected, saves);

        _syncingSelection = true;
        SelectAllBox.IsChecked = selected.Count == 0 ? false : selected.Count == _worlds.Count ? true : null;
        _syncingSelection = false;
        SelectionCount.Content = BundlePickerText.SelectionCount(selected.Count, _worlds.Count);
        SelectionCount.Visibility = _worlds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        IncludedTotals.Text = summary.IncludedSaves;
        IncludedSaves.Visibility = saves ? Visibility.Visible : Visibility.Collapsed;
        ZipCount.Text = summary.ZipCount;
        BackupSize.Text = BackupPickerText.Separator + summary.BeforeCompression;
        BackupButton.IsEnabled = selected.Count > 0 && _cancel is null && !_openingRestore;
    }

    private async void Backup_Click(object sender, RoutedEventArgs e) => await BackUpAsync();

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_cancel is not null || _openingRestore) return;
        _openingRestore = true;
        var token = _load.Token;
        ++_loadVersion;
        RestoreButton.IsEnabled = false;
        Refresh();
        bool didRestore;
        try
        {
            await StopThumbnailsAsync();
            await WorldPickerRow.WaitForFolderThumbnailsAsync();
            if (token.IsCancellationRequested) return;
            var dialog = new RestoreDialog(_main, _userData, DialogAppearance.GetIsModernTheme(this)) { Owner = this };
            dialog.ShowDialog();
            didRestore = dialog.DidRestore;
        }
        finally
        {
            _openingRestore = false;
            if (!token.IsCancellationRequested)
            {
                RestoreButton.IsEnabled = true;
                Refresh();
            }
        }
        if (token.IsCancellationRequested) return;
        if (didRestore || _listStale) await LoadWorldsAsync();
        else await StartThumbnailsAsync();
    }

    private void CancelWrite_Click(object sender, RoutedEventArgs e) => _cancel?.Cancel();

    private void Open_Click(object sender, RoutedEventArgs e) => OpenFolder();

    private void ShowStatus(string message)
    {
        WriteStatus.Text = message;
        StatusScroll.Visibility = Visibility.Visible;
    }

    private async Task BackUpAsync()
    {
        if (_cancel is not null || _openingRestore) return;
        bool saves = IncludeSavesBox.IsChecked == true;
        CheckGame();
        if (saves && IncludeSavesBox.IsChecked != true)
        {
            Refresh();
            ShowStatus("No backup was made, because the game is running. Close the game to include saves.");
            return;
        }

        string[] worlds = [.. Selected().Select(w => w.Name)];
        if (worlds.Length == 0) return;
        string worldsDir = _userData.GeneratedWorldsDir, savesDir = _userData.SavesDir, folder = _main.WorldBackupFolder;
        // The user data folder can have changed since this backup folder was chosen.
        if (WorldBackup.FolderError(folder, worldsDir, savesDir) is { } error)
        {
            ShowStatus("No backup was made. " + error);
            return;
        }
        var pending = _main.RebuildPending;
        var completed = new List<BackupZip>();
        using var write = new CancellationTokenSource();
        _cancel = write;
        var token = write.Token;
        SetBusy(true);
        try
        {
            var sinceReport = Stopwatch.StartNew();
            await Task.Run(() => WorldBackup.Write(worlds, worldsDir, savesDir, pending, folder, saves, DateTime.Now, GameWindow.IsRunning,
                completed, p =>
                {
                    // About 10 updates a second.
                    if (sinceReport.ElapsedMilliseconds < 100) return;
                    sinceReport.Restart();
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (_cancel != write) return;
                        WriteProgress.Maximum = Math.Max(1, p.BytesTotal);
                        WriteProgress.Value = p.BytesDone;
                        WriteStatus.Text = $"Backing up {p.World}...";
                    });
                }, token));
            WriteProgress.Value = WriteProgress.Maximum;
            ShowStatus($"Backed up {(completed.Count == 1 ? completed[0].World : $"{completed.Count} worlds")} to {folder}");
            _openFolder = folder;
            OpenButton.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException)
        {
            WriteProgress.Visibility = Visibility.Collapsed;
            ShowStatus("Cancelled. " + CompletedText(completed));
        }
        catch (Exception e) when (IsFileError(e))
        {
            WriteProgress.Visibility = Visibility.Collapsed;
            ShowStatus($"Failed: {e.Message}\n{CompletedText(completed)}");
        }
        finally
        {
            _cancel = null;
            SetBusy(false);
        }
    }

    private static string CompletedText(List<BackupZip> completed) => completed.Count == 0
        ? "No backup was made."
        : $"Backed up completely: {string.Join(", ", completed.Select(zip => zip.World))}. No backup was made of the other worlds.";

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException;

    private void SetBusy(bool busy)
    {
        WorldTable.IsEnabled = !busy;
        ChangeButton.IsEnabled = !busy;
        CloseButton.IsEnabled = Banner.CanClose = !busy;
        CancelWriteButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        RestoreButton.IsEnabled = !busy;
        RestoreButton.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
        if (busy)
        {
            IncludeSavesBox.IsEnabled = false;
            OpenButton.Visibility = Visibility.Collapsed;
            WriteProgress.Visibility = Visibility.Visible;
            WriteProgress.Value = 0;
            ShowStatus("Preparing...");
        }
        else CheckGame();
        Refresh();
        if (busy) CancelWriteButton.Focus();
    }

    private void OpenFolder()
    {
        try
        {
            using var opened = Process.Start(new ProcessStartInfo(_openFolder) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            ShowStatus("Couldn't open the folder: " + e.Message);
        }
    }
}

internal sealed class BackupWorldRow(BackupWorld world)
    : WorldPickerRow(world.Name, world.Path, world.Modified, BackupPickerText.Size(world.Bytes))
{
    public string Saves { get; } = BackupPickerText.Saves(world.Saves, world.SaveBytes);
}
