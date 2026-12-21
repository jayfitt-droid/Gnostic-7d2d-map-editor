using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MapEditor.Core.Layout;

namespace MapEditor.App;

/// <summary>The tool panel's lists of colours and names (#774).</summary>
public partial class MainWindow
{
    private void ToolList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var list = (ListBox)sender;
        // Ctrl+click takes a ListBox's pick away: put it back. A refill takes the row away too, and is left alone.
        if (list.SelectedItem is null && e.RemovedItems.Count > 0 && list.Items.Contains(e.RemovedItems[0]))
            list.SelectedItem = e.RemovedItems[0];
        else RevealSelectedRow(list);
    }

    private void ToolList_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => RevealSelectedRow((ListBox)sender);

    /// <summary>
    /// Scrolls the list to its pick. ScrollIntoView would scroll the whole tool panel as well, so this moves only the list.
    /// </summary>
    private void RevealSelectedRow(ListBox list) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (!list.IsVisible || list.SelectedItem is null
            || list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is not FrameworkElement row
            || list.Template.FindName("Scroll", list) is not ScrollViewer { Content: UIElement rows } scroll) return;
        double top = row.TranslatePoint(default, rows).Y, bottom = top + row.ActualHeight;
        if (top < scroll.VerticalOffset) scroll.ScrollToVerticalOffset(top);
        else if (bottom > scroll.VerticalOffset + scroll.ViewportHeight) scroll.ScrollToVerticalOffset(bottom - scroll.ViewportHeight);
    });

    /// <summary>The scroll bar is drawn over the rows: keep the check mark clear of it.</summary>
    private void ToolList_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var list = (ListBox)sender;
        var padding = new Thickness(3, 3, e.ExtentHeight > e.ViewportHeight ? 13 : 3, 3);
        if (list.Padding != padding) list.Padding = padding;
    }

    /// <summary>A ListBox keeps the wheel even when it can't scroll; hand it on to the tool panel then.</summary>
    private void ToolList_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var list = (ListBox)sender;
        if (list.Template.FindName("Scroll", list) is not ScrollViewer scroll
            || ListWheel.ListTakes(scroll.VerticalOffset, scroll.ScrollableHeight, e.Delta)
            || VisualTreeHelper.GetParent(list) is not UIElement parent) return;
        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = MouseWheelEvent, Source = list });
    }
}
