using System.Windows;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    private bool _rebuildWaitActive;
    private string? _rebuildResultStatus;
    private bool ShowingRebuildResult => _rebuildResultStatus is not null && _vm.Status == _rebuildResultStatus;

    private async Task<(GameLinkStatus? Status, GameLinkError Error)> ReadExportGameStatusAsync()
    {
        if (_gameLinkActionRunning) return (null, GameLinkError.NoReply);

        BeginPlaytestAction();
        _vm.IsBusy = true;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1.25));
        try
        {
            var reply = await _gameLink.GetStatusAsync(deadline.Token);
            ShowGameLinkStatus(reply.Status, reply.Error);
            return (reply.Status, reply.Error);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            ShowGameLinkStatus(null);
            return (null, GameLinkError.NoReply);
        }
        finally
        {
            _vm.IsBusy = false;
            EndPlaytestAction();
            CloseIfWaiting();
        }
    }

    private async Task<GameLinkStatus?> PrepareRebuildExportAsync(string folder, World world, GameInstall install,
        GameLinkStatus initial, int radius)
    {
        if (_gameLinkActionRunning)
        {
            _vm.Status = "A Game Link request is already in progress.";
            return null;
        }

        BeginPlaytestAction();
        _vm.IsBusy = true;
        try
        {
            _vm.Status = "Checking the game...";
            var currentReply = await _gameLink.GetStatusAsync();
            var current = currentReply.Status;
            ShowGameLinkStatus(current, currentReply.Error);
            if (_closeWhenIdle) return null;
            if (current is null && GameLinkWorld.IsModMismatch(currentReply.Error))
            {
                _vm.Report(GameLinkErrorText(currentReply.Error), MessageKind.Error);
                return null;
            }
            if (GameLinkRebuild.UnavailableReason(folder, install, current, GameLinkExportFolder, ExportHasChanges,
                currentReply.Error) is { } unavailable)
            {
                _vm.Status = "Export cancelled. " + unavailable;
                return null;
            }
            if (current is not { Player: { } player } || !GameLinkRebuild.IsSameSave(initial, current))
            {
                _vm.Status = "Export cancelled. The game changed saves.";
                return null;
            }

            _vm.Status = "Calculating the rebuild area...";
            var library = _vm.Prefabs;
            GameLinkRebuildArea.Summary summary;
            try
            {
                summary = await Task.Run(() => GameLinkRebuild.SummarizeExport(folder, world, library, player, radius,
                    _loadedLayouts.Read(folder)));
            }
            catch (Exception ex) when (IsBadInput(ex))
            {
                _vm.Report("Export cancelled. Could not calculate the rebuild area.", MessageKind.Error);
                if (!_closeWhenIdle)
                    ThemedMessageBox.Show(this, ex.Message, "Rebuild the area around the player",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            if (_closeWhenIdle) return null;

            var warning = GameLinkRebuild.Warning(current, summary, radius);
            if (ThemedMessageBox.Show(this, warning.Text, "Rebuild the area around the player",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning,
                defaultResult: warning.CancelIsDefault ? MessageBoxResult.Cancel : MessageBoxResult.OK) != MessageBoxResult.OK)
            {
                _vm.Status = "Export cancelled.";
                return null;
            }
            _vm.Status = "Checking the game...";
            var confirmReply = await _gameLink.GetStatusAsync();
            var confirmed = confirmReply.Status;
            ShowGameLinkStatus(confirmed, confirmReply.Error);
            if (_closeWhenIdle) return null;
            if (confirmed is null && GameLinkWorld.IsModMismatch(confirmReply.Error))
            {
                _vm.Report(GameLinkErrorText(confirmReply.Error), MessageKind.Error);
                return null;
            }
            if (GameLinkRebuild.UnavailableReason(folder, install, confirmed) is { } reason)
            {
                _vm.Status = "Export cancelled. " + reason;
                return null;
            }
            if (!GameLinkRebuild.IsSameSave(current, confirmed!))
            {
                _vm.Status = "Export cancelled. The game changed saves.";
                return null;
            }
            return await LeaveForExportAsync(current.Save) == true ? current : null;
        }
        finally
        {
            _vm.IsBusy = false;
            EndPlaytestAction();
            CloseIfWaiting();
        }
    }

    private void StartRebuild(GameLinkStatus target, int radius, string exportFolder) =>
        StartExportGameWait(wait => RebuildAreaAsync(target, radius, exportFolder, wait));

    private async Task RebuildAreaAsync(GameLinkStatus target, int radius, string exportFolder,
        CancellationTokenSource wait)
    {
        string rebuilding = $"Rebuilding around the player in '{target.Save}'... Press Shift-Esc to stop waiting.";
        _vm.Status = rebuilding;
        _rebuildWaitActive = true;
        try
        {
            var reply = await _gameLink.RebuildAsync(target.World, target.Save, target.Player!, radius, wait.Token);
            if (reply.OperationId is not { } id)
            {
                _vm.Report("World exported. Could not start the rebuild. " + (reply.Message ?? GameLinkErrorText(reply.Error)), MessageKind.Warning);
                return;
            }

            var (result, _) = await PollPlaytestAsync(
                (status, expired) => GameLinkRebuild.Wait(status, target.World, target.Save, id, expired), wait.Token);
            wait.Token.ThrowIfCancellationRequested();
            // The game loaded the folder's current files, so it holds no older layout (#245).
            if (result.State == GameLinkWaitState.Rebuilt) _loadedLayouts.Forget(exportFolder);
            if (result is { State: GameLinkWaitState.Failed, Reason: "backup_failed" })
            {
                _vm.Report($"Could not make a backup of '{target.Save}'. Nothing was rebuilt. The game is at the main menu: " +
                    "continue the save from there. See the game log.", MessageKind.Error);
                return;
            }
            // The full folder: the status bar shows the whole line when you point to it, and the Messages panel keeps it.
            string backup = result.Backup.Length > 0 ? $" Backup of the save: {result.Backup}" : "";
            _vm.Status = result switch
            {
                { State: GameLinkWaitState.Rebuilt, Chunks: > 0 } =>
                    $"Rebuilt {result.Chunks:N0} chunks around the player in '{target.Save}'.",
                { State: GameLinkWaitState.Rebuilt } => $"Rebuilt the area around the player in '{target.Save}'.",
                { State: GameLinkWaitState.Blocked } =>
                    $"The game could not continue '{target.Save}'. Check the game's Continue screen.",
                { State: GameLinkWaitState.Failed, Reason: "reset_failed" } =>
                    $"The game could not complete the chunk reset in '{target.Save}'. See the game log.",
                { State: GameLinkWaitState.Failed, Reason: not "timeout" } => PlaytestFailure(result.Reason),
                _ => $"The game did not report the rebuild in '{target.Save}' complete in time.",
            } + backup;
            if (result.State == GameLinkWaitState.Rebuilt) GameWindow.TryActivate();
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            if (_vm.Status == rebuilding) _vm.Status = "Stopped waiting for the game.";
        }
        catch (Exception ex) when (IsBadInput(ex) || ex is InvalidOperationException)
        {
            _vm.Report($"Could not rebuild the area in '{target.Save}'. {ex.Message}", MessageKind.Error);
        }
        finally
        {
            _rebuildResultStatus = _vm.Status;
            _rebuildWaitActive = false;
            _openInGameWait = null;
            wait.Dispose();
            EndPlaytestAction();
        }
    }
}
