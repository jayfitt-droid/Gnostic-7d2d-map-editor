using System.Windows;
using System.Windows.Input;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class PoiCompatibilityDialog : Window
{
    public bool Replace { get; private set; }

    public PoiCompatibilityDialog(IReadOnlyList<MissingPoi> missing)
    {
        InitializeComponent();
        MissingList.Text = string.Join(Environment.NewLine, missing.Select(poi => poi.Replacement is { } replacement
            ? $"{poi.Name} ({poi.Count:N0}) -> {replacement.Name}"
            : $"{poi.Name} ({poi.Count:N0}) - no similar {(poi.IsTrader ? "trader" : "POI")}"));
        ReplaceButton.IsEnabled = missing.Any(poi => poi.Replacement is not null);
        Loaded += (_, _) => CancelButton.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Enter && ReplaceButton.IsKeyboardFocusWithin) e.Handled = true;
    }

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        Replace = true;
        DialogResult = true;
    }

    private void Export_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
