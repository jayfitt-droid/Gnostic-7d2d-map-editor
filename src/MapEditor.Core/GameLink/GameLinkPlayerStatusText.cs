namespace MapEditor.Core.GameLink;

/// <summary>
/// Decides when Show player's messages go in the status bar. The result of a teleport, or of opening the save after
/// an export, stays while the player spawns (#846).
/// </summary>
public sealed class GameLinkPlayerStatusText
{
    private GameLinkMissedReplies _missed = new();
    private string? _result;

    /// <summary>The last message that Show player reported, or null if it has nothing to say.</summary>
    public string? Current { get; private set; }

    /// <summary>Keeps this result for as long as the status bar shows it.</summary>
    public void KeepResult(string text)
    {
        _result = text.Length > 0 ? text : null;
        _missed = new();
    }

    /// <summary>Records Show player's message. Returns the new status bar text, or null to leave the text alone.</summary>
    /// <param name="statusBar">The text now in the status bar.</param>
    /// <param name="message">The message, or null if there is nothing to say.</param>
    /// <param name="reply">The status reply that the message is about, if there is one.</param>
    public string? Report(string statusBar, string? message, GameLinkReply? reply = null)
    {
        // A teleport can stall the game for longer than it has to reply, so one or two missed replies are not news.
        bool missed = reply is { Status: null, Error: GameLinkError.Unavailable or GameLinkError.NoReply or GameLinkError.NotReady };
        bool lost = _missed.Record(!missed);
        bool spawning = reply?.Status?.State == GameLinkState.Loading;
        if (message is not null && statusBar == _result && (spawning || missed && !lost))
        {
            // The result replaced this message, so the message is news again when it no longer has to wait.
            if (message == Current) Current = null;
            return null;
        }

        if (message == Current) return null;
        string? text = message ?? (statusBar == Current ? "" : null);
        Current = message;
        return text;
    }
}
