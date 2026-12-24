using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using MapEditor.Core.Tips;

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

    /// <summary>A plain or bold part of a tip or a What's new card, for secondary text.</summary>
    internal static Run TextRun(TipPart part)
    {
        var run = new Run(part.Text);
        if (part.Kind != TipPartKind.Bold) return run;
        run.FontWeight = FontWeights.SemiBold;
        run.SetResourceReference(TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
        return run;
    }

    /// <summary>Copies the text when the key is Ctrl+C.</summary>
    internal static void CopyOnCtrlC(KeyEventArgs e, string text)
    {
        if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control) return;
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is busy.
        }
        e.Handled = true;
    }

    internal static void ScrollOuterAtBoundary(ScrollViewer inner, ScrollViewer outer, MouseWheelEventArgs e)
    {
        if (e.Delta > 0 ? inner.VerticalOffset > 0 : inner.VerticalOffset < inner.ScrollableHeight) return;
        outer.ScrollToVerticalOffset(outer.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }
}
