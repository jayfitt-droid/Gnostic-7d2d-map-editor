using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Validate;
using Microsoft.Win32;

namespace MapEditor.App;

/// <summary>
/// Picks a world name and parent folder for an export, and shows the validation results first so problems are
/// seen before the world reaches the game. The world is written to Location\Name.
/// </summary>
public partial class ExportDialog : Window
{
    private readonly bool _hasErrors;
    private readonly GameInstall? _install;
    private readonly GameLinkStatus? _gameStatus;
    private readonly GameLinkError _gameError;
    private readonly string? _previousExportFolder;
    private readonly bool? _exportHasChanges;
    private readonly Func<string, bool>? _hasPending;
    private GameUserData UserData => _install?.UserData ?? GameUserData.Default;

    /// <param name="prefabNote">Shown above the issues, e.g. which prefabs keep RWG's heights; null for none.</param>
    /// <param name="hasPending">Whether earlier exports to a folder left chunks to rebuild (#311).</param>
    public ExportDialog(string name, string location, IReadOnlyList<ValidationIssue> issues, string? prefabNote,
        GameInstall? install, AfterExportAction choice, GameLinkStatus? gameStatus, bool isModernTheme,
        string? previousExportFolder, bool? exportHasChanges, Func<string, bool>? hasPending = null,
        GameLinkError gameError = GameLinkError.None)
    {
        _gameError = gameError;
        _install = install;
        _gameStatus = gameStatus;
        _previousExportFolder = previousExportFolder;
        _exportHasChanges = exportHasChanges;
        _hasPending = hasPending;
        ActionPreference = choice;
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        if (prefabNote is not null)
        {
            PrefabNote.Text = prefabNote;
            PrefabNote.Visibility = Visibility.Visible;
        }
        NameBox.Text = name;
        LocationBox.Text = location;
        UpdateDestination();
        IssuesList.ItemsSource = issues;

        int errors = issues.Count(i => i.Severity == IssueSeverity.Error);
        int warnings = issues.Count(i => i.Severity == IssueSeverity.Warning);
        _hasErrors = errors > 0;
        var counts = ExportDialogText.ValidationCounts(errors, warnings);
        ErrorCount.Text = issues.Count == 0 ? "No problems found." : counts.Errors;
        WarningCount.Text = counts.Warnings;
        Warnings.Visibility = IssuesToggle.Visibility = issues.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (warnings > 0)
            WarningCount.SetResourceReference(ForegroundProperty, "SystemFillColorCautionBrush");
        if (_hasErrors)
        {
            ErrorIcon.Data = Icons.IssueError;
            ErrorIcon.SetResourceReference(System.Windows.Shapes.Path.StrokeProperty, "SystemFillColorCriticalBrush");
            ErrorCount.SetResourceReference(ForegroundProperty, "SystemFillColorCriticalBrush");
            ExportLabel.Text = "Export anyway";
            AutomationProperties.SetName(ExportButton, ExportLabel.Text);
            IssuesToggle.IsChecked = true;
        }

        SourceInitialized += (_, _) => LimitToMonitor(Owner ?? this);
        Loaded += (_, _) =>
        {
            LimitToMonitor(this);
            FitToMonitor();
            NameBox.Focus();
            NameBox.SelectAll();
        };
        IssuesToggle.Checked += (_, _) =>
        {
            LimitToMonitor(this);
            Dispatcher.InvokeAsync(FitToMonitor, DispatcherPriority.Loaded);
        };
        LocationChanged += (_, _) =>
        {
            if (IsLoaded) LimitToMonitor(this);
        };
        DpiChanged += (_, _) =>
        {
            LimitToMonitor(this);
            Dispatcher.InvokeAsync(FitToMonitor, DispatcherPriority.Loaded);
        };
        SizeChanged += (_, e) =>
        {
            if (IsLoaded && e.HeightChanged)
                Dispatcher.InvokeAsync(FitToMonitor, DispatcherPriority.Loaded);
        };
    }

    /// <summary>
    /// The issue double-clicked (or Enter) to find on the map: the dialog closes without exporting, and the window
    /// shows it (#27). Null otherwise.
    /// </summary>
    public ValidationIssue? GoTo { get; private set; }

    private void Issue_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Only a double-click on a row: not on the scroll bar or the empty space under the last row.
        if (ItemsControl.ContainerFromElement(IssuesList, (DependencyObject)e.OriginalSource) is not ListBoxItem { DataContext: ValidationIssue issue }) return;
        Find(issue);
    }

    private void Issue_KeyDown(object sender, KeyEventArgs e)
    {
        // Enter on an issue finds it, rather than pressing the default Export button.
        if (e.Key != Key.Enter || IssuesList.SelectedItem is not ValidationIssue issue) return;
        Find(issue);
        e.Handled = true;
    }

    private void Find(ValidationIssue issue)
    {
        if (!issue.HasLocation) return;
        GoTo = issue;
        DialogResult = false;
    }

    /// <summary>The chosen world folder, set when the dialog returns true.</summary>
    public string? Folder { get; private set; }

    /// <summary>The action to run for this export.</summary>
    public AfterExportAction Action => RebuildRadio.IsChecked == true ? AfterExportAction.Rebuild :
        NewPlaytestRadio.IsChecked == true ? AfterExportAction.NewPlaytest :
        PlaytestRadio.IsChecked == true ? AfterExportAction.Playtest : AfterExportAction.None;

    /// <summary>The last choice stays remembered when the current export cannot use it.</summary>
    public AfterExportAction ActionPreference { get; private set; }

    private string? CurrentFolder()
    {
        string name = NameBox.Text.Trim();
        string location = LocationBox.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || location.Length == 0) return null;
        try
        {
            return Path.GetFullPath(Path.Combine(location, name));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (RebuildNote is null || ExportButton is null) return;
        UpdateDestination();
    }

    private void UpdateDestination()
    {
        var folder = CurrentFolder();
        UpdateActions(folder);

        var message = ExportDialogText.Destination(folder, folder is null ? ExportFolderState.EmptyOrMissing : ExportFolder.Check(folder));
        DestinationBar.ToolTip = folder;
        DestinationBeforeName.Text = message.BeforeName;
        DestinationName.Text = message.Name ?? "";
        DestinationAfterName.Text = message.AfterName ?? "";
        var (foreground, background, icon) = message.Kind switch
        {
            ExportDialogText.DestinationKind.Warning => ("SystemFillColorCautionBrush", "SystemFillColorCautionBackgroundBrush", Icons.ActivityIssues),
            ExportDialogText.DestinationKind.Error => ("SystemFillColorCriticalBrush", "SystemFillColorCriticalBackgroundBrush", Icons.IssueError),
            _ => ("TextFillColorSecondaryBrush", null, null),
        };
        InfoText.SetResourceReference(ForegroundProperty, foreground);
        DestinationIcon.Data = icon;
        DestinationIcon.Visibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        DestinationBar.Padding = icon is null ? new Thickness(0) : new Thickness(13, 9, 13, 9);
        if (background is null)
        {
            DestinationBar.ClearValue(Border.BackgroundProperty);
            DestinationOutline.ClearValue(Border.BorderBrushProperty);
        }
        else
        {
            DestinationBar.SetResourceReference(Border.BackgroundProperty, background);
            DestinationOutline.SetResourceReference(Border.BorderBrushProperty, foreground);
        }
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        ActionPreference = Action;
        UpdateActions(CurrentFolder());
    }

    private void UpdateActions(string? folder)
    {
        string? note = null;
        string? wrongBuild = _gameStatus is null ? GameLinkInstallation.Find(_install).WrongBuildMessage : null;
        if (folder is null || !GameLinkPlaytest.CanOpen(folder, _install))
            note = "Export to the game's GeneratedWorlds folder to open it in the game.";
        else if (!GameLinkPlaytest.CanEnterSaveName(GameLinkPlaytest.SaveName(Path.GetFileName(folder))))
            note = "Use a world name that the game can use for the playtest save. The save name can have up to 50 characters.";
        else if (_gameStatus is null)
            note = GameLinkWorld.ModMismatchText(_gameError, _install!.MajorVersion);
        bool canPlaytest = note is null;
        string world = folder is null ? "" : Path.GetFileName(folder);
        string save = GameLinkPlaytest.SaveName(world);
        bool saveExists = canPlaytest && GameLinkPlaytest.SaveExists(UserData.SavesDir, world);
        NewPlaytestRadio.IsEnabled = canPlaytest;
        PlaytestRadio.IsEnabled = canPlaytest && saveExists;
        NewPlaytestRadio.ToolTip = note;
        PlaytestRadio.ToolTip = note ?? (saveExists ? null
            : $"There is no playtest save '{save}' yet. Use Start a new playtest save in the game.");
        string? newPlaytestNote = canPlaytest ? ExportDialogText.NewPlaytestNote(save, saveExists) : null;
        ShowNote(NewPlaytestNote, newPlaytestNote);
        AutomationProperties.SetHelpText(NewPlaytestRadio, newPlaytestNote ?? note ?? "");
        AutomationProperties.SetHelpText(PlaytestRadio, PlaytestRadio.ToolTip as string ?? "");

        string? rebuildReason = wrongBuild ?? GameLinkRebuild.UnavailableReason(folder, _install, _gameStatus,
            _previousExportFolder, _exportHasChanges, _gameError, _hasPending);
        RebuildRadio.IsEnabled = rebuildReason is null;
        RebuildRadio.ToolTip = rebuildReason;
        if (RebuildRadio.IsEnabled && ActionPreference == AfterExportAction.Rebuild)
            RebuildRadio.IsChecked = true;
        else if (NewPlaytestRadio.IsEnabled && ActionPreference == AfterExportAction.NewPlaytest)
            NewPlaytestRadio.IsChecked = true;
        else if (PlaytestRadio.IsEnabled && ActionPreference == AfterExportAction.Playtest)
            PlaytestRadio.IsChecked = true;
        else
            DoNothingRadio.IsChecked = true;

        string? rebuildNote = RebuildRadio.IsEnabled
            ? $"Rebuilds the chunks that your map changes touch, in '{_gameStatus!.Save}'."
            : null;
        ShowNote(RebuildNote, rebuildNote);
        AutomationProperties.SetHelpText(RebuildRadio, rebuildNote ?? rebuildReason ?? "");
        UnavailableActionHint.Visibility = PlaytestRadio.IsEnabled && RebuildRadio.IsEnabled
            ? Visibility.Collapsed : Visibility.Visible;
        ExportButton.IsEnabled = folder is not null;
    }

    private static void ShowNote(TextBlock block, string? note)
    {
        block.Text = note;
        block.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Issues_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (FindScrollViewer(IssuesList) is { } inner)
            DialogAppearance.ScrollOuterAtBoundary(inner, DialogScroll, e);
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject element)
    {
        if (element is ScrollViewer viewer) return viewer;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(element, i)) is { } child) return child;
        }
        return null;
    }

    private void LimitToMonitor(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        nint monitor = MonitorFromWindow(handle, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        _monitorWorkArea = info.WorkArea;
        MaxHeight = (info.WorkArea.Bottom - info.WorkArea.Top) / VisualTreeHelper.GetDpi(this).DpiScaleY;
    }

    private void FitToMonitor()
    {
        if (!IsVisible) return;
        var top = PointToScreen(new Point()).Y;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
        double height = Math.Min(ActualHeight, MaxHeight) * scale;
        if (_monitorWorkArea is not { } area) return;
        double fittedTop = Math.Clamp(top, area.Top, Math.Max(area.Top, area.Bottom - height));
        if (Math.Abs(fittedTop - top) >= 1) Top += (fittedTop - top) / scale;
    }

    private MonitorRect? _monitorWorkArea;

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public MonitorRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose where to export the world", InitialDirectory = LocationBox.Text };
        if (dialog.ShowDialog(this) == true) LocationBox.Text = dialog.FolderName;
    }

    private void GameFolder_Click(object sender, RoutedEventArgs e) => LocationBox.Text = UserData.GeneratedWorldsDir;

    internal Action? ExportClicked { get; init; }

    private void Export_Click(object sender, RoutedEventArgs e)
    {
        if (CurrentFolder() is not { } folder) return;
        ExportClicked?.Invoke();
        if (_hasErrors &&
            ThemedMessageBox.Show(this, "The world has errors, so the game may not load it properly. Export it anyway?", "Export World",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        if (File.Exists(Path.Combine(folder, WorldFiles.Height)) &&
            ThemedMessageBox.Show(this, $"Replace the world in '{Path.GetFileName(folder)}'?", "Export World",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Folder = folder;
        DialogResult = true;
    }
}
