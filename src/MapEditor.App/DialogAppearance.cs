using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MapEditor.App;

public static class DialogAppearance
{
    public static readonly DependencyProperty IsModernThemeProperty = DependencyProperty.RegisterAttached(
        "IsModernTheme", typeof(bool), typeof(DialogAppearance),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.Inherits));

    public static bool GetIsModernTheme(DependencyObject element) => (bool)element.GetValue(IsModernThemeProperty);

    public static void SetIsModernTheme(DependencyObject element, bool value) => element.SetValue(IsModernThemeProperty, value);

    public static readonly DependencyProperty HighlightCheckedRowProperty = DependencyProperty.RegisterAttached(
        "HighlightCheckedRow", typeof(bool), typeof(DialogAppearance), new PropertyMetadata(false));

    public static bool GetHighlightCheckedRow(DependencyObject element) => (bool)element.GetValue(HighlightCheckedRowProperty);

    public static void SetHighlightCheckedRow(DependencyObject element, bool value) => element.SetValue(HighlightCheckedRowProperty, value);

    internal static void ScrollOuterAtBoundary(ScrollViewer inner, ScrollViewer outer, MouseWheelEventArgs e)
    {
        if (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight) return;
        outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }
}
