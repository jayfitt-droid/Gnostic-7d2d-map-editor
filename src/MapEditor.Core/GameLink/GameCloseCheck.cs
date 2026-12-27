namespace MapEditor.Core.GameLink;

/// <summary>Ends a wait for the game when the game closes, also for a game without Game Link (#988).</summary>
/// <param name="stopOnMissedReplies">
/// Failed status replies end the wait too. Only for a game that answered and doesn't load a save during the wait.
/// </param>
public sealed class GameCloseCheck(bool stopOnMissedReplies = false)
{
    /// <summary>
    /// The number of polls in a row without the game after which it counts as closed: about 10 s, because a poll
    /// without a reply takes about 2.5 s. That leaves time for a game that is closed and started again.
    /// </summary>
    public const int GoneLimit = 5;

    private readonly GameLinkMissedReplies _missed = new();
    private bool _seen;
    private int _gone;

    /// <summary>Records one poll and returns its result. A finished result wins over a closed game.</summary>
    /// <param name="replied">Game Link sent its status.</param>
    /// <param name="running">The game's process is running.</param>
    public GameLinkWaitResult Check(GameLinkWaitResult result, bool replied, bool running)
    {
        _seen |= running;
        _gone = _seen && !running && !replied ? _gone + 1 : 0;
        bool missed = _missed.Record(replied) && stopOnMissedReplies;
        return result.State == GameLinkWaitState.Waiting && (missed || _gone >= GoneLimit)
            ? new(GameLinkWaitState.GameClosed) : result;
    }
}
