using System.Windows;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public partial class DrawLandDialog : Window
{
    internal DrawLandDialog(int? savedSize, bool isModernTheme)
    {
        DialogAppearance.SetIsModernTheme(this, isModernTheme);
        InitializeComponent();
        var sizes = NewWorldPreferences.Sizes.ToList();
        int defaultSize = new NewWorldPreferences().Size;
        int selectedIndex = sizes.IndexOf(savedSize ?? defaultSize);
        SizeBox.ItemsSource = sizes.Select(NewWorldDialog.SizeLabel).ToList();
        SizeBox.SelectedIndex = selectedIndex >= 0 ? selectedIndex : sizes.IndexOf(defaultSize);
        Loaded += (_, _) => SizeBox.Focus();
    }

    internal int Size => NewWorldPreferences.Sizes[SizeBox.SelectedIndex];

    private void StartDrawing_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
