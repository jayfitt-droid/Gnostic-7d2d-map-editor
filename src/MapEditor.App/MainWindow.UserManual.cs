using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using MapEditor.Core;
using MapEditor.Core.GameLink;

namespace MapEditor.App;

public partial class MainWindow
{
    private void UserManual_Click(object sender, RoutedEventArgs e)
    {
        var heading = (sender as FrameworkElement)?.Tag as string;
        OpenBrowser(this, UserManual.Url(Updates.Version, heading), "User Manual");
    }

    internal void OpenGameLinkDownloadPage(Window owner) =>
        OpenBrowser(owner, GameLinkInstallation.DownloadPage(Updates.Version), "Game Link");

    private static void OpenReleaseNotes(Window owner) =>
        OpenBrowser(owner, UserManual.ReleaseNotesUrl(Updates.Version), "Release Notes");

    private static void OpenBrowser(Window owner, string url, string title)
    {
        try
        {
            using var browser = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            ThemedMessageBox.Show(owner, $"Could not open your web browser. Open this address:\n\n{url}",
                title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
