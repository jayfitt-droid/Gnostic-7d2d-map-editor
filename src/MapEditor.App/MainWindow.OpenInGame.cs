using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    private static readonly TimeSpan PlaytestTimeout = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan PlaytestPollInterval = TimeSpan.FromSeconds(1.5);
    private CancellationTokenSource? _openInGameWait;
    private CancellationTokenSource? _leaveWait;
    private Task _openInGameTask = Task.CompletedTask;
    private string? _openInGameStatus;
    private string _openInGameCancelReason = "";
    private bool _startingNewPlaytest;

    private (int X, int Z)? PlaytestDestination(World world)
    {
        var map = Map.ScreenToMap(new Point(Map.ActualWidth / 2, Map.ActualHeight / 2));
        int x = (int)Math.Floor(map.X);
        int z = world.Size - 1 - (int)Math.Floor(map.Y);
        return TeleportCommand.CoordinatesForCell(world, x, z);
    }

    /// <summary>Returns true after leaving a save, false if there was no save to leave, or null to cancel export.</summary>
    private async Task<bool?> PreparePlaytestExportAsync(string save, bool startNew)
    {
        if (_gameLinkActionRunning)
        {
            _vm.Status = "A Game Link request is already in progress.";
            return null;
        }

        BeginPlaytestAction();
        _vm.IsBusy = true;
        _vm.Status = "Checking the game...";
        try
        {
            var reply = await _gameLink.GetStatusAsync();
            ShowGameLinkStatus(reply.Status, reply.Error);
            if (_closeWhenIdle) return null;
            if (reply.Status is null && GameLinkWorld.IsModMismatch(reply.Error))
            {
                _vm.Report(GameLinkErrorText(reply.Error), MessageKind.Error);
                return null;
            }
            if (reply.Status is not { } status) return false;
            if (status.Operation?.State is "leaving" or "opening" or "rebuilding" || status is { State: GameLinkState.Menu, Hosting: true })
            {
                _vm.Status = "The game is busy. Wait for it to finish and try the export again.";
                return null;
            }
            if (status.State == GameLinkState.Menu) return false;

            if (GameLinkReadinessError(status) is { } error)
            {
                _vm.Report(GameLinkErrorText(error), MessageKind.Error);
                return null;
            }
            if (status.Save.Length == 0)
            {
                _vm.Report("Game Link could not identify the current save. Install the mod that matches this editor.", MessageKind.Error);
                return null;
            }

            var message = startNew
                ? new MessageBoxContent("Start a new playtest save?", "The game will save ", status.Save, " and go to the main menu.")
                {
                    BoxTitle = $"Then the editor makes a backup of '{save}' and deletes it.",
                    Box = $"The game starts a new '{save}'. The playtest player starts new.",
                }
                : new MessageBoxContent("Open the playtest save?", "The game will save ", status.Save, " and go to the main menu.")
                {
                    Body = $"Then it opens '{save}'.",
                };
            if (ThemedMessageBox.Show(this, message,
                startNew ? "Start a new playtest save in the game" : "Open the playtest save in the game",
                MessageBoxButton.OKCancel, MessageBoxImage.Question,
                [startNew ? "Start new save" : "Open save", "Cancel"]) != MessageBoxResult.OK)
            {
                _vm.Status = "Export cancelled.";
                return null;
            }

            var confirmReply = await _gameLink.GetStatusAsync();
            var confirmed = confirmReply.Status;
            ShowGameLinkStatus(confirmed, confirmReply.Error);
            if (_closeWhenIdle) return null;
            if (confirmed is null)
            {
                _vm.Report(GameLinkWorld.IsModMismatch(confirmReply.Error)
                    ? GameLinkErrorText(confirmReply.Error)
                    : "Export cancelled. Game Link could not verify the current save.", MessageKind.Error);
                return null;
            }
            if (confirmed.State != GameLinkState.Ready ||
                confirmed.World != status.World || confirmed.Save != status.Save)
            {
                _vm.Status = "Export cancelled. The game changed saves.";
                return null;
            }
            return await LeaveForExportAsync(status.Save);
        }
        finally
        {
            _vm.IsBusy = false;
            EndPlaytestAction();
            CloseIfWaiting();
        }
    }

    private async Task<bool?> LeaveForExportAsync(string save)
    {
        string waiting = $"Waiting for the game to save '{save}' and return to the main menu... Press Shift-Esc to stop waiting.";
        _vm.Status = waiting;
        using var wait = new CancellationTokenSource();
        _leaveWait = wait;
        try
        {
            var leave = await _gameLink.LeaveAsync(wait.Token);
            if (leave.OperationId is not { } id)
            {
                _vm.Report(GameLinkErrorText(leave.Error), MessageKind.Error);
                return null;
            }

            var (result, _) = await PollPlaytestAsync(
                (game, expired) => GameLinkPlaytest.WaitForMenu(game, id, expired), wait.Token, stopWhenGameCloses: true);
            if (result.State == GameLinkWaitState.AtMenu) return true;
            _vm.Status = result.State switch
            {
                GameLinkWaitState.GameClosed => "The game closed. Export cancelled.",
                GameLinkWaitState.TimedOut => "Export cancelled. The game did not return to the main menu in time.",
                _ when result.Reason == "timeout" => "Export cancelled. The game did not return to the main menu in time.",
                _ => PlaytestFailure(result.Reason),
            };
            return null;
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            _vm.Status = "Export cancelled. Stopped waiting for the game.";
            return null;
        }
        finally
        {
            _leaveWait = null;
        }
    }

    /// <summary>Stops the wait for the game to save and go to the main menu, so the export does not write the world.</summary>
    private bool CancelLeaveWait()
    {
        if (_leaveWait is not { IsCancellationRequested: false } wait) return false;
        wait.Cancel();
        return true;
    }

    private void StartOpenInGame(GameInstall install, string world, string save, bool startNew, bool movePlayer,
        (int X, int Z)? destination, string exportFolder)
        => StartExportGameWait(wait => OpenInGameAsync(install, world, save, startNew, movePlayer, destination, exportFolder, wait));

    private void StartExportGameWait(Func<CancellationTokenSource, Task> run)
    {
        var wait = new CancellationTokenSource();
        _openInGameWait = wait;
        BeginPlaytestAction();
        _openInGameTask = run(wait);
    }

    private async Task OpenInGameAsync(GameInstall install, string world, string save, bool startNew, bool movePlayer,
        (int X, int Z)? destination, string exportFolder, CancellationTokenSource wait)
    {
        string arrival = destination is { } planned ? $" at {planned.X}, {planned.Z}" : "";
        string opening = $"Opening '{save}' in the game{arrival}...";
        _vm.Status = opening;
        try
        {
            string? operationId = null;
            bool launched = !GameWindow.IsRunning();
            if (launched)
            {
                if (OpenInGameStopped(save, wait.Token)) return;
                if (startNew && !await StartNewPlaytestSaveAsync(world, save, install.UserData, wait.Token)) return;
                _vm.Status = opening;
                var start = new ProcessStartInfo(Path.Combine(install.Root, "7DaysToDie.exe"))
                {
                    WorkingDirectory = install.Root,
                    UseShellExecute = false,
                };
                start.ArgumentList.Add("-LoadSaveGame=true");
                start.ArgumentList.Add("-world=" + world);
                start.ArgumentList.Add("-name=" + save);
                if (install.UserData.Source != GameUserDataSource.Default)
                    start.ArgumentList.Add("-userdatafolder=" + install.UserData.Root);
                using var game = Process.Start(start);
            }
            else
            {
                var status = await _gameLink.GetStatusAsync(wait.Token);
                ShowGameLinkStatus(status.Status, status.Error);
                if (status.Status is null && GameLinkWorld.IsModMismatch(status.Error))
                {
                    _vm.Report("The world was exported. " + GameLinkErrorText(status.Error), MessageKind.Warning);
                    return;
                }
                if (status.Status is null)
                {
                    _vm.Status = _gameLinkInstallation.WrongBuildMessage ??
                        $"The game is running without Gnostic Game Link. Close the game, or open '{world}' from the game's menu.";
                    return;
                }
                if (status.Status.State != GameLinkState.Menu)
                {
                    _vm.Status = "The world was exported. Go to the game's main menu and export again to open the playtest save.";
                    return;
                }

                if (OpenInGameStopped(save, wait.Token)) return;
                if (startNew && !await StartNewPlaytestSaveAsync(world, save, install.UserData, wait.Token)) return;
                _vm.Status = opening;
                bool create = !GameLinkPlaytest.SaveExists(install.UserData.SavesDir, world);
                var open = await _gameLink.OpenAsync(world, save, create, wait.Token);
                operationId = open.OperationId;
                if (operationId is null)
                {
                    _vm.Report(PlaytestError(open.Error), MessageKind.Error);
                    return;
                }
            }

            wait.Token.ThrowIfCancellationRequested();
            _openInGameCancelReason = destination is null ? "The game can still open the save." : "Automatic teleport cancelled.";
            _vm.Status = _openInGameStatus = (destination is null
                ? "Press Shift-Esc to stop waiting. " : "Press Shift-Esc to cancel the automatic teleport. ") + opening;

            var (result, linked) = await PollPlaytestAsync(
                (game, expired) => GameLinkPlaytest.WaitForSave(game, world, save, operationId, expired), wait.Token);
            wait.Token.ThrowIfCancellationRequested();
            // The game loaded the folder's current files, so it holds no older layout (#245).
            if (result.State == GameLinkWaitState.Teleport) _loadedLayouts.Forget(exportFolder);
            switch (result.State)
            {
                case GameLinkWaitState.Teleport when destination is { } point:
                    _openInGameStatus = null;
                    _vm.Status = $"Moving the player to {point.X}, {point.Z}...";
                    var reply = await _gameLink.TeleportAsync(point.X, point.Z, null, wait.Token);
                    wait.Token.ThrowIfCancellationRequested();
                    _vm.Status = reply.Ok
                        ? $"Opened '{save}' at {point.X}, {point.Z}."
                        : $"Could not teleport to {point.X}, {point.Z}. {GameLinkErrorText(reply.Error)}";
                    if (reply.Ok && !GameWindow.TryActivate()) _vm.Status += " Switch to the game to see the destination.";
                    break;
                case GameLinkWaitState.Teleport:
                    _vm.Status = movePlayer
                        ? $"Opened '{save}'. The centre of the map view was outside the world."
                        : $"Opened '{save}'.";
                    GameWindow.TryActivate();
                    break;
                case GameLinkWaitState.Blocked:
                    _vm.Status = BlockedPlaytestMessage(save, result.Reason);
                    break;
                case GameLinkWaitState.Failed when result.Reason != "timeout":
                    _vm.Report(PlaytestFailure(result.Reason), MessageKind.Error);
                    break;
                default:
                    _vm.Status = launched && !linked && GameWindow.IsRunning()
                        ? $"Started the game to open '{save}' without Gnostic Game Link." +
                            (destination is { } coords ? $" Teleport to {coords.X}, {coords.Z} in the game." : "")
                        : $"The game did not report '{save}' ready in time" +
                            (destination is null ? "." : $" to move the player{arrival}.");
                    break;
            }
            _playerStatusText.KeepResult(_vm.Status);
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested) { }
        catch (Exception ex) when (IsBadInput(ex) || ex is Win32Exception or InvalidOperationException)
        {
            _vm.Report($"Could not open '{save}' in the game. {ex.Message}", MessageKind.Error);
        }
        finally
        {
            _openInGameWait = null;
            _openInGameStatus = null;
            wait.Dispose();
            EndPlaytestAction();
        }
    }

    /// <summary>
    /// Checks, just before the editor changes the playtest save or opens it in the game, that nothing stopped the open
    /// (#395). Returns true if the open must not go ahead: the wait was cancelled (another export, the world closed, or
    /// the editor closed), or the editor started to close. An open close question counts too, so if you cancel the
    /// question, the game still does not open the save and the status says so.
    /// </summary>
    private bool OpenInGameStopped(string save, CancellationToken cancel)
    {
        // The cancel's sender set the status.
        if (cancel.IsCancellationRequested) return true;
        if (!_closeWhenIdle && !_documentController.Activity.ConfirmingClose) return false;
        _vm.Status = $"The world was exported, but the game did not open '{save}' because the editor started to close.";
        return true;
    }

    /// <summary>
    /// Backs up and deletes the old playtest save while its files are closed (the game is closed or at the main menu),
    /// so the game makes a new save from the exported world (#373). A close or an update waits for the step, and
    /// Shift-Esc cancels it (#395). The step does not use the editor's busy state, which other commands share.
    /// Returns false, after a message, if the game must not open the save: the old save stays, the step was cancelled,
    /// or the editor is closing.
    /// </summary>
    private async Task<bool> StartNewPlaytestSaveAsync(string world, string save, GameUserData userData, CancellationToken cancel)
    {
        _vm.Status = "Backing up the playtest save... Press Shift-Esc to cancel.";
        var time = DateTime.Now;
        GameLinkPlaytestReset reset;
        _startingNewPlaytest = true;
        int keep = _settings.SaveBackupsToKeep;
        try
        {
            reset = await Task.Run(() => GameLinkPlaytest.StartNew(world, time, keep, cancel, userData));
        }
        finally
        {
            _startingNewPlaytest = false;
            CloseIfWaiting();
        }
        if (reset.Cancelled)
        {
            string cancelled = $"Cancelled. The world was exported, but the game did not open '{save}'. The old playtest save did not change.";
            if (reset.Backup is { } copy) _vm.Report($"{cancelled} The new backup of it stays: {copy}", MessageKind.Normal);
            else _vm.Status = cancelled;
            return false;
        }
        foreach (string problem in reset.Problems) _vm.Report(problem, MessageKind.Warning);
        if (reset.Error is { } error)
        {
            _vm.Report($"The world was exported. {error} The game did not open '{save}'.", MessageKind.Error);
            return false;
        }
        ClearPlayerTrail();
        if (reset.Backup is { } backup) _vm.Report($"Made a backup of '{save}' and deleted it. Backup: {backup}", MessageKind.Normal);
        if (cancel.IsCancellationRequested)
        {
            // The cancel came after the old backups and the save started to be deleted, which always finishes.
            _vm.Status = $"Cancelled. The world was exported, but the game did not open '{save}'." +
                (reset.Backup is null ? "" : " The old playtest save is deleted. The Messages panel shows its backup.");
            return false;
        }
        // A close that waited for the step goes ahead now; if its question is cancelled, the status tells why the game did not open.
        return !OpenInGameStopped(save, cancel);
    }

    /// <summary>Shift-Esc while the old playtest save is backed up and deleted: the game does not open the save (#395).</summary>
    private bool CancelNewPlaytestSave()
    {
        if (!_startingNewPlaytest || _openInGameWait is not { IsCancellationRequested: false } wait) return false;
        _vm.Status = "Cancelling...";
        wait.Cancel();
        return true;
    }

    private async Task<(GameLinkWaitResult Result, bool Linked)> PollPlaytestAsync(
        Func<GameLinkStatus?, bool, GameLinkWaitResult> decide, CancellationToken cancel = default,
        bool stopWhenGameCloses = false, TimeSpan? timeout = null)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout ?? PlaytestTimeout);
        bool linked = false;
        var missed = new GameLinkMissedReplies();
        try
        {
            while (!_closeWhenIdle)
            {
                var reply = await _gameLink.GetStatusAsync(deadline.Token);
                ShowGameLinkStatus(reply.Status, reply.Error);
                linked |= reply.Status is not null;
                if (missed.Record(reply.Status is not null) && stopWhenGameCloses)
                    return (new(GameLinkWaitState.GameClosed), linked);
                var result = decide(reply.Status, false);
                if (result.State != GameLinkWaitState.Waiting) return (result, linked);
                await Task.Delay(PlaytestPollInterval, deadline.Token);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested && deadline.IsCancellationRequested) { }
        return (decide(null, true), linked);
    }

    private void BeginPlaytestAction()
    {
        _gameLinkActionRunning = true;
        _gameLinkPollRequest?.Cancel();
        UpdateIssueStepControls();
    }

    private void EndPlaytestAction()
    {
        _gameLinkActionRunning = false;
        UpdateIssueStepControls();
    }

    private bool CancelOpenInGameWait(string reason)
    {
        if (_openInGameWait is not { IsCancellationRequested: false } wait) return false;
        _vm.Status = $"Stopped waiting for the game. {reason}";
        wait.Cancel();
        return true;
    }

    private string PlaytestFailure(string reason) => PlaytestError(reason switch
    {
        "players" => GameLinkError.Players,
        "busy" => GameLinkError.Busy,
        "not_ready" => GameLinkError.NotReady,
        "world_not_found" => GameLinkError.WorldNotFound,
        "save_not_found" => GameLinkError.SaveNotFound,
        "save_unplayable" => GameLinkError.SaveUnplayable,
        _ => GameLinkError.Failed,
    });

    private string PlaytestError(GameLinkError error) => error == GameLinkError.NotReady
        ? "The game is not ready to open the playtest save. Go to the game's main menu and try again."
        : GameLinkErrorText(error);

    private static string BlockedPlaytestMessage(string save, string reason) => reason switch
    {
        "older_version" => $"The game can't continue '{save}' (made with an older game version). Export again with Start a new playtest save in the game.",
        "newer_version" => $"The game can't continue '{save}' (made with a newer game version). Use that game version or delete the save in the game's Continue page.",
        "world_not_found" => $"The game can't continue '{save}' because its world is missing.",
        "start_disabled" => $"The game can't continue '{save}'. See the Start button on the game's Continue page for the reason.",
        _ => $"The game can't continue '{save}'. Export again with Start a new playtest save in the game.",
    };
}
