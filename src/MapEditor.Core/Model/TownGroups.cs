using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>Finds towns from the footprints of placed street tiles.</summary>
public static class TownGroups
{
    internal static GridRect? StreetTileFootprint(World world, PrefabInstance prefab, PrefabInfo? info)
    {
        if (!(info?.IsStreetTile ?? prefab.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)))
            return null;
        if (info is not null)
            return PrefabPlacer.Footprint(world, info, prefab.Position.X, prefab.Position.Z, prefab.Rotation);

        int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
        return new GridRect(x, z, x + TownSiteStage.Cell, z + TownSiteStage.Cell);
    }

    /// <summary>Groups footprints that share part of an edge, allowing a one-metre gap.</summary>
    public static IReadOnlyList<IReadOnlyList<GridRect>> Group(IEnumerable<GridRect> footprints)
    {
        var tiles = new Dictionary<(int, int), GridRect>();
        foreach (var tile in footprints)
            tiles[(tile.X0, tile.Z0)] = tile;

        var all = tiles.Values.ToArray();
        var seen = new bool[all.Length];
        var queue = new Queue<int>();
        var towns = new List<IReadOnlyList<GridRect>>();
        for (int start = 0; start < all.Length; start++)
        {
            if (seen[start]) continue;
            var town = new List<GridRect>();
            towns.Add(town);
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.TryDequeue(out int current))
            {
                town.Add(all[current]);
                for (int i = 0; i < all.Length; i++)
                    if (!seen[i] && SharesEdge(all[current], all[i]))
                    {
                        seen[i] = true;
                        queue.Enqueue(i);
                    }
            }
        }
        return towns;
    }

    private static bool SharesEdge(GridRect a, GridRect b)
    {
        const int Tolerance = 1;
        int overlapX = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
        int overlapZ = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
        bool sideBySide = Math.Abs(a.X1 - b.X0) <= Tolerance || Math.Abs(b.X1 - a.X0) <= Tolerance;
        bool endToEnd = Math.Abs(a.Z1 - b.Z0) <= Tolerance || Math.Abs(b.Z1 - a.Z0) <= Tolerance;
        return (sideBySide && overlapZ > 0) || (endToEnd && overlapX > 0);
    }
}
