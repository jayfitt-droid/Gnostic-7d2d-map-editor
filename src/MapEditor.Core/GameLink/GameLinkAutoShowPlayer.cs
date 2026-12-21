namespace MapEditor.Core.GameLink;

/// <summary>
/// Decides when Show player turns on by itself (#696): once for each connection, so it stays off if the user turns it off.
/// A connection starts when the game has the open world.
/// </summary>
public sealed class GameLinkAutoShowPlayer
{
    private GameLinkMissedReplies _missed = new();
    private bool _used;

    /// <summary>Records the result of a status request. Returns true when Show player must turn on.</summary>
    /// <param name="status">The game's status, or null if the request failed.</param>
    /// <param name="enabled">The setting. While it is off, the connection stays unused, so turning it on acts at the next reply.</param>
    public bool Record(string? exportFolder, GameLinkStatus? status, bool enabled)
    {
        // One or two missed replies don't end a connection. A reply from the menu or another world does.
        bool lost = _missed.Record(status is not null);
        bool open = GameLinkWorld.Indicator(exportFolder, status).State == GameLinkIndicatorState.ThisWorld;
        // The game also reports loading while the player spawns after a teleport or a death. It then still has the save open.
        bool spawning = status is { State: GameLinkState.Loading, Hosting: true, Save.Length: > 0 } &&
            GameLinkWorld.Matches(exportFolder, status.World);
        if (!enabled || lost || status is not null && !open && !spawning) _used = false;
        if (!enabled || !open || _used) return false;
        return _used = true;
    }

    /// <summary>Starts again, for another world in the editor.</summary>
    public void Reset()
    {
        _missed = new();
        _used = false;
    }
}
