using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Validate;

/// <summary>
/// An unconnected street exit at a grid cell. Directions are north (+Z), east, south and west.
/// Blocker is the street tile whose closed side the exit faces, or null when nothing is in front of it.
/// </summary>
public sealed record DeadEnd(PrefabInstance Tile, int Dir, int X, int Z, PrefabInstance? Blocker = null);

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
                // An exit into the tile's own placed group is part of the group's layout.
                if ((tile.Exits & (1 << dir)) == 0 || !tile.LeavesGroup(dir)) continue;

                PrefabInstance? blocker = null;
                if (HighwayStage.AdjacentStreetTile(tile.Rect, dir, hasTile) is { } neighbour)
                {
                    var (neighbourPrefab, neighbourTile) = tiles[neighbour];
                    int facing = (dir + 2) & 3;
                    // A tile whose street shape isn't known has no closed side to report.
                    if (neighbourTile.Exits == 0 || (neighbourTile.Exits & (1 << facing)) != 0) continue;
                    blocker = neighbourPrefab;
                }

                var exit = tile.ExitPoint(dir);
                int x = (int)exit.X, z = (int)exit.Y;
                var outward = HighwayStage.Outward(dir);
                int dx = (int)outward.X, dz = (int)outward.Y;
                if (!world.Height.Contains(x, z) || !world.Height.Contains(x + dx, z + dz)) continue;
                if (blocker is null && world.Roads is { } roads && HasRoad(roads, x, z, dx, dz)) continue;
                results.Add(new(prefab, dir, x, z, blocker));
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
