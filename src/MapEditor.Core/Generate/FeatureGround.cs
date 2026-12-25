using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The ground when features go in or come out. The loose prefabs placed on features that come out keep the level they were
/// given, and the ground around them slopes to what the features took off (#814). The ground records of roads, POIs and bridges
/// follow the ground both ways (#811).
/// </summary>
internal static class FeatureGround
{
    /// <summary>Metres of slope for each metre between a prefab's level and the ground that comes back.</summary>
    private const int SlopeRun = 4;

    /// <summary>A prefab counts as levelled when at least one in this many of its cells is at its level.</summary>
    private const int LevelShare = 4;

    /// <summary>A loose prefab on levelled ground: its cells at that level, and the wilderness POI it belongs to, if any.</summary>
    private sealed record Standing(GridRect Footprint, ushort Level, int Blend, List<(int X, int Z)> Cells, WildernessPoi? Poi);

    /// <summary>
    /// A ground record of something that can stand on a feature. <paramref name="Poi"/> is set for a wilderness POI's own
    /// ground, not for its road's.
    /// </summary>
    private sealed record Layer(Func<byte[]> Read, Action<byte[], EditSession> Write, WildernessPoi? Poi = null);

    /// <summary>
    /// Everything with a ground record, newest first, in the order the stages take it down: the tool bridges (built again at the
    /// end of every stage run), the wilderness POIs and their roads, then the highways. Projects from before
    /// <see cref="HighwayRoad.GroundOrder"/> have no order saved.
    /// </summary>
    private static List<Layer> LayersOf(GeneratorSettings? stages, List<PlacedBridge>? bridges)
    {
        var layers = new List<Layer>();
        foreach (var bridge in Enumerable.Reverse(bridges ?? []))
            for (int i = bridge.Grounds.Count - 1; i >= 0; i--)
            {
                int part = i;
                layers.Add(new(() => bridge.Grounds[part], (ground, session) =>
                {
                    session.TouchList(bridges!, b => b.Clone(), GridRect.Empty);
                    bridge.Grounds[part] = ground;
                }));
            }
        if (stages is null) return layers;

        var pois = stages.PlacedWilderness;
        var drawn = pois.Where(p => p.Drawn).ToList();
        layers.AddRange(drawn.Select(p => (p.Order, Layer: new Layer(() => p.Ground, (ground, session) =>
            {
                session.TouchList(pois, x => x.Clone(), GridRect.Empty);
                p.Ground = ground;
            }, p)))
            .Concat(drawn.Where(p => p.Road is not null).Select(p => (Order: p.RoadOrder, Layer: new Layer(() => p.Road!.Ground, (ground, session) =>
            {
                session.TouchList(pois, x => x.Clone(), GridRect.Empty);
                p.Road!.Ground = ground;
            }))))
            .OrderByDescending(l => l.Order).Select(l => l.Layer));

        var roads = stages.PlacedRoads;
        layers.AddRange(Enumerable.Reverse(roads).Select(road => new Layer(() => road.Ground, (ground, session) =>
        {
            session.TouchList(roads, r => r.Clone(), GridRect.Empty);
            road.Ground = ground;
        })));
        return layers;
    }

    private static bool IsOn(byte[] ground, IReadOnlyList<GridRect> reaches) =>
        ground.Length > 0 && reaches.Any(r => GroupGroundEdit.Overlaps(r, GroundRecord.BoundsOf(ground)));

    /// <summary>
    /// Runs <paramref name="draw"/>, which presses <paramref name="made"/> into the ground. The ground records of what stands
    /// there follow, so taking it out later leaves the ground with only the features in it, not below <paramref name="floor"/> (#811).
    /// </summary>
    internal static void PressIn(World world, GeneratorSettings? stages, List<PlacedBridge>? bridges, IReadOnlyList<Feature> made,
        ushort floor, EditSession session, Action draw)
    {
        GridRect[] reaches = [.. made.Select(f => f.Reach(world.Size))];
        var layers = LayersOf(stages, bridges);
        if (!layers.Any(l => IsOn(l.Read(), reaches)))
        {
            draw();
            return;
        }
        var change = new Change(GroundRecord.SnapshotBeforeAfter(world, reaches, draw, heightsOnly: true));
        var tooLow = new Dictionary<int, int>();
        if (MoveRecords(world, change, layers, [], reaches, session, tooLow, floor)) return;

        // The ground under a bank would go below the floor, and below 0 it couldn't come back. The features dig less there.
        var keptUp = new Dictionary<int, List<int[]>>();
        foreach (var (key, missing) in tooLow.OrderBy(c => c.Key))
        {
            int x = key % world.Size, z = key / world.Size;
            world.Height[x, z] += (ushort)missing;
            // The parts of a long river come out in this order. The last one takes its share off again when the others have
            // already put their ground back, so the cell can't go below 0 on the way.
            int last = Array.FindLastIndex(reaches, r => x >= r.X0 && x < r.X1 && z >= r.Z0 && z < r.Z1);
            if (!keptUp.TryGetValue(last, out var cells)) keptUp[last] = cells = [];
            cells.Add([x, z, missing]);
        }
        foreach (var (index, cells) in keptUp) made[index].Clipped = [.. made[index].Clipped, .. cells];
        MoveRecords(world, change, layers, [], reaches, session);
    }

    /// <summary>
    /// Runs <paramref name="putBack"/>, which puts back all the ground the features took off inside
    /// <paramref name="reaches"/> (already touched for undo), then gives the standing prefabs their level again. The ground
    /// records of the roads, POIs and bridges that stay follow, so taking those out later leaves the ground without the features.
    /// </summary>
    internal static void PutBack(World world, PrefabLibrary library, GeneratorSettings? stages, List<PlacedBridge>? bridges,
        IReadOnlyList<GridRect> reaches, EditSession session, Action putBack)
    {
        var drawn = stages?.PlacedWilderness.Where(p => p.Drawn).ToList() ?? [];
        var standing = FindStanding(world, library, drawn, reaches);
        var layers = LayersOf(stages, bridges);
        bool onRecords = layers.Any(l => IsOn(l.Read(), reaches));
        if (standing.Count == 0 && !onRecords)
        {
            putBack();
            return;
        }

        var change = new Change(GroundRecord.SnapshotBeforeAfter(world, reaches, putBack, heightsOnly: true));
        foreach (var s in standing.Where(s => s.Poi is null)) Hold(world, change, s, null);
        // The cells a POI holds back, with the height they have without the POIs.
        var held = new Dictionary<int, (ushort Without, WildernessPoi Poi)>();
        foreach (var s in standing.Where(s => s.Poi is not null)) Hold(world, change, s, held);
        if (onRecords || held.Count > 0) MoveRecords(world, change, layers, held, reaches, session);
    }

    /// <summary>
    /// The loose prefabs on the features with their ground at their own level. That leaves out one a feature was placed on
    /// top of: its ground comes back whole. Parts and bridges have no level ground of their own, and the level of a prefab
    /// the library doesn't have isn't known. What stands on a placed group follows the group.
    /// </summary>
    private static List<Standing> FindStanding(World world, PrefabLibrary library, List<WildernessPoi> drawn, IReadOnlyList<GridRect> reaches)
    {
        var found = new List<Standing>();
        var riders = PlacedGroupSites.Riders(world, library);
        Dictionary<PrefabInstance, WildernessPoi>? owners = null;
        foreach (var prefab in world.Prefabs)
        {
            if (prefab.Group is not null || library.Find(prefab.Name) is not { IsPart: false, IsBridge: false } info) continue;
            var footprint = PrefabPlacer.Footprint(world, prefab, library).Clamp(world.Size, world.Size);
            if (!reaches.Any(r => GroupGroundEdit.Overlaps(r, footprint)) || riders.Contains(prefab)) continue;
            ushort level = World.MetresToHeight(PrefabPlacer.GroundUnder(info, prefab.Position.Y));
            var cells = new List<(int X, int Z)>();
            for (int z = footprint.Z0; z < footprint.Z1; z++)
            {
                var row = world.Height.Row(z);
                for (int x = footprint.X0; x < footprint.X1; x++)
                    if (row[x] == level) cells.Add((x, z));
            }
            // On ground that was never levelled, a few cells can be at the prefab's level by chance.
            if (cells.Count == 0 || cells.Count * LevelShare < (footprint.X1 - footprint.X0) * (footprint.Z1 - footprint.Z0)) continue;
            owners ??= OwnersOf(world, drawn);
            found.Add(new(footprint, level, info.IsStreetTile ? PrefabPlacer.StreetTileBlend : PrefabPlacer.PoiBlend, cells,
                owners.GetValueOrDefault(prefab)));
        }
        return found;
    }

    private static Dictionary<PrefabInstance, WildernessPoi> OwnersOf(World world, List<WildernessPoi> drawn)
    {
        var owners = new Dictionary<PrefabInstance, WildernessPoi>(ReferenceEqualityComparer.Instance);
        if (drawn.Count == 0) return owners;
        var byRecord = new Dictionary<PlacedPrefab, WildernessPoi>(ReferenceEqualityComparer.Instance);
        foreach (var poi in drawn)
            foreach (var record in poi.Prefabs) byRecord[record] = poi;
        foreach (var (record, prefab) in PlacedPrefab.FindMatches(world.Prefabs, drawn.SelectMany(p => p.Prefabs)))
            owners[prefab] = byRecord[record];
        return owners;
    }

    /// <summary>
    /// Puts a prefab's cells at its level again and slopes the ground around them up or down to the ground that came back. Every
    /// cell stays between its height before and the one that came back, so the land outside the features doesn't change and
    /// their edges get no step. Where slopes meet, a cell keeps the height nearest to the one it had.
    /// </summary>
    private static void Hold(World world, Change change, Standing standing, Dictionary<int, (ushort Without, WildernessPoi Poi)>? held)
    {
        int difference = 0;
        foreach (var (x, z) in standing.Cells)
        {
            var (before, full) = change.At(world, x, z);
            difference = Math.Max(difference, Math.Abs(full - before));
        }
        if (difference == 0) return;

        var f = standing.Footprint;
        int width = WidthFor(difference);
        var area = AreaFor(width);
        // The ground around can be further from the level than what comes back now: a feature taken out earlier left its
        // slope here, or the land rises.
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                var (before, full) = change.At(world, x, z);
                if (before != full) difference = Math.Max(difference, Math.Abs(full - standing.Level));
            }
        width = WidthFor(difference);
        area = AreaFor(width);
        var nearest = NearestCells.Find(area, standing.Cells)!;
        for (int z = area.Z0; z < area.Z1; z++)
        {
            var row = world.Height.Row(z);
            for (int x = area.X0; x < area.X1; x++)
            {
                var (before, full) = change.At(world, x, z);
                if (before == full) continue;
                float share = nearest.Fraction(x, z, width);
                if (share >= 1) continue;
                int slope = standing.Level + (int)MathF.Round((full - standing.Level) * share);
                int height = Math.Clamp(slope, Math.Min(before, full), Math.Max(before, full));
                if (Math.Abs(height - before) >= Math.Abs(row[x] - before)) continue;
                if (held is not null)
                {
                    int key = x + z * world.Size;
                    held[key] = (held.TryGetValue(key, out var had) ? had.Without : row[x], standing.Poi!);
                }
                row[x] = (ushort)height;
            }
        }

        int WidthFor(int raw) => Math.Max(standing.Blend, (int)MathF.Ceiling(World.HeightToMetres((ushort)raw) * SlopeRun));
        GridRect AreaFor(int reach) =>
            new GridRect(f.X0 - reach, f.Z0 - reach, f.X1 + reach, f.Z1 + reach).Clamp(world.Size, world.Size);
    }

    /// <summary>
    /// The records were made on the ground as it was before the features went in or came out. They now put back the ground as it
    /// is since. A POI's slope over <paramref name="held"/> cells goes when the POI does: cells its own record doesn't have are
    /// added to it, what was built on it later keeps the slope, and what is older gets the ground without it.
    /// With <paramref name="tooLow"/>, nothing is written if a record would put back ground below <paramref name="floor"/>: it then has those cells and
    /// how far below, and the result is false.
    /// </summary>
    private static bool MoveRecords(World world, Change change, List<Layer> layers,
        Dictionary<int, (ushort Without, WildernessPoi Poi)> held, IReadOnlyList<GridRect> reaches, EditSession session,
        Dictionary<int, int>? tooLow = null, int floor = 0)
    {
        var updates = new List<(Layer Layer, byte[] Ground)>();
        var slopes = held.ToLookup(c => c.Value.Poi, c => c.Key);
        var under = new Dictionary<int, GroundRecord.MovedCell>();
        var reached = new HashSet<WildernessPoi>();
        foreach (var layer in layers)
        {
            var ground = layer.Read();
            var moved = layer.Poi is null ? null : new HashSet<int>();
            if (layer.Poi is not null) reached.Add(layer.Poi);
            var updated = IsOn(ground, reaches) ? GroundRecord.MoveHeights(ground, world.Size, under, HeightsAt, moved, tooLow, floor) : ground;

            var added = new List<GroundRecord.EasedCell>();
            foreach (int key in (layer.Poi is null ? [] : slopes[layer.Poi]).Where(key => !moved!.Contains(key)).Order())
            {
                int x = key % world.Size, z = key / world.Size;
                ushort was = change.At(world, x, z).Before;
                if (!under.TryGetValue(key, out var cell)) cell = new(was, world.Height[x, z]);
                int without = Math.Clamp(cell.Was + held[key].Without - was, 0, ushort.MaxValue);
                added.Add(new(x, z, (ushort)without, (ushort)cell.Now));
                under[key] = cell with { Now = without };
            }
            if (added.Count > 0) updated = GroundRecord.AddHeights(updated, added);
            if (!ReferenceEquals(updated, ground)) updates.Add((layer, updated));
        }
        if (tooLow is { Count: > 0 }) return false;
        foreach (var (layer, ground) in updates) layer.Write(ground, session);
        return true;

        (ushort Before, ushort Now, ushort Without)? HeightsAt(int x, int z)
        {
            ushort was = change.At(world, x, z).Before, now = world.Height[x, z];
            if (held.TryGetValue(x + z * world.Size, out var cell)) return (was, now, reached.Contains(cell.Poi) ? cell.Without : now);
            return was == now ? null : (was, now, now);
        }
    }

    /// <summary>The heights before the features went in or came out, and right after.</summary>
    private sealed class Change
    {
        private readonly GroundRecord.Snapshot _snapshot;
        private readonly Dictionary<(int, int), int> _blocks = [];

        internal Change(GroundRecord.Snapshot snapshot)
        {
            _snapshot = snapshot;
            for (int i = 0; i < snapshot.Rects.Length; i++)
                _blocks[(snapshot.Rects[i].X0 / GroundRecord.Block, snapshot.Rects[i].Z0 / GroundRecord.Block)] = i;
        }

        internal (ushort Before, ushort Full) At(World world, int x, int z)
        {
            if (!_blocks.TryGetValue((x / GroundRecord.Block, z / GroundRecord.Block), out int block))
                return (world.Height[x, z], world.Height[x, z]);
            var rect = _snapshot.Rects[block];
            int i = (z - rect.Z0) * (rect.X1 - rect.X0) + x - rect.X0;
            return (_snapshot.HeightBefore[block][i], _snapshot.HeightAfter[block][i]);
        }
    }
}
