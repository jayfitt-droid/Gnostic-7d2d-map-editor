using System.Windows;
using System.Windows.Controls;

namespace MapEditor.App;

public partial class WorldStatsPanel : UserControl
{
    public WorldStatsPanel() => InitializeComponent();

    public event RoutedEventHandler? ChangeGameFolder;

    private void ChangeGameFolder_Click(object sender, RoutedEventArgs e) => ChangeGameFolder?.Invoke(sender, e);
}
