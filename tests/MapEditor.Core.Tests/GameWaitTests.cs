using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public class GameWaitTests
{
    [Theory]
    [InlineData(GameWaitStep.Leaving, null)]
    [InlineData(GameWaitStep.ReplacingSave, "Cancelling...")]
    [InlineData(GameWaitStep.Opening, "Stopped waiting for the game. The game can still open the save.")]
    [InlineData(GameWaitStep.OpeningToTeleport, "Stopped waiting for the game. Automatic teleport cancelled.")]
    [InlineData(GameWaitStep.Rebuilding, "Stopped waiting for the game. The game can still finish the rebuild.")]
    public void ShiftEscStopsAWaitOnceAndGivesItsStatus(GameWaitStep step, string? expected)
    {
        var wait = new GameWait();
        using var run = wait.Start(step);

        Assert.True(wait.CanStop);
        string? status = null;
        bool cancelledFirst = false;
        Assert.True(wait.TryStop(text => { status = text; cancelledFirst = run.Token.IsCancellationRequested; }));
        Assert.Equal(expected, status);
        Assert.False(cancelledFirst);
        Assert.True(run.Token.IsCancellationRequested);

        Assert.False(wait.CanStop);
        Assert.False(wait.TryStop(NoStatus));
    }

    [Fact]
    public void ShiftEscFollowsTheStepOfTheWait()
    {
        var wait = new GameWait();
        Assert.False(wait.TryStop(NoStatus));
        using var run = wait.Start(GameWaitStep.Sending);
        Assert.False(wait.TryStop(NoStatus));

        run.Step = GameWaitStep.OpeningToTeleport;
        Assert.True(wait.CanStop);

        run.Step = GameWaitStep.Sending;
        Assert.False(wait.TryStop(NoStatus));
        Assert.False(run.Token.IsCancellationRequested);
    }

    [Theory]
    [InlineData(GameWaitStep.Sending)]
    [InlineData(GameWaitStep.ReplacingSave)]
    [InlineData(GameWaitStep.Opening)]
    [InlineData(GameWaitStep.OpeningToTeleport)]
    [InlineData(GameWaitStep.Rebuilding)]
    public void AnotherExportStopsAnOpenOrARebuildInEveryStep(GameWaitStep step)
    {
        var wait = new GameWait();
        using var run = wait.Start(step);

        string? status = null;
        bool cancelledFirst = false;
        Assert.True(wait.CancelAfterExport("Another export started.",
            text => { status = text; cancelledFirst = run.Token.IsCancellationRequested; }));
        Assert.Equal("Stopped waiting for the game. Another export started.", status);
        Assert.False(cancelledFirst);
        Assert.True(run.Token.IsCancellationRequested);
        Assert.False(wait.CancelAfterExport("The world was closed.", NoStatus));
    }

    [Fact]
    public void AnotherExportDoesNotStopTheWaitToLeaveASave()
    {
        var wait = new GameWait();
        using var run = wait.Start(GameWaitStep.Leaving);

        Assert.False(wait.CancelAfterExport("The world was closed.", NoStatus));
        Assert.False(run.Token.IsCancellationRequested);
    }

    [Fact]
    public void AnEndedWaitCanNotBeStopped()
    {
        var wait = new GameWait();
        wait.Start(GameWaitStep.Opening).Dispose();

        Assert.False(wait.CanStop);
        Assert.False(wait.TryStop(NoStatus));
        Assert.False(wait.CancelAfterExport("The world was closed.", NoStatus));
    }

    [Fact]
    public void AnEndedWaitLeavesANewerOneAlone()
    {
        var wait = new GameWait();
        var old = wait.Start(GameWaitStep.Opening);
        using var newer = wait.Start(GameWaitStep.Rebuilding);

        old.Dispose();

        Assert.False(newer.Token.IsCancellationRequested);
        Assert.True(wait.TryStop(_ => { }));
        Assert.True(newer.Token.IsCancellationRequested);
    }

    [Fact]
    public void TheSaveStepRunsUntilItEndsAlsoAfterACancel()
    {
        var wait = new GameWait();
        Assert.False(wait.ReplacingSave);
        using var run = wait.Start(GameWaitStep.ReplacingSave);
        wait.TryStop(_ => { });
        Assert.True(wait.ReplacingSave);

        run.Step = GameWaitStep.Sending;
        Assert.False(wait.ReplacingSave);
    }

    [Fact]
    public void TheFolderRefusalNamesShiftEscOnlyWhenItWorks()
    {
        var wait = new GameWait();
        using var run = wait.Start(GameWaitStep.Opening);
        Assert.Contains("close Settings and press Shift+Esc", wait.FolderChangeRefusal(false, false).Body);
        run.Step = GameWaitStep.ReplacingSave;
        Assert.Equal("The editor is backing up the playtest save.", wait.FolderChangeRefusal(false, false).Line);
        run.Step = GameWaitStep.Leaving;
        // The wait to leave a save also makes the editor busy.
        Assert.Contains("Shift+Esc", wait.FolderChangeRefusal(false, busy: true).Body);

        wait.TryStop(_ => { });
        var stopped = wait.FolderChangeRefusal(false, false);
        Assert.Equal("A game operation is running.", stopped.Line);
        Assert.Equal("Wait for it to finish, then try again.", stopped.Body);
        Assert.Equal("The editor is loading the game data.", wait.FolderChangeRefusal(true, true).Line);
        Assert.Equal("The editor is busy with another operation.", wait.FolderChangeRefusal(false, true).Line);
    }

    private static void NoStatus(string text) => Assert.Fail($"Nothing was stopped, but the status is: {text}");
}
