using System.IO.Compression;
using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The ground a road or prefab replaced, stored as compressed row runs.</summary>
internal static class GroundRecord
{
    internal const int Block = 64;

    /// <summary>
    /// Copies a record so it no longer puts back any heights: each height entry's before and after become the cell's
    /// height now, and legacy height changes are dropped. Road runs stay as they are. The pinned height entries let
    /// <see cref="Restore"/> still see a later regrade and keep that road's paint (#318, #725).
    /// </summary>
    internal static byte[] WithoutHeights(World world, byte[] ground) =>
        ground.Length == 0 ? ground : WriteRuns(ReadRuns(ground).Where(run => run.Kind is 4 || IsRoad(run.Kind)).Select(run =>
        {
            if (run.Kind != 4) return run;
            var row = world.Height.Row(run.Z);
            var values = new int[run.Values.Length];
            for (int i = 0; i < run.Count; i++) values[2 * i] = values[2 * i + 1] = row[run.X0 + i];
            return run with { Values = values };
        }));

    /// <summary>
    /// Copies a record so it puts back no heights or water in the cells <paramref name="pinned"/> picks (x, z): a height's
    /// before and after become the height now, and a legacy height change or a water change becomes none. A recorded road
    /// that is no longer painted there is dropped too: with the height pinned, <see cref="Restore"/> would take a road drawn
    /// there later for the recorded one. The other cells and roads stay as recorded.
    /// </summary>
    internal static byte[] PinHeights(World world, byte[] ground, Func<int, int, bool> pinned) =>
        ground.Length == 0 ? ground : WriteRuns(ReadRuns(ground).Select(run =>
        {
            if (!IsHeight(run.Kind) && run.Kind is not (5 or 6)) return run;
            var row = world.Height.Row(run.Z);
            var values = (int[])run.Values.Clone();
            for (int i = 0; i < run.Count; i++)
            {
                if (!pinned(run.X0 + i, run.Z)) continue;
                if (run.Kind == 5)
                {
                    if (world.Roads is not { } roads || !RoadPaint.IsRoad(roads[run.X0 + i, run.Z])) values[2 * i] = values[2 * i + 1];
                }
                else if (run.Kind == 4) values[2 * i] = values[2 * i + 1] = row[run.X0 + i];
                else if (run.Kind == 6) values[2 * i] = values[2 * i + 1];
                else values[i] = 0;
            }
            return run with { Values = values };
        }));

    /// <summary>A cell's height as a record left it, and the height it has there now. Not known where something else changed the cell.</summary>
    internal readonly record struct MovedCell(int Was, int Now, bool Known = true);

    /// <summary>
    /// Copies a record made on ground that has moved since (#814, #811). <paramref name="change"/> gives a cell's height before the
    /// move and its height now, or null if the cell didn't move. <paramref name="beneath"/> gives what the record puts back now
    /// at a cell (x, z), from the height it put back before and whether it had changed the cell. Call it for the newest record
    /// first. <paramref name="under"/> carries each cell (x + z * <paramref name="size"/>) on to the next older record.
    /// Cells changed after the record was made stay as recorded. What a record puts back stops at 0, so it always stays in step
    /// with the ground, and <paramref name="tooLow"/> receives how far below <paramref name="floor"/> the lowest one of each cell
    /// would have gone (or below its height before, if that was lower).
    /// </summary>
    internal static byte[] MoveHeights(byte[] ground, int size, Dictionary<int, MovedCell> under,
        Func<int, int, (ushort Before, ushort Now)?> change, Func<int, int, int, bool, int> beneath, Dictionary<int, int>? tooLow = null, int floor = 0)
    {
        if (ground.Length == 0) return ground;
        bool any = false;
        var runs = ReadRuns(ground).Select(run =>
        {
            if (!IsHeight(run.Kind)) return run;
            var values = run.Values;
            for (int i = 0; i < run.Count; i++)
            {
                int x = run.X0 + i, key = x + run.Z * size;
                if (change(x, run.Z) is not var (was, now)) continue;
                if (!under.TryGetValue(key, out var cell)) cell = new(was, now);
                if (!cell.Known) continue;
                if (run.Kind == 4 && values[2 * i + 1] != cell.Was)
                {
                    under[key] = cell with { Known = false };
                    continue;
                }
                int before = run.Kind == 4 ? values[2 * i] : cell.Was + values[i];
                int after = beneath(x, run.Z, before, before != cell.Was);
                int missing = Math.Min(before, floor) - after;
                if (missing > 0 && tooLow is not null) tooLow[key] = Math.Max(tooLow.GetValueOrDefault(key), missing);
                after = Math.Clamp(after, 0, ushort.MaxValue);
                if (run.Kind == 4) (values[2 * i], values[2 * i + 1]) = (after, cell.Now);
                else values[i] = after - cell.Now;
                under[key] = new(before, after);
                any = true;
            }
            // Kind 1 holds short changes only.
            return run.Kind == 1 && values.Any(v => v is < short.MinValue or > short.MaxValue) ? run with { Kind = 3 } : run;
        }).ToList();
        return any ? WriteRuns(runs) : ground;
    }

    /// <summary>Prevents later removal of placed items from restoring ground replaced by a heightmap import.</summary>
    internal static void ForgetPlacedHeights(World world, GeneratorSettings? generator, List<PlacedBridge>? bridges, EditSession session, GridRect fullWorld)
    {
        var grouped = world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!).ToArray();
        if (grouped.Length > 0)
        {
            session.TouchList(world.Prefabs, p => p.Clone(), fullWorld);
            foreach (var group in grouped)
            {
                var neutral = group.Key with { GroundRecord = [] };
                foreach (var member in group) member.Group = neutral;
            }
        }

        if (generator?.PlacedRoads is { Count: > 0 } roads)
        {
            session.TouchList(roads, road => road.Clone(), fullWorld);
            foreach (var road in roads) Forget(road);
        }

        if (generator?.PlacedWilderness is { Count: > 0 } pois)
        {
            session.TouchList(pois, poi => poi.Clone(), fullWorld);
            foreach (var poi in pois)
            {
                Forget(poi);
                if (poi.Road is { } road) Forget(road);
            }
        }

        if (generator?.Sites is { } sites && sites.Any(s => s.Outskirts is not null))
        {
            session.TouchList(sites, site => site.Clone(), fullWorld);
            foreach (var site in sites)
                if (site.Outskirts is { } outskirts) Forget(outskirts);
        }

        if (generator?.DrawnOutskirts is { Count: > 0 } drawn)
        {
            session.TouchList(drawn, outskirts => outskirts.Clone(), fullWorld);
            foreach (var outskirts in drawn) Forget(outskirts);
        }

        if (bridges is { Count: > 0 })
        {
            session.TouchList(bridges, bridge => bridge.Clone(), fullWorld);
            foreach (var bridge in bridges)
                for (int i = 0; i < bridge.Grounds.Count; i++)
                    bridge.Grounds[i] = WithoutHeights(world, bridge.Grounds[i]);
        }

        void Forget(IOrderedGround piece) => (piece.Ground, piece.Tail) = (WithoutHeights(world, piece.Ground), null);
    }

    /// <summary>
    /// Runs <paramref name="draw"/> and returns the changed cells as compressed row runs, with each cell's value
    /// before and after the draw. Height runs (kind 4) come before road runs (kind 5). A cell whose road changed has a
    /// height entry too, even if its height stayed the same, so <see cref="Restore"/> can see a later regrade there (#318).
    /// </summary>
    internal static byte[] Capture(World world, RoadPath road, Action draw) =>
        Capture(world, road, RoadOp.Centreline(road.Points, RoadOp.CornerRounding(road.Type)), draw);

    /// <summary>As above, along a centreline <paramref name="line"/> the caller has already worked out.</summary>
    internal static byte[] Capture(World world, RoadPath road, List<Vector2> line, Action draw)
        => Capture(world, RoadAreas(road, line), draw);

    internal static IEnumerable<GridRect> RoadAreas(RoadPath road, List<Vector2> line)
    {
        float reach = road.MaxReach + 2;
        return line.Select(p => new GridRect((int)(p.X - reach), (int)(p.Y - reach), (int)(p.X + reach) + 1, (int)(p.Y + reach) + 1));
    }

    /// <summary>As the road version, for whatever <paramref name="draw"/> changes inside <paramref name="areas"/> (grid metres).</summary>
    internal static byte[] Capture(World world, IEnumerable<GridRect> areas, Action draw, bool heightsOnly = false) =>
        SnapshotBeforeAfter(world, areas, draw, heightsOnly).Compress(heightsOnly);

    /// <summary>
    /// The ground and water a placed group changes. <paramref name="spared"/> lists the road cells its blend left alone, kept
    /// as entries without a change, so <see cref="RestoreGroup"/> can tell them from roads drawn after the group.
    /// </summary>
    internal static byte[] CaptureGroup(World world, GridRect area, Action<Grid<byte>?> draw, IReadOnlyList<GroundRun> spared)
    {
        var water = world.Water;
        if (water is null || !HasWater(water))
            return SnapshotBeforeAfter(world, [area], () => draw(null), heightsOnly: true).Compress(heightsOnly: true, spared);
        int width = area.X1 - area.X0;
        var before = new byte[width * (area.Z1 - area.Z0)];
        for (int z = area.Z0; z < area.Z1; z++)
            water.Row(z)[area.X0..area.X1].CopyTo(before.AsSpan((z - area.Z0) * width));
        var snapshot = SnapshotBeforeAfter(world, [area], () => draw(water), heightsOnly: true);
        return snapshot.Compress(heightsOnly: true, spared.Concat(WaterChanges()));

        bool HasWater(Grid<byte> grid)
        {
            for (int z = area.Z0; z < area.Z1; z++)
                if (grid.Row(z)[area.X0..area.X1].ContainsAnyExcept((byte)0)) return true;
            return false;
        }

        IEnumerable<GroundRun> WaterChanges()
        {
            for (int z = area.Z0; z < area.Z1; z++)
            {
                int rowStart = (z - area.Z0) * width - area.X0;
                int x = area.X0;
                while (x < area.X1)
                {
                    while (x < area.X1 && before[rowStart + x] == water[x, z]) x++;
                    int start = x;
                    while (x < area.X1 && before[rowStart + x] != water[x, z]) x++;
                    if (x == start) break;
                    var values = new int[2 * (x - start)];
                    for (int i = start; i < x; i++)
                    {
                        int j = 2 * (i - start);
                        values[j] = before[rowStart + i];
                        values[j + 1] = water[i, z];
                    }
                    yield return new GroundRun(6, z, start, x - start, values);
                }
            }
        }
    }

    internal readonly record struct Snapshot(GridRect[] Rects, ushort[][] HeightBefore, byte[][] RoadBefore,
        ushort[][] HeightAfter, byte[][] RoadAfter)
    {
        internal byte[] Compress(bool heightsOnly = false) => Compress(heightsOnly, []);

        internal byte[] Compress(bool heightsOnly, IEnumerable<GroundRun> extra) =>
            Encode(Rects, HeightBefore, RoadBefore, HeightAfter, RoadAfter, heightsOnly, extra);
    }

    internal static Snapshot SnapshotBeforeAfter(World world, IEnumerable<GridRect> areas, Action draw, bool heightsOnly = false)
    {
        var roads = heightsOnly ? null : world.Roads ??= new Grid<byte>(world.Size, world.Size);
        int size = world.Size, across = (size + Block - 1) / Block;
        var blocks = new SortedSet<int>();
        foreach (var a in areas)
        {
            var c = a.Clamp(size, size);
            if (c.IsEmpty) continue;
            for (int bz = c.Z0 / Block; bz <= (c.Z1 - 1) / Block; bz++)
                for (int bx = c.X0 / Block; bx <= (c.X1 - 1) / Block; bx++)
                    blocks.Add(bx + bz * across);
        }

        GridRect RectOf(int b) => new GridRect(b % across * Block, b / across * Block, b % across * Block + Block, b / across * Block + Block).Clamp(size, size);
        int blockCount = blocks.Count;
        var rects = new GridRect[blockCount];
        var heightBefore = new ushort[blockCount][];
        var roadBefore = new byte[blockCount][];
        int bi = 0;
        foreach (int b in blocks)
        {
            var r = RectOf(b);
            rects[bi] = r;
            int width = r.X1 - r.X0, height = r.Z1 - r.Z0;
            var hb = new ushort[width * height];
            var rb = heightsOnly ? [] : new byte[hb.Length];
            for (int z = r.Z0; z < r.Z1; z++)
            {
                int dst = (z - r.Z0) * width;
                world.Height.Row(z)[r.X0..r.X1].CopyTo(hb.AsSpan(dst));
                if (roads is not null) roads.Row(z)[r.X0..r.X1].CopyTo(rb.AsSpan(dst));
            }
            heightBefore[bi] = hb;
            roadBefore[bi] = rb;
            bi++;
        }

        draw();

        var heightAfter = new ushort[blockCount][];
        var roadAfter = new byte[blockCount][];
        for (int idx = 0; idx < blockCount; idx++)
        {
            var r = rects[idx];
            int width = r.X1 - r.X0, height = r.Z1 - r.Z0;
            var ha = new ushort[width * height];
            var ra = heightsOnly ? [] : new byte[ha.Length];
            for (int z = r.Z0; z < r.Z1; z++)
            {
                int dst = (z - r.Z0) * width;
                world.Height.Row(z)[r.X0..r.X1].CopyTo(ha.AsSpan(dst));
                if (roads is not null) roads.Row(z)[r.X0..r.X1].CopyTo(ra.AsSpan(dst));
            }
            heightAfter[idx] = ha;
            roadAfter[idx] = ra;
        }
        return new Snapshot(rects, heightBefore, roadBefore, heightAfter, roadAfter);
    }

    private static byte[] Encode(GridRect[] rects, ushort[][] heightBefore, byte[][] roadBefore, ushort[][] heightAfter, byte[][] roadAfter,
        bool heightsOnly, IEnumerable<GroundRun> extra)
    {
        int blockCount = rects.Length;
        using var ms = new MemoryStream(Math.Max(256, blockCount * 128));
        using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
        using (var w = new BinaryWriter(heightsOnly ? new BufferedStream(deflate) : deflate))
        {
            for (int pass = 0; pass < (heightsOnly ? 1 : 2); pass++)
            {
                bool heights = pass == 0;
                byte kind = heights ? (byte)4 : (byte)5;
                for (int idx = 0; idx < blockCount; idx++)
                {
                    var r = rects[idx];
                    int width = r.X1 - r.X0;
                    var hb = heightBefore[idx];
                    var rb = roadBefore[idx];
                    var ha = heightAfter[idx];
                    var ra = roadAfter[idx];
                    for (int z = r.Z0; z < r.Z1; z++)
                    {
                        int rowStart = (z - r.Z0) * width;
                        var hNow = ha.AsSpan(rowStart, width);
                        var rNow = heightsOnly ? Span<byte>.Empty : ra.AsSpan(rowStart, width);
                        var rbRow = heightsOnly ? Span<byte>.Empty : rb.AsSpan(rowStart, width);
                        bool roadSame = rNow.SequenceEqual(rbRow);
                        if (!heights)
                        {
                            if (roadSame) continue;
                            int x = 0;
                            while (x < width)
                            {
                                if (rNow[x] == rbRow[x]) { x++; continue; }
                                int x0 = x;
                                while (x < width && rNow[x] != rbRow[x]) x++;
                                WriteHeader(w, kind, z, r.X0 + x0, x - x0);
                                for (int i = x0; i < x; i++)
                                {
                                    w.Write(rbRow[i]);
                                    w.Write(rNow[i]);
                                }
                            }
                        }
                        else
                        {
                            var hbRow = hb.AsSpan(rowStart, width);
                            if (roadSame && hNow.SequenceEqual(hbRow)) continue;
                            int x = 0;
                            while (x < width)
                            {
                                if ((roadSame || rNow[x] == rbRow[x]) && hNow[x] == hbRow[x]) { x++; continue; }
                                int x0 = x;
                                while (x < width && (hNow[x] != hbRow[x] || !roadSame && rNow[x] != rbRow[x])) x++;
                                WriteHeader(w, kind, z, r.X0 + x0, x - x0);
                                for (int i = x0; i < x; i++)
                                {
                                    w.Write(hbRow[i]);
                                    w.Write(hNow[i]);
                                }
                            }
                        }
                    }
                }
            }
            foreach (var run in extra)
            {
                WriteHeader(w, run.Kind, run.Z, run.X0, run.Count);
                foreach (int value in run.Values) WriteValue(w, run.Kind, value);
            }
            w.Write((byte)0);
        }
        return ms.ToArray();
    }

    /// <summary>The road cells <see cref="Capture(World, IEnumerable{GridRect}, Action)"/> recorded, as runs: row <c>Z</c>, from <c>X0</c> for <c>Count</c> cells.</summary>
    internal static List<(int Z, int X0, int Count)> RoadRuns(byte[] ground)
    {
        var runs = new List<(int Z, int X0, int Count)>();
        if (ground.Length == 0) return runs;
        using var r = new BinaryReader(new BufferedStream(new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress)));
        while (ReadHeader(r) is { } header)
        {
            var (kind, z, x0, n) = header;
            if (IsRoad(kind)) runs.Add((z, x0, n));
            bool hasAfter = HasAfter(kind);
            for (int i = 0; i < n; i++)
            {
                ReadValue(r, kind);
                if (hasAfter) ReadValue(r, kind);
            }
        }
        return runs;
    }

    /// <summary>The cells whose height a record changed, with the height it left.</summary>
    internal static IEnumerable<(int X, int Z, int After)> ChangedHeights(byte[] ground)
    {
        foreach (var run in ReadRuns(ground))
            for (int i = 0; run.Kind == 4 && i < run.Count; i++)
                if (run.Values[2 * i] != run.Values[2 * i + 1]) yield return (run.X0 + i, run.Z, run.Values[2 * i + 1]);
    }

    /// <summary>The cells a record changed (height, road or water), as runs in one row.</summary>
    internal static IEnumerable<GridRect> ChangedCells(byte[] ground)
    {
        foreach (var run in ReadRuns(ground))
        {
            int start = -1;
            for (int i = 0; i <= run.Count; i++)
                if (i < run.Count && (HasAfter(run.Kind) ? run.Values[2 * i] != run.Values[2 * i + 1] : IsRoad(run.Kind) || run.Values[i] != 0)) start = start < 0 ? i : start;
                else if (start >= 0)
                {
                    yield return new(run.X0 + start, run.Z, run.X0 + i, run.Z + 1);
                    start = -1;
                }
        }
    }

    /// <summary>Whether a record has cells, and all of them are in <paramref name="region"/>.</summary>
    internal static bool LiesIn(byte[] ground, KeptRegion region) => ground.Length > 0 && region.Overlaps(BoundsOf(ground))
        && ReadRuns(ground).All(run => region.Runs(run.Z, run.X0, run.X0 + run.Count).All(r => r.Kept));

    /// <summary>Whether a record has a cell in <paramref name="region"/>.</summary>
    internal static bool ReachesInto(byte[] ground, KeptRegion region) => region.Overlaps(BoundsOf(ground))
        && ReadRuns(ground).Any(run => region.Overlaps(new(run.X0, run.Z, run.X0 + run.Count, run.Z + 1)));

    /// <summary>
    /// Cuts what a road or POI changed at the edge of <paramref name="region"/>: the part inside, the tail that is left outside, and
    /// the change that takes the rest off the ground (what each cell becomes, and what the record left there). The tail is the change
    /// of the cell, less and less of it up to <see cref="StandingGround.TailLength"/> metres from the region, and none of the paint.
    /// Without <paramref name="tails"/> all the ground outside comes back. <paramref name="tail"/> is what an earlier cut left.
    /// </summary>
    internal static (List<GroundRun> Inside, List<GroundRun> Tail, List<GroundRun> Change) Cut(World world, byte[] ground, byte[]? tail, KeptRegion? region, bool tails)
    {
        List<GroundRun> inside = [], outside = [], change = [];
        foreach (var run in ReadRuns(tail ?? []).Concat(ReadRuns(ground)))
        {
            int width = run.Values.Length / run.Count;
            foreach (var (x0, x1, kept) in region?.Runs(run.Z, run.X0, run.X0 + run.Count) ?? [(run.X0, run.X0 + run.Count, false)])
                (kept ? inside : outside).Add(run with { X0 = x0, Count = x1 - x0, Values = run.Values[((x0 - run.X0) * width)..((x1 - run.X0) * width)] });
        }

        // By cell: the ground without the road, what the road made of it, and the height of the tail.
        var cells = new Dictionary<int, (int Before, int After, int Tail)>();
        foreach (var run in outside)
        {
            if (run.Kind != 4)
            {
                change.Add(run);
                continue;
            }
            var values = new int[2 * run.Count];
            for (int i = 0; i < run.Count; i++)
            {
                int x = run.X0 + i, key = x + run.Z * world.Size;
                int before = run.Values[2 * i], after = run.Values[2 * i + 1];
                float share = !tails ? 0 : region!.ShareNear(x, run.Z, StandingGround.TailLength);
                if (share > 0)
                {
                    // The first of two entries for a cell is the newer one, so the second goes on from it.
                    bool first = !cells.TryGetValue(key, out var cell);
                    if (!first && cell.Before != after) (before, after) = (cell.Tail, cell.Tail);
                    else
                    {
                        int top = first ? after : cell.After, height = before + (int)MathF.Round((top - before) * share);
                        cells[key] = (before, top, height);
                        (before, after) = (height, first ? after : cell.Tail);
                    }
                }
                (values[2 * i], values[2 * i + 1]) = (before, after);
            }
            change.Add(new(4, run.Z, run.X0, run.Count, values));
        }
        var rest = cells.Where(c => c.Value.Before != c.Value.Tail)
            .Select(c => new GroundRun(4, c.Key / world.Size, c.Key % world.Size, 1, [c.Value.Before, c.Value.Tail])).ToList();
        return (inside, Joined(rest), change);
    }

    /// <summary>Whether a record is from before project format 7, with only the change of a height and the paint from before.</summary>
    internal static bool IsOld(byte[] ground) => ReadRuns(ground).Any(run => !HasAfter(run.Kind));

    /// <summary>
    /// What <see cref="IsOld"/> records hold is not enough once something under them or over them goes first (#1006). Gives
    /// <paramref name="records"/>, the newest first, with the before and after of each cell, from the ground as it is now.
    /// <paramref name="newer"/> has every record made after them. It is best the newest first, but their order isn't always known: at each cell, the
    /// one that left the height or paint there comes off next.
    /// </summary>
    internal static List<byte[]> WithBeforeAndAfter(World world, IEnumerable<byte[]> newer, List<byte[]> records)
    {
        Dictionary<int, int> heights = [], paint = [];
        foreach (var run in records.SelectMany(ReadRuns).Where(run => !HasAfter(run.Kind)))
            for (int x = run.X0; x < run.X0 + run.Count; x++)
                if (IsRoad(run.Kind)) paint[x + run.Z * world.Size] = world.Roads?[x, run.Z] ?? 0;
                else heights[x + run.Z * world.Size] = world.Height[x, run.Z];
        if (heights.Count + paint.Count == 0) return records;

        var all = newer.ToList();
        Dictionary<int, List<(int Before, int After)>> onHeights = [], onPaint = [];
        foreach (var run in all.Where(r => !IsOld(r)).SelectMany(ReadRuns).Where(run => run.Kind is 4 or 5))
        {
            var (now, on) = run.Kind == 4 ? (heights, onHeights) : (paint, onPaint);
            for (int i = 0; i < run.Count; i++)
            {
                int key = run.X0 + i + run.Z * world.Size, before = run.Values[2 * i], after = run.Values[2 * i + 1];
                if (before == after || !now.ContainsKey(key)) continue;
                if (!on.TryGetValue(key, out var changes)) on[key] = changes = [];
                changes.Add((before, after));
            }
        }
        foreach (var (now, on) in new[] { (heights, onHeights), (paint, onPaint) })
            foreach (var (key, changes) in on)
                while (changes.FindIndex(c => c.After == now[key]) is >= 0 and var top)
                {
                    now[key] = changes[top].Before;
                    changes.RemoveAt(top);
                }
        // A tool bridge can be as old as the roads.
        foreach (var record in all.Where(IsOld)) TakeOff(record);
        return [.. records.Select(TakeOff)];

        byte[] TakeOff(byte[] record)
        {
            bool old = false;
            var runs = new List<GroundRun>();
            foreach (var run in ReadRuns(record))
            {
                var now = IsHeight(run.Kind) ? heights : paint;
                var values = HasAfter(run.Kind) ? run.Values : new int[2 * run.Count];
                for (int i = 0; run.Kind != 6 && i < run.Count; i++)
                {
                    int key = run.X0 + i + run.Z * world.Size;
                    if (!now.TryGetValue(key, out int after)) continue;
                    if (!HasAfter(run.Kind))
                        (values[2 * i], values[2 * i + 1]) = (IsRoad(run.Kind) ? run.Values[i] : Math.Clamp(after + run.Values[i], 0, ushort.MaxValue), after);
                    if (values[2 * i + 1] == after) now[key] = values[2 * i];
                }
                old |= !HasAfter(run.Kind);
                runs.Add(HasAfter(run.Kind) ? run : run with { Kind = (byte)(IsRoad(run.Kind) ? 5 : 4), Values = values });
            }
            return old ? WriteRuns(runs) : record;
        }
    }

    /// <summary>Entries of one cell each as runs, in the order of the cells.</summary>
    internal static List<GroundRun> Joined(List<GroundRun> cells)
    {
        var runs = new List<GroundRun>();
        var sorted = cells.OrderBy(c => c.Z).ThenBy(c => c.X0).ToList();
        for (int i = 0; i < sorted.Count;)
        {
            int start = i++;
            while (i < sorted.Count && sorted[i].Kind == sorted[start].Kind && sorted[i].Z == sorted[start].Z && sorted[i].X0 == sorted[i - 1].X0 + 1) i++;
            runs.Add(sorted[start] with { Count = i - start, Values = [.. sorted[start..i].SelectMany(c => c.Values)] });
        }
        return runs;
    }

    /// <summary>What a record changed inside <paramref name="areas"/>: each cell's height (x + z * <paramref name="size"/>) before and after.</summary>
    internal static Dictionary<int, (int Before, int After)> HeightsIn(byte[] ground, IReadOnlyList<GridRect> areas, int size)
    {
        var heights = new Dictionary<int, (int Before, int After)>();
        foreach (var run in ReadRuns(ground).Where(run => run.Kind == 4))
            for (int i = 0; i < run.Count; i++)
            {
                int x = run.X0 + i;
                if (!areas.Any(a => a.Contains(x, run.Z))) continue;
                // The first of two entries for a cell is the newer one: it goes back first.
                int key = x + run.Z * size, after = heights.TryGetValue(key, out var newer) ? newer.After : run.Values[2 * i + 1];
                heights[key] = (run.Values[2 * i], after);
            }
        return heights;
    }

    /// <summary>
    /// Whether a record with these <paramref name="heights"/> was made on the ground that <paramref name="other"/> left: at more
    /// cells it found the other's height than the other way round.
    /// </summary>
    internal static bool IsBuiltOn(Dictionary<int, (int Before, int After)> heights, byte[] other, int size)
    {
        int newer = 0, older = 0;
        foreach (var run in ReadRuns(other).Where(run => run.Kind == 4))
            for (int i = 0; i < run.Count; i++)
            {
                if (!heights.TryGetValue(run.X0 + i + run.Z * size, out var cell)) continue;
                if (cell.Before == run.Values[2 * i + 1]) newer++;
                if (cell.After == run.Values[2 * i]) older++;
            }
        return newer > older;
    }

    /// <summary>The heights that <paramref name="records"/>, given in the order they were made, left in <paramref name="areas"/>, by x + z * the world's size.</summary>
    internal static Dictionary<int, int> HeightsOver(IEnumerable<byte[]> records, IReadOnlyList<GridRect> areas, int size)
    {
        var left = new Dictionary<int, int>();
        foreach (var record in records.Where(g => g.Length > 0))
            foreach (var (key, height) in HeightsIn(record, areas, size)) left[key] = height.After;
        return left;
    }

    /// <summary>The heights of <paramref name="cells"/> (x + z * the world's size) as <see cref="Restore"/> would leave them for these records, given newest first.</summary>
    internal static Dictionary<int, ushort> HeightsWithout(World world, IEnumerable<byte[]> records, IEnumerable<int> cells)
    {
        var heights = cells.ToDictionary(key => key, key => world.Height.Data[key]);
        foreach (var run in records.SelectMany(ReadRuns).Where(run => run.Kind == 4))
            for (int i = 0; i < run.Count; i++)
            {
                int key = run.X0 + i + run.Z * world.Size;
                if (heights.TryGetValue(key, out ushort now) && now == run.Values[2 * i + 1]) heights[key] = (ushort)run.Values[2 * i];
            }
        return heights;
    }

    /// <summary>
    /// Restores cells that still match the recorded values, except what <paramref name="keep"/> has,
    /// which a newer record has taken over (see <see cref="HandOn"/>). Legacy records restore without checking.
    /// Ground at the level of a street tile in <paramref name="tiles"/> stays: a cell can have the recorded height by chance
    /// after a town was built over it (#841). Its road paint still goes, as a road ends on the tile's street.
    /// <paramref name="kept"/> is told what goes back, to hold the ground of the prefabs that stay after the last record.
    /// In the cells (x + z * size) of <paramref name="heightStays"/>, the approaches of a tunnel that stays, only the paint goes.
    /// </summary>
    internal static void Restore(World world, byte[] ground, EditSession session, HandedOn? keep = null,
        Func<int, int, bool>? protectedCell = null, StreetTileLevels? tiles = null, KeptGround? kept = null, HashSet<int>? heightStays = null)
    {
        if (ground.Length == 0) return;
        if (protectedCell is null)
        {
            var sites = PlacedGroupSites.Read(world);
            if (!sites.IsEmpty) protectedCell = sites.Contains;
        }
        bool Keep(int x, int z) => protectedCell?.Invoke(x, z) == true || keep?.Cells.Contains(x + z * world.Size) == true;
        using var r = new BinaryReader(new BufferedStream(new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress)));
        HashSet<int>? changedHeights = null;
        while (ReadHeader(r) is { } header)
        {
            var (kind, z, x0, n) = header;
            var rect = new GridRect(x0, z, x0 + n, z + 1);
            if (IsHeight(kind))
            {
                session.Touch(world.Height, rect);
                var row = world.Height.Row(z);
                if (kind == 4)
                {
                    for (int x = x0; x < rect.X1; x++)
                    {
                        int before = ReadValue(r, kind), after = ReadValue(r, kind);
                        if (Keep(x, z))
                        {
                            kept?.Fix(x, z, row[x], stays: true);
                            continue;
                        }
                        if (keep?.Heights.TryGetValue(x + z * world.Size, out ushort bank) == true)
                        {
                            kept?.Fix(x, z, row[x], stays: false);
                            row[x] = bank;
                            continue;
                        }
                        if (heightStays?.Contains(x + z * world.Size) == true)
                        {
                            kept?.Fix(x, z, row[x], stays: true);
                            continue;
                        }
                        bool stays = row[x] != after || tiles?.Keeps(x, z, row[x]) == true;
                        if (row[x] != after) (changedHeights ??= []).Add(x + z * world.Size);
                        if (before == after) continue;
                        kept?.Add(x, z, row[x], before, after, stays);
                        if (!stays) row[x] = (ushort)before;
                    }
                }
                else
                {
                    for (int x = x0; x < rect.X1; x++)
                    {
                        int delta = ReadValue(r, kind);
                        if (Keep(x, z) || heightStays?.Contains(x + z * world.Size) == true)
                        {
                            kept?.Fix(x, z, row[x], stays: true);
                            continue;
                        }
                        bool stays = tiles?.Keeps(x, z, row[x]) == true;
                        if (delta != 0) kept?.Add(x, z, row[x], row[x] + delta, row[x], stays);
                        if (!stays) row[x] = (ushort)Math.Clamp(row[x] + delta, 0, ushort.MaxValue);
                    }
                }
            }
            else if (kind == 6)
            {
                var water = world.Water;
                if (water is not null) session.Touch(water, rect);
                for (int x = x0; x < rect.X1; x++)
                {
                    byte before = r.ReadByte(), after = r.ReadByte();
                    if (water is not null && water[x, z] == after && protectedCell?.Invoke(x, z) != true)
                    {
                        water[x, z] = before;
                        kept?.AddWater(x, z, after, before);
                    }
                }
            }
            else
            {
                var roads = world.Roads ??= new Grid<byte>(world.Size, world.Size);
                session.Touch(roads, rect);
                var row = roads.Row(z);
                if (kind == 5)
                {
                    for (int x = x0; x < rect.X1; x++)
                    {
                        int before = ReadValue(r, kind), after = ReadValue(r, kind);
                        int key = x + z * world.Size;
                        // A later road can regrade a cell while leaving the same paint on it.
                        if (row[x] == after && changedHeights?.Contains(key) != true && !Keep(x, z))
                        {
                            row[x] = (byte)before;
                            if (RoadPaint.IsRoad((byte)after) && !RoadPaint.IsRoad((byte)before)) kept?.RemoveRoad(x, z);
                        }
                    }
                }
                else
                {
                    for (int x = x0; x < rect.X1; x++)
                    {
                        byte before = (byte)ReadValue(r, kind);
                        if (Keep(x, z)) continue;
                        if (RoadPaint.IsRoad(row[x]) && !RoadPaint.IsRoad(before)) kept?.RemoveRoad(x, z);
                        row[x] = before;
                    }
                }
            }
        }
    }

    /// <summary>
    /// The cells (x + z * size) <see cref="HandOn"/> gave to newer records: whole ones, and ones beside a ramp, whose road paint
    /// goes and whose height becomes that of the ramp's bank on the older ground.
    /// </summary>
    internal sealed record HandedOn(HashSet<int> Cells, Dictionary<int, ushort> Heights);

    /// <summary>What <see cref="HandOn"/> found on a group's ground: cells handed to a newer record (by its place in the
    /// list), and cells a newer record changed after some other edit.</summary>
    internal sealed class NewerCells
    {
        internal Dictionary<int, int> HandedTo { get; } = [];
        internal HashSet<int> Covered { get; } = [];
        /// <summary>Cells <see cref="RestoreGroup"/> left standing, or eased towards standing ground.</summary>
        internal HashSet<int> Held { get; } = [];
    }

    /// <summary>
    /// A cell eased towards ground that stays, with the height it has without that ground. <paramref name="Street"/> is the height at which
    /// the record already has the cell without a change, for the paint of a street on it, or -1.
    /// </summary>
    internal readonly record struct EasedCell(int X, int Z, ushort Before, ushort After, int Street = -1);

    /// <summary>
    /// Puts back the ground under a placed group, in <paramref name="heights"/> (whose first cell is
    /// <paramref name="origin"/>). Later edits by hand move up or down with the ground below them, so they leave no step.
    /// Ground that has to stay (under a prefab, or handed on to a newer record) gets an eased edge over
    /// <paramref name="ease"/> metres. The easing beside handed-on ground is returned per layer, for that layer's record,
    /// so it goes when the layer does. <paramref name="sparedRoads"/> receives the road cells the group had left alone.
    /// </summary>
    internal static Dictionary<int, List<EasedCell>> RestoreGroup(int size, Grid<ushort> heights, GridRect origin, byte[] ground, int ease,
        Func<int, int, bool> keep, NewerCells newer, HashSet<int>? sparedRoads = null)
    {
        var moved = new List<GroundRun>();
        var bounds = GridRect.Empty;
        List<(int X, int Z)> standing = [], handed = [];
        foreach (var run in ReadRuns(ground))
        {
            if (run.Kind != 4) continue;
            bool changes = false;
            for (int i = 0; i < run.Count; i++)
            {
                int x = run.X0 + i, key = x + run.Z * size;
                if (run.Values[2 * i] == run.Values[2 * i + 1])
                {
                    sparedRoads?.Add(key);
                    continue;
                }
                bool isHanded = newer.HandedTo.ContainsKey(key);
                if (isHanded) handed.Add((x, run.Z));
                else if (newer.Covered.Contains(key) || keep(x, run.Z)) standing.Add((x, run.Z));
                else
                {
                    changes = true;
                    continue;
                }
                newer.Held.Add(key);
                run.Values[2 * i] = run.Values[2 * i + 1]; // Stays as it is.
            }
            if (!changes) continue;
            moved.Add(run);
            bounds = bounds.Union(new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1));
        }

        var eased = new Dictionary<int, List<EasedCell>>();
        if (moved.Count == 0) return eased;
        var area = new GridRect(bounds.X0 - ease, bounds.Z0 - ease, bounds.X1 + ease, bounds.Z1 + ease);
        var toStanding = NearestCells.Find(area, standing);
        var toHanded = NearestCells.Find(area, handed);
        foreach (var run in moved)
        {
            var row = heights.Row(run.Z - origin.Z0);
            for (int i = 0; i < run.Count; i++)
            {
                int delta = run.Values[2 * i] - run.Values[2 * i + 1];
                if (delta == 0) continue;
                int x = run.X0 + i, column = x - origin.X0;
                int now = row[column];
                float left = toStanding?.Fraction(x, run.Z, ease) ?? 1;
                ushort value = At(left);
                row[column] = value;
                if (left < 1) newer.Held.Add(x + run.Z * size);
                if (toHanded is null) continue;
                float beside = toHanded.Fraction(x, run.Z, ease);
                if (beside >= left) continue;
                ushort final = At(beside);
                if (final == value) continue;
                row[column] = final;
                var nearest = toHanded.At(x, run.Z);
                int layer = newer.HandedTo[nearest.X + nearest.Z * size];
                if (!eased.TryGetValue(layer, out var cells)) eased[layer] = cells = [];
                cells.Add(new(x, run.Z, value, final));
                newer.Held.Add(x + run.Z * size);
                newer.HandedTo.TryAdd(x + run.Z * size, layer);

                ushort At(float share) => (ushort)Math.Clamp(now + (int)MathF.Round(delta * share), 0, ushort.MaxValue);
            }
        }
        return eased;
    }

    /// <summary>
    /// Puts back the water a placed group cleared, where nothing has changed it since. Ground that stays above the water
    /// (<see cref="NewerCells.Held"/>) stays dry. Returns the dry cells per newer layer, for that layer's record, so the water
    /// comes back when the layer comes down.
    /// </summary>
    internal static Dictionary<int, List<GroundRun>> RestoreGroupWater(World world, byte[] ground, EditSession session,
        Func<int, int, bool> keep, NewerCells newer)
    {
        var dry = new Dictionary<int, List<GroundRun>>();
        if (world.Water is not { } water) return dry;
        foreach (var run in ReadRuns(ground))
        {
            if (run.Kind != 6) continue;
            session.Touch(water, new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1));
            for (int i = 0; i < run.Count; i++)
            {
                int x = run.X0 + i, key = x + run.Z * world.Size;
                int before = run.Values[2 * i], after = run.Values[2 * i + 1];
                if (water[x, run.Z] != after) continue;
                bool stays = keep(x, run.Z);
                if (!stays && !(newer.Held.Contains(key) && World.HeightToMetres(world.Height[x, run.Z]) - 0.5f > before))
                    water[x, run.Z] = (byte)before;
                else if (newer.HandedTo.TryGetValue(key, out int layer))
                {
                    if (!dry.TryGetValue(layer, out var runs)) dry[layer] = runs = [];
                    if (runs.Count > 0 && runs[^1] is var last && last.Z == run.Z && last.X0 + last.Count == x)
                        runs[^1] = last with { Count = last.Count + 1, Values = [.. last.Values, before, after] };
                    else runs.Add(new GroundRun(6, run.Z, x, 1, [before, after]));
                }
            }
        }
        return dry;
    }

    /// <summary>Adds water entries to a record.</summary>
    internal static byte[] AddWater(byte[] ground, IEnumerable<GroundRun> water) => WriteRuns([.. ReadRuns(ground), .. water]);

    /// <summary>
    /// Adds height entries to a record, given row by row. They come first, so a cell the record already has goes back in two steps.
    /// Under a street the entry that is there gets the heights instead: <see cref="Restore"/> leaves the paint where a height doesn't match.
    /// </summary>
    internal static byte[] AddHeights(byte[] ground, IReadOnlyList<EasedCell> cells)
    {
        var runs = ReadRuns(ground).ToList();
        var streets = cells.Where(c => c.Street >= 0).ToDictionary(c => (c.X, c.Z));
        if (streets.Count > 0)
        {
            foreach (var run in runs.Where(r => r.Kind == 4))
                for (int i = 0; i < run.Count; i++)
                    if (streets.TryGetValue((run.X0 + i, run.Z), out var cell) && run.Values[2 * i] == cell.Street && run.Values[2 * i + 1] == cell.Street)
                    {
                        (run.Values[2 * i], run.Values[2 * i + 1]) = (cell.Before, cell.After);
                        streets.Remove((cell.X, cell.Z));
                    }
            cells = [.. cells.Where(c => c.Street < 0 || (c.Before != c.After && streets.ContainsKey((c.X, c.Z))))];
        }
        var added = new List<GroundRun>();
        for (int i = 0; i < cells.Count;)
        {
            int start = i++;
            while (i < cells.Count && cells[i].Z == cells[start].Z && cells[i].X == cells[i - 1].X + 1) i++;
            var values = new int[2 * (i - start)];
            for (int k = start; k < i; k++) (values[2 * (k - start)], values[2 * (k - start) + 1]) = (cells[k].Before, cells[k].After);
            added.Add(new GroundRun(4, cells[start].Z, cells[start].X, i - start, values));
        }
        // Height runs stay ahead of road runs: Restore reads the heights first.
        return WriteRuns([.. added, .. runs]);
    }

    /// <summary>
    /// Hands the cells <paramref name="older"/> changed on to a newer set of records built on top of them, before the older
    /// records are restored (#317). Where a set in <paramref name="newer"/> (oldest first) found a cell's height or road as
    /// <paramref name="older"/> left it, the first such set takes over the cell: its "before" becomes the older one's, so it
    /// puts back the ground from before both when it comes down. A layer that set has no entry for at the cell is added to
    /// its record (a height only if the cell still holds the older value). Rewritten records are new arrays in the lists, so
    /// copies of the lists (for undo) keep the old records. <paramref name="ramps"/> has the bridge ramp each set (of one record)
    /// belongs to, if any: the record has no entry where the ramp looked the same as the road under it, so those cells are found
    /// from the ramp itself. Its road stays as built, and its banks are laid again on the ground from before the older records (#905).
    /// With <paramref name="paintOnly"/> the older records hand on road paint alone, for ground a heightmap import replaced.
    /// Returns the cells the older records must leave as they are.
    /// </summary>
    internal static HandedOn HandOn(World world, IReadOnlyList<byte[]> older, IReadOnlyList<List<byte[]>> newer,
        IReadOnlyList<IReadOnlyList<GridRect>>? footprints = null, Func<int, int, ushort>? heightNow = null, NewerCells? found = null,
        IReadOnlyList<RampCover?>? ramps = null, bool paintOnly = false)
    {
        int size = world.Size;
        heightNow ??= (x, z) => world.Height[x, z];
        // A long road has far more cells than the bridge on it: read only what a newer set can take over.
        GridRect[] reach = [.. newer.SelectMany(grounds => grounds).Select(BoundsOf), .. footprints?.SelectMany(rects => rects) ?? [],
            .. ramps?.OfType<RampCover>().Select(ramp => ramp.Area) ?? []];
        // Per cell, what the older records changed: the value before the first entry and after the last.
        var heights = new Dictionary<int, (int Before, int After)>();
        var roads = new Dictionary<int, (int Before, int After)>();
        foreach (var ground in older)
            foreach (var run in ReadRuns(ground))
            {
                if (run.Kind is not (4 or 5) || paintOnly && run.Kind == 4) continue;
                var row = new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1);
                if (!reach.Any(area => GroupGroundEdit.Overlaps(row, area))) continue;
                var cells = run.Kind == 4 ? heights : roads;
                for (int i = 0; i < run.Count; i++)
                {
                    int key = run.X0 + i + run.Z * size;
                    int before = cells.TryGetValue(key, out var had) ? had.Before : run.Values[2 * i];
                    cells[key] = (before, run.Values[2 * i + 1]);
                }
            }

        var keep = new HandedOn([], []);
        var open = new HashSet<int>(heights.Keys);
        open.UnionWith(roads.Keys);
        if (open.Count == 0) return keep;
        var regraded = new HashSet<int>();
        var layers = newer.Select(grounds => new NewerSet(grounds, size)).ToArray();
        for (int layerIndex = 0; layerIndex < newer.Count && open.Count > 0; layerIndex++)
        {
            var layer = layers[layerIndex];
            var standing = footprints?[layerIndex];
            var ramp = ramps?[layerIndex];
            var (firstHeight, firstRoad) = (layer.FirstHeight, layer.FirstRoad);
            if (layer.IsEmpty || firstHeight.Count == 0 && firstRoad.Count == 0 && standing is not { Count: > 0 } && ramp is null) continue;

            foreach (int key in open.ToList())
            {
                bool hasHeight = heights.TryGetValue(key, out var height), hasRoad = roads.TryGetValue(key, out var road);
                bool heightFound = firstHeight.TryGetValue(key, out var heightEntry), roadFound = firstRoad.TryGetValue(key, out var roadEntry);
                bool onHeight = hasHeight && heightFound && heightEntry.Run.Values[2 * heightEntry.I] == height.After;
                bool onRoad = hasRoad && roadFound && roadEntry.Run.Values[2 * roadEntry.I] == road.After;
                int x = key % size, z = key / size;
                // A deck or POI may stand on part of the older ground without having changed it.
                bool unchangedUnderPrefab = hasHeight && !heightFound && standing is { Count: > 0 }
                    && heightNow(x, z) == height.After && standing.Any(rect => rect.Contains(x, z));
                bool rampRoad = false;
                if (ramp?.PartAt(x, z) is { } part and not RampPart.None)
                {
                    int paint = PaintAfter(layerIndex, key), level = HeightAfter(layerIndex, key);
                    bool olderPaint = hasRoad && paint == road.After;
                    // A cell without an entry looked right to the ramp, unless something else changed it since.
                    if (part == RampPart.Road)
                        rampRoad = (roadFound || RoadPaint.IsRoad((byte)paint) && (olderPaint || !hasRoad))
                            // Records from v2.4.0 have no height entry where only the paint changed.
                            && (heightFound || !hasHeight || level == height.After);
                    // A bank leaves a road that stays alone.
                    else if (hasHeight && !RoadPaint.IsRoad((byte)(olderPaint ? road.Before : paint))
                        && (heightFound ? onHeight && level == heightEntry.Run.Values[2 * heightEntry.I + 1] : level == height.After))
                    {
                        ushort bank = ramp.BankOn(x, z, (ushort)height.Before, (cx, cz) => HeightAfter(layerIndex, cx + cz * size));
                        if (!heightFound && bank == height.Before) continue;
                        if (heightFound)
                        {
                            (heightEntry.Run.Values[2 * heightEntry.I], heightEntry.Run.Values[2 * heightEntry.I + 1]) = (height.Before, bank);
                            layer.Rewritten.Add(heightEntry.Record);
                        }
                        else layer.Add(0, 4, x, z, (height.Before, bank));
                        // The next set stands on this bank instead of the ground as it is now.
                        heights[key] = (bank, level);
                        regraded.Add(key);
                        continue;
                    }
                }
                if (!onHeight && !onRoad && !unchangedUnderPrefab && !rampRoad)
                {
                    if (heightFound) found?.Covered.Add(key);
                    continue;
                }

                int target = onHeight && onRoad ? Math.Min(heightEntry.Record, roadEntry.Record) : onHeight ? heightEntry.Record : roadEntry.Record;
                if (hasHeight) HandCell(4, heightFound, heightEntry, height);
                // Paint handed on after heightmap import still needs to recognise a future regrade.
                if (paintOnly && !heightFound)
                {
                    int level = heightNow(x, z);
                    layer.Add(target, 4, x, z, (level, level));
                }
                if (hasRoad) HandCell(5, roadFound, roadEntry, road);
                keep.Cells.Add(key);
                found?.HandedTo.TryAdd(key, layerIndex);
                open.Remove(key);

                void HandCell(byte kind, bool found, (int Record, GroundRun Run, int I) entry, (int Before, int After) cell)
                {
                    if (found)
                    {
                        // Built on a value someone else left after the older records: theirs to keep, not the newer set's.
                        if (entry.Run.Values[2 * entry.I] != cell.After) return;
                        entry.Run.Values[2 * entry.I] = cell.Before;
                        layer.Rewritten.Add(entry.Record);
                    }
                    // Paint counts even if a newer set painted over it: that set puts it back first.
                    else if (kind == 5 || rampRoad || heightNow(x, z) == cell.After)
                        layer.Add(target, kind, x, z, cell);
                }
            }
        }

        foreach (int key in regraded)
            if (open.Contains(key)) keep.Heights[key] = (ushort)heights[key].Before;
        foreach (var layer in layers) layer.Write();
        return keep;

        // What the sets after this one were built on at a cell, or what it has now if none changed it.
        int HeightAfter(int layerIndex, int key)
        {
            for (int i = layerIndex + 1; i < layers.Length; i++)
                if (layers[i].FirstHeight.TryGetValue(key, out var entry)) return entry.Run.Values[2 * entry.I];
            return heightNow(key % size, key / size);
        }

        int PaintAfter(int layerIndex, int key)
        {
            for (int i = layerIndex + 1; i < layers.Length; i++)
                if (layers[i].FirstRoad.TryGetValue(key, out var entry)) return entry.Run.Values[2 * entry.I];
            return world.Roads?[key % size, key / size] ?? 0;
        }
    }

    /// <summary>A newer set of records while <see cref="HandOn"/> works on it.</summary>
    private sealed class NewerSet
    {
        private readonly List<byte[]> _grounds;
        private readonly List<List<GroundRun>> _records;
        private readonly List<(int Record, GroundRun Run)> _added = [];

        // Each cell's first entry in this set, per layer: later entries in the set start from the set's own values.
        internal Dictionary<int, (int Record, GroundRun Run, int I)> FirstHeight { get; } = [];
        internal Dictionary<int, (int Record, GroundRun Run, int I)> FirstRoad { get; } = [];
        internal HashSet<int> Rewritten { get; } = [];
        internal bool IsEmpty => _records.Count == 0;

        internal NewerSet(List<byte[]> grounds, int size)
        {
            _grounds = grounds;
            _records = [.. grounds.Select(ground => ReadRuns(ground).ToList())];
            for (int k = 0; k < _records.Count; k++)
                foreach (var run in _records[k])
                    if (run.Kind is 4 or 5)
                        for (int i = 0; i < run.Count; i++)
                            (run.Kind == 4 ? FirstHeight : FirstRoad).TryAdd(run.X0 + i + run.Z * size, (k, run, i));
        }

        internal void Add(int record, byte kind, int x, int z, (int Before, int After) cell)
        {
            _added.Add((record, new GroundRun(kind, z, x, 1, [cell.Before, cell.After])));
            Rewritten.Add(record);
        }

        /// <summary>Puts the changed records in the list, as new arrays.</summary>
        internal void Write()
        {
            foreach (int k in Rewritten)
            {
                var runs = _records[k];
                // Height runs stay ahead of road runs: Restore reads the heights first.
                int roadsFrom = runs.FindIndex(r => IsRoad(r.Kind));
                if (roadsFrom < 0) roadsFrom = runs.Count;
                _grounds[k] = WriteRuns([
                    .. runs.Take(roadsFrom),
                    .. _added.Where(a => a.Record == k && a.Run.Kind == 4).Select(a => a.Run),
                    .. runs.Skip(roadsFrom),
                    .. _added.Where(a => a.Record == k && a.Run.Kind == 5).Select(a => a.Run),
                ]);
            }
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], RecordArea> Areas = new();
    private sealed record RecordArea(GridRect Bounds);

    internal static GridRect BoundsOf(byte[] record) => Areas.GetValue(record, static bytes =>
    {
        var bounds = GridRect.Empty;
        foreach (var run in ReadRuns(bytes))
            bounds = bounds.Union(new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1));
        return new RecordArea(bounds);
    }).Bounds;

    /// <summary>Whether a ground record has cells in <paramref name="area"/>.</summary>
    internal static bool Touches(byte[] record, GridRect area) =>
        GroupGroundEdit.Overlaps(BoundsOf(record), area) && ReadRuns(record).Any(run =>
            GroupGroundEdit.Overlaps(new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1), area));

    internal static bool Touches(byte[] record, PlacedGroupSites.Site site, int blend) =>
        site.BandOverlaps(BoundsOf(record), blend) && ReadRuns(record).Any(run =>
            site.BandOverlaps(new GridRect(run.X0, run.Z, run.X0 + run.Count, run.Z + 1), blend));

    /// <summary>One run of a ground record, read whole: kinds 4 and 5 hold each cell's before and after in turn, the legacy kinds one value.</summary>
    internal sealed record GroundRun(byte Kind, int Z, int X0, int Count, int[] Values);

    internal static IEnumerable<GroundRun> ReadRuns(byte[] ground)
    {
        if (ground.Length == 0) yield break;
        using var r = new BinaryReader(new BufferedStream(new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress)));
        while (ReadHeader(r) is { } header)
        {
            var (kind, z, x0, n) = header;
            var values = new int[HasAfter(kind) ? 2 * n : n];
            for (int i = 0; i < values.Length; i++)
                values[i] = ReadValue(r, kind);
            yield return new GroundRun(kind, z, x0, n, values);
        }
    }

    internal static byte[] WriteRuns(IEnumerable<GroundRun> runs)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true)))
        {
            foreach (var run in runs)
            {
                WriteHeader(w, run.Kind, run.Z, run.X0, run.Count);
                foreach (int value in run.Values) WriteValue(w, run.Kind, value);
            }
            w.Write((byte)0);
        }
        return ms.ToArray();
    }

    private static (byte Kind, int Z, int X0, int Count)? ReadHeader(BinaryReader reader)
    {
        byte kind = reader.ReadByte();
        return kind == 0 ? null : (kind, reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32());
    }

    private static void WriteHeader(BinaryWriter writer, byte kind, int z, int x0, int count)
    {
        writer.Write(kind);
        writer.Write(z);
        writer.Write(x0);
        writer.Write(count);
    }

    /// <summary>Height runs: kinds 1 and 3 hold a legacy change, kind 4 each cell's before and after.</summary>
    internal static bool IsHeight(byte kind) => kind is 1 or 3 or 4;

    /// <summary>Road runs: kind 2 holds the legacy value, kind 5 each cell's before and after.</summary>
    private static bool IsRoad(byte kind) => kind is 2 or 5;

    private static bool HasAfter(byte kind) => kind is 4 or 5 or 6;

    private static int ReadValue(BinaryReader reader, byte kind) => kind switch
    {
        1 => reader.ReadInt16(),
        3 => reader.ReadInt32(),
        4 => reader.ReadUInt16(),
        _ => reader.ReadByte(),
    };

    private static void WriteValue(BinaryWriter writer, byte kind, int value)
    {
        switch (kind)
        {
            case 1: writer.Write((short)value); break;
            case 3: writer.Write(value); break;
            case 4: writer.Write((ushort)value); break;
            default: writer.Write((byte)value); break;
        }
    }
}
