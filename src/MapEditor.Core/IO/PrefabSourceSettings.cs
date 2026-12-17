using MapEditor.Core.GameData;

namespace MapEditor.Core.IO;

/// <summary>Generator prefab source choices, with an absent entry meaning the folder has not been asked about yet.</summary>
public static class PrefabSourceSettings
{
    internal static string? FolderKey(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try { return WorldFiles.NormalizeFolder(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    public static PrefabSources? ForFolder(IReadOnlyDictionary<string, PrefabSources> choices, string? folder)
    {
        if (FolderKey(folder) is not { } key) return null;
        foreach (var (path, sources) in choices)
            if (StringComparer.OrdinalIgnoreCase.Equals(FolderKey(path), key))
                return (sources | PrefabSources.Game) & PrefabSources.All;
        return null;
    }

    public static void SetForFolder(Dictionary<string, PrefabSources> choices, string? folder, PrefabSources sources)
    {
        if (FolderKey(folder) is not { } key) return;
        foreach (string existing in choices.Keys.Where(path =>
            StringComparer.OrdinalIgnoreCase.Equals(FolderKey(path), key)).ToArray())
            choices.Remove(existing);
        choices[key] = (sources | PrefabSources.Game) & PrefabSources.All;
    }

    public static bool ShouldAsk(IReadOnlyDictionary<string, PrefabSources> choices, string? folder, (int Mods, int Local) counts) =>
        (counts.Mods > 0 || counts.Local > 0) && FolderKey(folder) is not null && ForFolder(choices, folder) is null;
}
