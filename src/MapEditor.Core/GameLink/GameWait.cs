using MapEditor.Core.Messages;

namespace MapEditor.Core.GameLink;

/// <summary>What the editor does or waits for in the game around an export.</summary>
public enum GameWaitStep
{
    /// <summary>A short step that Shift+Esc can't stop, such as a status check or sending a request.</summary>
    Sending,
    /// <summary>The game saves and goes to the main menu before the export.</summary>
    Leaving,
    /// <summary>The old playtest save is backed up and deleted (#373).</summary>
    ReplacingSave,
    Opening,
    /// <summary>The game opens the save, and then the editor moves the player.</summary>
    OpeningToTeleport,
    Rebuilding,
}

/// <summary>
/// The editor's wait for the game around an export (#988). It owns the cancellation and knows the current step, so the
/// status bar's text never decides whether Shift+Esc stops the wait. Use it on the UI thread.
/// </summary>
public sealed class GameWait
{
    private Run? _current;

    /// <summary>Starts a wait. Dispose the result when the wait ends.</summary>
    public Run Start(GameWaitStep step) => _current = new Run(this, step);

    /// <summary>The old playtest save is being backed up and deleted, also if that step is cancelled but not done yet.</summary>
    public bool ReplacingSave => _current?.Step == GameWaitStep.ReplacingSave;

    /// <summary>Shift+Esc can stop the current step.</summary>
    public bool CanStop => _current is { Token.IsCancellationRequested: false, Step: not GameWaitStep.Sending };

    /// <summary>
    /// Shift+Esc: stops the wait if its step allows that. Returns true if it stopped the wait. It shows the status before
    /// it cancels, because the cancelled code can run at once and read it. The wait to leave a save sets its own.
    /// </summary>
    public bool TryStop(Action<string> showStatus)
    {
        if (!CanStop) return false;
        var wait = _current!;
        string? status = wait.Step switch
        {
            GameWaitStep.ReplacingSave => "Cancelling...",
            GameWaitStep.Opening => Stopped("The game can still open the save."),
            GameWaitStep.OpeningToTeleport => Stopped("Automatic teleport cancelled."),
            GameWaitStep.Rebuilding => Stopped("The game can still finish the rebuild."),
            _ => null,
        };
        if (status is not null) showStatus(status);
        wait.Cancel();
        return true;
    }

    /// <summary>
    /// Stops an open or a rebuild in any step, for example because another export starts. Returns true if it stopped
    /// one, and shows the status first. It doesn't stop the wait for the game to leave a save.
    /// </summary>
    public bool CancelAfterExport(string reason, Action<string> showStatus)
    {
        if (_current is not { Token.IsCancellationRequested: false, Step: not GameWaitStep.Leaving } wait) return false;
        showStatus(Stopped(reason));
        wait.Cancel();
        return true;
    }

    /// <summary>Why Settings can't change the game or user data folder now.</summary>
    /// <param name="loadingGameData">The editor still reads the current game folder.</param>
    /// <param name="busy">The editor does other work, not in the game.</param>
    public MessageBoxContent FolderChangeRefusal(bool loadingGameData, bool busy)
    {
        const string heading = "Can't change the folder";
        if (CanStop && ReplacingSave)
            return new(heading, "The editor is backing up the playtest save.")
            {
                Body = "Wait for it to finish, or close Settings and press Shift+Esc to cancel. Then try again.",
            };
        if (CanStop)
            return new(heading, "The editor is waiting for the game.")
            {
                Body = "To stop waiting, close Settings and press Shift+Esc. Then try again.",
            };
        string work = loadingGameData ? "The editor is loading the game data."
            : busy ? "The editor is busy with another operation."
            : "A game operation is running.";
        return new(heading, work) { Body = "Wait for it to finish, then try again." };
    }

    private static string Stopped(string reason) => $"Stopped waiting for the game. {reason}";

    /// <summary>One wait, from its start until it is disposed.</summary>
    public sealed class Run : IDisposable
    {
        private readonly GameWait _owner;
        private readonly CancellationTokenSource _cancel = new();

        internal Run(GameWait owner, GameWaitStep step)
        {
            _owner = owner;
            Step = step;
            Token = _cancel.Token;
        }

        public GameWaitStep Step { get; set; }

        public CancellationToken Token { get; }

        internal void Cancel() => _cancel.Cancel();

        public void Dispose()
        {
            // A newer wait can have taken its place.
            if (_owner._current == this) _owner._current = null;
            _cancel.Dispose();
        }
    }
}
