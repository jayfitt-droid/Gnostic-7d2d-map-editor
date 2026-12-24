using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using MapEditor.Core.Messages;
using MapEditor.Core.Tips;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>Set when a quick tip or What's new opens, so the start-up offer never shows a second one.</summary>
    private bool _tipsOrNewsOpened;

    private static bool IsSmokeTest => Environment.GetCommandLineArgs().Contains("--smoke-test", StringComparer.OrdinalIgnoreCase);

    private StartupDialog NextStartupDialog => WhatsNew.AtStart(_settings.WhatsNewSeen, _settings.ShowTipsAtStart);

    private async Task OfferStartupDialogAsync()
    {
        if (NextStartupDialog == StartupDialog.None || IsSmokeTest || !Environment.UserInteractive) return;

        try
        {
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            if (!CanShowStartupDialog()) return;

            // Game data can still be loading and might open the prefab source prompt.
            await _gameDataLoad;
            if (!CanShowStartupDialog()) return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (NextStartupDialog == StartupDialog.WhatsNew) ReportWhatsNewError(ex);
            else ReportTipError(ex);
            return;
        }

        if (NextStartupDialog == StartupDialog.WhatsNew) ShowWhatsNew();
        else ShowTips();
    }

    private bool CanShowStartupDialog()
    {
        var activity = _documentController.Activity;
        return IsLoaded && IsVisible && NextStartupDialog != StartupDialog.None && !_tipsOrNewsOpened
            && !activity.HasWorld && !activity.OpeningOrBusy && !activity.LandMode
            && !activity.ClosePending && !activity.ConfirmingClose && !activity.CloseConfirmed
            && IsWindowEnabled(new WindowInteropHelper(this).Handle)
            && !Application.Current.Windows.OfType<Window>().Any(window => window != this && window.IsVisible);
    }

    private void QuickTips_Click(object sender, RoutedEventArgs e) => ShowTips();

    private void ShowTips()
    {
        try
        {
            var dialog = new TipsDialog(_vm.IsModernTheme, _settings.ShowTipsAtStart, _settings.NextTip,
                SetShowTipsAtStart, SaveNextTip) { Owner = this };
            _tipsOrNewsOpened = true;
            dialog.ShowDialog();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportTipError(ex);
        }
    }

    private void ReportTipError(Exception ex)
    {
        App.LogError(ex);
        _vm.Report("Couldn't show a quick tip. Details are in crash.log.", MessageKind.Warning);
    }

    internal void SetShowTipsAtStart(bool enabled)
    {
        _settings.ShowTipsAtStart = enabled;
        if (!_settings.Save()) _vm.Report("Couldn't save the quick tips setting. Details are in crash.log.", MessageKind.Warning);
    }

    private void SaveNextTip(int nextTip)
    {
        _settings.NextTip = nextTip;
        if (!_settings.Save()) _vm.Report("Couldn't save the next quick tip. Details are in crash.log.", MessageKind.Warning);
    }
}
