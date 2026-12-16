using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using MapEditor.Core;

namespace MapEditor.App;

public partial class MainWindow
{
    private void UserManual_Click(object sender, RoutedEventArgs e)
    {
        var heading = (sender as FrameworkElement)?.Tag as string;
        OpenBrowser(UserManual.Url(Updates.Version, heading));
    }

    private void OpenBrowser(string url)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ThemedMessageBox.Show(this, $"Could not open your web browser. Open this address:\n\n{url}",
                "User manual", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
