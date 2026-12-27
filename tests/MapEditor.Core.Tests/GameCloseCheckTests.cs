using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public class GameCloseCheckTests
{
    private static readonly GameLinkWaitResult Waiting = new(GameLinkWaitState.Waiting);
    private static readonly GameLinkWaitResult Closed = new(GameLinkWaitState.GameClosed);

    [Fact]
    public void AGameWithoutGameLinkCountsAsClosedAfterSeveralPollsWithoutIt()
    {
        var check = new GameCloseCheck();
        Assert.Equal(Waiting, check.Check(Waiting, false, running: true));

        Miss(check, GameCloseCheck.GoneLimit - 1);
        Assert.Equal(Closed, check.Check(Waiting, false, running: false));
    }

    [Fact]
    public void AGameThatWasNeverSeenIsNotClosed() => Miss(new GameCloseCheck(), GameCloseCheck.GoneLimit * 3);

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AGameThatComesBackRestartsTheCount(bool replied, bool running)
    {
        var check = new GameCloseCheck();
        check.Check(Waiting, false, running: true);
        Miss(check, GameCloseCheck.GoneLimit - 1);

        Assert.Equal(Waiting, check.Check(Waiting, replied, running));

        Miss(check, GameCloseCheck.GoneLimit - 1);
        Assert.Equal(Closed, check.Check(Waiting, false, running: false));
    }

    [Fact]
    public void AFinishedResultWinsOverAClosedGame()
    {
        var check = new GameCloseCheck(stopOnMissedReplies: true);
        check.Check(Waiting, false, running: true);
        for (int i = 0; i < GameCloseCheck.GoneLimit; i++) check.Check(Waiting, false, running: false);

        var done = new GameLinkWaitResult(GameLinkWaitState.Rebuilt) { Chunks = 4 };
        Assert.Equal(done, check.Check(done, false, running: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissedRepliesEndOnlyTheWaitThatAsksForIt(bool stopOnMissedReplies)
    {
        var check = new GameCloseCheck(stopOnMissedReplies);
        for (int i = 1; i < GameLinkMissedReplies.Limit; i++)
            Assert.Equal(Waiting, check.Check(Waiting, false, running: true));

        Assert.Equal(stopOnMissedReplies ? Closed : Waiting, check.Check(Waiting, false, running: true));
    }

    private static void Miss(GameCloseCheck check, int polls)
    {
        for (int i = 0; i < polls; i++) Assert.Equal(Waiting, check.Check(Waiting, false, running: false));
    }
}
