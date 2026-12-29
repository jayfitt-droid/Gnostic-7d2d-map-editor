using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>
/// The ground when features go in or come out. The loose prefabs placed on features that come out keep the level they were
/// given, and the ground around them slopes to what the features took off (#814). The ground records of roads, POIs, bridges
/// and organic towns follow the ground both ways (#811, #952). A feature that a terrain run takes out keeps a record of the
/// ground held level, for when it is drawn again (#820).
/// </summary>
internal static class FeatureGround
{
    /// <summary>Metres of slope for each metre between a prefab's level and the ground that comes back.</summary>
    private const int SlopeRun = 4;

    /// <summary>A prefab counts as levelled when at least one in this many of its cells is at its level.</summary>
    private const int LevelShare = 4;

    /// <summary>A loose prefab on levelled ground: its cells at that level, and the wilderness POI or organic town it belongs to, if any.</summary>
    private sealed record Standing(GridRect Footprint, ushort Level, int Blend, List<(int X, int Z)> Cells, object? Owner);

    /// <summary>
    /// A ground record of something that can stand on a feature. <paramref name="Owner"/> is the wilderness POI or the organic
    /// town whose prefabs stand on the record's own ground, or the one with these slopes. A POI's road has none.
    /// <paramref name="Slopes"/> is where a new slope beside those prefabs goes. In a project without a saved order that is null, and
    /// the slope goes in the record itself.
    /// </summary>
    private sealed record Layer(Func<byte[]> Read, Action<byte[], EditSession> Write, object? Owner = null, Layer? Slopes = null, bool IsTail = false);

    /// <summary>
    /// Everything with a ground record, newest first, in the order the stages take it down: the tool bridges (built again at the
    /// end of every stage run), the wilderness POIs and their roads, the highways, then the organic towns. Projects from before
    /// <see cref="HighwayRoad.GroundOrder"/> have no order saved. A town drawn with the Town tool can be newer than any of the
    /// others: <see cref="InOrder"/> finds its place.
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

        bool ordered = StandingGround.HasOrder(stages);
        foreach (var item in StandingGround.NewestFirst(stages))
        {
            var owner = item is HighwayRoad ? null : item;
            var tail = new Layer(() => item.Tail ?? [], (ground, session) => Replace(session, () => item.Tail = ground), owner, IsTail: true);
            if (item.Tail is not null) layers.Add(tail);
            layers.Add(new(() => item.Ground, (ground, session) => Replace(session, () => item.Ground = ground), owner, ordered ? tail : null));
        }
        return layers;

        void Replace(EditSession session, Action write)
        {
            StandingGround.Touch(stages, session);
            write();
        }
    }

    /// <summary>The layers, with the organic towns in their places in a project without a saved order.</summary>
    private static List<Layer> InOrder(List<Layer> layers, GeneratorSettings? stages, IReadOnlyList<GridRect> reaches, int size) =>
        stages is not null && StandingGround.HasOrder(stages) ? layers : InOrder(layers, l => l.Read(), l => l.Owner is TownOutskirts, reaches, size);

    /// <summary>
    /// The items, the newest first, with each organic town moved in front of the ones it was built on. The records tell: the newer
    /// one found the heights that the older one left.
    /// </summary>
    internal static List<T> InOrder<T>(List<T> items, Func<T, byte[]> read, Func<T, bool> isTown, IReadOnlyList<GridRect> reaches, int size)
    {
        var ordered = items.Where(i => !isTown(i)).ToList();
        // The oldest first, so that each finds the older towns it was built on in their places.
        foreach (var town in items.Where(isTown).Reverse())
        {
            var ground = read(town);
            int older = -1;
            if (IsOn(ground, reaches))
            {
                var bounds = GroundRecord.BoundsOf(ground);
                var heights = new Lazy<Dictionary<int, (int Before, int After)>>(() => GroundRecord.HeightsIn(ground, reaches, size));
                older = ordered.FindIndex(i => read(i) is var other && IsOn(other, reaches) && IsOn(other, [bounds])
                    && GroundRecord.IsBuiltOn(heights.Value, other, size));
            }
            // With nothing to tell, it is older than all but the towns before it.
            ordered.Insert(older < 0 ? ordered.FindLastIndex(i => !isTown(i)) + 1 : older, town);
        }
        return ordered;
    }

    /// <summary>The ground records of the roads, POIs, tool bridges and organic towns.</summary>
    internal static List<byte[]> RecordsOf(GeneratorSettings? stages, List<PlacedBridge>? bridges) =>
        [.. LayersOf(stages, bridges).Select(l => l.Read())];

    internal static bool IsOn(byte[] ground, IReadOnlyList<GridRect> reaches) =>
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
        layers = InOrder(layers, stages, reaches, world.Size);
        var change = new Change(world, GroundRecord.SnapshotBeforeAfter(world, reaches, draw, heightsOnly: true));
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
    /// Runs <paramref name="edit"/>, which moves the ground inside <paramref name="reaches"/> while a stage has the tool bridges
    /// down. The ground records of what still stands there follow.
    /// </summary>
    internal static void Follow(World world, GeneratorSettings? stages, IReadOnlyList<GridRect> reaches, EditSession session, Action edit)
    {
        var layers = LayersOf(stages, null);
        if (!layers.Any(l => IsOn(l.Read(), reaches)))
        {
            edit();
            return;
        }
        layers = InOrder(layers, stages, reaches, world.Size);
        var change = new Change(world, GroundRecord.SnapshotBeforeAfter(world, reaches, edit, heightsOnly: true));
        MoveRecords(world, change, layers, [], reaches, session);
    }

    /// <summary>
    /// Runs <paramref name="putBack"/>, which puts back all the ground the features took off inside
    /// <paramref name="reaches"/> (already touched for undo), then gives the standing prefabs their level again. The ground
    /// records of the roads, POIs, bridges and towns that stay follow, so taking those out later leaves the ground without the features.
    /// </summary>
    internal static void PutBack(World world, PrefabLibrary library, GeneratorSettings? stages, List<PlacedBridge>? bridges,
        IReadOnlyList<GridRect> reaches, EditSession session, Action putBack)
    {
        List<(object Owner, List<PlacedPrefab> Prefabs)> owners = stages is null ? [] :
        [
            .. stages.PlacedWilderness.Where(p => p.Drawn).Select(p => ((object)p, p.Prefabs)),
            .. stages.Sites.Select(s => s.Outskirts).OfType<TownOutskirts>().Concat(stages.DrawnOutskirts).Select(t => ((object)t, t.Prefabs)),
        ];
        var standing = FindStanding(world, library, owners, reaches);
        var layers = LayersOf(stages, bridges);
        bool onRecords = layers.Any(l => IsOn(l.Read(), reaches));
        if (standing.Count == 0 && !onRecords)
        {
            putBack();
            return;
        }

        layers = InOrder(layers, stages, reaches, world.Size);
        var change = new Change(world, GroundRecord.SnapshotBeforeAfter(world, reaches, putBack, heightsOnly: true));
        foreach (var s in standing.Where(s => s.Owner is null)) Hold(world, change, s, null);
        // The cells a POI holds back, with the height they have without the POIs.
        var held = new Dictionary<int, (ushort Without, object Owner)>();
        foreach (var s in standing.Where(s => s.Owner is not null)) Hold(world, change, s, held);
        if (onRecords || held.Count > 0) MoveRecords(world, change, layers, held, reaches, session);
    }

    /// <summary>
    /// Puts back all the ground of <paramref name="features"/> (already touched for undo) for a terrain run. The result gives the
    /// prefabs standing on them their level ground again, to run after the terrain. Each feature placed by hand records its share
    /// in <see cref="Feature.Held"/>, so it can come back, or be dropped, without the others.
    /// </summary>
    internal static Action TakeOut(World world, PrefabLibrary library, IReadOnlyList<(Feature Feature, Action PutBack)> features)
    {
        GridRect[] reaches = [.. features.Select(f => f.Feature.Reach(world.Size))];
        var standing = FindStanding(world, library, [], reaches);
        if (standing.Count == 0)
        {
            foreach (var (_, putBack) in features) putBack();
            return () => { };
        }

        var parts = new List<Part>();
        var change = new Change(world, GroundRecord.SnapshotBeforeAfter(world, reaches, () =>
        {
            foreach (var (feature, putBack) in features)
            {
                var part = new Part(feature, feature.Reach(world.Size));
                part.Add(world.Height, 1);
                putBack();
                part.Add(world.Height, -1);
                parts.Add(part);
            }
        }, heightsOnly: true));
        return () =>
        {
            // One hold for all of them, as in PutBack: held one by one, the edge of one beside a prefab on another is a cliff.
            var ground = new MovedGround(world, change);
            foreach (var s in standing) Hold(world, ground, s, null);
            foreach (var (key, cell) in ground.Cells.OrderBy(c => c.Key))
            {
                int x = key % world.Size, z = key / world.Size;
                Split(parts, x, z, cell.Held, cell.Near);
                world.Height[x, z] = (ushort)(world.Height[x, z] + cell.Held);
            }
            foreach (var part in parts)
                if (part.Feature.ByHand && part.Held.Count > 0) part.Feature.Held = part.Held;
        };
    }

    /// <summary>
    /// Splits the height a cell is held by over the features, in proportion to what each changed there. At a prefab's own
    /// cells each gets exactly what it changed. Where one feature raised the ground and another lowered it, the total can be
    /// near 0 and say little about the shares, so they follow <paramref name="near"/> there: 1 at a prefab, 0 at the end of its
    /// slope. The shares always add up to <paramref name="held"/>.
    /// </summary>
    private static void Split(List<Part> parts, int x, int z, int held, float near)
    {
        long total = 0, size = 0;
        foreach (var part in parts)
        {
            int amount = part.At(x, z);
            total += amount;
            size += Math.Abs(amount);
        }
        if (size == 0) return;
        double rest = (held - (double)near * total) / size;
        long amounts = 0, sizes = 0;
        int given = 0;
        foreach (var part in parts)
        {
            int amount = part.At(x, z);
            if (amount == 0) continue;
            amounts += amount;
            sizes += Math.Abs(amount);
            int sum = (int)Math.Round((double)near * amounts + rest * sizes), share = sum - given;
            given = sum;
            if (share != 0) part.Held.Add([x, z, share]);
        }
    }

    /// <summary>Takes away what <paramref name="feature"/> holds level for prefabs (already touched for undo).</summary>
    internal static void GiveBack(World world, Feature feature, PlacedGroupSites? sites = null)
    {
        foreach (var c in feature.Held ?? [])
            if (sites is null || sites.IsEmpty || !sites.Contains(c[0], c[1]))
                world.Height[c[0], c[1]] = (ushort)Math.Clamp(world.Height[c[0], c[1]] - c[2], 0, ushort.MaxValue);
        feature.Held = null;
    }

    /// <summary>
    /// Takes away what the features in <paramref name="back"/> hold level, before they are drawn again. Drawing them levels that
    /// ground. The result, to run after that, holds the same prefabs where it doesn't: the terrain floor can stop a feature
    /// from digging as deep as before.
    /// </summary>
    internal static Action GiveBack(World world, PrefabLibrary library, IReadOnlyList<Feature> back, EditSession session)
    {
        var given = back.SelectMany(f => f.Held ?? []).Select(c => (c[0], c[1])).ToHashSet();
        if (given.Count == 0) return () => { };
        GridRect[] reaches = [.. back.Select(f => f.Reach(world.Size))];
        // A prefab placed since on other ground isn't held: the feature goes on top of it.
        var standing = FindStanding(world, library, [], reaches).Where(s => s.Cells.Any(given.Contains)).ToList();
        var before = Heights();
        foreach (var f in back.Where(f => f.Held is not null))
        {
            session.Touch(world.Height, f.Reach(world.Size));
            GiveBack(world, f);
        }
        return () =>
        {
            if (standing.All(s => s.Cells.All(c => world.Height[c.X, c.Z] == s.Level))) return;
            var drawn = Heights();
            var change = new Change(world, before with { HeightAfter = drawn.HeightAfter });
            foreach (var s in standing) Hold(world, change, s, null);

            // Part of the features now, so taking them out again puts back the right ground.
            var cells = new Dictionary<int, List<int[]>>();
            for (int i = 0; i < drawn.Rects.Length; i++)
            {
                var r = drawn.Rects[i];
                int at = 0;
                for (int z = r.Z0; z < r.Z1; z++)
                    for (int x = r.X0; x < r.X1; x++, at++)
                    {
                        int amount = world.Height[x, z] - drawn.HeightAfter[i][at];
                        // The last one, as in PressIn: the others have put their ground back before it takes this off.
                        int owner = amount == 0 ? -1 : Array.FindLastIndex(reaches, reach => reach.Contains(x, z));
                        if (owner < 0) continue;
                        if (!cells.TryGetValue(owner, out var list)) cells[owner] = list = [];
                        list.Add([x, z, amount]);
                    }
            }
            foreach (var (owner, list) in cells) back[owner].Clipped = [.. back[owner].Clipped, .. list];
        };

        GroundRecord.Snapshot Heights() =>
            GroundRecord.SnapshotBeforeAfter(world, standing.Count == 0 ? [] : reaches, () => { }, heightsOnly: true);
    }

    /// <summary>
    /// The loose prefabs on the features with their ground at their own level. That leaves out one a feature was placed on
    /// top of: its ground comes back whole. Parts and bridges have no level ground of their own, and the level of a prefab
    /// the library doesn't have isn't known. What stands on a placed group follows the group.
    /// </summary>
    private static List<Standing> FindStanding(World world, PrefabLibrary library,
        IReadOnlyList<(object Owner, List<PlacedPrefab> Prefabs)> owned, IReadOnlyList<GridRect> reaches)
    {
        var found = new List<Standing>();
        var riders = PlacedGroupSites.Riders(world, library);
        Dictionary<PrefabInstance, object>? owners = null;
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
            owners ??= OwnersOf(world, owned);
            found.Add(new(footprint, level, info.IsStreetTile ? PrefabPlacer.StreetTileBlend : PrefabPlacer.PoiBlend, cells,
                owners.GetValueOrDefault(prefab)));
        }
        return found;
    }

    private static Dictionary<PrefabInstance, object> OwnersOf(World world, IReadOnlyList<(object Owner, List<PlacedPrefab> Prefabs)> owned)
    {
        var owners = new Dictionary<PrefabInstance, object>(ReferenceEqualityComparer.Instance);
        if (owned.Count == 0) return owners;
        var byRecord = new Dictionary<PlacedPrefab, object>(ReferenceEqualityComparer.Instance);
        foreach (var (owner, prefabs) in owned)
            foreach (var record in prefabs) byRecord[record] = owner;
        foreach (var (record, prefab) in PlacedPrefab.FindMatches(world.Prefabs, owned.SelectMany(o => o.Prefabs)))
            owners[prefab] = byRecord[record];
        return owners;
    }

    /// <summary>
    /// Puts a prefab's cells at its level again and slopes the ground around them up or down to the ground that came back. Every
    /// cell stays between its height before and the one that came back, so the land outside the features doesn't change and
    /// their edges get no step. Where slopes meet, a cell keeps the height nearest to the one it had.
    /// </summary>
    private static void Hold(World world, HeldGround change, Standing standing, Dictionary<int, (ushort Without, object Owner)>? held)
    {
        int difference = 0;
        foreach (var (x, z) in standing.Cells)
        {
            var (before, full) = change.At(x, z);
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
                var (before, full) = change.At(x, z);
                if (before != full) difference = Math.Max(difference, Math.Abs(full - standing.Level));
            }
        width = WidthFor(difference);
        area = AreaFor(width);
        var nearest = NearestCells.Find(area, standing.Cells)!;
        for (int z = area.Z0; z < area.Z1; z++)
        {
            for (int x = area.X0; x < area.X1; x++)
            {
                float share = nearest.Fraction(x, z, width);
                if (share >= 1) continue;
                change.Reach(x, z, 1 - share);
                var (before, full) = change.At(x, z);
                if (before == full) continue;
                int slope = standing.Level + (int)MathF.Round((full - standing.Level) * share);
                int height = Math.Clamp(slope, Math.Min(before, full), Math.Max(before, full));
                int now = change[x, z];
                if (Math.Abs(height - before) >= Math.Abs(now - before)) continue;
                if (held is not null)
                {
                    int key = x + z * world.Size;
                    held[key] = (held.TryGetValue(key, out var had) ? had.Without : (ushort)now, standing.Owner!);
                }
                change[x, z] = height;
            }
        }

        int WidthFor(int raw) => Math.Max(standing.Blend, (int)MathF.Ceiling(World.HeightToMetres((ushort)Math.Min(raw, ushort.MaxValue)) * SlopeRun));
        GridRect AreaFor(int reach) =>
            new GridRect(f.X0 - reach, f.Z0 - reach, f.X1 + reach, f.Z1 + reach).Clamp(world.Size, world.Size);
    }

    /// <summary>
    /// The records were made on the ground as it was before the features went in or came out. They now put back the ground as it
    /// is since. A POI's slope over <paramref name="held"/> cells goes when the POI does: cells its own record doesn't have are
    /// added to it (or to its slopes, see <see cref="Layer"/>), what was built on it later keeps the slope, and what is older gets the
    /// ground without it.
    /// With <paramref name="tooLow"/>, nothing is written if a record would put back ground below <paramref name="floor"/>: it then has those cells and
    /// how far below, and the result is false.
    /// </summary>
    private static bool MoveRecords(World world, Change change, List<Layer> layers,
        Dictionary<int, (ushort Without, object Owner)> held, IReadOnlyList<GridRect> reaches, EditSession session,
        Dictionary<int, int>? tooLow = null, int floor = 0)
    {
        var updates = new List<(Layer Layer, byte[] Ground)>();
        var slopes = held.ToLookup(c => c.Value.Owner, c => c.Key);
        var under = new Dictionary<int, GroundRecord.MovedCell>();
        // The POIs and towns whose records had their turn, with the cells that moved in them.
        var reached = new Dictionary<object, HashSet<int>>();
        var more = new List<(Layer Slopes, List<GroundRecord.EasedCell> Cells)>();
        foreach (var layer in layers)
        {
            var ground = layer.Read();
            HashSet<int>? moved = null;
            if (layer.Owner is not null && !reached.TryGetValue(layer.Owner, out moved)) reached[layer.Owner] = moved = [];
            var updated = IsOn(ground, reaches) ? GroundRecord.MoveHeights(ground, world.Size, under, HeightsAt, moved, tooLow, floor) : ground;

            var added = new List<GroundRecord.EasedCell>();
            foreach (int key in (layer.Owner is null || layer.IsTail ? [] : slopes[layer.Owner]).Where(key => !moved!.Contains(key)).Order())
            {
                int x = key % world.Size, z = key / world.Size;
                ushort was = (ushort)change.At(x, z).Before;
                if (!under.TryGetValue(key, out var cell)) cell = new(was, world.Height[x, z]);
                int without = Math.Clamp(cell.Was + held[key].Without - was, 0, ushort.MaxValue);
                added.Add(new(x, z, (ushort)without, (ushort)cell.Now));
                under[key] = cell with { Now = without };
            }
            if (added.Count > 0 && layer.Slopes is { } tail) more.Add((tail, added));
            else if (added.Count > 0) updated = GroundRecord.AddHeights(updated, added);
            if (!ReferenceEquals(updated, ground)) updates.Add((layer, updated));
        }
        if (tooLow is { Count: > 0 }) return false;
        foreach (var (layer, ground) in updates) layer.Write(ground, session);
        foreach (var (tail, cells) in more) tail.Write(GroundRecord.AddHeights(tail.Read(), cells), session);
        return true;

        (ushort Before, ushort Now, ushort Without)? HeightsAt(int x, int z)
        {
            ushort was = (ushort)change.At(x, z).Before, now = world.Height[x, z];
            if (held.TryGetValue(x + z * world.Size, out var cell)) return (was, now, reached.ContainsKey(cell.Owner) ? cell.Without : now);
            return was == now ? null : (was, now, now);
        }
    }

    /// <summary>The ground a prefab is held on: before the features went in or came out, right after, and with the prefabs held so far.</summary>
    private abstract class HeldGround
    {
        internal abstract (int Before, int Full) At(int x, int z);
        internal abstract int this[int x, int z] { get; set; }

        /// <summary>A prefab's slope reaches this cell: <paramref name="near"/> is 1 at the prefab and 0 at the slope's end.</summary>
        internal virtual void Reach(int x, int z, float near) { }
    }

    /// <summary>
    /// A feature that came out for a terrain run: what the ground was higher with it than without, and its share of what is
    /// held for prefabs, as [x, z, raw amount].
    /// </summary>
    private sealed class Part(Feature feature, GridRect area)
    {
        private readonly int[] _amounts = new int[(area.X1 - area.X0) * (area.Z1 - area.Z0)];

        internal Feature Feature => feature;
        internal List<int[]> Held { get; } = [];
        internal int At(int x, int z) => area.Contains(x, z) ? _amounts[(z - area.Z0) * (area.X1 - area.X0) + x - area.X0] : 0;

        internal void Add(Grid<ushort> height, int sign)
        {
            int i = 0;
            for (int z = area.Z0; z < area.Z1; z++)
                foreach (ushort h in height.Row(z)[area.X0..area.X1]) _amounts[i++] += sign * h;
        }
    }

    /// <summary>
    /// The ground after features came out and new terrain went in. "Before" is worked out from the ground now, so the terrain
    /// moves it and "after" alike and the features' edges get no step. What is held is kept aside, not written to the world.
    /// </summary>
    private sealed class MovedGround(World world, Change change) : HeldGround
    {
        /// <summary>By cell (x + z * the world's size): how much higher it is held, and how near the closest prefab is.</summary>
        internal Dictionary<int, (int Held, float Near)> Cells { get; } = [];

        internal override (int Before, int Full) At(int x, int z)
        {
            var (before, full) = change.At(x, z);
            int now = world.Height[x, z];
            return (now + before - full, now);
        }

        internal override int this[int x, int z]
        {
            get => world.Height[x, z] + Cells.GetValueOrDefault(x + z * world.Size).Held;
            set => Cells[x + z * world.Size] = Cells[x + z * world.Size] with { Held = value - world.Height[x, z] };
        }

        internal override void Reach(int x, int z, float near)
        {
            if (!change.Has(x, z)) return;
            int key = x + z * world.Size;
            var cell = Cells.GetValueOrDefault(key);
            if (near > cell.Near) Cells[key] = cell with { Near = near };
        }
    }

    /// <summary>The heights before the features went in or came out, and right after.</summary>
    private sealed class Change : HeldGround
    {
        private readonly World _world;
        private readonly GroundRecord.Snapshot _snapshot;
        private readonly Dictionary<(int, int), int> _blocks = [];

        internal Change(World world, GroundRecord.Snapshot snapshot)
        {
            _world = world;
            _snapshot = snapshot;
            for (int i = 0; i < snapshot.Rects.Length; i++)
                _blocks[(snapshot.Rects[i].X0 / GroundRecord.Block, snapshot.Rects[i].Z0 / GroundRecord.Block)] = i;
        }

        internal bool Has(int x, int z) => _blocks.ContainsKey((x / GroundRecord.Block, z / GroundRecord.Block));

        internal override (int Before, int Full) At(int x, int z)
        {
            if (!_blocks.TryGetValue((x / GroundRecord.Block, z / GroundRecord.Block), out int block))
                return (_world.Height[x, z], _world.Height[x, z]);
            var rect = _snapshot.Rects[block];
            int i = (z - rect.Z0) * (rect.X1 - rect.X0) + x - rect.X0;
            return (_snapshot.HeightBefore[block][i], _snapshot.HeightAfter[block][i]);
        }

        internal override int this[int x, int z]
        {
            get => _world.Height[x, z];
            set => _world.Height[x, z] = (ushort)value;
        }
    }
}
