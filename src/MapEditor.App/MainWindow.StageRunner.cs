using System.Diagnostics;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainWindow
{
    /// <summary>Shows the stage's busy state and supplies its progress, cancellation and running timer.</summary>
    private async Task<T> RunBusyAsync<T>(string? status, bool canCancel,
        Func<IProgress<double>?, CancellationToken, Stopwatch, Task<T>> body, GenerationBatch? batch = null)
    {
        if (batch is not null)
            return await body(batch.Progress, batch.Cancel, Stopwatch.StartNew());

        var g = _vm.Generate;
        using var cancel = canCancel ? new CancellationTokenSource() : null;
        if (cancel is not null) _generateCancel = cancel;
        _vm.IsBusy = true;
        g.IsRunning = true;
        g.IsCancellable = canCancel;
        if (canCancel) g.Progress = 0;
        if (status is not null) _vm.Status = status;
        var progress = canCancel ? new Progress<double>(v => g.Progress = v) : null;
        var sw = Stopwatch.StartNew();
        try
        {
            return await body(progress, cancel?.Token ?? CancellationToken.None, sw);
        }
        finally
        {
            if (cancel is not null) _generateCancel = null;
            g.IsRunning = false;
            g.IsCancellable = false;
            _vm.IsBusy = false;
        }
    }

    /// <summary>Runs a stage as one background edit. EditRunner reports and rolls back a failure or cancellation.</summary>
    private Task<StageOutcome<T>?> RunStageAsync<T>(World world, string editName, string status, bool canCancel,
        Func<EditSession, IProgress<double>?, CancellationToken, StageRun<T>> work, Action<EditSession> prepare,
        GenerationBatch? batch = null, Action<EditSession>? finish = null) =>
        RunBusyAsync<StageOutcome<T>?>(status, canCancel, async (progress, cancel, sw) =>
        {
            StageRun<T>? run = null;
            EditSession? ran = null;
            bool ok = await _edits.RunInBackgroundAsync(world, editName, session =>
            {
                cancel.ThrowIfCancellationRequested();
                ran = session;
                run = work(session, progress, cancel);
            }, prepare, cancel, finish);
            if (!ok || run is null || ran is null) return null;
            if (batch is not null) batch.Kept = batch.Kept.Or(run.Changes.Kept);
            return new(run, ran, sw);
        }, batch);

    /// <summary>The successful run, its committed edit and the timer that keeps running during UI updates.</summary>
    private sealed record StageOutcome<T>(StageRun<T> Run, EditSession Session, Stopwatch Timer);
}
