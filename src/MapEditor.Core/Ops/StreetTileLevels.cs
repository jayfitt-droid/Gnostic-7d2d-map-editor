using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>The street tiles standing in a world and the height each one's ground is level at. Left out are tiles in placed
/// groups, and tiles whose prefab is missing: their level isn't known.</summary>
internal sealed class StreetTileLevels
{
    private const int Bucket = 128;
    private readonly Dictionary<(int, int), List<(GridRect Cells, ushort Level)>> _buckets = [];

    /// <param name="leaving">Prefabs that go in the same edit: their tiles keep nothing.</param>
    internal StreetTileLevels(World world, PrefabLibrary library, IReadOnlySet<PrefabInstance>? leaving = null)
    {
        foreach (var prefab in world.Prefabs)
        {
            if (prefab.Group is not null || leaving?.Contains(prefab) == true) continue;
            if (library.Find(prefab.Name) is not { } info) continue;
            if (TownGroups.StreetTileFootprint(world, prefab, info)?.Clamp(world.Size, world.Size) is not { IsEmpty: false } cells) continue;
            ushort level = World.MetresToHeight(PrefabPlacer.GroundUnder(info, prefab.Position.Y + (prefab.NeedsGroundLevelOffset ? info.YOffset : 0)));
            for (int z = cells.Z0 / Bucket; z <= (cells.Z1 - 1) / Bucket; z++)
                for (int x = cells.X0 / Bucket; x <= (cells.X1 - 1) / Bucket; x++)
                {
                    if (!_buckets.TryGetValue((x, z), out var tiles)) _buckets[(x, z)] = tiles = [];
                    tiles.Add((cells, level));
                }
        }
    }

    /// <summary>Whether a street tile keeps this cell at <paramref name="height"/>: the cell is under it, at its level.</summary>
    internal bool Keeps(int x, int z, ushort height)
    {
        if (!_buckets.TryGetValue((x / Bucket, z / Bucket), out var tiles)) return false;
        foreach (var (cells, level) in tiles)
            if (cells.Contains(x, z) && level == height) return true;
        return false;
    }
}
