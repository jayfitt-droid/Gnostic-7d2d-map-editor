using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MapEditor.Core.Ops;

namespace MapEditor.App;

/// <summary>
/// Picks a replacement for each prefab of a placed group that the game folder lacks (#859). The buttons have no access
/// keys: WPF fires one without Alt when a button has the focus.
/// </summary>
public partial class ReplaceMissingDialog : Window
{
    private readonly IReadOnlyList<MissingPieceRow> _rows;

    /// <summary>The missing prefabs with the picked replacement. Those left as they are aren't in it.</summary>
    public IReadOnlyList<MissingPoi> Picked =>
        [.. _rows.Where(row => row.Selected.Prefab is not null).Select(row => row.Missing with { Replacement = row.Selected.Prefab })];

    public ReplaceMissingDialog(string groupName, IReadOnlyList<MissingPieceRow> rows, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        _rows = rows;
        Banner.Subtitle = $"These prefabs in {groupName} are missing from the selected game folder.";
        Rows.ItemsSource = rows;
        UpdateReplaceButton();
        Loaded += (_, _) => (ReplaceButton.IsEnabled ? ReplaceButton : CancelButton).Focus();
    }

    private void Choice_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateReplaceButton();

    // The wheel over a closed drop-down would change the pick instead of scrolling the rows.
    private void Choice_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (((ComboBox)sender).IsDropDownOpen) return;
        RowsScroll.ScrollToVerticalOffset(RowsScroll.VerticalOffset - e.Delta / 3.0);
        e.Handled = true;
    }

    private void UpdateReplaceButton() => ReplaceButton.IsEnabled = _rows.Any(row => row.Selected.Prefab is not null);

    private void Replace_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
