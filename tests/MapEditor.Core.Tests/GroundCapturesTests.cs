using MapEditor.Core.Edit;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class GroundCapturesTests
{
    [Fact]
    public async Task An_early_return_waits_for_ground_records() =>
        Assert.Equal(42, await RunWithBlockedCapture(() => 42));

    [Fact]
    public async Task Cancellation_waits_for_ground_records_and_keeps_the_original_exception()
    {
        using var source = new CancellationTokenSource();
        var expected = new OperationCanceledException(source.Token);
        var actual = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            RunWithBlockedCapture(() =>
            {
                source.Cancel();
                throw expected;
            }));
        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task The_first_compression_failure_surfaces_after_the_other_captures_finish()
    {
        var expected = new InvalidOperationException("First compression failed.");
        var actual = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            RunWithBlockedCapture(() => 42, expected, new ArgumentException("Second compression failed.")));
        Assert.Same(expected, actual);
    }

    [Fact]
    public async Task The_stage_exception_wins_over_a_compression_failure()
    {
        var expected = new ArgumentException("The stage failed.");
        var actual = await Assert.ThrowsAsync<ArgumentException>(() =>
            RunWithBlockedCapture(() => throw expected, new InvalidOperationException("Compression failed.")));
        Assert.Same(expected, actual);
    }

    private static async Task<int> RunWithBlockedCapture(Func<int> leaveStage, Exception? firstFailure = null,
        Exception? lastFailure = null)
    {
        var cancel = TestContext.Current.CancellationToken;
        var world = TestWorlds.Flat(64, roads: true);
        GridRect[] areas = [new GridRect(0, 0, 8, 8)];
        using var release = new ManualResetEventSlim();
        var assignmentStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stageLeaving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        bool assigned = false;
        var run = Task.Factory.StartNew(() => GroundCaptures.Run(captures =>
        {
            if (firstFailure is not null) captures.Add(world, areas, () => { }, _ => throw firstFailure);
            captures.Add(world, areas, () => { }, _ =>
            {
                assignmentStarted.SetResult();
                release.Wait(cancel);
                assigned = true;
                if (lastFailure is not null) throw lastFailure;
            });
            try
            {
                assignmentStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), cancel).GetAwaiter().GetResult();
                return leaveStage();
            }
            finally { stageLeaving.SetResult(); }
        }), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        try
        {
            await Task.WhenAll(assignmentStarted.Task, stageLeaving.Task).WaitAsync(TimeSpan.FromSeconds(10), cancel);
            await Assert.ThrowsAsync<TimeoutException>(() => run.WaitAsync(TimeSpan.FromMilliseconds(150), cancel));
        }
        finally
        {
            release.Set();
        }

        try { return await run; }
        finally { Assert.True(assigned); }
    }
}
