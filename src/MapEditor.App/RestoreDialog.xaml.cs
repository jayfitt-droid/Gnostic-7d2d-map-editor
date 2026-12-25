using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using Microsoft.Win32;

namespace MapEditor.App;

public sealed partial class RestoreDialog : Window
{
    private readonly MainWindow _main;
    private readonly GameUserData _userData;
    private readonly string _folder;
    private readonly CancellationTokenSource _load = new();
    private CancellationTokenSource? _restore;
    private bool _reading = true;

    internal bool DidRestore { get; private set; }

    internal RestoreDialog(MainWindow main, GameUserData userData, bool isModernTheme)
    {
        _main = main;
        _userData = userData;
        _folder = main.WorldBackupFolder;
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
        Activated += (_, _) => Refresh();
        Closing += (_, e) => e.Cancel = _restore is not null;
        Closed += (_, _) => { _load.Cancel(); _load.Dispose(); };
        Refresh();
    }

    private RestoreRow? Selected => BackupList.SelectedItem as RestoreRow;

    private async Task LoadAsync()
    {
        var token = _load.Token;
        try
        {
            var backups = await Task.Run(() => WorldRestore.List(_folder, token), token);
            if (token.IsCancellationRequested) return;
            var rows = backups.Select(zip => new RestoreRow(zip)).ToArray();
            foreach (var row in rows) BackupList.Items.Add(row);
            UpdateList();
            _reading = false;
            Refresh();
            await WorldPickerRow.LoadThumbnailsAsync(rows, Dispatcher, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e) when (IsFileError(e))
        {
            if (token.IsCancellationRequested) return;
            BackupMessage.Text = "Couldn't read the backup folder. " + e.Message;
            _reading = false;
            Refresh();
        }
    }

    private void UpdateList()
    {
        bool any = BackupList.Items.Count > 0;
        BackupTable.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        BackupMessage.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        BackupMessage.Text = "No backups found in " + _folder;
    }

    private RestoreRow AddOrUpdate(RestoreZip zip)
    {
        var existing = BackupList.Items.OfType<RestoreRow>().FirstOrDefault(
            row => string.Equals(row.Zip.Path, zip.Path, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) BackupList.Items.Remove(existing);
        var added = new RestoreRow(zip);
        int index = BackupList.Items.OfType<RestoreRow>().TakeWhile(row => row.Zip.Time >= zip.Time).Count();
        BackupList.Items.Insert(index, added);
        UpdateList();
        return added;
    }

    private async void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Select a world backup", Filter = "ZIP files (*.zip)|*.zip" };
        if (Directory.Exists(_folder)) dialog.InitialDirectory = _folder;
        if (dialog.ShowDialog(this) != true) return;

        var token = _load.Token;
        _reading = true;
        Status.Text = "Checking the backup...";
        Refresh();
        try
        {
            var zip = await Task.Run(() => WorldRestore.Read(dialog.FileName, token), token);
            if (token.IsCancellationRequested) return;
            var row = AddOrUpdate(zip);
            BackupList.SelectedItem = row;
            BackupList.ScrollIntoView(row);
            Status.Text = "";
            _reading = false;
            Refresh();
            await WorldPickerRow.LoadThumbnailsAsync([row], Dispatcher, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (IsFileError(error))
        {
            if (token.IsCancellationRequested) return;
            _reading = false;
            Status.Text = "Couldn't open the backup. " + error.Message;
            Refresh();
        }
    }

    private void BackupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SavesBox.IsChecked = Selected?.Zip.HasWorld == false;
        Refresh();
    }

    private bool Refresh()
    {
        bool running = GameWindow.IsRunning();
        bool busy = _restore is not null;
        var zip = Selected?.Zip;
        GameNote.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        SavesOptions.Visibility = zip?.HasSaves == true ? Visibility.Visible : Visibility.Collapsed;
        SavesBox.IsEnabled = !busy && !_reading && zip?.HasWorld == true;
        RestoreButton.IsEnabled = !busy && !_reading && !running && zip is not null;
        BrowseButton.IsEnabled = BackupList.IsEnabled = !busy && !_reading;
        CloseButton.IsEnabled = Banner.CanClose = !busy;
        return !running;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        CancelButton.IsEnabled = false;
        _restore?.Cancel();
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_restore is not null || _reading || !Refresh() || Selected is not { Zip: var zip }) return;
        bool saves = SavesBox.IsChecked == true;
        string worlds = _userData.GeneratedWorldsDir, savesDir = _userData.SavesDir;
        RestoreTarget target;
        try { target = WorldRestore.GetTarget(zip.World, worlds, savesDir); }
        catch (Exception error) when (IsFileError(error))
        {
            Status.Text = "Couldn't check the current files. " + error.Message;
            return;
        }

        var confirmation = RestorePickerText.Confirm(zip, target, saves, _folder, _main.IsWorldFolderOpen(target.WorldFolder));
        if (ThemedMessageBox.Show(this, confirmation, "Restore a World", MessageBoxButton.OKCancel, MessageBoxImage.Warning,
                ["Restore", "Cancel"], defaultResult: MessageBoxResult.Cancel, dismissResult: MessageBoxResult.Cancel) != MessageBoxResult.OK)
            return;

        using var restore = new CancellationTokenSource();
        _restore = restore;
        Refresh();
        CancelButton.Visibility = RestoreProgressBar.Visibility = Visibility.Visible;
        CancelButton.IsEnabled = true;
        CancelButton.Focus();
        ShowProgress(new(RestorePhase.Checking));
        RestoreRow? safetyRow = null;
        try
        {
            var sinceReport = Stopwatch.StartNew();
            RestorePhase? last = null;
            var pending = _main.RebuildPending;
            var library = _main.PrefabLibrary;
            var result = await Task.Run(() => WorldRestore.Restore(zip, worlds, savesDir, pending, library, _folder, saves, DateTime.Now,
                GameWindow.IsRunning, progress =>
                {
                    if (last == progress.Phase && sinceReport.ElapsedMilliseconds < 100) return;
                    last = progress.Phase;
                    sinceReport.Restart();
                    Dispatcher.Invoke(() => ShowProgress(progress));
                }, restore.Token));
            DidRestore = true;
            if (result.ListError is { } listError) App.LogError(listError);
            if (result.WorldFolder is { } folder) await _main.WorldFolderRestoredAsync(folder);
            Status.Text = RestorePickerText.Completed(result);
            if (result.SafetyZip is { } safetyZip)
            {
                try
                {
                    safetyRow = AddOrUpdate(await Task.Run(() => WorldRestore.Read(safetyZip)));
                }
                catch (Exception error) when (IsFileError(error)) { }
            }
        }
        catch (OperationCanceledException)
        {
            Status.Text = "Restore cancelled. Nothing was replaced.";
        }
        catch (Exception error) when (IsFileError(error))
        {
            Status.Text = "Couldn't restore the backup. " + error.Message;
            if (error is RestoreRollbackException rollback)
            {
                if (rollback.ListError is { } listError)
                {
                    App.LogError(listError);
                    Status.Text += "\n" + RestorePickerText.ListWarning;
                }
                // The folder can hold either version now, so nothing may count it as unchanged.
                DidRestore = true;
                if (zip.HasWorld) await _main.WorldFolderRestoredAsync(target.WorldFolder);
            }
            else Status.Text += "\nNothing was replaced.";
        }
        finally
        {
            _restore = null;
            RestoreProgressBar.Visibility = CancelButton.Visibility = Visibility.Collapsed;
            Refresh();
            CloseButton.Focus();
        }
        if (safetyRow is not null)
            await WorldPickerRow.LoadThumbnailsAsync([safetyRow], Dispatcher, _load.Token);
    }

    private void ShowProgress(RestoreProgress progress)
    {
        Status.Text = progress.Phase switch
        {
            RestorePhase.Checking => "Checking the backup...",
            RestorePhase.Comparing => "Comparing the worlds...",
            RestorePhase.BackingUp => "Backing up the current files...",
            _ => "Replacing the files...",
        };
        if (progress.Phase == RestorePhase.Replacing) CancelButton.IsEnabled = false;
        RestoreProgressBar.IsIndeterminate = progress.BytesTotal == 0;
        RestoreProgressBar.Maximum = Math.Max(1, progress.BytesTotal);
        RestoreProgressBar.Value = progress.BytesDone;
    }

    private static bool IsFileError(Exception error) =>
        error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or NotSupportedException;
}

internal sealed class RestoreRow : WorldPickerRow
{
    public RestoreZip Zip { get; }
    public string Saves { get; }
    public string Mark { get; }
    public Visibility MarkVisibility => Mark.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string BackedUp => Date + " " + Time;
    public string AccessibleName => string.Join(", ", new[] { Name, Size, Saves, BackedUp, Mark }.Where(text => text.Length > 0));

    internal RestoreRow(RestoreZip zip) : this(zip, RestorePickerText.Summarize(zip)) { }

    private RestoreRow(RestoreZip zip, (string Size, string Saves, string Mark) summary)
        : base(zip.World, zip.Path, zip.Time, summary.Size)
    {
        Zip = zip;
        (_, Saves, Mark) = summary;
    }

    protected override WorldThumbnail? ThumbnailSource() => Zip.HasWorld ? new WorldThumbnail(Zip) : null;

    protected override BitmapImage? LoadBiomeThumbnail(CancellationToken cancel)
    {
        try
        {
            using var stream = WorldRestore.ReadThumbnail(Zip, cancel);
            return stream is null ? null : DecodeThumbnail(stream);
        }
        catch (Exception e) when (IsThumbnailError(e)) { return null; }
    }
}
