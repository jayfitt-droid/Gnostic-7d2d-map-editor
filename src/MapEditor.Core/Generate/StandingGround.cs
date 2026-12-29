using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>A highway, a wilderness POI, a gravel road or the outskirts of an organic town: what can stand on another one's ground (#1006).</summary>
internal interface IOrderedGround
{
    /// <summary>What it changed itself. Of one that was cut at a Keep area, only the cells in it.</summary>
    byte[] Ground { get; set; }

    /// <summary>
    /// Its slopes, as a record of heights, or null if it has none: what is left outside the edge where it was cut, and the ground
    /// beside its prefabs that slopes to what came back when something under it went. A slope has no height of its own: it goes up
    /// and down with the ground under it. Newer than <see cref="Ground"/>.
    /// </summary>
    byte[]? Tail { get; set; }

    /// <summary>
    /// Its place in the order they were built, the oldest first. The stretches of a road that was cut share one. 0 for all of them
    /// in a project without Keep areas, where the stages always build and take down in the same order.
    /// </summary>
    int BuildOrder { get; set; }
}

/// <summary>
/// The roads, POIs and organic towns in the order they were built (#1006). They can come down in any order, and the ground from before
/// all of them comes back, because every cell of a record has one owner:
/// <list type="bullet">
/// <item>The ground that a town or POI with prefabs changed is its own (<see cref="IOrderedGround.Ground"/>). It keeps its height when the
/// ground under it goes, and only its record gets the new ground.</item>
/// <item>A road, a tail and the slope beside a prefab have no height of their own. They go up or down with the ground under them.</item>
/// <item>The slope beside a prefab is in the tail of the town or POI that has the prefab, and goes with it. Where it crosses own ground,
/// of that town or of a newer one, it is part of that ground.</item>
/// </list>
/// </summary>
internal sealed class StandingGround
{
    /// <summary>Metres from the Keep area to the end of a tail.</summary>
    internal const int TailLength = 50;

    private readonly World _world;
    private readonly GeneratorSettings _settings;
    private readonly EditSession _session;
    /// <summary>The oldest first.</summary>
    private readonly List<IOrderedGround> _items;
    /// <summary>What is down, cut or finished: what is left of its ground is in the Keep areas, which never move.</summary>
    private readonly HashSet<IOrderedGround> _inside = new(ReferenceEqualityComparer.Instance);

    private StandingGround(World world, GeneratorSettings settings, EditSession session)
    {
        (_world, _settings, _session) = (world, settings, session);
        _items = [.. NewestFirst(settings).Reverse()];
    }

    /// <summary>
    /// Null without Keep areas and without an order from when there were some, so that every take-down goes in the order of the stages.
    /// </summary>
    internal static StandingGround? Find(World world, GeneratorSettings settings, EditSession session, KeptRegion? region) =>
        region is null && !HasOrder(settings) ? null : new(world, settings, session);

    internal static bool HasTails(GeneratorSettings settings) =>
        InStages(settings).Any(i => i.Tail is not null);

    // ---- the order ----

    internal static bool HasOrder(GeneratorSettings settings) => InStages(settings).Any(i => i.BuildOrder > 0);

    private static bool NeedsOrder(GeneratorSettings settings) => settings.KeepAreas.Count > 0 || HasOrder(settings);

    /// <summary>All of them, the newest first: in the order they were built, or without one, in the order the stages take them down.</summary>
    internal static IEnumerable<IOrderedGround> NewestFirst(GeneratorSettings settings) => InStages(settings).OrderByDescending(i => i.BuildOrder);

    private static IEnumerable<IOrderedGround> InStages(GeneratorSettings settings)
    {
        var wild = settings.PlacedWilderness.Where(p => p.Drawn).ToList();
        return wild.Select(p => (p.Order, Item: (IOrderedGround)p))
            .Concat(wild.Where(p => p.Road is not null).Select(p => (Order: p.RoadOrder, Item: (IOrderedGround)p.Road!)))
            .OrderByDescending(p => p.Order).Select(p => p.Item)
            .Concat(Enumerable.Reverse(settings.PlacedRoads))
            .Concat(Enumerable.Reverse(settings.DrawnOutskirts))
            .Concat(Enumerable.Reverse(settings.Sites).Select(s => s.Outskirts).OfType<TownOutskirts>());
    }

    /// <summary>For undo, before any of them changes.</summary>
    internal static void Touch(GeneratorSettings settings, EditSession session)
    {
        session.TouchList(settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
        session.TouchList(settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
        session.TouchList(settings.Sites, s => s.Clone(), GridRect.Empty);
        session.TouchList(settings.DrawnOutskirts, o => o.Clone(), GridRect.Empty);
    }

    /// <summary>
    /// Gives an order to what stands there from before the first Keep area: that of the stages, with the towns of the Town tool where
    /// their records place them. Call it before anything changes in an edit that takes down or builds. It also completes
    /// their records, which say too little once something can go from under something else: see
    /// <see cref="GroundRecord.WithBeforeAndAfter"/> and <see cref="RecordSamePaint"/>.
    /// </summary>
    internal static void EnsureOrder(World world, GeneratorSettings settings, List<PlacedBridge>? bridges, IReadOnlyList<PlacedTunnel>? tunnels, EditSession session)
    {
        if (!NeedsOrder(settings)) return;
        var items = NewestFirst(settings).ToList();
        if (items.TrueForAll(i => i.BuildOrder > 0)) return;
        Touch(settings, session);

        // The groups, tool bridges and tunnels, the newest first. One that is older than some of the items does no harm: at each
        // cell, a record only comes off where it left what is there now.
        List<byte[]> above = [.. world.Prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().Distinct().Select(g => (g.Order, Grounds: (IEnumerable<byte[]>)[g.GroundRecord]))
            .Concat((bridges ?? []).AsEnumerable().Reverse().Select(b => (Order: b.GroundOrder, Grounds: Enumerable.Reverse(b.Grounds))))
            .Concat((tunnels ?? []).Reverse().Select(t => (Order: t.GroundOrder, Grounds: Enumerable.Reverse(t.Grounds))))
            .OrderByDescending(n => n.Order).SelectMany(n => n.Grounds)];
        var old = items.AsParallel().AsOrdered().Where(i => GroundRecord.IsOld(i.Ground)).ToList();
        if (old.Count > 0)
        {
            // Every record of today is newer than the old ones.
            var records = GroundRecord.WithBeforeAndAfter(world, above.Concat(items.Except(old).Select(i => i.Ground)), [.. old.Select(i => i.Ground)]);
            foreach (var (item, record) in old.Zip(records)) item.Ground = record;
        }

        var drawn = settings.DrawnOutskirts.Where(t => t.BuildOrder == 0).ToHashSet<IOrderedGround>(ReferenceEqualityComparer.Instance);
        items = [.. items.Where(i => i.BuildOrder > 0), .. FeatureGround.InOrder([.. items.Where(i => i.BuildOrder == 0)], i => i.Ground, drawn.Contains,
            [new(0, 0, world.Size, world.Size)], world.Size)];
        RecordSamePaint(world, items, above);
        for (int i = 0; i < items.Count; i++) items[i].BuildOrder = items.Count - i;
    }

    /// <summary>
    /// The numbers for what is built next. Call it after the take-down: once nothing needs an order any more, the project goes back to
    /// having none.
    /// </summary>
    internal static BuildCounter CountFrom(GeneratorSettings settings, EditSession session)
    {
        ForgetOrder(settings, session);
        return NeedsOrder(settings) ? new(InStages(settings).Select(i => i.BuildOrder).DefaultIfEmpty().Max() + 1) : BuildCounter.None;
    }

    /// <summary>
    /// Drops the order when there is no Keep area and no tail left, and everything stands on what an earlier stage built. From then on
    /// every edit goes as in a project that never had an area. The order stays while the boxes round two records overlap the other way
    /// round, whether or not they touch: it does no harm, and the next run of the older one's stage ends it.
    /// </summary>
    internal static void ForgetOrder(GeneratorSettings settings, EditSession session)
    {
        if (settings.KeepAreas.Count > 0 || !HasOrder(settings) || HasTails(settings)) return;
        var items = InStages(settings).ToList();
        for (int i = 0; i < items.Count; i++)
            for (int k = i + 1; k < items.Count; k++)
                if (items[i].BuildOrder < items[k].BuildOrder
                    && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(items[i].Ground), GroundRecord.BoundsOf(items[k].Ground))) return;
        Touch(settings, session);
        foreach (var item in items) item.BuildOrder = 0;
    }

    /// <summary>
    /// A road over an older one of the same paint had no record of that. Adds it, or the road would lose its paint when the older one
    /// goes. The paint is worked out from the road's points, so this comes before the first cut. <paramref name="above"/> has
    /// the records of everything else that paints, on top of <paramref name="items"/>. Both are the newest first.
    /// </summary>
    private static void RecordSamePaint(World world, List<IOrderedGround> items, List<byte[]> above)
    {
        if (world.Roads is not { } roads) return;
        var paint = new List<GroundRecord.GroundRun>[items.Count];
        Parallel.For(0, items.Count, i => paint[i] = PaintIn(items[i].Ground));
        // By block, the oldest item with paint in it: a road only needs the paint where an older one can go.
        int across = (world.Size + GroundRecord.Block - 1) / GroundRecord.Block;
        var oldest = new int[across * across];
        for (int i = 0; i < items.Count; i++)
            foreach (var run in paint[i])
                for (int bx = run.X0 / GroundRecord.Block; bx <= (run.X0 + run.Count - 1) / GroundRecord.Block; bx++)
                    oldest[bx + run.Z / GroundRecord.Block * across] = i;
        // By road, the cells it runs over without a record of their paint.
        var missing = new Dictionary<int, RoadType>?[items.Count];
        Parallel.For(0, items.Count, i =>
        {
            if (items[i] is not HighwayRoad { Kind: not HighwayKind.Bridge } road) return;
            var cells = PaintOf(road, world.Size, (x, z) => oldest[x / GroundRecord.Block + z / GroundRecord.Block * across] > i);
            foreach (var run in paint[i])
                for (int x = run.X0; x < run.X0 + run.Count; x++) cells.Remove(x + run.Z * world.Size);
            if (cells.Count > 0) missing[i] = cells;
        });
        // The paint of those cells, with the newer records taken off one by one.
        var now = new Dictionary<int, int>();
        foreach (int key in missing.SelectMany(m => m?.Keys ?? Enumerable.Empty<int>())) now[key] = roads.Data[key];
        if (now.Count == 0) return;
        foreach (var record in above) TakeOff(PaintIn(record));
        var added = new List<GroundRecord.GroundRun>?[items.Count];
        for (int i = 0; i < items.Count; i++)
        {
            var same = missing[i]?.Where(c => now[c.Key] == (int)c.Value)
                .Select(c => new GroundRecord.GroundRun(5, c.Key / world.Size, c.Key % world.Size, 1, [(int)c.Value, (int)c.Value])).ToList();
            if (same is { Count: > 0 }) added[i] = GroundRecord.Joined(same);
            TakeOff(paint[i]);
        }
        Parallel.For(0, items.Count, i =>
        {
            if (added[i] is { } more) items[i].Ground = GroundRecord.WriteRuns(GroundRecord.ReadRuns(items[i].Ground).Concat(more));
        });

        static List<GroundRecord.GroundRun> PaintIn(byte[] record) => [.. GroundRecord.ReadRuns(record).Where(r => r.Kind == 5)];

        void TakeOff(List<GroundRecord.GroundRun> runs)
        {
            foreach (var run in runs)
                for (int i = 0; i < run.Count; i++)
                    if (now.TryGetValue(run.X0 + i + run.Z * world.Size, out int after) && after == run.Values[2 * i + 1])
                        now[run.X0 + i + run.Z * world.Size] = run.Values[2 * i];
        }
    }

    /// <summary>By cell, what a road paints there: asphalt has gravel along its edges. Only the cells (x, z) that are <paramref name="wanted"/>.</summary>
    private static Dictionary<int, RoadType> PaintOf(HighwayRoad road, int size, Func<int, int, bool> wanted)
    {
        var paint = new Dictionary<int, RoadType>();
        if (road.Points.Count < 2) return paint;
        var line = RoadOp.Centreline([.. road.Points.Select(p => new Vector2(p[0], p[1]))], RoadOp.CornerRounding(road.Type));
        foreach (var (from, to) in line.Zip(line.Skip(1)))
        {
            var path = new RoadPath([from, to], road.Type, road.Radius);
            Vector2 low = Vector2.Min(from, to) - new Vector2(road.Radius + 1), high = Vector2.Max(from, to) + new Vector2(road.Radius + 1);
            var area = new GridRect((int)low.X, (int)low.Y, (int)high.X + 1, (int)high.Y + 1).Clamp(size, size);
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                {
                    if (!wanted(x, z)) continue;
                    var (onRoad, fromEdge, _) = RoadOp.Locate(path, x, z);
                    if (!onRoad) continue;
                    if (!path.HasShoulder || fromEdge <= -1) paint[x + z * size] = road.Type;
                    else paint.TryAdd(x + z * size, RoadType.Gravel);
                }
        }
        return paint;
    }

    // ---- taking down ----

    /// <summary>The ground of this item outside the Keep areas is down, or it stays as it is.</summary>
    internal void Settle(IOrderedGround item) => _inside.Add(item);

    /// <summary>Whether something newer than <paramref name="item"/> has a record on this ground.</summary>
    internal bool IsUnder(IOrderedGround item, GridRect ground) => Newer(item, ground).Any();

    /// <summary>
    /// Works out what a change of the ground under newer pieces does to them. <paramref name="change"/> has runs of heights and of
    /// road paint: what each cell of <paramref name="item"/> becomes, and what it left there. Records built on such a cell get the new
    /// ground, and tails and roads move with it. Gives the runs as the ground must change on top of them all. <paramref name="held"/>
    /// receives the cells where something stands at a height of its own, so that the ground there stays, and <paramref name="sloped"/>
    /// those where the slope beside a prefab moves.
    /// </summary>
    internal List<GroundRecord.GroundRun> Shift(IOrderedGround item, List<GroundRecord.GroundRun> change, List<HeldCell> held, List<(int X, int Z)> sloped)
    {
        var bounds = change.Aggregate(GridRect.Empty, (r, run) => r.Union(new(run.X0, run.Z, run.X0 + run.Count, run.Z + 1)));
        List<Layer> layers = [.. Newer(item, bounds).Select(l => new Layer(l.Records, l.Moves, _world.Size, bounds) { IsSlope = l.IsSlope })];
        if (layers.Count == 0) return change;
        var shifted = new List<GroundRecord.GroundRun>();
        foreach (var run in change)
        {
            if (run.Kind is not (4 or 5))
            {
                shifted.Add(run);
                continue;
            }
            int[] values = [.. run.Values];
            for (int i = 0; i < run.Count; i++)
            {
                // Also where only the paint goes: the height has to match for that.
                int x = run.X0 + i, before = values[2 * i], after = values[2 * i + 1];
                foreach (var layer in layers)
                {
                    int under = after;
                    if (run.Kind == 4 ? !layer.Move(x, run.Z, ref before, ref after) : layer.Covers(x, run.Z, before, after))
                    {
                        // It stands on that ground at a height of its own, or has its own paint there: that stays as it is.
                        if (run.Kind == 4) held.Add(new(x, run.Z, values[2 * i], values[2 * i + 1]));
                        before = after = run.Kind == 4 ? _world.Height[x, run.Z] : after;
                        break;
                    }
                    if (layer.IsSlope && after != under) sloped.Add((x, run.Z));
                }
                (values[2 * i], values[2 * i + 1]) = (before, after);
            }
            shifted.Add(run with { Values = values });
        }
        if (layers.Any(l => l.Changed))
        {
            Touch(_settings, _session);
            foreach (var layer in layers) layer.Write();
        }
        return shifted;
    }

    /// <summary>A cell that stays while the ground under it goes, with the height under the item that goes and the height that item left.</summary>
    internal readonly record struct HeldCell(int X, int Z, int Before, int After);

    /// <summary>
    /// The ground beside the prefabs that stay was sloped after a take-down (<see cref="KeptGround"/>). The slope goes in the tail of
    /// the town or POI that has the prefab, or in the topmost own ground where it crosses some. What was built on it later moves along.
    /// A prefab without a record, such as one placed by hand, has only the slope.
    /// </summary>
    /// <param name="moved">The cells of the slopes, with the height each had before.</param>
    internal void Follow(Dictionary<(int X, int Z), ushort> moved, List<(PrefabInstance Prefab, GridRect Footprint)> staying, PrefabLibrary library)
    {
        if (moved.Count == 0) return;
        Touch(_settings, _session);
        var owners = OwnersOf(staying, library);
        foreach (var cells in moved.GroupBy(c => owners.MinBy(o => Distance(o.Footprint, c.Key)).Owner))
        {
            var bounds = cells.Aggregate(GridRect.Empty, (r, c) => r.Union(new(c.Key.X, c.Key.Z, c.Key.X + 1, c.Key.Z + 1)));
            List<Layer> newer = [.. Newer(cells.Key, bounds).Select(l => new Layer(l.Records, l.Moves, _world.Size, bounds))];
            var own = cells.Key is { } owner ? new Layer([TailOf(owner), GroundOf(owner)], moves: false, _world.Size, bounds) : null;
            var added = new List<GroundRecord.EasedCell>();
            foreach (var ((x, z), was) in cells.OrderBy(c => c.Key.Z).ThenBy(c => c.Key.X))
            {
                int rise = _world.Height[x, z] - was, at = was;
                // From the ground down: the first own ground takes the slope.
                var over = new List<(Layer Layer, int Entry)>();
                foreach (var layer in Enumerable.Reverse(newer)) layer.FindDown(x, z, ref at, over);
                own?.FindDown(x, z, ref at, over);
                int holder = own is null ? Math.Min(0, over.Count - 1) : over.FindIndex(o => !o.Layer.CanLift(o.Entry, rise));
                for (int i = 0; i < (holder < 0 ? over.Count : holder); i++) over[i].Layer.Lift(over[i].Entry, rise);
                if (holder >= 0) over[holder].Layer.Raise(over[holder].Entry, rise);
                else if (own is not null) added.Add(new(x, z, (ushort)at, (ushort)(at + rise)));
            }
            foreach (var layer in newer) layer.Write();
            own?.Write();
            if (added.Count > 0) cells.Key!.Tail = GroundRecord.AddHeights(cells.Key.Tail ?? [], added);
        }

        static int Distance(GridRect r, (int X, int Z) cell)
        {
            int dx = Math.Max(0, Math.Max(r.X0 - cell.X, cell.X - r.X1 + 1)), dz = Math.Max(0, Math.Max(r.Z0 - cell.Z, cell.Z - r.Z1 + 1));
            return dx * dx + dz * dz;
        }
    }

    /// <summary>The prefabs of the towns and POIs that have slopes, with the street tiles of those towns.</summary>
    internal HashSet<PrefabInstance> WithSlopes(PrefabLibrary library)
    {
        var owners = _items.Where(i => i.Tail is not null && !_inside.Contains(i)).ToList();
        var prefabs = PlacedPrefab.FindMatches(_world.Prefabs, owners.SelectMany(PrefabsOf)).Select(m => m.Prefab).ToHashSet();
        foreach (var town in owners.OfType<TownOutskirts>())
            prefabs.UnionWith(_world.Prefabs.Where(p => library.Find(p.Name) is { IsStreetTile: true } && town.Owns(PrefabPlacer.Footprint(_world, p, library))));
        return prefabs;
    }

    private static List<PlacedPrefab> PrefabsOf(IOrderedGround item) => item switch { TownOutskirts town => town.Prefabs, WildernessPoi poi => poi.Prefabs, _ => [] };

    /// <summary>The town or POI that has each of these prefabs, if any.</summary>
    private List<(GridRect Footprint, IOrderedGround? Owner)> OwnersOf(List<(PrefabInstance Prefab, GridRect Footprint)> staying, PrefabLibrary library)
    {
        var owners = new Dictionary<PrefabInstance, IOrderedGround>(ReferenceEqualityComparer.Instance);
        List<PrefabInstance> prefabs = [.. staying.Select(s => s.Prefab)];
        foreach (var item in _items.Where(i => !_inside.Contains(i)))
            foreach (var (_, prefab) in PlacedPrefab.FindMatches(prefabs, PrefabsOf(item))) owners.TryAdd(prefab, item);
        return [.. staying.Select(s => (s.Footprint, owners.GetValueOrDefault(s.Prefab) ?? (library.Find(s.Prefab.Name) is { IsStreetTile: true }
            ? _items.OfType<TownOutskirts>().FirstOrDefault(t => !_inside.Contains(t) && t.Owns(s.Footprint)) : null)))];
    }

    /// <summary>One ground record: how to read it, and how to replace it.</summary>
    private sealed record Record(Func<byte[]> Read, Action<byte[]> Write);

    private static Record GroundOf(IOrderedGround item) => new(() => item.Ground, bytes => item.Ground = bytes);

    private static Record TailOf(IOrderedGround item) => new(() => item.Tail ?? [], bytes => item.Tail = bytes);

    /// <summary>
    /// The records on this ground of everything that was built after <paramref name="item"/>, the oldest first. Without an item, of
    /// all that stands. A slope is one beside a prefab.
    /// </summary>
    private IEnumerable<(List<Record> Records, bool Moves, bool IsSlope)> Newer(IOrderedGround? item, GridRect ground)
    {
        foreach (var newer in _items.Where(i => item is null || i.BuildOrder > item.BuildOrder))
        {
            Record? tail = newer.Tail is { } slope && Reaches(slope) ? TailOf(newer) : null;
            Record? own = !_inside.Contains(newer) && Reaches(newer.Ground) ? GroundOf(newer) : null;
            // A town has a height of its own, and so have a POI and the pieces of a stage's bridge.
            if (newer is TownOutskirts or WildernessPoi { Prefabs.Count: > 0 } or HighwayRoad { Prefabs.Count: > 0 })
            {
                if (own is not null) yield return ([own], false, false);
                if (tail is not null) yield return ([tail], true, true);
            }
            else if (tail is not null || own is not null) yield return ([.. new[] { tail, own }.OfType<Record>()], true, false);
        }

        bool Reaches(byte[] record) => record.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(record), ground);
    }

    /// <summary>The entries of one piece's records near a change.</summary>
    private sealed class Layer
    {
        private readonly bool _moves;
        private readonly int _size;
        private readonly List<(Record Record, List<GroundRecord.GroundRun> Runs, bool[] Changed)> _records = [];
        private readonly List<(int Record, int[] Values, int I, int Newer)> _entries = [];
        /// <summary>By cell, the oldest entry of a height and of road paint. The others follow through <c>Newer</c>.</summary>
        private readonly Dictionary<int, int> _heights = [], _paint = [];

        internal bool IsSlope { get; init; }

        internal bool Changed => _records.Any(r => r.Changed[0]);

        internal Layer(List<Record> records, bool moves, int size, GridRect area)
        {
            (_moves, _size) = (moves, size);
            foreach (var record in records)
            {
                List<GroundRecord.GroundRun> runs = [.. GroundRecord.ReadRuns(record.Read())];
                foreach (var run in runs.Where(r => r.Kind is 4 or 5 && r.Z >= area.Z0 && r.Z < area.Z1))
                {
                    var oldest = run.Kind == 4 ? _heights : _paint;
                    for (int i = Math.Max(0, area.X0 - run.X0); i < Math.Min(run.Count, area.X1 - run.X0); i++)
                    {
                        // Of two entries for a cell, the first is the newer one.
                        int key = run.X0 + i + run.Z * size;
                        _entries.Add((_records.Count, run.Values, i, oldest.GetValueOrDefault(key, -1)));
                        oldest[key] = _entries.Count - 1;
                    }
                }
                _records.Add((record, runs, [false]));
            }
        }

        /// <summary>False if the piece stands at a height of its own on the ground that changes. Then nothing above it changes.</summary>
        internal bool Move(int x, int z, ref int before, ref int after)
        {
            for (int e = _heights.GetValueOrDefault(x + z * _size, -1); e >= 0; e = _entries[e].Newer)
            {
                var (record, values, i, _) = _entries[e];
                if (values[2 * i] != after) continue;
                if (before != after)
                {
                    values[2 * i] = before;
                    _records[record].Changed[0] = true;
                }
                if (!_moves) return false;
                int was = values[2 * i + 1], now = Math.Clamp(was + before - after, 0, ushort.MaxValue);
                values[2 * i + 1] = now;
                (before, after) = (now, was);
            }
            return true;
        }

        /// <summary>Whether the piece is painted over this paint. Then it puts back what was there <paramref name="before"/> it.</summary>
        internal bool Covers(int x, int z, int before, int after)
        {
            for (int e = _paint.GetValueOrDefault(x + z * _size, -1); e >= 0; e = _entries[e].Newer)
            {
                var (record, values, i, _) = _entries[e];
                if (values[2 * i] != after) continue;
                values[2 * i] = before;
                _records[record].Changed[0] = true;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Goes down through the entries of a cell from the height <paramref name="at"/>, the newest first: each one that left that
        /// height goes in <paramref name="found"/>, and the height it was built on is the next.
        /// </summary>
        internal void FindDown(int x, int z, ref int at, List<(Layer Layer, int Entry)> found)
        {
            foreach (int e in NewestFirst(x, z))
            {
                if (_entries[e].Values[2 * _entries[e].I + 1] != at) continue;
                at = _entries[e].Values[2 * _entries[e].I];
                found.Add((this, e));
            }
        }

        private IEnumerable<int> NewestFirst(int x, int z)
        {
            var found = new List<int>();
            for (int e = _heights.GetValueOrDefault(x + z * _size, -1); e >= 0; e = _entries[e].Newer) found.Add(e);
            return Enumerable.Reverse(found);
        }

        /// <summary>Whether an entry can move up by <paramref name="rise"/>, or down: not if the piece has a height of its own.</summary>
        internal bool CanLift(int entry, int rise)
        {
            var (_, values, i, _) = _entries[entry];
            return _moves && Math.Min(values[2 * i], values[2 * i + 1]) + rise >= 0 && Math.Max(values[2 * i], values[2 * i + 1]) + rise <= ushort.MaxValue;
        }

        internal void Lift(int entry, int rise)
        {
            var (record, values, i, _) = _entries[entry];
            values[2 * i] += rise;
            values[2 * i + 1] += rise;
            _records[record].Changed[0] = true;
        }

        /// <summary>The piece leaves the ground higher by <paramref name="rise"/>, on the same ground as before.</summary>
        internal void Raise(int entry, int rise)
        {
            var (record, values, i, _) = _entries[entry];
            values[2 * i + 1] += rise;
            _records[record].Changed[0] = true;
        }

        internal void Write()
        {
            foreach (var (record, runs, changed) in _records)
                if (changed[0]) record.Write(GroundRecord.WriteRuns(runs));
        }
    }

    /// <summary>Takes the tails off the ground in <paramref name="area"/>, for new ground. A cell that something else changed since stays as it is, and is no longer part of the tail.</summary>
    internal LiftedTails LiftTails(GridRect area, KeptRegion region)
    {
        var lifted = new List<(IOrderedGround Piece, List<GroundRecord.GroundRun> Stay, List<(int X, int Z, int Rise)> Cells)>();
        // The ground without the tails that stay where they are, past the new ground.
        var past = new Dictionary<int, (int Bare, int Raised)>();
        foreach (var piece in Enumerable.Reverse(_items))
        {
            if (piece.Tail is not { } tail || !GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(tail), area)) continue;
            var stay = new List<GroundRecord.GroundRun>();
            var cells = new List<(int X, int Z, int Rise)>();
            foreach (var run in GroundRecord.ReadRuns(tail))
            {
                _session.Touch(_world.Height, new(run.X0, run.Z, run.X0 + run.Count, run.Z + 1));
                for (int i = 0; i < run.Count; i++)
                {
                    int x = run.X0 + i, before = run.Values[2 * i], after = run.Values[2 * i + 1];
                    if (region.Contains(x, run.Z)) stay.Add(new(4, run.Z, x, 1, [before, after]));
                    else if (!area.Contains(x, run.Z))
                    {
                        stay.Add(new(4, run.Z, x, 1, [before, after]));
                        past[x + run.Z * _world.Size] = (before, 0);
                    }
                    else if (_world.Height[x, run.Z] == after)
                    {
                        _world.Height[x, run.Z] = (ushort)before;
                        cells.Add((x, run.Z, after - before));
                    }
                }
            }
            lifted.Add((piece, stay, cells));
        }
        lifted.Reverse();
        return new(_world, () => Touch(_settings, _session), lifted, past);
    }
}

/// <summary>The tails that are off the ground while it is made new. They go back on it with <see cref="Lay"/>, and <see cref="Save"/> writes their records.</summary>
/// <param name="pieces">The oldest first, with the entries that stay as they are, and how much its tail changes each other cell.</param>
/// <param name="under">By cell of a tail, the ground without any of them, and the height it was raised to since. It starts with the cells past the new ground.</param>
internal sealed class LiftedTails(World world, Action touch, List<(IOrderedGround Piece, List<GroundRecord.GroundRun> Stay, List<(int X, int Z, int Rise)> Cells)> pieces, Dictionary<int, (int Bare, int Raised)> under)
{
    private readonly List<GroundRecord.GroundRun[]> _laid = [];

    internal void Lay()
    {
        foreach (var (_, _, cells) in pieces)
            _laid.Add([.. cells.Select(c =>
            {
                int before = world.Height[c.X, c.Z], after = Math.Clamp(before + c.Rise, 0, ushort.MaxValue);
                world.Height[c.X, c.Z] = (ushort)after;
                under.TryAdd(c.X + c.Z * world.Size, (before, 0));
                return new GroundRecord.GroundRun(4, c.Z, c.X, 1, [before, after]);
            })]);
    }

    /// <summary>The height of this cell without the tails.</summary>
    internal ushort BareAt(int x, int z) => under.TryGetValue(x + z * world.Size, out var cell) ? (ushort)Math.Max(cell.Bare, cell.Raised) : world.Height[x, z];

    /// <summary>The ground is at least so high here now, with and without the tails. False if it was, without them.</summary>
    internal bool Raise(int x, int z, int height)
    {
        int key = x + z * world.Size;
        if (!under.TryGetValue(key, out var cell)) return false;
        if (cell.Raised < height) under[key] = cell with { Raised = height };
        return Math.Max(cell.Bare, cell.Raised) < height;
    }

    internal void Save()
    {
        if (pieces.Count == 0) return;
        touch();
        foreach (var ((piece, stay, _), laid) in pieces.Zip(_laid))
        {
            foreach (var cell in laid)
            {
                // Ground that was raised since hides the part of a tail that is below it.
                int raised = under[cell.X0 + cell.Z * world.Size].Raised, before = Math.Max(cell.Values[0], raised), after = Math.Max(cell.Values[1], raised);
                if (before != after) stay.Add(cell with { Values = [before, after] });
            }
            piece.Tail = stay.Count == 0 ? null : GroundRecord.WriteRuns(GroundRecord.Joined(stay));
        }
    }
}
