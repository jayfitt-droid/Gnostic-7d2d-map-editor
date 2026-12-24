using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using MapEditor.Core.Messages;

namespace MapEditor.App;

/// <summary>Rebuilds the runs when a recycled row gets a different message.</summary>
public static class MessageText
{
    public static readonly DependencyProperty LineProperty = DependencyProperty.RegisterAttached(
        "Line", typeof(MessageLine), typeof(MessageText), new PropertyMetadata(null, OnLineChanged));

    public static MessageLine? GetLine(DependencyObject element) => (MessageLine?)element.GetValue(LineProperty);

    public static void SetLine(DependencyObject element, MessageLine? value) => element.SetValue(LineProperty, value);

    private static void OnLineChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not TextBlock text) return;
        var line = e.NewValue as MessageLine;
        // Set the plain text for UI Automation before replacing the runs.
        text.Text = line?.Text ?? "";
        text.Inlines.Clear();
        if (line is null) return;

        foreach (var (part, isName) in line.TextParts())
            text.Inlines.Add(new Run(part) { FontWeight = isName ? FontWeights.SemiBold : FontWeights.Normal });
    }
}
