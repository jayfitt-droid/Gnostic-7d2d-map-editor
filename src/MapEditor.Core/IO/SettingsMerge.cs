using System.Text.Json.Nodes;

namespace MapEditor.Core.IO;

/// <summary>Merges one editor window's changes into the latest settings file.</summary>
public static class SettingsMerge
{
    private static readonly StringComparer NameComparer = StringComparer.OrdinalIgnoreCase;
    public const int MaxRecentGameFolders = 8;

    /// <summary>Applies differences between <paramref name="baseline"/> and <paramref name="mine"/> to a copy of
    /// <paramref name="latest"/>. Unknown settings from the latest file are carried through.</summary>
    /// <param name="openedRecentFiles">Paths this window opened or saved since the baseline: they go to the top of the
    /// recent list, in this window's order.</param>
    /// <param name="removedRecentFiles">Paths this window removed from the recent list since the baseline.</param>
    /// <param name="openedGameFolders">Game folders this window used since the baseline.</param>
    /// <param name="removedGameFolders">Game folders this window dropped from its list since the baseline.</param>
    public static JsonObject Merge(JsonObject baseline, JsonObject mine, JsonObject latest, int maxRecentFiles,
        IReadOnlySet<string>? openedRecentFiles = null, IReadOnlySet<string>? removedRecentFiles = null,
        IReadOnlySet<string>? openedGameFolders = null, IReadOnlySet<string>? removedGameFolders = null)
    {
        bool recentChanged = openedRecentFiles is { Count: > 0 } || removedRecentFiles is { Count: > 0 };
        var merged = (JsonObject)latest.DeepClone();
        foreach (string name in baseline.Select(p => p.Key).Union(mine.Select(p => p.Key)))
        {
            bool hasValue = mine.TryGetPropertyValue(name, out var value);
            if (hasValue == baseline.TryGetPropertyValue(name, out var original)
                && JsonNode.DeepEquals(original, value)
                && !(name == "RecentFiles" && recentChanged)
                && name != "RecentGameFolders")
                continue;

            if (!hasValue)
            {
                merged.Remove(name);
                continue;
            }

            merged[name] = name switch
            {
                "TownPresets" or "GeneratorPresets" => MergeNamed(original, value, latest[name],
                    item => item?["Name"]?.GetValue<string>(), compareValues: true),
                "FavouritePrefabs" or "OfferedTownPresets" or "PinnedFiles" => MergeNamed(original, value, latest[name],
                    item => item?.GetValue<string>(), compareValues: false),
                "RecentFiles" => MergeRecent(value, latest[name], maxRecentFiles, openedRecentFiles, removedRecentFiles),
                "RecentGameFolders" => MergeRecent(value, latest[name], MaxRecentGameFolders, openedGameFolders, removedGameFolders, GameFolderKey),
                "UserDataFolders" => MergeFolderOverrides(original, value, latest[name], Path.TrimEndingDirectorySeparator),
                "PrefabSourcesByGameFolder" => MergeFolderOverrides(original, value, latest[name], PrefabSourceSettings.FolderKey),
                _ => value?.DeepClone(),
            };
        }
        return merged;
    }

    private static JsonObject MergeFolderOverrides(JsonNode? baseline, JsonNode? mine, JsonNode? latest,
        Func<string, string?> folderKey)
    {
        Dictionary<string, JsonNode?> Index(JsonNode? node)
        {
            var entries = new Dictionary<string, JsonNode?>(NameComparer);
            if (node is JsonObject folders)
                foreach (var (key, value) in folders)
                    if (folderKey(key) is { } path) entries.TryAdd(path, value);
            return entries;
        }

        var original = Index(baseline);
        var current = Index(mine);
        var result = Index(latest);
        foreach (string key in original.Keys.Union(current.Keys, NameComparer))
        {
            var path = current.GetValueOrDefault(key);
            if (JsonNode.DeepEquals(original.GetValueOrDefault(key), path)) continue;
            if (path is null) result.Remove(key);
            else result[key] = path;
        }
        return new JsonObject(result.Select(pair =>
            KeyValuePair.Create(pair.Key, pair.Value?.DeepClone())));
    }

    private static JsonArray MergeNamed(JsonNode? baseline, JsonNode? mine, JsonNode? latest,
        Func<JsonNode?, string?> key, bool compareValues)
    {
        Dictionary<string, JsonNode?> Index(JsonNode? list)
        {
            var items = new Dictionary<string, JsonNode?>(NameComparer);
            if (list is JsonArray array)
                foreach (var item in array)
                    if (key(item) is { } name) items[name] = item;
            return items;
        }

        var original = Index(baseline);
        var current = Index(mine);
        var merged = Index(latest);
        foreach (string name in original.Keys)
            if (!current.ContainsKey(name)) merged.Remove(name);
        var additions = new List<JsonNode?>();
        foreach (var (name, item) in current)
        {
            if (original.TryGetValue(name, out var was) && (!compareValues || JsonNode.DeepEquals(was, item)))
                continue;
            if (merged.ContainsKey(name)) merged[name] = item;
            else additions.Add(item);
        }
        return new JsonArray(merged.Values.Concat(additions).Select(item => item?.DeepClone()).ToArray());
    }

    private static JsonArray MergeRecent(JsonNode? mine, JsonNode? latest, int limit,
        IReadOnlySet<string>? opened, IReadOnlySet<string>? removed, Func<string, string>? key = null)
    {
        static string[] Paths(JsonNode? list) =>
            list is JsonArray array ? array.Select(item => item!.GetValue<string>()).ToArray() : [];

        // This window's list is newest first, so its opened paths keep the order they were opened in. A path that fell
        // off the end of a full list is not a removal: only removals this window made are taken out of the latest list.
        var openedKeys = key is null ? opened : opened?.Select(key).ToHashSet(NameComparer);
        key ??= path => path;
        var openedHere = Paths(mine).Where(path => openedKeys?.Contains(key(path)) == true);
        var latestKept = Paths(latest).Where(path => removed?.Contains(path) != true);
        return new JsonArray(openedHere.Concat(latestKept)
            .DistinctBy(key, NameComparer).Take(limit).Select(path => (JsonNode?)JsonValue.Create(path)).ToArray());
    }

    private static string GameFolderKey(string path)
    {
        try { return WorldFiles.NormalizeFolder(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
    }
}
