using System.IO;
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

    private async Task<RebuildExport?> PrepareRebuildExportAsync(string folder, World world, GameInstall install,
        GameLinkStatus initial)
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
                currentReply.Error, f => !_rebuildPending.Read(f).IsEmpty) is { } unavailable)
            {
                _vm.Status = "Export cancelled. " + unavailable;
                return null;
            }
            if (current is not { Player: { } player } || !GameLinkRebuild.IsSameSave(initial, current))
            {
                _vm.Status = "Export cancelled. The game changed saves.";
                return null;
            }

            _vm.Status = "Finding the changed chunks...";
            var library = _vm.Prefabs;
            HashSet<(int X, int Z)> changes;
            GameLinkRebuild.RebuildArea area;
            try
            {
                (changes, area) = await Task.Run(() =>
                {
                    // This export's changes, and the chunks that earlier exports to the folder left (#311).
                    var found = GameLinkMapChanges.Find(folder, world, library,
                        () => GameInstall.SavedGamesOn(Path.GetFileName(folder), install.UserData.SavesDir).Count > 0);
                    var pending = _rebuildPending.Read(folder).In(GameLinkRebuild.Bounds(world));
                    return (found, GameLinkRebuild.ExportArea(folder, world, library, player, found.Concat(pending),
                        _loadedLayouts.Read(folder)));
                });
            }
            catch (Exception ex) when (IsBadInput(ex))
            {
                _vm.Report("Export cancelled. Could not calculate the rebuild area.", MessageKind.Error);
                if (!_closeWhenIdle)
                    ThemedMessageBox.Show(this, new("Couldn't calculate the rebuild area", "The export was cancelled.") { Box = ex.Message },
                        "Rebuild changed chunks in the open save",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                return null;
            }
            if (_closeWhenIdle) return null;
            if (area.Chunks.Count == 0)
            {
                _vm.Status = "Export cancelled. There are no map changes to rebuild in this folder.";
                return null;
            }

            var warning = GameLinkRebuild.Warning(current, area.Summary, _settings.SaveBackupsToKeep,
                install.UserData.Root);
            if (!RebuildConfirmDialog.Show(this, warning, _vm.IsModernTheme))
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
            return await LeaveForExportAsync(current.Save) == true ? new(current, area.Chunks, changes, warning.BackupsKept) : null;
        }
        finally
        {
            _vm.IsBusy = false;
            EndPlaytestAction();
            CloseIfWaiting();
        }
    }

    private void StartRebuild(RebuildExport rebuild, string exportFolder) =>
        StartExportGameWait(wait => RebuildAreaAsync(rebuild, exportFolder, wait));

    private async Task RebuildAreaAsync(RebuildExport rebuild, string exportFolder, CancellationTokenSource wait)
    {
        var target = rebuild.Target;
        string rebuilding = $"Rebuilding the changed chunks in '{target.Save}'... Press Shift-Esc to stop waiting.";
        _vm.Status = rebuilding;
        _rebuildWaitActive = true;
        try
        {
            var reply = await _gameLink.RebuildAsync(target.World, target.Save, target.Player!, rebuild.Chunks, rebuild.BackupsKept,
                target.ModVersion, wait.Token);
            if (reply.OperationId is not { } id)
            {
                _vm.Report("World exported. Could not start the rebuild. " + (reply.Message ?? GameLinkErrorText(reply.Error)), MessageKind.Warning);
                return;
            }

            var (result, _) = await PollPlaytestAsync(
                (status, expired) => GameLinkRebuild.Wait(status, target.World, target.Save, id, expired),
                wait.Token, timeout: GameLinkRebuild.WaitTimeout);
            wait.Token.ThrowIfCancellationRequested();
            // The game loaded the folder's current files, so it holds no older layout (#245), and it rebuilt the
            // chunks this rebuild sent (#311). An export during the wait can add newer chunks, so only those are
            // removed from the list. A failed or cancelled rebuild keeps the list.
            if (result.State == GameLinkWaitState.Rebuilt)
            {
                _loadedLayouts.Forget(exportFolder);
                try { _rebuildPending.Remove(exportFolder, rebuild.Chunks); }
                catch (Exception ex) when (IsWriteError(ex))
                {
                    App.LogError(ex);
                    _vm.Messages.Add("Could not update the list of changed chunks. A later rebuild can rebuild these " +
                        "chunks again.", MessageKind.Warning, nameof(RebuildAreaAsync));
                }
            }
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
                    $"Rebuilt {result.Chunks:N0} chunks in '{target.Save}'.",
                { State: GameLinkWaitState.Rebuilt } => $"Rebuilt the changed chunks in '{target.Save}'.",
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
            _vm.Report($"Could not rebuild the changed chunks in '{target.Save}'. {ex.Message}", MessageKind.Error);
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

/// <summary>
/// A rebuild the player agreed to: the save to rebuild, the chunks to send to the game, the chunks this export
/// changes, which the export adds to the folder's pending list (#311), and the backups that the warning said stay (#777).
/// </summary>
public sealed record RebuildExport(GameLinkStatus Target, IReadOnlyCollection<(int X, int Z)> Chunks,
    IReadOnlyCollection<(int X, int Z)> Changes, int BackupsKept);
