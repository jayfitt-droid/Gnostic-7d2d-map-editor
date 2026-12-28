using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

internal enum RampPart { None, Road, Bank }

/// <summary>
/// The cells one built ramp of a Bridge tool bridge covers, worked out from the bridge: its record has no entry for a cell
/// that already looked as the ramp wanted it (#905).
/// </summary>
internal sealed class RampCover
{
    private readonly RoadPath _road;
    private readonly Lazy<List<(GridRect Rect, bool Bridge, bool StreetTile)>> _footprints;
    private readonly Lazy<List<GridRect>> _streetTiles;

    /// <summary>The ramp's place in <see cref="PlacedBridge.Grounds"/>.</summary>
    internal int Record { get; }

    /// <summary>Everything the ramp's road and banks can reach.</summary>
    internal GridRect Area { get; }

    private RampCover(World world, PrefabLibrary library, PlacedBridge bridge, IEnumerable<PlacedBridge> newer, RoadPath road, int record)
    {
        (_road, Record) = (road, record);
        var (a, b) = (road.Points[0], road.Points[1]);
        Area = Around(new GridRect((int)MathF.Floor(MathF.Min(a.X, b.X)), (int)MathF.Floor(MathF.Min(a.Y, b.Y)),
            (int)MathF.Ceiling(MathF.Max(a.X, b.X)), (int)MathF.Ceiling(MathF.Max(a.Y, b.Y)))).Clamp(world.Size, world.Size);
        _footprints = new(() =>
        {
            // As the road painter had them: no paint under a bridge or on a placed group, and no grading under any prefab.
            var found = new List<(GridRect, bool, bool)> { (bridge.Where.Rect, true, false) };
            // A newer bridge wasn't there yet.
            var later = PlacedPrefab.FindMatches(world.Prefabs, newer.SelectMany(n => n.Prefabs)).Select(p => p.Prefab).ToHashSet();
            foreach (var prefab in world.Prefabs)
            {
                var rect = PrefabPlacer.Footprint(world, prefab, library);
                if (!GroupGroundEdit.Overlaps(rect, Area) || later.Contains(prefab)) continue;
                var info = library.Find(prefab.Name);
                found.Add((rect, info?.IsBridge == true, info?.IsStreetTile == true));
            }
            foreach (var site in PlacedGroupSites.Read(world, library).Areas)
                if (GroupGroundEdit.Overlaps(site, Area)) found.Add((site, true, true));
            return found;
        });
        _streetTiles = new(() => [.. _footprints.Value.Where(f => f.StreetTile).Select(f => f.Rect)]);
    }

    /// <summary>The ramps <paramref name="bridge"/> was built with, before the bridges in <paramref name="newer"/>.</summary>
    internal static List<RampCover> Of(World world, PrefabLibrary library, PlacedBridge bridge, IEnumerable<PlacedBridge> newer)
    {
        var covers = new List<RampCover>();
        // The footings' record comes first, then the start's ramp and the end's.
        int last = bridge.Grounds.Count - 1;
        if (last < 1) return covers;
        foreach (bool atStart in new[] { true, false })
            if (BridgeTool.BuiltRamp(world, library, bridge, atStart) is { } road)
                covers.Add(new(world, library, bridge, newer, road, atStart ? 1 : last));
        return covers;
    }

    /// <summary>The area plus the farthest a ramp's banks reach.</summary>
    internal static GridRect Around(GridRect area)
    {
        int reach = (int)MathF.Ceiling(new RoadPath([], RoadType.Asphalt, BridgeOp.Width / 2f).MaxReach);
        return new(area.X0 - reach, area.Z0 - reach, area.X1 + reach, area.Z1 + reach);
    }

    /// <summary>Whether the ramp paints the cell, or may lay its bank on it.</summary>
    internal RampPart PartAt(int x, int z)
    {
        if (!Area.Contains(x, z)) return RampPart.None;
        bool onRoad = RoadOp.Locate(_road, x, z).OnRoad;
        return _footprints.Value.Any(f => (f.Bridge || !onRoad) && f.Rect.Contains(x, z)) ? RampPart.None
            : onRoad ? RampPart.Road : RampPart.Bank;
    }

    /// <summary>The height the ramp's bank gives a cell beside its road that is at <paramref name="ground"/> without it.</summary>
    internal ushort BankOn(int x, int z, ushort ground, Func<int, int, int> heightAt)
    {
        var (_, fromEdge, along) = RoadOp.Locate(_road, x, z);
        // The road's height at the nearest cell of its middle. The ground under the deck and past the tip isn't the ramp's.
        var (a, b) = (_road.Points[0], _road.Points[1]);
        float length = Vector2.Distance(a, b);
        var nearest = Vector2.Lerp(a, b, Math.Clamp(along, 0.5f / length, 1 - 0.5f / length));
        float ramp = World.HeightToMetres((ushort)heightAt((int)nearest.X, (int)nearest.Y));
        return RoadOp.Graded(_road, ground, ramp, fromEdge, x, z, _streetTiles.Value);
    }
}

/// <summary>
/// The Bridge tool bridges that stay up while older roads, POIs or a bridge under them come down. Make one for the whole
/// take-down: each bridge's ramps are worked out once, before the first <see cref="HandOn"/> changes its records.
/// </summary>
internal sealed class StandingBridges(World world, PrefabLibrary library, List<PlacedBridge>? all, EditSession session,
    PlacedBridge? after = null, bool paintOnly = false)
{
    private readonly Dictionary<PlacedBridge, List<RampCover>> _ramps = [];

    /// <summary>
    /// Before the older <paramref name="grounds"/> are restored: where a standing bridge was built on the ground they left, its
    /// record takes over the ground from before both (#317, #842). Taking that bridge down later puts it back, whatever order
    /// they come down in. Returns the cells the restore must treat differently.
    /// </summary>
    internal GroundRecord.HandedOn? HandOn(params IReadOnlyList<byte[]> grounds)
    {
        if (all is not { Count: > 0 }) return null;
        GridRect[] areas = [.. grounds.Where(g => g.Length > 0).Select(GroundRecord.BoundsOf)];
        if (areas.Length == 0) return null;
        // Their records, or the longest ramps they could have, reach the ground.
        var over = all.Skip(after is null ? 0 : all.IndexOf(after) + 1).Where(b => b.Grounds.Select(GroundRecord.BoundsOf)
            .Append(RampCover.Around(BridgeTool.KeepClearArea(b, world.Size)))
            .Any(reach => areas.Any(area => GroupGroundEdit.Overlaps(area, reach)))).ToList();
        if (over.Count == 0) return null;
        session.TouchList(all, b => b.Clone(), GridRect.Empty);

        // Each record is a layer of its own: a ramp's bank lies on what the records before it left.
        var layers = over.SelectMany(b => b.Grounds.Select((ground, i) => (Bridge: b, Index: i, Grounds: new List<byte[]> { ground }))).ToList();
        var kept = GroundRecord.HandOn(world, grounds, [.. layers.Select(l => l.Grounds)],
            ramps: [.. layers.Select(l => RampsOf(l.Bridge).Find(ramp => ramp.Record == l.Index))], paintOnly: paintOnly);
        foreach (var (bridge, index, ground) in layers) bridge.Grounds[index] = ground[0];
        return kept;
    }

    private List<RampCover> RampsOf(PlacedBridge bridge)
    {
        if (!_ramps.TryGetValue(bridge, out var ramps))
            _ramps[bridge] = ramps = RampCover.Of(world, library, bridge, all!.Skip(all!.IndexOf(bridge) + 1));
        return ramps;
    }
}
