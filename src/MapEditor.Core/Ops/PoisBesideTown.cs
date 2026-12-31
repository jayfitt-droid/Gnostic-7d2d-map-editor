using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>A POI that stays too close to a planned town at another height, so the town's slope ends at it in a steep bank (#1082).</summary>
/// <param name="Cells">Its footprint in grid metres.</param>
/// <param name="Gap">Metres to the nearest street tile of the town.</param>
/// <param name="Rise">How many metres its ground is above the town's. Less than zero for a POI that is lower.</param>
public sealed record PoiBesideTown(string Name, GridRect Cells, float Gap, int Rise)
{
    /// <summary>How steep the ground between the town and the POI gets, in metres up or down for each metre.</summary>
    internal float Bank => BankOf(Rise, Gap);

    internal static float BankOf(int rise, float gap) => Math.Abs(rise) / Math.Max(gap, 1);
}

/// <summary>
/// The single POIs in a world that keep their ground when a town is built beside them (#1082). The town's build and the warning
/// in its plan both choose them here.
/// </summary>
public sealed class PoisBesideTown
{
    /// <summary>A bank lower than this, in metres, is no worse than the ones round any POI.</summary>
    public const int SmallestRise = 2;

    /// <summary>The slope is up to 1.5 times as steep in its middle as on average, so from here on its middle is over 45 degrees.</summary>
    public const float SteepestBank = 2 / 3f;

    private readonly List<(PrefabInstance Prefab, PrefabInfo Info, GridRect Cells)> _pois = [];
    private readonly List<(PrefabInstance Prefab, GridRect Cells)> _tiles = [];

    /// <summary>
    /// Reads the prefabs once, for any number of towns. The members of a placed group have the group's site. Parts, bridge sections
    /// and tunnels have no ground of their own.
    /// </summary>
    internal PoisBesideTown(World world, PrefabLibrary library, IReadOnlyList<PrefabInstance> prefabs)
    {
        foreach (var p in prefabs)
        {
            if (library.Find(p.Name) is not { IsPart: false, IsBridgeSection: false } info || TunnelPrefabs.IsPiece(p.Name)) continue;
            if (!info.IsStreetTile && p.Group is not null) continue;
            var cells = PrefabPlacer.Footprint(world, info, p.Position.X, p.Position.Z, p.Rotation).Clamp(world.Size, world.Size);
            if (cells.IsEmpty) continue;
            if (info.IsStreetTile) _tiles.Add((p, cells));
            else _pois.Add((p, info, cells));
        }
    }

    /// <summary>
    /// The POIs that stay in reach of the town's slope. Not those on a street tile that stays, as they have the tile's ground.
    /// Where a POI is on one of the town's own tiles, the tile comes first: a hole in the town's level ground would be worse.
    /// </summary>
    /// <param name="tilesYield">Whether the town leaves out a tile that a POI is on, so that the POI stays beside the others.</param>
    internal List<(PrefabInfo Info, GridRect Cells, float Gap, int Ground)> StayingBeside(TownPlan plan, bool tilesYield = false)
    {
        var staying = new List<(PrefabInfo, GridRect, float, int)>();
        if (plan.Tiles.Count == 0) return staying;
        var bounds = plan.Bounds;
        var reach = new GridRect(bounds.X0 - plan.Blend, bounds.Z0 - plan.Blend, bounds.X1 + plan.Blend, bounds.Z1 + plan.Blend);
        var town = plan.Tiles.Select(t => t.Cells).ToList();
        int blend = plan.Blend;
        if (tilesYield && town.RemoveAll(t => _pois.Any(p => Overlaps(t, p.Cells))) > 0) blend = TownPlan.BlendOf(town.Count);
        if (town.Count == 0) return staying;
        HashSet<PrefabInstance>? removed = null;
        List<GridRect>? tiles = null;
        foreach (var (prefab, info, cells) in _pois)
        {
            if (!Overlaps(cells, reach)) continue;
            removed ??= [.. plan.Removed];
            if (removed.Contains(prefab) || town.Any(t => Overlaps(t, cells))) continue;
            float gap = town.Min(t => GapBetween(t, cells));
            if (gap >= blend) continue;
            tiles ??= [.. _tiles.Where(t => Overlaps(t.Cells, reach) && !removed.Contains(t.Prefab)).Select(t => t.Cells)];
            if (tiles.Any(t => t.Union(cells) == t)) continue;
            staying.Add((info, cells, gap, PrefabPlacer.GroundUnder(info, prefab.Position.Y)));
        }
        return staying;
    }

    /// <summary>
    /// The POIs that get a steep bank when the planned towns are built, the nearest first and of those the ones with the most height
    /// between. A POI near two towns is there once, with its steepest bank.
    /// </summary>
    /// <param name="leaving">Prefabs that the build takes down first, or null.</param>
    /// <param name="tilesYield">As for <see cref="StayingBeside"/>.</param>
    public static IReadOnlyList<PoiBesideTown> TooClose(World world, PrefabLibrary library, IEnumerable<TownPlan> plans,
        IReadOnlySet<PrefabInstance>? leaving = null, bool tilesYield = false)
    {
        var worst = new Dictionary<(string, GridRect), PoiBesideTown>();
        PoisBesideTown? pois = null;
        foreach (var plan in plans)
        {
            // While a stage changes the world on another thread, the map shows the prefabs from before.
            pois ??= new(world, library, leaving is { Count: > 0 } ? [.. world.ShownPrefabs.Where(p => !leaving.Contains(p))] : world.ShownPrefabs);
            foreach (var (info, cells, gap, ground) in pois.StayingBeside(plan, tilesYield))
            {
                int rise = ground - plan.Ground;
                if (Math.Abs(rise) < SmallestRise || PoiBesideTown.BankOf(rise, gap) < SteepestBank) continue;
                var poi = new PoiBesideTown(info.Name, cells, gap, rise);
                if (!worst.TryGetValue((poi.Name, cells), out var other) || poi.Bank > other.Bank) worst[(poi.Name, cells)] = poi;
            }
        }
        return [.. worst.Values.OrderBy(p => p.Gap).ThenByDescending(p => Math.Abs(p.Rise)).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.Cells.Z0).ThenBy(p => p.Cells.X0)];
    }

    private static float GapBetween(GridRect a, GridRect b)
    {
        int dx = Math.Max(0, Math.Max(a.X0 - b.X1, b.X0 - a.X1)), dz = Math.Max(0, Math.Max(a.Z0 - b.Z1, b.Z0 - a.Z1));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    private static bool Overlaps(GridRect a, GridRect b) => a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;
}
