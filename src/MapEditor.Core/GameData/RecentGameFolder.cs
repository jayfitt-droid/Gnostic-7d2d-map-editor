using MapEditor.Core.IO;

namespace MapEditor.Core.GameData;

public sealed record RecentGameFolder(string Path, bool IsCurrent)
{
    /// <summary>Valid installs in recent order, with the active install included even if it has fallen off the list.</summary>
    public static IReadOnlyList<RecentGameFolder> ForDisplay(IEnumerable<string> recentPaths, string? currentPath)
    {
        string? current = ValidFolder(currentPath);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new List<RecentGameFolder>();
        foreach (string path in recentPaths)
        {
            if (ValidFolder(path) is not { } folder || !seen.Add(folder)) continue;
            folders.Add(new(folder, StringComparer.OrdinalIgnoreCase.Equals(folder, current)));
            if (folders.Count == SettingsMerge.MaxRecentGameFolders) break;
        }

        if (current is not null && !seen.Contains(current))
        {
            if (folders.Count == SettingsMerge.MaxRecentGameFolders) folders.RemoveAt(folders.Count - 1);
            folders.Insert(0, new(current, true));
        }
        return folders;
    }

    private static string? ValidFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            string folder = WorldFiles.NormalizeFolder(path);
            return GameInstall.IsValid(folder) ? folder : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }
}
