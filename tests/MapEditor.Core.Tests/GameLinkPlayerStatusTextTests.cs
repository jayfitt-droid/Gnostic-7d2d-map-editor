using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class GameLinkPlayerStatusTextTests
{
    private const string Result = "Teleported to 100, 200. The editor has changes since export.";
    private const string Waiting = "Game Link is waiting for the player to enter the world.";
    private const string NoReply = "Game Link is not getting a reply from the game.";

    private readonly GameLinkPlayerStatusText _text = new();
    private string _statusBar = "";

    private static GameLinkReply Reply(GameLinkState state, string world = "Mine") =>
        new(GameLinkError.None, Status: new(world, state != GameLinkState.Remote, state, "1.6.0", null) { Save = "Playtest" });

    private void Report(string? message, GameLinkReply? reply = null) =>
        _statusBar = _text.Report(_statusBar, message, reply) ?? _statusBar;

    private void Load() => Report(Waiting, Reply(GameLinkState.Loading));

    private void Spawn() => Report(null, Reply(GameLinkState.Ready));

    private void Miss(GameLinkError error = GameLinkError.NoReply) => Report(NoReply, new(error));

    private void Teleport()
    {
        _statusBar = Result;
        _text.KeepResult(Result);
    }

    [Fact]
    public void TheResultStaysWhileThePlayerSpawns()
    {
        Teleport();
        Load();
        Assert.Equal(Result, _statusBar);
        Assert.Null(_text.Current);
        Load();
        Spawn();
        Assert.Equal(Result, _statusBar);
    }

    [Theory]
    [InlineData(GameLinkState.Dead, "Mine", "The player is dead.")]
    [InlineData(GameLinkState.Menu, "", Waiting)]
    [InlineData(GameLinkState.Remote, "Mine", "Game Link works when you host the game.")]
    [InlineData(GameLinkState.Ready, "Navezgane", "Game Link is running 'Navezgane', a different world.")]
    [InlineData(GameLinkState.Ready, "Mine", "The player is outside the editor map.")]
    public void NewsFromTheGameReplacesTheResult(GameLinkState state, string world, string message)
    {
        Teleport();
        Load();
        Report(message, Reply(state, world));
        Assert.Equal(message, _statusBar);
    }

    [Theory]
    [InlineData(GameLinkError.UnsupportedProtocol)]
    [InlineData(GameLinkError.InvalidToken)]
    [InlineData(GameLinkError.InvalidReply)]
    public void AModOrProtocolErrorReplacesTheResult(GameLinkError error)
    {
        Teleport();
        Load();
        Report("Install the mod.", new(error));
        Assert.Equal("Install the mod.", _statusBar);
    }

    [Theory]
    [InlineData(GameLinkError.Unavailable)]
    [InlineData(GameLinkError.NoReply)]
    [InlineData(GameLinkError.NotReady)]
    public void OnlyALostConnectionReplacesTheResult(GameLinkError error)
    {
        Teleport();
        for (int i = 1; i < GameLinkMissedReplies.Limit; i++) Miss(error);
        Load();
        for (int i = 1; i < GameLinkMissedReplies.Limit; i++) Miss(error);
        Assert.Equal(Result, _statusBar);

        Miss(error);
        Assert.Equal(NoReply, _statusBar);
    }

    [Fact]
    public void RepliesMissedBeforeTheTeleportDoNotCount()
    {
        for (int i = 0; i < GameLinkMissedReplies.Limit; i++) Miss();
        Teleport();
        for (int i = 1; i < GameLinkMissedReplies.Limit; i++) Miss();
        Assert.Equal(Result, _statusBar);
        Miss();
        Assert.Equal(NoReply, _statusBar);
    }

    // The status bar showed these messages before the game opened the save, so they are not repeats after the result.
    [Fact]
    public void AMessageFromBeforeTheResultCanShowAgain()
    {
        Miss();
        Teleport();
        for (int i = 0; i < GameLinkMissedReplies.Limit; i++) Miss();
        Assert.Equal(NoReply, _statusBar);

        Report(Waiting, Reply(GameLinkState.Menu));
        Teleport();
        Load();
        Report(Waiting, Reply(GameLinkState.Menu));
        Assert.Equal(Waiting, _statusBar);
    }

    [Fact]
    public void OtherTextEndsTheProtection()
    {
        Teleport();
        Load();
        _statusBar = "Saved Mine.7dmap.";
        Load();
        Assert.Equal(Waiting, _statusBar);
        Spawn();
        Assert.Equal("", _statusBar);
    }

    [Fact]
    public void WithNoResultMessagesShowAndClear()
    {
        Load();
        Assert.Equal(Waiting, _statusBar);
        Spawn();
        Assert.Equal("", _statusBar);
        Miss();
        Assert.Equal(NoReply, _statusBar);

        // A repeat does not replace newer text, and the end of the message does not clear it.
        _statusBar = "Saved Mine.7dmap.";
        Miss();
        Spawn();
        Assert.Equal("Saved Mine.7dmap.", _statusBar);
    }

    // A teleport that shows a message box for its error leaves the status bar empty.
    [Fact]
    public void AnEmptyResultIsNotKept()
    {
        _text.KeepResult("");
        Load();
        Assert.Equal(Waiting, _statusBar);
    }
}
