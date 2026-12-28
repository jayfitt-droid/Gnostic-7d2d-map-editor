using System.IO;
using System.Windows;
using MapEditor.Core.IO;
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
                await WhenReadyAsync(activity => !activity.DialogOpen && !activity.ConfirmingClose, () =>
                {
                    ThemedMessageBox.Show(this, result.Message, "Check for Updates", MessageBoxButton.OK, MessageBoxImage.Information);
                    return Task.CompletedTask;
                });
                return;
            }
            if (!_documentController.Activity.CanAskToUpdate)
                _vm.Status = "An update is available. The editor asks about it when the current work is done and no window is open.";
            await WhenReadyAsync(activity => activity.CanAskToUpdate, () => AskAndInstallAsync(result));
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
    /// Waits until <paramref name="ready"/> allows it, then runs <paramref name="action"/>. Does nothing if the editor is
    /// closing. The action starts right after the check: if the caller awaited this and then asked, a dialog could open
    /// in between.
    /// </summary>
    private async Task WhenReadyAsync(Func<DocumentActivity, bool> ready, Func<Task> action)
    {
        while (true)
        {
            var activity = _documentController.Activity;
            if (!IsVisible || activity.ClosePending || activity.CloseConfirmed) return;
            if (ready(activity)) break;
            await Task.Delay(250);
        }
        await action();
    }

    private async Task AskAndInstallAsync(Updates.Result found)
    {
        if (ThemedMessageBox.Show(this, found.Message, "Check for Updates", MessageBoxButton.YesNo, MessageBoxImage.Question,
            ["Install", "Later"]) == MessageBoxResult.Yes) await InstallUpdateAsync(found);
    }

    /// <summary>
    /// Installs a found update. The caller holds <see cref="MainViewModel.IsUpdateRunning"/>. The close is confirmed and
    /// the recovery copy deleted only after the download is complete, so a failure leaves the editor as it was. The
    /// restart waits for an open dialog, because Package Maps and others also work during the download.
    /// </summary>
    private async Task InstallUpdateAsync(Updates.Result result)
    {
        if (!_documentController.Activity.CanInstallUpdate || !IsVisible)
        {
            _vm.Status = "The editor is busy or closing. Try the update again when the editor is idle.";
            return;
        }
        if (!await _documentController.ConfirmDiscardAsync(finishGesture: true)) return;
        // The user can close the editor while the save runs.
        if (_documentController.ClosePending) return;
        _vm.Status = "Downloading the update...";
        _vm.IsBusy = true;
        try
        {
            await Updates.DownloadAsync(result);
            if (!_documentController.Activity.CanRestartToUpdate)
                _vm.Status = "The update is ready. The editor restarts when the open window is closed and the work in progress is done.";
            while (!_documentController.Activity.CanRestartToUpdate) await Task.Delay(250);
            _documentController.CloseConfirmed = true;
            // The user closed the editor meanwhile: it closes when the busy state ends below, and doesn't start again.
            if (_documentController.ClosePending) return;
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
            // The user can open a dialog or a project, or start to draw, while the update check is in progress (#960).
            await WhenReadyAsync(activity => activity.CanAskToUpdate, async () =>
            {
                if (!_settings.CheckForUpdatesAtStart) return;
                _vm.Status = result.Message.Line + " Use Help > Check for Updates to install it.";
                await AskAndInstallAsync(result);
            });
        }
        finally
        {
            _vm.IsUpdateRunning = false;
        }
    }
}
