using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Prefab facts saved with a project for use when a different game install lacks the prefab.</summary>
public sealed record StoredPrefabInfo(string Name, Int3 Size, int YOffset, int RotationToFaceNorth,
    IReadOnlyList<string> Zoning, int DifficultyTier, bool HasDifficultyTier, bool IsPart, bool IsStreetTile,
    bool IsBridge = false, bool IsTrader = false)
{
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
            info.DifficultyTier, info.HasDifficultyTier, info.IsPart, info.IsStreetTile, info.IsBridge, info.IsTrader);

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

    public static List<MissingPoi> FindMissing(World world, PrefabLibrary library, IEnumerable<StoredPrefabInfo> stored)
    {
        var missing = world.Prefabs.GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => library.Find(group.Key) is null)
            .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (missing.Count == 0) return [];
        var originals = Index(stored);
        var candidates = library.All.Where(p => !p.IsInternal && !p.IsPart && !p.IsStreetTile && !p.IsBridge)
            .ToLookup(p => (p.HasDifficultyTier, p.DifficultyTier, p.IsTrader));
        var result = new List<MissingPoi>();
        foreach (var group in missing)
        {
            var original = originals.GetValueOrDefault(group.Key);
            bool isTrader = original?.IsTrader == true || PrefabInfo.HasTraderName(group.Key);
            PrefabInfo? replacement = null;
            if (original is { IsPart: false, IsStreetTile: false, IsBridge: false }
                && !group.Key.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)
                && !group.Key.StartsWith("rwg_bridge_", StringComparison.OrdinalIgnoreCase))
                replacement = Closest(original, candidates[(original.HasDifficultyTier, original.DifficultyTier, isTrader)]);
            result.Add(new(group.Key, group.Count(), original, replacement, isTrader));
        }
        return result;
    }

    internal static Dictionary<string, StoredPrefabInfo> Index(IEnumerable<StoredPrefabInfo> stored)
    {
        var byName = new Dictionary<string, StoredPrefabInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var info in stored) byName.TryAdd(info.Name, info);
        return byName;
    }

    private static PrefabInfo? Closest(StoredPrefabInfo original, IEnumerable<PrefabInfo> candidates)
    {
        // Compare facing north. Rotating both footprints by the same amount preserves the fit in every instance.
        var (oldX, oldZ) = original.Footprint(original.RotationToFaceNorth);
        var zoning = new HashSet<string>(original.Zoning, StringComparer.OrdinalIgnoreCase);
        return candidates.Where(p =>
            {
                var (x, z) = p.Footprint(p.RotationToFaceNorth);
                return x > 0 && z > 0 && x <= oldX && z <= oldZ && zoning.SetEquals(p.Zoning);
            })
            .OrderByDescending(p => (long)p.Size.X * p.Size.Z)
            .ThenBy(p => Math.Abs((long)p.Size.Y - original.Size.Y))
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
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

    public static bool Replace(World world, PrefabLibrary library, EditRunner edits, IReadOnlyList<MissingPoi> missing)
    {
        var byName = missing.Where(p => p.Replacement is not null).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        return edits.Run(world, "Replace missing POIs", session =>
        {
            var parts = new HashSet<PrefabInstance>();
            var changedGroups = new HashSet<PlacedPoiGroup>();
            for (int i = 0; i < world.Prefabs.Count; i++)
            {
                var instance = world.Prefabs[i];
                if (!byName.TryGetValue(instance.Name, out var poi)) continue;
                var original = poi.Original!;
                var (width, depth) = original.Footprint(instance.Rotation);
                int x = world.WorldToGrid(instance.Position.X), z = world.WorldToGrid(instance.Position.Z);
                var bounds = new GridRect(x, z, x + width, z + depth);
                foreach (var part in PrefabPlacer.Contents(world, library, instance, bounds, isStreetTile: false))
                {
                    if (part.Group is null) parts.Add(part);
                    bounds = bounds.Union(PrefabPlacer.Footprint(world, part, library));
                }
                session.TouchList(world.Prefabs, p => p.Clone(), bounds.Clamp(world.Size, world.Size));
                if (instance.Group is { } group) changedGroups.Add(group);
                world.Prefabs[i] = BuildReplacement(instance, original, poi.Replacement!);
            }
            world.Prefabs.RemoveAll(parts.Contains);
            foreach (var group in changedGroups)
            {
                var members = world.Prefabs.Where(p => p.Group == group).ToArray();
                var facts = new Dictionary<string, StoredPrefabInfo>(group.Facts ?? new Dictionary<string, StoredPrefabInfo>(),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var member in members)
                    if (library.Find(member.Name) is { } info) facts[info.Name] = FactsFor(info);
                var updated = group with { Facts = facts };
                foreach (var member in members) member.Group = updated;
            }
        });
    }
}
