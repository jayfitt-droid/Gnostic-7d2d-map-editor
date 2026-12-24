using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.App;

public partial class MainWindow
{
    public static readonly DependencyProperty IssueRowClosedProperty =
        DependencyProperty.Register(nameof(IssueRowClosed), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public bool IssueRowClosed
    {
        get => (bool)GetValue(IssueRowClosedProperty);
        private set => SetValue(IssueRowClosedProperty, value);
    }

    private void Issues_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender)) IssueRowClosed = false;
    }

    /// <summary>
    /// The issue whose row is under the mouse, or null over a button or outside the rows. With <paramref name="summaryOnly"/>,
    /// only the row's one-line summary counts: a click on the open text or its buttons (even a disabled one) leaves the row open.
    /// </summary>
    private ValidationIssue? IssueAtMouse(MouseButtonEventArgs e, bool summaryOnly = false)
    {
        if (e.OriginalSource is not DependencyObject source ||
            ItemsControl.ContainerFromElement(IssuesList, source) is not ListBoxItem { DataContext: ValidationIssue issue } item)
            return null;

        for (DependencyObject? element = source; element is not null && !ReferenceEquals(element, item);
             element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is ButtonBase) return null;
            if (element is FrameworkElement { Name: "IssueSummary" }) summaryOnly = false;
        }
        return summaryOnly ? null : issue;
    }

    private void Issue_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 && IssueAtMouse(e, summaryOnly: true) is { } issue && ReferenceEquals(issue, IssuesList.SelectedItem))
            IssueRowClosed = !IssueRowClosed;
    }

    private const int HotkeyMessage = 0x0312;
    private const int PreviousIssueHotkey = 1, NextIssueHotkey = 2;
    private const uint IssueHotkeyModifiers = 0x4000 | 0x0002 | 0x0001; // MOD_NOREPEAT | MOD_CONTROL | MOD_ALT

    private readonly IssueStepper _issueStepper = new();
    private HwndSource? _issueHotkeySource;

    private IReadOnlyList<TourStop> _gameTourStops = [];
    private readonly DispatcherTimer _gameTourTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(250)
    };
    private bool _gameTourStale;
    private TourList SelectedTourList => StepThroughList.SelectedValue is TourList list ? list : TourList.Issues;
    private bool ShowingGameTour => SelectedTourList != TourList.Issues;
    private bool ShownListHasStops => ShowingGameTour ? _gameTourStops.Any(s => s.CanTeleport) : _issueStepper.HasStops;

    private void ResetIssueSteps()
    {
        _poiCheckList = null;
        ResetIssueCategories();
        StepThroughList.SelectedValue = TourList.Issues;
        RebuildIssueSteps([]);
    }

    private void StepThrough_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TourStopsList is null) return;
        _gameTourStops = [];
        TourStopsList.ItemsSource = null;
        IssuesList.Visibility = ShowingGameTour ? Visibility.Collapsed : Visibility.Visible;
        RebuildGameTour();
    }

    private void RebuildGameTour()
    {
        // A background edit or a drag may be changing the world: build the tour after it.
        if (ShowingGameTour && !CanChangeUndoHistory)
        {
            QueueGameTour();
            return;
        }
        _gameTourTimer.Stop();
        _gameTourStale = false;
        if (ShowingGameTour && _world is { } world)
        {
            var stops = GameTour.Build(world, _vm.Prefabs, SelectedTourList);
            if (!_gameTourStops.SequenceEqual(stops))
            {
                var selected = TourStopsList.SelectedItem as TourStop;
                _gameTourStops = stops;
                TourStopsList.ItemsSource = stops;
                TourStopsList.SelectedItem = selected is null ? null : FindCurrentTourStop(selected);
            }
        }

        bool empty = ShowingGameTour && _gameTourStops.Count == 0;
        TourStopsList.Visibility = ShowingGameTour && !empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyTourHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        EmptyTourHint.Text = SelectedTourList switch
        {
            TourList.Traders => "This world has no traders.",
            TourList.SpawnPoints => "This world has no spawn points.",
            TourList.Tier5Pois when _vm.Prefabs.Count == 0 => "Set the game folder to list tier 5 POIs.",
            TourList.Tier5Pois => "This world has no tier 5 POIs.",
            TourList.Towns => "This world has no towns.",
            _ => "",
        };
        UpdateIssueStepControls();
    }

    private void QueueGameTour()
    {
        if (!ShowingGameTour) return;
        _gameTourStale = true;
        _gameTourTimer.Stop();
        _gameTourTimer.Start();
    }

    private TourStop? FindCurrentTourStop(TourStop stop) =>
        _gameTourStops.FirstOrDefault(s => s == stop) ??
        _gameTourStops.FirstOrDefault(s => s.X == stop.X && s.Z == stop.Z &&
            (s.Name == stop.Name || SelectedTourList is TourList.Towns or TourList.SpawnPoints));

    private void RebuildIssueSteps(IReadOnlyList<TeleportSpot> spots)
    {
        _issueStepper.Rebuild(spots);
        UpdateIssueStepControls();
    }

    private void UpdateIssueStepControls()
    {
        bool canRunGameLinkAction = _vm.GameLinkInstalled && _vm.GameLinkConnected && _vm.GameLinkPlayerReady &&
            !_vm.IsBusy && !_gameLinkActionRunning;
        _vm.CanTeleportIssues = canRunGameLinkAction;
        StepThroughList.IsEnabled = _world is not null && !_vm.IsBusy;
        IssueHotkeysCheck.IsEnabled = _vm.GameLinkInstalled && ShownListHasStops;
        if (!IssueHotkeysCheck.IsEnabled && _issueHotkeySource is not null) StopIssueHotkeys();
        TakeIssuePicturesButton.IsEnabled = !ShowingGameTour && _vm.Issues.Count > 0 && canRunGameLinkAction;
        UpdatePoiCheckButton();
    }

    /// <summary>Selects an issue's row and scrolls to it. Without <paramref name="openCategory"/>, a row in a closed category stays hidden.</summary>
    private void SelectIssueRow(ValidationIssue issue, bool openCategory = true)
    {
        var items = IssuesList.Items;
        int index = 0;
        while (index < items.Count && !ReferenceEquals(items[index], issue)) index++;
        // Validation rebuilds the list, so restore the same finding if its old row has gone.
        if (index == items.Count) index = items.IndexOf(issue);
        if (index < 0) return;
        IssuesList.SelectedIndex = index;
        IssueRowClosed = false;
        var category = CategoryOf((ValidationIssue)items[index]);
        if (openCategory) category.IsExpanded = true;
        if (!category.IsExpanded) return;
        // In a category opened just now, the first scroll only makes its rows and can stop short: the second one gets there.
        for (int pass = 0; pass < 2; pass++)
        {
            IssuesList.UpdateLayout();
            IssuesList.ScrollIntoView(items[index]);
        }
    }

    private async void TeleportIssue_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ValidationIssue issue })
            await TeleportToIssueAsync(issue);
    }

    private Task StepShownListAsync(bool next)
    {
        if (ShowingGameTour)
        {
            if (!CanChangeUndoHistory) return Task.CompletedTask;
            if (_gameTourStale) RebuildGameTour();
            return TourStepper.AdjacentStop(_gameTourStops, TourStopsList.SelectedIndex, next) is { } stop
                ? TeleportToTourStopAsync(stop) : Task.CompletedTask;
        }

        // The grouped view orders the rows by check. Headers are not items in this collection.
        var displayedIssues = IssuesList.Items.Cast<ValidationIssue>().ToArray();
        return _issueStepper.AdjacentIssue(displayedIssues, IssuesList.SelectedIndex, next) is { } issue
            ? TeleportToIssueAsync(issue) : Task.CompletedTask;
    }

    private async void TeleportTourStop_Click(object sender, RoutedEventArgs e)
    {
        if (!ShowingGameTour || !CanChangeUndoHistory || sender is not FrameworkElement { DataContext: TourStop stop })
            return;
        if (_gameTourStale) RebuildGameTour();
        if (FindCurrentTourStop(stop) is { } current) await TeleportToTourStopAsync(current);
    }

    private async Task TeleportToTourStopAsync(TourStop stop)
    {
        var (x, z, facing) = stop.StandingCell;
        if (!_vm.CanTeleportIssues || !stop.CanTeleport || _world is not { } world ||
            TeleportCommand.CoordinatesForCell(world, x, z) is not { } target) return;

        var stops = _gameTourStops;
        bool IsCurrentStop() => !_gameTourStale && ReferenceEquals(stops, _gameTourStops);
        bool selectionChanged = false;
        void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => selectionChanged = true;
        TourStopsList.SelectionChanged += OnSelectionChanged;
        try
        {
            await RunGameLinkActionAsync(world, target.X, target.Z, facing, onTeleported: () =>
            {
                if (selectionChanged || !IsCurrentStop()) return;
                TourStopsList.SelectedItem = stop;
                TourStopsList.ScrollIntoView(stop);
            }, isCurrentStop: IsCurrentStop);
        }
        finally { TourStopsList.SelectionChanged -= OnSelectionChanged; }
    }

    private void TourStop_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(TourStopsList, source) is ListBoxItem { DataContext: TourStop stop })
            JumpToListCell(stop.X, stop.Z);
    }

    private void TourStop_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is Button || TourStopsList.SelectedItem is not TourStop stop) return;
        JumpToListCell(stop.X, stop.Z);
        e.Handled = true;
    }

    private async Task TeleportToIssueAsync(ValidationIssue issue)
    {
        if (!_vm.CanTeleportIssues || _world is not { } world || !CanUseGameLink(world) ||
            _issueStepper.StopFor(issue)?.StandingCell is not { } standing ||
            TeleportCommand.CoordinatesForCell(world, standing.X, standing.Z) is not { } target) return;

        var selected = IssuesList.SelectedItem as ValidationIssue;
        bool selectionChanged = false;
        void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.AddedItems.Count == 0 || ReferenceEquals(e.AddedItems[0], selected)) return;
            // Validate can replace the selected row with an equal result.
            if (!Equals(e.AddedItems[0], selected) || _vm.Issues.Any(row => ReferenceEquals(row, selected)))
                selectionChanged = true;
        }
        IssuesList.SelectionChanged += OnSelectionChanged;
        try
        {
            await RunGameLinkActionAsync(world, target.X, target.Z, standing.Facing, issue: issue, onTeleported: () =>
            {
                if (!selectionChanged) SelectIssueRow(issue);
            }, isCurrentStop: () => !ShowingGameTour);
        }
        finally { IssuesList.SelectionChanged -= OnSelectionChanged; }
    }

    private void IssueHotkeys_Click(object sender, RoutedEventArgs e)
    {
        if (IssueHotkeysCheck.IsChecked != true)
        {
            StopIssueHotkeys();
            return;
        }

        if (PresentationSource.FromVisual(this) is HwndSource source &&
            RegisterHotKey(source.Handle, PreviousIssueHotkey, IssueHotkeyModifiers, (uint)KeyInterop.VirtualKeyFromKey(Key.Left)))
        {
            if (RegisterHotKey(source.Handle, NextIssueHotkey, IssueHotkeyModifiers, (uint)KeyInterop.VirtualKeyFromKey(Key.Right)))
            {
                source.AddHook(IssueHotkeyHook);
                _issueHotkeySource = source;
                return;
            }
            UnregisterHotKey(source.Handle, PreviousIssueHotkey);
        }

        IssueHotkeysCheck.IsChecked = false;
        _vm.Report("Could not enable the in-game shortcuts. You can still use the Teleport buttons.", MessageKind.Warning);
    }

    private void StopIssueHotkeys()
    {
        if (_issueHotkeySource is { IsDisposed: false } source)
        {
            source.RemoveHook(IssueHotkeyHook);
            UnregisterHotKey(source.Handle, PreviousIssueHotkey);
            UnregisterHotKey(source.Handle, NextIssueHotkey);
        }
        _issueHotkeySource = null;
        IssueHotkeysCheck.IsChecked = false;
    }

    private IntPtr IssueHotkeyHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != HotkeyMessage) return IntPtr.Zero;
        int id = wParam.ToInt32();
        if (id is not (PreviousIssueHotkey or NextIssueHotkey)) return IntPtr.Zero;
        handled = true;
        // Run outside the native hook, since a step can show a modal dialog.
        _ = Dispatcher.InvokeAsync(new Action(async () =>
        {
            if (_issueHotkeySource is { IsDisposed: false } source && IsWindowEnabled(source.Handle) &&
                GameWindow.IsGameOrEditorInForeground())
                await StepShownListAsync(next: id == NextIssueHotkey);
        }));
        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);
}
