using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;

namespace MapEditor.App;

/// <summary>Zips worlds from GeneratedWorlds, and optionally their saves, into the world backup folder.</summary>
public sealed class BackupDialog : Window
{
    private readonly MainWindow _main;
    private readonly GameUserData _userData;
    private readonly List<(CheckBox Box, BackupWorld World)> _worlds = [];
    private readonly StackPanel _list = new();
    private readonly CheckBox _saves = new() { Content = "_Include the saves of these worlds", Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _savesNote = new() { Text = "Close the game to include saves.", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _folder = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _change = new() { Content = "C_hange...", MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ProgressBar _bar = new() { Height = 8, Margin = new Thickness(0, 12, 0, 6), Visibility = Visibility.Collapsed };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _backUp = new() { Content = new AccessText { Text = "_Back up" }, MinWidth = 110, IsDefault = true, IsEnabled = false, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _cancelWrite = new() { Content = "C_ancel", MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly Button _open = new() { Content = "_Open folder", MinWidth = 110, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
    private readonly Button _close = new() { Content = "_Close", MinWidth = 90, IsCancel = true };
    private readonly CancellationTokenSource _load = new();
    private CancellationTokenSource? _cancel;
    private string _openFolder = "";

    internal BackupDialog(MainWindow main, GameUserData userData)
    {
        _main = main;
        _userData = userData;
        Title = "Back up worlds";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        MaxHeight = SystemParameters.WorkArea.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(Secondary("Copies each selected world to its own zip file. The editor never deletes these backups."));

        root.Children.Add(new TextBlock { Text = "Worlds in GeneratedWorlds", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 6) });
        _list.Children.Add(Secondary("Reading worlds..."));
        root.Children.Add(new ScrollViewer
        {
            Content = _list, Height = 220, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            BorderThickness = new Thickness(1), BorderBrush = (Brush)FindResource("DividerStrokeColorDefaultBrush"),
            Padding = new Thickness(8, 4, 8, 4),
        });

        root.Children.Add(_saves);
        _savesNote.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        root.Children.Add(_savesNote);
        root.Children.Add(_summary);

        root.Children.Add(new TextBlock { Text = "Backup folder", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 6) });
        var folderRow = new DockPanel();
        DockPanel.SetDock(_change, Dock.Right);
        AutomationProperties.SetName(_change, "Change world backup folder");
        folderRow.Children.Add(_change);
        folderRow.Children.Add(_folder);
        root.Children.Add(folderRow);

        AutomationProperties.SetName(_bar, "Backup progress");
        root.Children.Add(_bar);
        root.Children.Add(new ScrollViewer
        {
            Content = _status, MaxHeight = 72, Margin = new Thickness(0, 6, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        // The accent style shows a plain string's access key as an underscore.
        _backUp.Style = (Style)FindResource("AccentButtonStyle");
        AutomationProperties.SetName(_backUp, "Back up");
        buttons.Children.Add(_backUp);
        buttons.Children.Add(_cancelWrite);
        buttons.Children.Add(_open);
        buttons.Children.Add(_close);
        root.Children.Add(buttons);
        Content = root;

        _backUp.Click += async (_, _) => await BackUpAsync();
        _cancelWrite.Click += (_, _) => _cancel?.Cancel();
        _open.Click += (_, _) => OpenFolder();
        _change.Click += (_, _) => { _main.ChooseWorldBackupFolder(this); ShowFolder(); };
        _saves.Click += (_, _) => { CheckGame(); Refresh(); };
        Activated += (_, _) => { CheckGame(); Refresh(); };
        Loaded += async (_, _) => await LoadWorldsAsync();
        Closing += (_, e) => { if (_cancel is not null) e.Cancel = true; };
        Closed += (_, _) => _load.Cancel();

        ShowFolder();
        CheckGame();
        Refresh();
    }

    private TextBlock Secondary(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap,
        Foreground = (Brush)FindResource("TextFillColorSecondaryBrush"),
    };

    private void ShowFolder()
    {
        _folder.Text = _main.WorldBackupFolder;
        _folder.ToolTip = _folder.Text;
    }

    /// <summary>Saves can only be included while the game is closed.</summary>
    private void CheckGame()
    {
        if (_cancel is not null) return;
        bool running = GameWindow.IsRunning();
        if (running) _saves.IsChecked = false;
        _saves.IsEnabled = !running;
        _savesNote.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadWorldsAsync()
    {
        string worldsDir = _userData.GeneratedWorldsDir, savesDir = _userData.SavesDir;
        var token = _load.Token;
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
            _list.Children.Clear();
            _list.Children.Add(Secondary("Couldn't read the worlds: " + e.Message));
            return;
        }
        if (token.IsCancellationRequested) return;

        _list.Children.Clear();
        foreach (var world in worlds)
        {
            var box = new CheckBox { Content = Row(world), Margin = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(box, $"{world.Name}, {Size(world.Bytes)}, {SavesText(world)}, {world.Modified:yyyy-MM-dd HH:mm}");
            box.Checked += (_, _) => Refresh();
            box.Unchecked += (_, _) => Refresh();
            _worlds.Add((box, world));
            _list.Children.Add(box);
        }
        if (worlds.Count == 0) _list.Children.Add(Secondary("No worlds found in " + worldsDir));
        Refresh();
    }

    private static Grid Row(BackupWorld world)
    {
        var row = new Grid();
        string[] cells = [world.Name, Size(world.Bytes), SavesText(world), $"{world.Modified:yyyy-MM-dd HH:mm}"];
        double[] widths = [270, 80, 140, 120];
        for (int i = 0; i < cells.Length; i++)
        {
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(widths[i]) });
            var cell = new TextBlock { Text = cells[i], TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
            Grid.SetColumn(cell, i);
            row.Children.Add(cell);
        }
        row.ToolTip = world.Path;
        return row;
    }

    private static string Size(long? bytes) => bytes is { } known ? WorldBackup.SizeText(known) : "size unknown";

    private static string SavesText(BackupWorld world) => world.Saves switch
    {
        0 => "no saves",
        1 => "1 save, " + Size(world.SaveBytes),
        { } count => $"{count} saves, " + Size(world.SaveBytes),
        null => "saves unknown",
    };

    private List<BackupWorld> Selected() => [.. _worlds.Where(w => w.Box.IsChecked == true).Select(w => w.World)];

    private void Refresh()
    {
        var selected = Selected();
        bool saves = _saves.IsChecked == true;
        long?[] sizes = [.. selected.SelectMany(w => saves ? [w.Bytes, w.SaveBytes] : new[] { w.Bytes })];
        _summary.Text = $"{selected.Count} world{(selected.Count == 1 ? "" : "s")} selected, "
            + (sizes.Contains(null) ? "at least " : "") + WorldBackup.SizeText(sizes.Sum() ?? 0);
        _backUp.IsEnabled = selected.Count > 0 && _cancel is null;
    }

    private async Task BackUpAsync()
    {
        bool saves = _saves.IsChecked == true;
        CheckGame();
        if (saves && _saves.IsChecked != true)
        {
            Refresh();
            _status.Text = "No backup was made, because the game is running. Close the game to include saves.";
            return;
        }

        string[] worlds = [.. Selected().Select(w => w.Name)];
        if (worlds.Length == 0) return;
        string worldsDir = _userData.GeneratedWorldsDir, savesDir = _userData.SavesDir, folder = _main.WorldBackupFolder;
        // The user data folder can have changed since this backup folder was chosen.
        if (WorldBackup.FolderError(folder, worldsDir, savesDir) is { } error)
        {
            _status.Text = "No backup was made. " + error;
            return;
        }
        var completed = new List<BackupZip>();
        _cancel = new CancellationTokenSource();
        var token = _cancel.Token;
        SetBusy(true);
        try
        {
            var sinceReport = Stopwatch.StartNew();
            await Task.Run(() => WorldBackup.Write(worlds, worldsDir, savesDir, folder, saves, DateTime.Now, GameWindow.IsRunning,
                completed, p =>
                {
                    // About 10 updates a second.
                    if (sinceReport.ElapsedMilliseconds < 100) return;
                    sinceReport.Restart();
                    Dispatcher.BeginInvoke(() =>
                    {
                        _bar.Maximum = Math.Max(1, p.BytesTotal);
                        _bar.Value = p.BytesDone;
                        _status.Text = $"Backing up {p.World}...";
                    });
                }, token));
            _bar.Value = _bar.Maximum;
            _status.Text = $"Backed up {(completed.Count == 1 ? completed[0].World : $"{completed.Count} worlds")} to {folder}";
            _openFolder = folder;
            _open.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException)
        {
            _bar.Visibility = Visibility.Collapsed;
            _status.Text = "Cancelled. " + CompletedText(completed);
        }
        catch (Exception e) when (IsFileError(e))
        {
            _bar.Visibility = Visibility.Collapsed;
            _status.Text = $"Failed: {e.Message}\n{CompletedText(completed)}";
        }
        finally
        {
            _cancel.Dispose();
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
        foreach (var (box, _) in _worlds) box.IsEnabled = !busy;
        _change.IsEnabled = !busy;
        _close.IsEnabled = !busy;
        _cancelWrite.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (busy)
        {
            _saves.IsEnabled = false;
            _open.Visibility = Visibility.Collapsed;
            _bar.Visibility = Visibility.Visible;
            _bar.Value = 0;
            _status.Text = "Preparing...";
        }
        else CheckGame();
        Refresh();
    }

    private void OpenFolder()
    {
        try
        {
            using var opened = Process.Start(new ProcessStartInfo(_openFolder) { UseShellExecute = true });
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            _status.Text = "Couldn't open the folder: " + e.Message;
        }
    }
}
