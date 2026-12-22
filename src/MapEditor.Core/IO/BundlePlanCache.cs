namespace MapEditor.Core.IO;

/// <summary>Reuses the last bundle plan while the set of selected world folders stays the same.</summary>
public sealed class BundlePlanCache(Func<IReadOnlyList<string>, BundlePlan> planner)
{
    private HashSet<string> _selection = new(StringComparer.OrdinalIgnoreCase);
    private BundlePlan _plan = new([], [], 0, []);
    private bool _stale;

    /// <summary>Makes the next GetPlan read the folders again, also for the same maps.</summary>
    public void Invalidate() => _stale = true;

    public BundlePlan GetPlan(IEnumerable<string> worlds)
    {
        var selection = worlds.Select(MapBundle.FullFolder).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!_stale && _selection.SetEquals(selection)) return _plan;

        var plan = selection.Count == 0 ? new BundlePlan([], [], 0, []) : planner(selection.ToArray());
        _selection = selection;
        _plan = plan;
        _stale = false;
        return plan;
    }
}
