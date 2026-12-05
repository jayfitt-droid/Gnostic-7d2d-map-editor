using System.IO;
using System.Windows;
using MapEditor.Core.Messages;

namespace MapEditor.App;

public partial class MainWindow
{
    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsUpdateRunning) return;
        _vm.IsUpdateRunning = true;
        try
        {
            var result = await Updates.CheckAsync(_settings);
            if (result.Update is null)
            {
                ThemedMessageBox.Show(this, result.Message, "Check for Updates", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (ThemedMessageBox.Show(this, result.Message + "\n\nInstall it now? The editor restarts.", "Check for Updates",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            await InstallUpdateAsync(result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            App.LogError(ex);
            _vm.Report("Update failed: " + ex.Message, MessageKind.Error);
        }
        finally
        {
            _vm.IsUpdateRunning = false;
        }
    }

    /// <summary>
    /// Installs a found update. The caller holds <see cref="MainViewModel.IsUpdateRunning"/>. The close is confirmed and
    /// the recovery copy deleted only after the download is complete, so a failure leaves the editor as it was.
    /// </summary>
    private async Task InstallUpdateAsync(Updates.Result result)
    {
        if (!_documentController.Activity.CanInstallUpdate || !IsVisible)
        {
            _vm.Status = "The editor is busy or closing. Try the update again when the editor is idle.";
            return;
        }
        if (_vm.IsLandMode && !ConfirmDiscardLand()) return;
        if (!_newLandWorld && !await _documentController.ConfirmDiscardAsync()) return;
        _vm.Status = "Downloading the update...";
        _vm.IsBusy = true;
        try
        {
            await Updates.DownloadAsync(result);
            if (_vm.IsLandMode) CancelLand();
            _documentController.CloseConfirmed = true;
            SaveStateForExit("The editor is restarting.");
            Updates.Restart(result);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _documentController.CloseConfirmed = false;
            if (ex is not (System.Net.Http.HttpRequestException or IOException)) App.LogError(ex);
            _vm.Report("Update failed: " + ex.Message, MessageKind.Error);
        }
        finally
        {
            _vm.IsBusy = false;
        }
    }

    private void CheckUpdatesAtStart_Click(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdatesAtStart = CheckUpdatesAtStartItem.IsChecked;
        if (!_settings.Save()) _vm.Report("Couldn't save the update setting. Details are in crash.log.", MessageKind.Warning);
    }

    /// <summary>Offers an update after start-up work has finished.</summary>
    private async Task CheckUpdatesAtStartupAsync()
    {
        if (_vm.IsUpdateRunning) return;
        _vm.IsUpdateRunning = true;
        try
        {
            Updates.Result result;
            try
            {
                result = await Updates.CheckAsync(_settings);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                App.LogError(ex);
                return;
            }
            if (result.Update is null) return;

            await _gameDataLoad;
            // A project can also be opened (or its Open dialog shown) while the update check is in progress.
            while (_documentController.Activity.OpeningOrBusy) await Task.Delay(250);
            var activity = _documentController.Activity;
            if (!IsVisible || activity.ClosePending || activity.ConfirmingClose || !_settings.CheckForUpdatesAtStart) return;

            _vm.Status = result.Message + " Use Help > Check for Updates to install it.";
            if (ThemedMessageBox.Show(this, result.Message + "\n\nInstall it now? The editor restarts.", "Check for Updates",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, labels: ["Install", "Later"]) == MessageBoxResult.Yes)
                await InstallUpdateAsync(result);
        }
        finally
        {
            _vm.IsUpdateRunning = false;
        }
    }
}
