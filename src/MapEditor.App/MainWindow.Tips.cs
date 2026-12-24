using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using MapEditor.Core.Messages;

namespace MapEditor.App;

public partial class MainWindow
{
    private bool _tipsOpened;

    private static bool IsSmokeTest => Environment.GetCommandLineArgs().Contains("--smoke-test", StringComparer.OrdinalIgnoreCase);

    private async Task OfferStartupTipAsync()
    {
        if (!_settings.ShowTipsAtStart || IsSmokeTest || !Environment.UserInteractive) return;

        try
        {
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            if (!CanShowStartupTip()) return;

            // Game data can still be loading and might open the prefab source prompt.
            await _gameDataLoad;
            if (CanShowStartupTip()) ShowTips();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportTipError(ex);
        }
    }

    private bool CanShowStartupTip()
    {
        var activity = _documentController.Activity;
        return IsLoaded && IsVisible && _settings.ShowTipsAtStart && !_tipsOpened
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
            _tipsOpened = true;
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
