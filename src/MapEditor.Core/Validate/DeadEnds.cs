using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Validate;

/// <summary>An unconnected street exit at a grid cell. Directions are north (+Z), east, south and west.</summary>
public sealed record DeadEnd(PrefabInstance Tile, int Dir, int X, int Z);

public static class DeadEnds
{
    private const int ProbeReach = 6;

    public static List<DeadEnd> Find(World world, PrefabLibrary library)
    {
        if (library.Count == 0) return [];

        var tiles = HighwayStage.ReadStreetTiles(world, library);
        Func<(int, int), bool> hasTile = tiles.ContainsKey;
        var results = new List<DeadEnd>();
        foreach (var (prefab, tile) in tiles.Values)
            for (int dir = 0; dir < 4; dir++)
            {
                if ((tile.Exits & (1 << dir)) == 0 || HighwayStage.AdjacentStreetTile(tile.Rect, dir, hasTile) is not null)
                    continue;

                var exit = tile.ExitPoint(dir);
                int x = (int)exit.X, z = (int)exit.Y;
                var outward = HighwayStage.Outward(dir);
                int dx = (int)outward.X, dz = (int)outward.Y;
                if (!world.Height.Contains(x, z) || !world.Height.Contains(x + dx, z + dz)) continue;
                if (world.Roads is { } roads && HasRoad(roads, x, z, dx, dz)) continue;
                results.Add(new(prefab, dir, x, z));
            }
        return results;
    }

    private static bool HasRoad(Grid<byte> roads, int x, int z, int dx, int dz)
    {
        // Highways start with a straight lead. A short town link can turn at the exit,
        // so also check to either side of the centre line.
        for (int ahead = 1; ahead <= ProbeReach; ahead++)
            for (int side = -ProbeReach; side <= ProbeReach; side++)
            {
                int px = x + dx * ahead + dz * side;
                int pz = z + dz * ahead - dx * side;
                if (roads.Contains(px, pz) && RoadPaint.IsRoad(roads[px, pz])) return true;
            }
        return false;
    }
}
