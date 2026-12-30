using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>Builds planned outskirts into the world.</summary>
public static class OutskirtBuilder
{
    /// <summary>How close to a street the level ground round a POI starts to give way to the street's own bank, in metres.</summary>
    private const int RoadClearance = 4;

    /// <summary>The same for the town's street tiles.</summary>
    private const int TileClearance = 6;

    /// <summary>
    /// Draws the streets, levels the lots, adds the POIs and draws their connecting roads as part of
    /// <paramref name="session"/>. Returns the area changed.
    /// </summary>
    public static GridRect Apply(World world, PrefabLibrary library, OutskirtPlan plan, EditSession session)
    {
        if (plan.Streets.Count == 0) return GridRect.Empty;
        world.Roads ??= new Grid<byte>(world.Size, world.Size);
        var changed = GridRect.Empty;
        // The town's tiles keep their ground and paint; a street only paints its round end over the tile's edge.
        var index = new RoadOp.PrefabFootprintIndex(world, library);
        foreach (var street in plan.Streets) changed = changed.Union(Draw(street, index, plan.Tiles, capOnly: true));

        changed = changed.Union(LevelLots(world, plan, session));
        session.TouchList(world.Prefabs, p => p.Clone(), plan.Bounds.Clamp(world.Size, world.Size));
        world.Prefabs.AddRange(plan.Lots.Select(l => l.Poi));
        world.Prefabs.AddRange(plan.Parts);

        index = new RoadOp.PrefabFootprintIndex(world, library);
        var lots = plan.Lots.Select(l => l.Cells).ToList();
        foreach (var drive in plan.Lots.SelectMany(l => l.Drives)) changed = changed.Union(Draw(drive, index, lots, capOnly: false));

        var locked = RoadSteps.UnderPrefab(world, library);
        var nearExit = RoadSteps.NearStreetExit(world, library);
        var streetTiles = new PrefabPlacer.StreetTileIndex(world, library, [.. plan.Options.BridgeAreas, .. plan.Options.Tunnels.Ground]);
        foreach (var road in plan.Streets.Concat(plan.Lots.SelectMany(l => l.Drives)))
            changed = changed.Union(RoadSteps.Ease(world, road.Line, road.Radius, library, session, locked, nearExit, streetTiles));
        return changed;

        GridRect Draw(OutskirtRoad road, RoadOp.PrefabFootprintIndex prefabs, IReadOnlyList<GridRect> keep, bool capOnly)
        {
            var path = new RoadPath(road.Line, road.Type, road.Radius);
            var before = world.Roads!;
            var ends = new[] { road.Line[0], road.Line[^1] };
            float reach = path.MaxReach + 1;
            var (x0, x1, z0, z1) = (road.Line.Min(p => p.X) - reach, road.Line.Max(p => p.X) + reach, road.Line.Min(p => p.Y) - reach, road.Line.Max(p => p.Y) + reach);
            var near = keep.Where(r => r.X0 < x1 && r.X1 > x0 && r.Z0 < z1 && r.Z1 > z0).ToArray();
            return RoadOp.Draw(world, path, [.. road.Line], [.. road.Heights], session, library, TownGenerator.KeepBridges(world, plan.Options.BridgeAreas, key =>
            {
                int x = key % world.Size, z = key / world.Size;
                foreach (var r in near)
                    if (r.Contains(x, z))
                    {
                        // At a town exit the end's round cap meets the tile's own street.
                        var p = new Vector2(x + 0.5f, z + 0.5f);
                        return (capOnly && ends.Any(e => Vector2.DistanceSquared(e, p) <= road.Radius * road.Radius && Geometry.Distance(r, e) < 2), false);
                    }
                // Where it meets a road that is there, that road keeps its height, and asphalt covers its shoulder.
                byte existing = before.Data[key];
                return RoadPaint.IsRoad(existing) ? (existing != (byte)RoadType.Asphalt, false) : (true, true);
            }), prefabs, keepGround: plan.Options.Tunnels.Ground);
        }
    }

    /// <summary>
    /// Levels every lot and blends the ground between them. All lots are done together: levelling them one by one would
    /// let each one's blend spoil the level ground of the lots beside it.
    /// </summary>
    private static GridRect LevelLots(World world, OutskirtPlan plan, EditSession session)
    {
        const int blend = PrefabPlacer.PoiBlend;
        var bounds = plan.Lots.Aggregate(GridRect.Empty, (r, l) => r.Union(l.Cells));
        if (bounds.IsEmpty) return bounds;
        var area = new GridRect(bounds.X0 - blend, bounds.Z0 - blend, bounds.X1 + blend, bounds.Z1 + blend).Clamp(world.Size, world.Size);
        int width = area.X1 - area.X0, depth = area.Z1 - area.Z0;
        // Of the lots in reach of a cell, the nearer ones count for more; right at a lot's edge only that lot counts.
        var sum = new float[width * depth];
        var weight = new float[width * depth];
        var pull = new float[width * depth];
        foreach (var lot in plan.Lots)
        {
            var c = lot.Cells;
            var reach = new GridRect(c.X0 - blend, c.Z0 - blend, c.X1 + blend, c.Z1 + blend).Clamp(world.Size, world.Size);
            session.Touch(world.Height, reach);
            for (int z = reach.Z0; z < reach.Z1; z++)
                for (int x = reach.X0; x < reach.X1; x++)
                {
                    int dx = Math.Max(0, Math.Max(c.X0 - x, x - c.X1 + 1)), dz = Math.Max(0, Math.Max(c.Z0 - z, z - c.Z1 + 1));
                    float d = MathF.Sqrt(dx * dx + dz * dz), t = d / blend;
                    if (t >= 1) continue;
                    float near = 1 - t * t * (3 - 2 * t), w = d == 0 ? 1e6f : near / (d * d);
                    int i = x - area.X0 + (z - area.Z0) * width;
                    sum[i] += lot.Ground * w;
                    weight[i] += w;
                    pull[i] = Math.Max(pull[i], near);
                }
        }
        // How clear of the town's tiles each cell is: 0 on one, 1 from 6 m off.
        var clearOfTiles = new float[width * depth];
        Array.Fill(clearOfTiles, 1);
        foreach (var tile in plan.Tiles)
        {
            var beside = new GridRect(Math.Max(tile.X0 - TileClearance, area.X0), Math.Max(tile.Z0 - TileClearance, area.Z0),
                Math.Min(tile.X1 + TileClearance, area.X1), Math.Min(tile.Z1 + TileClearance, area.Z1));
            for (int z = beside.Z0; z < beside.Z1; z++)
                for (int x = beside.X0; x < beside.X1; x++)
                {
                    ref float clear = ref clearOfTiles[x - area.X0 + (z - area.Z0) * width];
                    clear = Math.Min(clear, Geometry.Distance(tile, new Vector2(x + 0.5f, z + 0.5f)) / TileClearance);
                }
        }
        var road = PrefabPlacer.RoadDistance(world, area, RoadClearance);
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                int i = x - area.X0 + (z - area.Z0) * width;
                if (weight[i] == 0) continue;
                float share = pull[i];
                if (share < 1)
                {
                    float clear = Math.Min((road?[i] ?? float.MaxValue) / RoadClearance, clearOfTiles[i]);
                    if (clear <= 0) continue;
                    share *= clear * clear * (3 - 2 * clear);
                }
                float now = World.HeightToMetres(world.Height[x, z]);
                world.Height[x, z] = World.MetresToHeight(now + (sum[i] / weight[i] - now) * share);
            }
        // Exactly level under the POIs, without what the sums round off.
        foreach (var lot in plan.Lots)
        {
            var c = lot.Cells.Clamp(world.Size, world.Size);
            for (int z = c.Z0; z < c.Z1; z++)
                for (int x = c.X0; x < c.X1; x++) world.Height[x, z] = World.MetresToHeight(lot.Ground);
        }
        return area;
    }
}
