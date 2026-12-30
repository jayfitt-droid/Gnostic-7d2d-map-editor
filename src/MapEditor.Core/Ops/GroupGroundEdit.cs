using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Temporarily lifts a connected set of group sites during one edit.</summary>
internal sealed class GroupGroundEdit
{
    internal sealed record Entry(IGrouping<PlacedPoiGroup, PrefabInstance> Members, PlacedGroupSites.Site Site)
    {
        internal PlacedPoiGroup Group => Members.Key;
    }

    private readonly World _world;
    private readonly PrefabLibrary _library;
    private readonly BridgeOwners? _bridges;
    private readonly Entry[] _entries;
    private readonly HashSet<PlacedPoiGroup> _groups;
    private readonly IReadOnlySet<PrefabInstance>? _leaving;
    private readonly Dictionary<PlacedPoiGroup, HashSet<int>> _sparedRoads = [];
    private IEnumerable<Layer> _laterLayers = [];
    private readonly IReadOnlySet<PrefabInstance>? _covered;
    private HashSet<PrefabInstance>? _ignore, _riders;
    private Func<int, int, bool>? _keep;
    /// <summary>The Keep areas with what stands in them. Its groups are not lifted, and nothing in it changes.</summary>
    private readonly KeptRegion? _region;

    private GroupGroundEdit(World world, PrefabLibrary library, BridgeOwners? bridges, Entry[] entries,
        IReadOnlySet<PrefabInstance>? leaving, IReadOnlySet<PrefabInstance>? covered, KeptRegion? region)
    {
        _region = region;
        _world = world;
        _library = library;
        _bridges = bridges;
        _entries = entries;
        _groups = entries.Select(e => e.Group).ToHashSet();
        _leaving = leaving;
        _covered = covered;
    }

    internal IReadOnlyList<Entry> Entries => _entries;
    internal PlacedGroupSites StandingSites => PlacedGroupSites.Read(_world, _library, _groups).With(_region);

    internal static GroupGroundEdit Find(World world, PrefabLibrary library,
        IReadOnlySet<PlacedPoiGroup>? edited = null, IReadOnlySet<PrefabInstance>? leaving = null,
        IEnumerable<(PlacedGroupSites.Site Site, int Blend)>? destinations = null,
        IEnumerable<GridRect>? changed = null, IEnumerable<byte[]>? records = null, BridgeOwners? bridges = null,
        IReadOnlySet<PrefabInstance>? covered = null, KeptRegion? region = null)
    {
        var all = world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!).Where(g => region?.Keeps(g.Key) != true)
            .Select(g => new Entry(g, PlacedGroupSites.For(world, library, g))).ToArray();
        if (all.Length == 0) return new(world, library, bridges, [], leaving, covered, region);

        var areas = changed?.ToArray() ?? [];
        var targets = destinations?.ToArray() ?? [];
        var grounds = records?.Where(r => r.Length != 0).ToArray() ?? [];
        var selected = all.Where(e => edited?.Contains(e.Group) == true ||
            targets.Any(t => e.Site.BandOverlaps(t.Site, e.Group.Blend, t.Blend)) ||
            areas.Any(r => e.Site.BandOverlaps(r, e.Group.Blend)) ||
            grounds.Any(r => GroundRecord.Touches(r, e.Site, e.Group.Blend))).ToList();
        var found = selected.ToHashSet();
        for (int i = 0; i < selected.Count; i++)
        {
            var hit = selected[i];
            foreach (var entry in all)
                if (!found.Contains(entry) && hit.Site.BandOverlaps(entry.Site, hit.Group.Blend, entry.Group.Blend))
                {
                    found.Add(entry);
                    selected.Add(entry);
                }
        }

        return new(world, library, bridges, selected.OrderBy(e => e.Group.Order).ToArray(), leaving, covered, region);
    }

    internal byte[][] Records => _entries.Reverse().Select(e => e.Group.GroundRecord).ToArray();

    private HashSet<PrefabInstance> Ignore()
    {
        if (_ignore is not null) return _ignore;
        var ignore = _entries.SelectMany(e => e.Members).ToHashSet();
        _riders = PlacedGroupSites.CaptureRiders(_world, _library, _world.Prefabs, ignore).Keys.ToHashSet();
        ignore.UnionWith(_riders);
        if (_leaving is not null) ignore.UnionWith(_leaving);
        return _ignore = ignore;
    }

    // Loose prefabs a new group replaces keep the ground they stand on until the group is levelled. The placement
    // preview then only depends on the groups, and shows the ground the placement will find.
    private Func<int, int, bool> Keep => _keep ??= PlacedGroupSites.KeepOnRestore(_world, _library, _groups,
        _covered is null ? Ignore() : Ignore().Where(p => !_covered.Contains(p) || p.Group is not null || _riders!.Contains(p)).ToHashSet(), _bridges);

    internal GroundPreview? Preview(GridRect bounds, IEnumerable<Layer> layers)
    {
        if (_entries.Length == 0 || bounds.IsEmpty) return null;
        bounds = Records.Select(GroundRecord.BoundsOf).Aggregate(bounds, (a, b) => a.Union(b));
        var heights = new Grid<ushort>(bounds.X1 - bounds.X0, bounds.Z1 - bounds.Z0);
        for (int z = bounds.Z0; z < bounds.Z1; z++)
            _world.Height.Row(z)[bounds.X0..bounds.X1].CopyTo(heights.Row(z - bounds.Z0));
        RestoreGround(heights, bounds, layers);
        return new(bounds, heights);
    }

    internal sealed record GroundPreview(GridRect Bounds, Grid<ushort> Heights)
    {
        internal void CopyRow(int x, int z, Span<ushort> row)
        {
            if (z < Bounds.Z0 || z >= Bounds.Z1) return;
            int left = Math.Max(x, Bounds.X0), right = Math.Min(x + row.Length, Bounds.X1);
            if (left < right) Heights.Row(z - Bounds.Z0).Slice(left - Bounds.X0, right - left).CopyTo(row[(left - x)..]);
        }
    }

    /// <summary>
    /// Puts back the heights (and, with a <paramref name="session"/>, the water) under each group, newest first. What newer <paramref name="layers"/> were built on is handed on
    /// to them first; returns the layers' new records.
    /// </summary>
    private Dictionary<Layer, List<byte[]>> RestoreGround(Grid<ushort> heights, GridRect origin, IEnumerable<Layer> layers,
        EditSession? session = null)
    {
        var rewritten = new Dictionary<Layer, List<byte[]>>();
        var newer = layers.OrderBy(l => l.Order).ToArray();
        foreach (var entry in _entries.Reverse())
        {
            var touched = newer.Where(layer => layer.Order > entry.Group.Order &&
                (Current(layer).Any(r => GroundRecord.Touches(r, entry.Site, entry.Group.Blend)) ||
                    layer.Footprints.Any(rect => entry.Site.BandOverlaps(rect, entry.Group.Blend)))).ToArray();
            var records = touched.Select(l => Current(l).ToList()).ToArray();
            var cells = new GroundRecord.NewerCells();
            if (touched.Length > 0)
                GroundRecord.HandOn(_world, [entry.Group.GroundRecord], records, touched.Select(l => l.Footprints).ToArray(),
                    (x, z) => heights[x - origin.X0, z - origin.Z0], cells);
            var spared = _sparedRoads[entry.Group] = [];
            var eased = GroundRecord.RestoreGroup(_world.Size, heights, origin, entry.Group.GroundRecord, entry.Group.Blend, Keep, cells, spared);
            foreach (var (k, changed) in eased)
            {
                int slopes = touched[k].SlopesApart ? 1 : 0;
                while (records[k].Count <= slopes) records[k].Add([]);
                records[k][slopes] = GroundRecord.AddHeights(records[k][slopes], changed);
            }
            if (session is not null)
                foreach (var (k, dry) in GroundRecord.RestoreGroupWater(_world, entry.Group.GroundRecord, session, Keep, cells))
                    if (records[k].Count == 0) records[k].Add(GroundRecord.AddWater([], dry));
                    else records[k][0] = GroundRecord.AddWater(records[k][0], dry);
            for (int k = 0; k < records.Length; k++)
                if (!records[k].SequenceEqual(Current(touched[k]))) rewritten[touched[k]] = records[k];
        }
        return rewritten;

        IReadOnlyList<byte[]> Current(Layer layer) => rewritten.TryGetValue(layer, out var updated) ? updated : layer.Grounds;
    }

    /// <summary>
    /// Puts back the ground and water under the groups. <paramref name="layers"/> are all the generated roads, POIs and tool
    /// bridges in the world: leaving some out loses the ground they were built on. <paramref name="later"/> are those still
    /// standing at a <see cref="LiftMore"/>, if some come down in between.
    /// </summary>
    internal void Lift(EditSession session, IEnumerable<Layer> layers, IEnumerable<Layer>? later = null)
    {
        _laterLayers = later ?? layers;
        if (_entries.Length == 0) return;
        var whole = new GridRect(0, 0, _world.Size, _world.Size);
        foreach (var record in Records) session.Touch(_world.Height, GroundRecord.BoundsOf(record));
        foreach (var (layer, records) in RestoreGround(_world.Height, whole, layers, session)) layer.Replace(records, session);
    }

    /// <summary>Whether the group's blend goes around this road cell: only where the road was there before the group.</summary>
    internal Func<int, int, bool>? SparedRoads(PlacedPoiGroup group) =>
        _sparedRoads.TryGetValue(group, out var cells) ? (x, z) => cells.Contains(x + z * _world.Size) : null;

    // A planner can discover further affected sites after removing old output.
    // Each connected component was lifted as a whole, so the new components can come up independently.
    internal GroupGroundEdit LiftMore(EditSession session, IEnumerable<GridRect> changed)
    {
        var all = Find(_world, _library, _groups, _leaving, changed: changed, bridges: _bridges, region: _region);
        all._laterLayers = _laterLayers;
        var more = all._entries.Where(e => !_groups.Contains(e.Group)).ToArray();
        if (more.Length == 0) return this;
        var lifted = new GroupGroundEdit(_world, _library, _bridges, more, _leaving, _covered, _region);
        lifted.Lift(session, _laterLayers);
        foreach (var (group, cells) in _sparedRoads.Concat(lifted._sparedRoads)) all._sparedRoads[group] = cells;
        return all;
    }

    internal void LevelAgain(EditSession session, IReadOnlySet<PlacedPoiGroup>? removed = null,
        IReadOnlyDictionary<PlacedPoiGroup, int>? heights = null, GridRect? terrain = null,
        IEnumerable<GridRect>? extraProtected = null, CancellationToken cancel = default,
        IReadOnlyList<StoredPrefabInfo>? stored = null)
    {
        if (_entries.Length == 0) return;
        var standing = _entries.Where(e => removed?.Contains(e.Group) != true).ToArray();
        var placer = new PoiGroupPlacer(_world, _library, stored, _bridges);
        long order = NextOrder(_world);
        foreach (var entry in standing)
        {
            cancel.ThrowIfCancellationRequested();
            int level = heights?.GetValueOrDefault(entry.Group, entry.Group.Ground) ?? entry.Group.Ground;
            int blend = terrain is { } region && entry.Site.BandOverlaps(region, entry.Group.Blend)
                ? placer.TerrainBlend(entry.Site, level) : entry.Group.Blend;
            var otherSites = standing.Where(e => e != entry).SelectMany(e => e.Site.Areas).Concat(extraProtected ?? [])
                .Concat(_region?.Rectangles(entry.Site.BandBounds(blend + TerrainStage.Feather)) ?? []);
            var record = placer.Level(entry.Site, level, Ignore(), session, blend, otherSites, SparedRoads(entry.Group));
            session.TouchList(_world.Prefabs, p => p.Clone(), entry.Site.Bounds);
            var updated = entry.Group with { Ground = level, GroundRecord = record, Blend = blend, Order = order++ };
            PlacedGroupSites.Remember(updated, entry.Site);
            foreach (var prefab in entry.Members) prefab.Group = updated;
        }
    }

    private static long _lastOrder;

    internal static long NextOrder(World world)
    {
        long previous = world.Prefabs.Select(p => p.Group?.Order ?? 0).DefaultIfEmpty().Max();
        long order;
        do
        {
            long current = Volatile.Read(ref _lastOrder);
            order = Math.Max(DateTime.UtcNow.Ticks, Math.Max(current, previous) + 1);
            if (Interlocked.CompareExchange(ref _lastOrder, order, current) == current) break;
        } while (true);
        return order;
    }

    internal static bool Overlaps(GridRect a, GridRect b) =>
        !a.IsEmpty && !b.IsEmpty && a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;

    /// <param name="SlopesApart">The first record is the piece's own ground, and slopes go in the second one (<see cref="IOrderedGround.Tail"/>).</param>
    internal sealed record Layer(long Order, Func<IReadOnlyList<byte[]>> Read, Action<List<byte[]>, EditSession> Replace, IReadOnlyList<GridRect> Footprints, bool SlopesApart = false)
    {
        internal IReadOnlyList<byte[]> Grounds => Read();
    }

    /// <summary>Everything in the world that was built with a ground record, for <see cref="Lift"/>.</summary>
    internal static IEnumerable<Layer> AllLayers(World world, PrefabLibrary library, GeneratorSettings? generator, List<PlacedBridge>? bridges) =>
        (generator is null ? [] : RoadLayers(generator.PlacedRoads, world, library).Concat(WildernessLayers(generator.PlacedWilderness, world, library)))
            .Concat(bridges is null ? [] : BridgeLayers(bridges, world, library));

    /// <summary>Every record of the stages' output, the organic towns and the Bridge tool bridges.</summary>
    internal static IEnumerable<byte[]> AllRecords(GeneratorSettings? generator, List<PlacedBridge>? bridges)
    {
        IEnumerable<IOrderedGround?> pieces = generator is null ? [] : [.. generator.PlacedRoads, .. generator.PlacedWilderness.Where(p => p.Drawn).SelectMany(p => new IOrderedGround?[] { p, p.Road }),
            .. generator.Sites.Select(s => s.Outskirts), .. generator.DrawnOutskirts];
        return pieces.OfType<IOrderedGround>().SelectMany(Read).Concat((bridges ?? []).SelectMany(b => b.Grounds)).Where(g => g.Length > 0);
    }

    internal static IEnumerable<Layer> RoadLayers(List<HighwayRoad> roads, World world, PrefabLibrary library) =>
        roads.Select(road => new Layer(road.GroundOrder,
        () => Read(road), (grounds, session) =>
        {
            session.TouchList(roads, r => r.Clone(), GridRect.Empty);
            Write(road, grounds);
        }, BoundsOf(road.Prefabs, world, library)));

    internal static IEnumerable<Layer> WildernessLayers(List<WildernessPoi> pois, World world, PrefabLibrary library) =>
        pois.Where(p => p.Drawn).SelectMany(p => p.Road is { } road
            ? new[] { Poi(p, pois, world, library), (p.RoadOrder, new Layer(road.GroundOrder, () => Read(road), (grounds, session) =>
            {
                session.TouchList(pois, x => x.Clone(), GridRect.Empty);
                Write(road, grounds);
            }, [])) }
            : [Poi(p, pois, world, library)]).OrderBy(x => x.Item1).Select(x => x.Item2);

    internal static IEnumerable<Layer> BridgeLayers(List<PlacedBridge> bridges, World world, PrefabLibrary library) => bridges.Select(bridge => new Layer(bridge.GroundOrder,
        () => bridge.Grounds, (grounds, session) =>
        {
            session.TouchList(bridges, b => b.Clone(), GridRect.Empty);
            bridge.Grounds = grounds;
        }, [.. new BridgeOwners([bridge], null).Areas(world, library)]));

    /// <summary>
    /// The approaches of the tunnels. The mountain over a tunnel isn't its own ground, so there are no footprints. The third record is
    /// that of the paint.
    /// </summary>
    internal static IEnumerable<Layer> TunnelLayers(List<PlacedTunnel> tunnels) => tunnels.Select(tunnel => new Layer(tunnel.GroundOrder,
        () => [.. tunnel.Grounds.Take(2)], (grounds, session) =>
        {
            session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
            tunnel.Grounds = [.. grounds, .. tunnel.Grounds.Skip(2)];
        }, []));

    private static (int, Layer) Poi(WildernessPoi poi, List<WildernessPoi> pois, World world, PrefabLibrary library) =>
        (poi.Order, new Layer(poi.GroundOrder,
        () => Read(poi), (grounds, session) =>
        {
            session.TouchList(pois, p => p.Clone(), GridRect.Empty);
            Write(poi, grounds);
        }, BoundsOf(poi.Prefabs, world, library), SlopesApart: poi.BuildOrder > 0));

    // With its slopes, if it has any.
    private static byte[][] Read(IOrderedGround piece) => piece.Tail is { } tail ? [piece.Ground, tail] : [piece.Ground];

    private static void Write(IOrderedGround piece, List<byte[]> grounds) =>
        (piece.Ground, piece.Tail) = (grounds[0], grounds.Count > 1 ? grounds[1] : null);

    private static GridRect[] BoundsOf(List<PlacedPrefab> prefabs, World world, PrefabLibrary library) => prefabs.Select(p =>
    {
        var (width, depth) = library.Find(p.Name)?.Footprint(p.Rotation) ?? (WorldQuery.MissingPrefabSize, WorldQuery.MissingPrefabSize);
        int x = world.WorldToGrid(p.X), z = world.WorldToGrid(p.Z);
        return new GridRect(x, z, x + width, z + depth);
    }).ToArray();
}
