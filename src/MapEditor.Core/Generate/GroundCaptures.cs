using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>Finishes all ground records before a stage can commit or roll back.</summary>
internal sealed class GroundCaptures
{
    private readonly List<Task> _tasks = [];

    private GroundCaptures() { }

    internal static T Run<T>(Func<GroundCaptures, T> stage)
    {
        var captures = new GroundCaptures();
        T result;
        try
        {
            result = stage(captures);
        }
        catch
        {
            captures.Finish(throwOnFailure: false);
            throw;
        }
        captures.Finish(throwOnFailure: true);
        return result;
    }

    internal void Add(World world, RoadPath road, List<Vector2> line, Action draw, Action<byte[]> assign,
        List<GroundRecord.GroundRun>? more = null) => Add(world, GroundRecord.RoadAreas(road, line), draw, assign, more);

    /// <param name="more">Entries of one cell each that <paramref name="draw"/> adds for the end of the record.</param>
    internal void Add(World world, IEnumerable<GridRect> areas, Action draw, Action<byte[]> assign, List<GroundRecord.GroundRun>? more = null)
    {
        var snapshot = GroundRecord.SnapshotBeforeAfter(world, areas, draw);
        _tasks.Add(Task.Run(() => assign(snapshot.Compress(heightsOnly: false, GroundRecord.Joined(more ?? [])))));
    }

    private void Finish(bool throwOnFailure)
    {
        Task.WhenAll(_tasks).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
        if (throwOnFailure)
            _tasks.FirstOrDefault(task => !task.IsCompletedSuccessfully)?.GetAwaiter().GetResult();
    }
}
