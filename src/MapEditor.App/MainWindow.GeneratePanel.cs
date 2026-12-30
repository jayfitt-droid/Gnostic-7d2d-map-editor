using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.Core.Layout;

namespace MapEditor.App;

public partial class MainWindow
{
    private const double ShortGeneratePanelHeight = 560;
    private const double CompactGeneratePanelHeight = 340;
    private bool _sectionsAutoClosed;
    private (double Height, bool WorldSettings, bool KeepAreas, bool HasKeepAreas) _lastGeneratePanelLayout;

    private void GeneratePanel_LayoutUpdated(object? sender, EventArgs e)
    {
        if (GeneratePanel is not { IsVisible: true, IsEnabled: true } || KeepAreaList is null) return;
        // The content can be taller than the visible slot when the window shrinks.
        double height = LayoutInformation.GetLayoutSlot(GeneratePanel).Height
            - GeneratePanel.Margin.Top - GeneratePanel.Margin.Bottom;
        // LayoutUpdated fires for every layout pass in the window: only act when the panel's height or an open section changed.
        var layout = (Height: height, WorldSettings: WorldSettingsToggle.IsChecked == true, KeepAreas: KeepAreasToggle.IsChecked == true,
            HasKeepAreas: _vm.Generate.HasKeepAreas);
        if (height <= 0 || layout == _lastGeneratePanelLayout) return;
        _lastGeneratePanelLayout = layout;
        bool compact = height < CompactGeneratePanelHeight;
        if (GeneratePanel.Tag is not bool wasCompact || wasCompact != compact)
            GeneratePanel.Tag = compact;
        // Keep some room for stage settings even when the user reopens the sections above them.
        (WorldSettingsBody.MaxHeight, KeepAreaList.MaxHeight) =
            GeneratePanelHeight.Largest(height, layout.WorldSettings, layout.KeepAreas, layout.HasKeepAreas);
        if (height >= ShortGeneratePanelHeight || _sectionsAutoClosed) return;
        _sectionsAutoClosed = true;
        WorldSettingsToggle.IsChecked = KeepAreasToggle.IsChecked = false;
    }

    private void StageSelector_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox list || e.OriginalSource is not ListBoxItem current ||
            Keyboard.Modifiers != ModifierKeys.None) return;

        int index = list.Items.IndexOf(current);
        int next = e.Key switch
        {
            Key.Left when index % 2 == 1 => index - 1,
            Key.Right when index % 2 == 0 => index + 1,
            Key.Up when index >= 2 => index - 2,
            Key.Down when index + 2 < list.Items.Count => index + 2,
            Key.Left or Key.Right or Key.Up or Key.Down or Key.Enter or Key.Space => index,
            _ => -1,
        };
        if (next < 0) return;
        var item = (ListBoxItem)list.Items[next];
        item.IsSelected = true;
        item.Focus();
        e.Handled = true;
    }

    private void StageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedIndex: -1 } selector && e.RemovedItems.Count > 0)
            selector.SetCurrentValue(Selector.SelectedValueProperty, _vm.Generate.OpenStage);
    }

    private void StageHelp_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: FrameworkElement help })
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (help.IsVisible) help.BringIntoView();
            });
    }

    private void MoreStageActions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void MoreStageActions_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter && !(e.Key == Key.System && e.SystemKey == Key.Down &&
            Keyboard.Modifiers == ModifierKeys.Alt)) return;
        MoreStageActions_Click(sender, e);
        e.Handled = true;
    }

    private void SettingsGroupHeader_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not ToggleButton header) return;
        if (!e.IsRepeat) header.SetCurrentValue(ToggleButton.IsCheckedProperty, header.IsChecked != true);
        e.Handled = true;
    }

    private void SettingsSegments_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) ||
            sender is not Panel panel || e.OriginalSource is not RadioButton current ||
            Keyboard.Modifiers != ModifierKeys.None) return;
        var next = (RadioButton)panel.Children[ReferenceEquals(panel.Children[0], current) ? 1 : 0];
        if (next.Focus()) next.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        e.Handled = true;
    }

    private void TownSettingsScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, sender)) UpdateTownTableHeader();
    }

    private void TownTable_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateTownTableHeader();

    private void TownRows_RequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is not FrameworkElement target || TownTableHeader.ActualHeight <= 0) return;
        Rect bounds = e.TargetRect.IsEmpty ? new Rect(target.RenderSize) : e.TargetRect;
        if (bounds.Top < 0) return;
        // Reserve the heading's height above the focused row when the ScrollViewer brings it into view.
        e.Handled = true;
        double headerHeight = TownTableHeader.ActualHeight;
        target.BringIntoView(new Rect(bounds.X, bounds.Y - headerHeight, bounds.Width, bounds.Height + headerHeight));
    }

    private void UpdateTownTableHeader()
    {
        if (TownTable is not { IsVisible: true } || !TownSettingsScroll.IsAncestorOf(TownTable)) return;
        double top = TownTable.TranslatePoint(new Point(), TownSettingsScroll).Y;
        double limit = Math.Max(0, TownTable.ActualHeight - TownTableHeader.ActualHeight);
        TownTableHeaderOffset.Y = Math.Clamp(-top, 0, limit);
    }
}
