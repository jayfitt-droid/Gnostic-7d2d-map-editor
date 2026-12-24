using System.Windows;
using MapEditor.Core.Messages;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class MainWindow
{
    private void WhatsNew_Click(object sender, RoutedEventArgs e) => ShowWhatsNew();

    private void ShowWhatsNew()
    {
        WhatsNewDialog dialog;
        try
        {
            dialog = new WhatsNewDialog(_vm.IsModernTheme, () => BackupCommand.CanExecute(null, this),
                MarkWhatsNewSeen, OpenReleaseNotes) { Owner = this };
            _tipsOrNewsOpened = true;
            dialog.ShowDialog();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportWhatsNewError(ex);
            return;
        }
        if (dialog.BackUpRequested) BackupCommand.Execute(null, this);
    }

    private void ReportWhatsNewError(Exception ex)
    {
        App.LogError(ex);
        _vm.Report("Couldn't show What's new. Details are in crash.log.", MessageKind.Warning);
    }

    private void MarkWhatsNewSeen()
    {
        int seen = WhatsNew.MarkSeen(_settings.WhatsNewSeen);
        if (seen == _settings.WhatsNewSeen) return;
        _settings.WhatsNewSeen = seen;
        if (!_settings.Save()) _vm.Report("Couldn't save that What's new was shown. Details are in crash.log.", MessageKind.Warning);
    }
}
