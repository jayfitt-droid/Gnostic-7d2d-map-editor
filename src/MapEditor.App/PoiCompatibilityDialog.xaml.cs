using System.Windows;
using System.Windows.Input;
using MapEditor.Core.Ops;

namespace MapEditor.App;

/// <summary>
/// Asks what to do with POIs that the game folder lacks. Ctrl+C copies the whole list. Replace and Export have no access
/// keys: WPF fires one without Alt when a button has the focus.
/// </summary>
public partial class PoiCompatibilityDialog : Window
{
    private readonly IReadOnlyList<MissingPoi> _missing;

    public bool Replace { get; private set; }

    public PoiCompatibilityDialog(IReadOnlyList<MissingPoi> missing, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        _missing = missing;
        MissingList.ItemsSource = missing;
        ReplaceButton.IsEnabled = missing.Any(poi => poi.Replacement is not null);
        Loaded += (_, _) => CancelButton.Focus();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Enter && ReplaceButton.IsKeyboardFocusWithin) e.Handled = true;
        DialogAppearance.CopyOnCtrlC(e, $"{Title}\n\n{string.Join("\n", _missing.Select(poi => poi.ToText()))}");
    }

    private void Replace_Click(object sender, RoutedEventArgs e)
    {
        Replace = true;
        DialogResult = true;
    }

    private void Export_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
