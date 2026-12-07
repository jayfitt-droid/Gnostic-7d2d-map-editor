namespace MapEditor.Core.IO;

public static class RecentList
{
    /// <summary>Lists all pinned paths in pin order, followed by up to <paramref name="max"/> unpinned paths.</summary>
    public static IReadOnlyList<string> Display(IReadOnlyList<string> recent, IReadOnlyList<string> pinned, int max)
    {
        var pinnedPaths = pinned.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. pinned, .. recent.Where(path => !pinnedPaths.Contains(path)).Take(max)];
    }
}
