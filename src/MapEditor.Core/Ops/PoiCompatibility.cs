using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Prefab facts saved with a project for use when a different game install lacks the prefab.</summary>
public sealed record StoredPrefabInfo(string Name, Int3 Size, int YOffset, int RotationToFaceNorth,
    IReadOnlyList<string> Zoning, int DifficultyTier, bool HasDifficultyTier, bool IsPart, bool IsStreetTile,
    bool IsTrader = false)
{
    /// <summary>
    /// Worked out from the name. Projects hold it too, but the value there is never read: older versions saved a wrong one
    /// for some prefabs, or none (#976).
    /// </summary>
    public bool IsBridge => PrefabInfo.HasBridgeName(Name ?? "", IsPart);

    public (int X, int Z) Footprint(int rotation) => (rotation & 1) == 0 ? (Size.X, Size.Z) : (Size.Z, Size.X);
}

public sealed record MissingPoi(string Name, int Count, StoredPrefabInfo? Original, PrefabInfo? Replacement, bool IsTrader)
{
    public string CountText => Count.ToString("N0");
    public string ReplacementText => Replacement?.Name ?? $"No similar {(IsTrader ? "trader" : "POI")}";
    public string AccessibleName => $"{Name}, count {CountText}, "
        + (Replacement is null ? ReplacementText : "suggested replacement " + ReplacementText);

    public string ToText() => $"{Name} ({CountText}) "
        + (Replacement is null ? $"- no similar {(IsTrader ? "trader" : "POI")}" : "-> " + ReplacementText);
}

public static class PoiCompatibility
{
    internal static StoredPrefabInfo FactsFor(PrefabInfo info) =>
        new(info.Name, info.Size, info.YOffset, info.RotationToFaceNorth, [.. info.Zoning],
            info.DifficultyTier, info.HasDifficultyTier, info.IsPart, info.IsStreetTile, info.IsTrader);

    public static List<StoredPrefabInfo> Capture(World world, PrefabLibrary library, IEnumerable<StoredPrefabInfo> previous)
    {
        var old = Index(previous);
        var result = new List<StoredPrefabInfo>();
        foreach (string name in world.Prefabs.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (library.Find(name) is { } info)
                result.Add(FactsFor(info) with { Name = name });
            else if (old.TryGetValue(name, out var saved))
                result.Add(saved);
        }
        return result;
    }

    public static List<MissingPoi> FindMissing(World world, PrefabLibrary library, IEnumerable<StoredPrefabInfo> stored) =>
        FindMissing(world.Prefabs, library, library, stored);

    /// <summary>The same for some prefabs only, with the replacements from <paramref name="available"/>.</summary>
    internal static List<MissingPoi> FindMissing(IEnumerable<PrefabInstance> prefabs, PrefabLibrary library, PrefabLibrary available,
        IEnumerable<StoredPrefabInfo> stored)
    {
        var missing = prefabs.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            // Tunnel pieces have no replacement. Validate says in one line when their files are missing.
            .Where(group => !TunnelPrefabs.IsPiece(group.Key) && library.Find(group.Key) is null)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count == 0) return [];
        var originals = Index(stored);
        var candidates = available.All.Where(p => !p.IsInternal && !p.IsPart && !p.IsStreetTile && !p.IsBridge)
            .ToLookup(p => (p.HasDifficultyTier, p.DifficultyTier, p.IsTrader));
        var result = new List<MissingPoi>();
        foreach (var group in missing)
        {
            var original = originals.GetValueOrDefault(group.Key);
            bool isTrader = original?.IsTrader == true || PrefabInfo.HasTraderName(group.Key);
            PrefabInfo? replacement = null;
            if (original is { IsPart: false } && !IsStreetTile(original) && !original.IsBridge)
                replacement = Closest(original, candidates[(original.HasDifficultyTier, original.DifficultyTier, isTrader)]);
            result.Add(new(group.Key, group.Count(), original, replacement, isTrader));
        }
        return result;
    }

    // Older or incomplete facts can lack the flag, so the name counts too.
    internal static bool IsStreetTile(StoredPrefabInfo info) =>
        info.IsStreetTile || info.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase);

    internal static Dictionary<string, StoredPrefabInfo> Index(IEnumerable<StoredPrefabInfo> stored)
    {
        var byName = new Dictionary<string, StoredPrefabInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in stored) byName.TryAdd(info.Name, info);
        return byName;
    }

    /// <summary>The footprint size of a prefab, from <paramref name="stored"/> if the library doesn't have it. Null if nothing tells.</summary>
    internal static (int X, int Z)? SizeOf(PrefabInstance prefab, PrefabLibrary library, IReadOnlyDictionary<string, StoredPrefabInfo>? stored) =>
        library.Find(prefab.Name)?.Footprint(prefab.Rotation) ?? stored?.GetValueOrDefault(prefab.Name)?.Footprint(prefab.Rotation);

    /// <summary>
    /// <see cref="PrefabPlacer.Footprint(World, PrefabInstance, PrefabLibrary)"/> with the saved size of a prefab the library doesn't have.
    /// Without a saved size it is one cell there too.
    /// </summary>
    internal static GridRect Footprint(World world, PrefabInstance prefab, PrefabLibrary library, IReadOnlyDictionary<string, StoredPrefabInfo>? stored)
    {
        var (width, depth) = SizeOf(prefab, library, stored) ?? (1, 1);
        int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
        return new(x, z, x + width, z + depth);
    }

    private static PrefabInfo? Closest(StoredPrefabInfo original, IEnumerable<PrefabInfo> candidates)
    {
        var zoning = new HashSet<string>(original.Zoning, StringComparer.OrdinalIgnoreCase);
        return candidates.Where(p => Fits(original, p) && zoning.SetEquals(p.Zoning))
            .OrderByDescending(p => (long)p.Size.X * p.Size.Z)
            .ThenBy(p => Math.Abs((long)p.Size.Y - original.Size.Y))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>Whether the footprint fits inside the original's when both face the same way.</summary>
    internal static bool Fits(StoredPrefabInfo original, PrefabInfo prefab)
    {
        // Compare facing north. Rotating both footprints by the same amount preserves the fit in every instance.
        var (oldX, oldZ) = original.Footprint(original.RotationToFaceNorth);
        var (x, z) = prefab.Footprint(prefab.RotationToFaceNorth);
        return x > 0 && z > 0 && x <= oldX && z <= oldZ;
    }

    public static PrefabInstance BuildReplacement(PrefabInstance instance, StoredPrefabInfo original, PrefabInfo replacement)
    {
        int front = (instance.Rotation - original.RotationToFaceNorth) & 3;
        int rotation = (front + replacement.RotationToFaceNorth) & 3;
        var (oldX, oldZ) = original.Footprint(instance.Rotation);
        var (newX, newZ) = replacement.Footprint(rotation);
        var position = instance.Position;
        // An unresolved instance already holds ground Y. A resolved instance remembers the offset applied to it.
        int groundY = instance.NeedsGroundLevelOffset ? position.Y : position.Y - (instance.GroundLevelOffset ?? original.YOffset);
        var result = instance.CloneAsNew();
        result.Group = instance.Group;
        result.Name = replacement.Name;
        result.Rotation = rotation;
        result.Position = new(position.X + (oldX - newX) / 2, groundY + replacement.YOffset, position.Z + (oldZ - newZ) / 2);
        result.GroundLevel = true;
        result.GroundLevelOffset = replacement.YOffset;
        return result;
    }

    public static bool Replace(World world, PrefabLibrary library, EditRunner edits, IReadOnlyList<MissingPoi> missing) =>
        edits.Run(world, "Replace missing POIs", session => Replace(world, library, missing, _ => true, session));

    /// <summary>
    /// Replaces the copies that <paramref name="within"/> accepts, with their own parts. Each group keeps its site.
    /// Returns the new record of each group with a replaced piece, by its old record, and the number of prefabs replaced.
    /// </summary>
    internal static (Dictionary<PlacedPoiGroup, PlacedPoiGroup> Groups, int Count) Replace(World world, PrefabLibrary library,
        IReadOnlyList<MissingPoi> missing, Func<PrefabInstance, bool> within, EditSession session,
        IReadOnlyDictionary<string, StoredPrefabInfo>? facts = null)
    {
        var byName = missing.Where(p => p is { Replacement: not null, Original: not null })
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var replaced = world.Prefabs.Select((prefab, index) => (Prefab: prefab, Index: index))
            .Where(t => byName.ContainsKey(t.Prefab.Name) && within(t.Prefab)).ToArray();
        if (replaced.Length == 0) return ([], 0);

        var sites = CaptureSites(world, library, replaced.Select(t => t.Prefab));
        var parts = TouchLeaving(world, library, [.. replaced.Select(t => (t.Prefab, byName[t.Prefab.Name].Original))], session, facts);
        var emptied = sites.Keys.ToDictionary(group => group, _ => new List<GridRect>());
        foreach (var (prefab, index) in replaced)
        {
            var poi = byName[prefab.Name];
            var after = world.Prefabs[index] = BuildReplacement(prefab, poi.Original!, poi.Replacement!);
            if (prefab.Group is not { } group) continue;
            var area = PlacedGroupSites.Footprint(world, prefab, library);
            var cells = PlacedGroupSites.Footprint(world, after, library);
            if (cells.Union(area) != cells) emptied[group].Add(area);
        }
        world.Prefabs.RemoveAll(parts.Contains);
        return (sites.ToDictionary(t => t.Key, t => PlacedGroupSites.KeepSite(world, library, t.Key, t.Value, emptied[t.Key])), replaced.Length);
    }

    internal static Dictionary<PlacedPoiGroup, PlacedGroupSites.Site> CaptureSites(World world, PrefabLibrary library, IEnumerable<PrefabInstance> prefabs)
    {
        var groups = prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
        return world.Prefabs.Where(p => p.Group is { } group && groups.Contains(group)).GroupBy(p => p.Group!)
            .ToDictionary(g => g.Key, g => PlacedGroupSites.For(world, library, g));
    }

    /// <summary>
    /// Saves the prefabs for undo and returns the loose parts that belong to the ones that leave, as
    /// <see cref="PrefabPlacer.Contents(World, PrefabLibrary, PrefabInstance)"/> finds them. A loose POI on a street tile
    /// stays, and so do its parts: <paramref name="facts"/> tell which missing prefabs are POIs.
    /// </summary>
    internal static HashSet<PrefabInstance> TouchLeaving(World world, PrefabLibrary library,
        IReadOnlyList<(PrefabInstance Prefab, StoredPrefabInfo? Original)> leaving, EditSession session,
        IReadOnlyDictionary<string, StoredPrefabInfo>? facts = null)
    {
        var gone = leaving.Select(t => t.Prefab).ToHashSet();
        var owners = new List<(GridRect Cells, bool Tile)>();
        var bounds = GridRect.Empty;
        foreach (var (prefab, original) in leaving)
        {
            bounds = bounds.Union(PlacedGroupSites.Footprint(world, prefab, library));
            if (original is null) continue;
            var (width, depth) = original.Footprint(prefab.Rotation);
            int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
            var cells = new GridRect(x, z, x + width, z + depth);
            bounds = bounds.Union(cells);
            if (!original.IsPart) owners.Add((cells, IsStreetTile(original)));
        }

        var parts = new HashSet<PrefabInstance>();
        List<GridRect>? staying = null;
        foreach (var part in world.Prefabs)
        {
            if (part.Group is not null || TunnelPrefabs.IsPiece(part.Name) || library.Find(part.Name) is not { IsPart: true }) continue;
            var cells = PrefabPlacer.Footprint(world, part, library);
            var holders = owners.Where(owner => owner.Cells.Union(cells) == owner.Cells).ToArray();
            if (holders.Length == 0) continue;
            if (holders.All(owner => owner.Tile))
            {
                staying ??= [.. world.Prefabs.Where(p => !gone.Contains(p)).Select(PoiCells).OfType<GridRect>()];
                if (staying.Any(poi => poi.Union(cells) == poi)) continue;
            }
            parts.Add(part);
            bounds = bounds.Union(cells);
        }
        session.TouchList(world.Prefabs, p => p.Clone(), bounds.Clamp(world.Size, world.Size));
        return parts;

        GridRect? PoiCells(PrefabInstance p)
        {
            if (library.Find(p.Name) is { } info) return info is { IsPart: false, IsStreetTile: false } ? PrefabPlacer.Footprint(world, p, library) : null;
            if ((p.Group?.Facts?.GetValueOrDefault(p.Name) ?? facts?.GetValueOrDefault(p.Name)) is not { IsPart: false } known || IsStreetTile(known)) return null;
            var (width, depth) = known.Footprint(p.Rotation);
            int x = world.WorldToGrid(p.Position.X), z = world.WorldToGrid(p.Position.Z);
            return new(x, z, x + width, z + depth);
        }
    }
}
