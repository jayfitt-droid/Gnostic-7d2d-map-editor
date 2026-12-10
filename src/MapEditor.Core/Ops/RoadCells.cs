using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

internal static class RoadCells
{
    /// <summary>Whether any nonempty road-layer cell exists in the rectangle expanded by <paramref name="reach"/>.</summary>
    internal static bool AnyNear(World world, GridRect cells, int reach)
    {
        if (world.Roads is not { } roads) return false;
        var near = new GridRect(cells.X0 - reach, cells.Z0 - reach, cells.X1 + reach, cells.Z1 + reach)
            .Clamp(world.Size, world.Size);
        int width = near.X1 - near.X0;
        if (width <= 0) return false;
        for (int z = near.Z0; z < near.Z1; z++)
            if (roads.Row(z).Slice(near.X0, width).ContainsAnyExcept((byte)0)) return true;
        return false;
    }

    /// <summary>All nonempty road-layer cells in the rectangle expanded by <paramref name="reach"/>.</summary>
    internal static IEnumerable<(int X, int Z, byte Paint)> Near(World world, GridRect cells, int reach)
    {
        if (world.Roads is not { } roads) yield break;
        var near = new GridRect(cells.X0 - reach, cells.Z0 - reach, cells.X1 + reach, cells.Z1 + reach)
            .Clamp(world.Size, world.Size);
        int width = near.X1 - near.X0;
        if (width <= 0) yield break;
        for (int z = near.Z0; z < near.Z1; z++)
        {
            if (!roads.Row(z).Slice(near.X0, width).ContainsAnyExcept((byte)0)) continue;
            for (int x = near.X0; x < near.X1; x++)
            {
                byte paint = roads[x, z];
                if (paint != 0) yield return (x, z, paint);
            }
        }
    }

    /// <summary>Asphalt and gravel cells within <paramref name="reach"/> metres of a footprint.</summary>
    internal static IEnumerable<(int X, int Z)> Touching(World world, GridRect cells, int reach)
    {
        foreach (var (x, z, paint) in Near(world, cells, reach))
        {
            if (!RoadPaint.IsRoad(paint)) continue;
            int dx = x < cells.X0 ? cells.X0 - x : x >= cells.X1 ? x - (cells.X1 - 1) : 0;
            int dz = z < cells.Z0 ? cells.Z0 - z : z >= cells.Z1 ? z - (cells.Z1 - 1) : 0;
            if (dx * dx + dz * dz <= reach * reach) yield return (x, z);
        }
    }
}
