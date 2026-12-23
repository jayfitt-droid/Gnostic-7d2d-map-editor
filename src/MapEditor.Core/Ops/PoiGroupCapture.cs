using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public sealed record PoiGroupCapture(IReadOnlyList<PoiGroupPiece> Pieces, int Ground, int Bridges, int Unknown, int Riders, int Spawns)
{
    public string? Refusal => Pieces.Count < 2 ? "At least two eligible prefabs are needed to save a group." : null;

    public static PoiGroupCapture Capture(World world, PrefabLibrary library, IEnumerable<PrefabInstance> prefabs,
        IEnumerable<SpawnPoint> spawns, Func<PrefabInstance, bool> isBridgePiece)
    {
        var selection = new PrefabGroup(world, library, prefabs, []);
        var ordered = world.Prefabs.Where(selection.MovingPrefabs.Contains).ToArray();
        var bridges = ordered.Where(isBridgePiece).ToHashSet();
        var known = ordered.Where(p => !bridges.Contains(p) && library.Find(p.Name) is not null)
            .ToDictionary(p => p, p => library.Find(p.Name)!);
        int unknown = ordered.Length - bridges.Count - known.Count;
        var included = ordered.Where(p => known.ContainsKey(p) &&
            (selection.ParentOf(p) is not { } parent || known.ContainsKey(parent))).ToArray();
        int riders = known.Count - included.Length;
        int spawnCount = spawns.Distinct().Count();
        if (included.Length < 2) return new([], 0, bridges.Count, unknown, riders, spawnCount);

        var grounds = included.ToDictionary(p => p, p => p.Group?.Ground ??
            selection.SurfaceGround(known[p], PrefabPlacer.Footprint(world, p, library)));
        var levels = included.Where(p => known[p].IsStreetTile).ToArray();
        if (levels.Length == 0) levels = included.Where(p => !known[p].IsPart && selection.ParentOf(p) is null).ToArray();
        if (levels.Length == 0) levels = included;
        int level = (int)PoiGroup.CommonGround(levels.Select(p => (long)grounds[p]));

        int Shift(PrefabInstance p)
        {
            if (p.Group is { } group) return level - group.Ground;
            if (selection.ParentOf(p) is { } parent) return Shift(parent);
            int oldY = GroundLevel.ForComparison(p, library).Y;
            return PrefabPlacer.PrefabY(known[p], level) + selection.HeightOffset(p, known[p]) - oldY;
        }

        int x = included.Min(p => p.Position.X), z = included.Min(p => p.Position.Z);
        var pieces = included.Select(p => new PoiGroupPiece(p.Name,
            new(checked(p.Position.X - x), checked(GroundLevel.ForComparison(p, library).Y + Shift(p)),
                checked(p.Position.Z - z)), p.Rotation & 3)).ToArray();
        return new(pieces, level, bridges.Count, unknown, riders, spawnCount);
    }
}
