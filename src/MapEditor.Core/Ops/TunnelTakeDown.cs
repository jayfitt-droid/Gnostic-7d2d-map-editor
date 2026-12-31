using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>
/// Takes tunnels out of the world: their prefabs, their records and the ground they changed. Every way a tunnel goes ends here:
/// the Delete key, the Generate stages and a heightmap import. Every change is made in the caller's <see cref="EditSession"/>.
/// </summary>
public static class TunnelTakeDown
{
    /// <summary>Road paint goes where the ground rises more than this over the road: the road ends at the mountain, in metres.</summary>
    private const float RisenOver = 0.5f;

    /// <summary>The part of a tunnel's middle that a road must have painted to be the road through it.</summary>
    private const double RoadShare = 0.9;

    /// <summary>How far from a tunnel's records the foot of its approaches is looked for, in metres.</summary>
    private const int FootReach = 16;

    /// <summary>
    /// A mountain raises the foot of an approach by less than this, in metres. Where the ground lies higher over the road, someone had raised
    /// it before the tunnel was built.
    /// </summary>
    private const double FootRise = 0.1;

    // ---- solid ground ----

    /// <summary>
    /// Deletes a tunnel and puts the mountain back: the ground of its approaches too, and the road ends there. The paint between
    /// the openings stays away. What was built on the approaches later keeps its ground until it goes.
    /// </summary>
    /// <param name="generator">The generated roads, POIs and towns, which may stand on this ground.</param>
    public static void RemoveToSolidGround(World world, PrefabLibrary library, List<PlacedTunnel> tunnels, PlacedTunnel tunnel, EditSession session,
        List<PlacedBridge>? bridges = null, GeneratorSettings? generator = null)
    {
        if (!tunnels.Contains(tunnel)) throw new ArgumentException("The tunnel isn't in the list.", nameof(tunnel));
        var leaving = PlacedPrefab.FindMatches(world.Prefabs, tunnel.Prefabs).Select(p => p.Prefab).ToHashSet();
        var groups = GroupGroundEdit.Find(world, library, leaving: leaving, records: tunnel.Grounds);
        groups.Lift(session, GroupGroundEdit.AllLayers(world, library, generator, bridges).Concat(GroupGroundEdit.TunnelLayers(tunnels)));
        TakeDown(world, library, tunnels, [tunnel], [], session, groups.StandingSites, bridges, generator);
        groups.LevelAgain(session);
    }

    /// <summary>
    /// Takes tunnels down to solid ground, the newest first, with their prefabs and records. The placed groups near them are
    /// lifted already.
    /// </summary>
    /// <param name="withRoad">Those of <paramref name="which"/> whose road goes right after this. They get its paint back, so that the road's own
    /// record can take it away, except where newer ground buried it.</param>
    /// <param name="standing">The tool bridges, if they are not down for a stage.</param>
    internal static void TakeDown(World world, PrefabLibrary library, List<PlacedTunnel> tunnels, IReadOnlyCollection<PlacedTunnel> which,
        IReadOnlyCollection<PlacedTunnel> withRoad, EditSession session, PlacedGroupSites sites, List<PlacedBridge>? standing, GeneratorSettings? generator,
        KeptRegion? region = null)
    {
        if (which.Count == 0) return;
        TakePieces(world, tunnels, which, session);
        // Prefabs beside an approach don't keep their level ground, unlike those beside a ramp.
        var ground = new GroundTakeDown(world, library, session, sites, standing, kept: null, region: region);
        foreach (var tunnel in Enumerable.Reverse(tunnels).Where(which.Contains).ToList())
        {
            var change = new List<GroundRecord.GroundRun>();
            foreach (var cell in CellsOf(world, tunnels, tunnel))
                if (cell.Without != cell.Left) change.Add(new(4, cell.Z, cell.X, 1, [cell.Without, cell.Left]));
            tunnels.Remove(tunnel);
            var handed = HandOnToStages(world, generator, change, session);
            change.RemoveAll(c => handed.Contains(c.X0 + c.Z * world.Size));
            // A placed group that went can have left dry cells beside the approaches.
            var water = tunnel.Grounds.SelectMany(GroundRecord.ReadRuns).Where(r => r.Kind == 6);
            var record = GroundRecord.WriteRuns([.. GroundRecord.Joined(change), .. water]);
            bool goes = withRoad.Contains(tunnel);
            // The approaches never cut other roads, so the paint on them is that of the tunnel's own.
            var road = goes || world.Roads is not { } roads ? [] : change.Where(c => RoadPaint.IsRoad(roads[c.X0, c.Z]))
                .Select(c => (X: c.X0, c.Z, Was: world.Height[c.X0, c.Z])).ToList();
            if (goes && tunnel.Grounds.Count > 2)
            {
                ground.Restore(record, tunnel.Grounds[2]);
                RemovePaint(world, UnderNewerGround(world, generator, tunnels, tunnel, [record, tunnel.Grounds[2]], region), session);
            }
            else ground.Restore(record);
            var buried = road.Where(c => World.HeightToMetres(world.Height[c.X, c.Z]) - World.HeightToMetres(c.Was) > RisenOver)
                .Select(c => (c.X, c.Z)).ToList();
            RemovePaint(world, buried, session);
            // A generated road couldn't take its paint away later where the ground is higher than it left it, even by a little.
            if (!goes) RemovePaint(world, UnderNewerGround(world, generator, tunnels, tunnel, [record], region), session);
        }
        ground.Level();
    }

    /// <summary>Takes every tunnel out before a heightmap import, which replaces the ground: only the prefabs and the records go. Returns how many.</summary>
    internal static int RemoveAll(World world, List<PlacedTunnel>? tunnels, EditSession session)
    {
        if (tunnels is not { Count: > 0 }) return 0;
        int count = tunnels.Count;
        TakePieces(world, tunnels, tunnels, session);
        tunnels.Clear();
        return count;
    }

    private static void TakePieces(World world, List<PlacedTunnel> tunnels, IEnumerable<PlacedTunnel> which, EditSession session)
    {
        session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
        List<PlacedPrefab> pieces = [.. which.SelectMany(t => t.Prefabs)];
        if (pieces.Count == 0) return;
        var bounds = which.Aggregate(GridRect.Empty, (all, t) => all.Union(TunnelTool.BoundsOf(new(t))));
        session.TouchList(world.Prefabs, p => p.Clone(), bounds.Clamp(world.Size, world.Size));
        PlacedPrefab.RemoveMatches(world.Prefabs, pieces);
    }

    private static void RemovePaint(World world, List<(int X, int Z)> cells, EditSession session)
    {
        if (cells.Count == 0 || world.Roads is not { } roads) return;
        foreach (var area in TunnelTool.Blocks(cells)) session.Touch(roads, area);
        foreach (var (x, z) in cells) roads[x, z] = (byte)RoadType.None;
    }

    /// <summary>
    /// The painted cells of <paramref name="records"/> where a mountain was raised over the generated road later. The road's own record
    /// leaves ground alone that has changed since, with its paint, so the paint would stay on the mountain, even at its foot
    /// (<see cref="FootOf"/>).
    /// </summary>
    /// <param name="others">The tunnels that still stand.</param>
    private static List<(int X, int Z)> UnderNewerGround(World world, GeneratorSettings? generator, IReadOnlyList<PlacedTunnel> others, PlacedTunnel tunnel,
        IReadOnlyList<byte[]> records, KeptRegion? region)
    {
        if (generator is null || world.Roads is not { } roads) return [];
        var bounds = TunnelBuffer.Expand(records.Aggregate(GridRect.Empty, (all, g) => all.Union(GroundRecord.BoundsOf(g))), FootReach);
        var levels = new Dictionary<int, int>();
        foreach (var road in GeneratorStages.RoadsOf(generator, highways: true))
            if (road.Ground.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(road.Ground), bounds))
                foreach (var (key, height) in GroundRecord.HeightsIn(road.Ground, [bounds], world.Size))
                    levels[key] = Math.Max(height.After, levels.GetValueOrDefault(key));
        var cells = records.SelectMany(GroundRecord.ReadRuns).SelectMany(run => Enumerable.Range(run.X0, run.Count).Select(x => (X: x, run.Z))).ToHashSet();
        var foot = FootOf(world, new(tunnel), cells.Select(c => c.X + c.Z * world.Size), levels, others).Select(key => (X: key % world.Size, Z: key / world.Size))
            .Where(c => region?.Contains(c.X, c.Z) != true);
        return [.. cells.Where(c => RoadPaint.IsRoad(roads[c.X, c.Z]) && levels.TryGetValue(c.X + c.Z * world.Size, out int level)
            && world.Height[c.X, c.Z] > level), .. foot];
    }

    /// <summary>
    /// The painted cells (x + z * the world's size) at the foot of a tunnel's approaches that a mountain raised a little, but not above the
    /// tunnel's line. There was nothing to cut, so no record of the tunnel has them. They hang together with its <paramref name="approaches"/>.
    /// </summary>
    /// <param name="levels">The heights that the generated roads left.</param>
    /// <param name="others">The other tunnels, whose approaches don't count.</param>
    internal static List<int> FootOf(World world, TunnelLayout layout, IEnumerable<int> approaches, IReadOnlyDictionary<int, int> levels,
        IReadOnlyList<PlacedTunnel> others)
    {
        var foot = new List<int>();
        if (world.Roads is not { } roads) return foot;
        var ground = TunnelBuffer.GroundOf(others);
        var seen = approaches.ToHashSet();
        var queue = new Queue<int>(seen);
        while (queue.TryDequeue(out int from))
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = from % world.Size + dx, z = from / world.Size + dz, key = x + z * world.Size;
                    if (!roads.Contains(x, z) || !seen.Add(key) || !IsFoot(x, z, key)) continue;
                    foot.Add(key);
                    queue.Enqueue(key);
                }
        return foot;

        bool IsFoot(int x, int z, int key) => RoadPaint.IsRoad(roads[x, z]) && levels.TryGetValue(key, out int level)
            && world.Height[x, z] > level && world.Height[x, z] - level < FootRise * 257
            && layout.Field.TryGet(x, z, out var cell) && cell.Offset <= layout.Half + TunnelCutting.Verge && cell.Beyond <= 0
            && world.Height[x, z] <= TerrainBrush.ToRaw((float)cell.Floor) && !TunnelBuffer.Contains(ground, x, z);
    }

    /// <summary>
    /// The generated roads, POIs and towns that were built on what a tunnel left take over the ground from before it, as a newer bridge
    /// does. Returns the cells (x + z * the world's size) that they keep.
    /// </summary>
    private static HashSet<int> HandOnToStages(World world, GeneratorSettings? generator, List<GroundRecord.GroundRun> change, EditSession session)
    {
        if (generator is null || change.Count == 0) return [];
        var bounds = change.Aggregate(GridRect.Empty, (all, c) => all.Union(new(c.X0, c.Z, c.X0 + c.Count, c.Z + 1)));
        var newer = StandingGround.NewestFirst(generator).Reverse()
            .Where(i => new[] { i.Ground, i.Tail ?? [] }.Any(g => g.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(g), bounds))
                && IsBuiltOnApproach(world, i, change, bounds)).ToList();
        if (newer.Count == 0) return [];
        var record = GroundRecord.WriteRuns(GroundRecord.Joined(change));
        List<List<byte[]>> grounds = [.. newer.Select(i => i.Tail is { } tail ? new List<byte[]> { i.Ground, tail } : [i.Ground])];
        var kept = GroundRecord.HandOn(world, [record], grounds);
        if (kept.Cells.Count == 0) return [];
        StandingGround.Touch(generator, session);
        foreach (var (item, ground) in newer.Zip(grounds))
        {
            item.Ground = ground[0];
            if (ground.Count > 1) item.Tail = ground[1];
        }
        return kept.Cells;
    }

    /// <summary>
    /// Whether <paramref name="built"/> was built on top of the tunnel's approach <paramref name="change"/>. One that was cut at a Keep
    /// area can lie there with only its tail. An older road painted on
    /// flat land before the mountain was raised can have before == after == the tunnel's after height by chance, so unchanged cells never
    /// count as proof of being newer, and a cell whose height now is still the tunnel's after height counts against it.
    /// </summary>
    private static bool IsBuiltOnApproach(World world, IOrderedGround built, List<GroundRecord.GroundRun> change, GridRect bounds)
    {
        var heights = GroundRecord.HeightsIn(built.Ground, [bounds], world.Size);
        // The tail is on top.
        foreach (var (key, tail) in GroundRecord.HeightsIn(built.Tail ?? [], [bounds], world.Size))
            heights[key] = heights.TryGetValue(key, out var own) ? (own.Before, tail.After) : tail;
        if (heights.Count == 0) return false;
        int newer = 0, older = 0;
        foreach (var cell in change)
        {
            int x = cell.X0, z = cell.Z;
            if (!heights.TryGetValue(x + z * world.Size, out var item)) continue;
            int tBefore = cell.Values[0], tAfter = cell.Values[1];
            ushort now = world.Height[x, z];
            if (item.After == tBefore) older++;
            else if (item.Before != item.After)
            {
                if (item.Before == tAfter && now != tAfter) newer++;
                else if (now == tAfter && item.After != tAfter) older++;
            }
            else if (item.Before != tAfter && now == tAfter) older++;
        }
        return newer > older;
    }

    // ---- open cutting ----

    /// <summary>
    /// Why <paramref name="tunnel"/> can't become an open cutting, or null if it can: something stands on the ground that would get lower.
    /// </summary>
    /// <param name="generator">The generated roads, POIs and towns.</param>
    /// <param name="storedPrefabs">The facts saved with the project, for the size of prefabs that the library doesn't have.</param>
    public static TunnelOpenProblem? WhyNotOpen(World world, PrefabLibrary library, IReadOnlyList<PlacedTunnel> tunnels, PlacedTunnel tunnel,
        IReadOnlyList<PlacedBridge>? bridges = null, GeneratorSettings? generator = null, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null) =>
        PlanOpen(world, library, tunnels, tunnel, bridges, generator, storedPrefabs).Problem;

    private static (OpenCutting Cutting, TunnelOpenProblem? Problem) PlanOpen(World world, PrefabLibrary library, IReadOnlyList<PlacedTunnel> tunnels,
        PlacedTunnel tunnel, IReadOnlyList<PlacedBridge>? bridges, GeneratorSettings? generator, IReadOnlyList<StoredPrefabInfo>? storedPrefabs)
    {
        // The check runs before a question box opens. In a large project just loaded, reading where the records lie one by one takes most of a second.
        Parallel.ForEach(GroupGroundEdit.AllRecords(generator, bridges as List<PlacedBridge>), record => GroundRecord.BoundsOf(record));
        PlacedTunnel[] others = [.. tunnels.Where(t => t != tunnel)];
        var roads = generator is null ? [] : StandingGround.NewestFirst(generator).OfType<HighwayRoad>();
        var cutting = new OpenCutting(world, new TunnelLayout(tunnel), others, roads);
        return (cutting, cutting.Problem(library, others, bridges, generator, storedPrefabs));
    }

    /// <summary>
    /// Deletes a tunnel and leaves its whole road in a valley: the rock over it goes, and the road's paint comes back. The approaches get the
    /// height of the generated road again, which the tunnel had moved by some centimetres. No record gets the cut, so from then on the valley
    /// is ground like any other. Throws and changes nothing when something is in the way (<see cref="WhyNotOpen"/>).
    /// </summary>
    public static void RemoveToOpenCutting(World world, PrefabLibrary library, List<PlacedTunnel> tunnels, PlacedTunnel tunnel, EditSession session,
        IReadOnlyList<PlacedBridge>? bridges = null, GeneratorSettings? generator = null, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null)
    {
        if (!tunnels.Contains(tunnel)) throw new ArgumentException("The tunnel isn't in the list.", nameof(tunnel));
        var (cutting, problem) = PlanOpen(world, library, tunnels, tunnel, bridges, generator, storedPrefabs);
        if (problem is not null) throw new EditRefusedException(TunnelText.Blocked(problem));
        TakePieces(world, tunnels, [tunnel], session);
        tunnels.Remove(tunnel);
        var heights = cutting.RoadHeights(tunnels).Concat(cutting.Heights).ToList();
        foreach (var area in TunnelTool.Blocks(heights.Select(h => (h.Key % world.Size, h.Key / world.Size)))) session.Touch(world.Height, area);
        foreach (var (key, height) in heights) world.Height[key % world.Size, key / world.Size] = height;
        PutPaintBack(world, tunnel, session);
    }

    private static void PutPaintBack(World world, PlacedTunnel tunnel, EditSession session)
    {
        if (tunnel.Grounds.Count <= 2 || world.Roads is not { } roads) return;
        var paint = new List<(int X, int Z, byte Was)>();
        foreach (var run in GroundRecord.ReadRuns(tunnel.Grounds[2]).Where(r => r.Kind == 5))
            for (int i = 0; i < run.Count; i++)
                if (RoadPaint.IsRoad((byte)run.Values[2 * i]) && !RoadPaint.IsRoad(roads[run.X0 + i, run.Z])) paint.Add((run.X0 + i, run.Z, (byte)run.Values[2 * i]));
        foreach (var area in TunnelTool.Blocks(paint.Select(c => (c.X, c.Z)))) session.Touch(roads, area);
        foreach (var (x, z, was) in paint) roads[x, z] = was;
    }

    // ---- the cells of several tunnels ----

    private readonly record struct SharedCell(int X, int Z, ushort Left, ushort Without);

    // Replay the surviving tunnels' wanted heights, and update their records for a later take-down.
    private static List<SharedCell> CellsOf(World world, IReadOnlyList<PlacedTunnel> tunnels, PlacedTunnel gone)
    {
        int size = world.Size;
        var entries = new Dictionary<int, List<Entry>>();
        foreach (var (_, _, run, _) in Runs(gone))
            for (int i = 0; i < run.Count; i++) entries.TryAdd(run.X0 + i + run.Z * size, []);
        var bounds = entries.Keys.Aggregate(GridRect.Empty, (all, key) => all.Union(new(key % size, key / size, key % size + 1, key / size + 1)));
        var records = new List<Record>();
        foreach (var tunnel in tunnels)
        {
            if (!tunnel.Grounds.Any(g => GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(g), bounds))) continue;
            foreach (var (index, runs, run, isPaint) in Runs(tunnel))
            {
                if (records.Count == 0 || records[^1].Runs != runs) records.Add(new(tunnel, index, runs));
                for (int i = 0; i < run.Count; i++)
                    // The paint's record has the ground's height beside it, which the tunnel doesn't want there.
                    if (entries.TryGetValue(run.X0 + i + run.Z * size, out var list) && !(isPaint && run.Values[2 * i] == run.Values[2 * i + 1]))
                        list.Add(new(records[^1], run.Values, 2 * i));
            }
        }

        var cells = new List<SharedCell>();
        foreach (var (key, list) in entries)
        {
            ushort now = world.Height.Data[key];
            int left = list.Find(e => e.Changes) is { Record: not null } first ? first.Before : now;
            int without = left;
            bool broken = false;
            var values = new List<(Entry Entry, int Before, int After)>();
            foreach (var entry in list)
            {
                if (entry.Changes && entry.Before != left)
                {
                    broken = true;
                    break;
                }
                bool raises = entry.After > entry.Before;
                if (entry.Changes) left = entry.After;
                if (entry.Record.Tunnel == gone) continue;
                int before = without;
                if (raises || entry.After < without) without = entry.After;
                int after = without;
                values.Add((entry, before == after ? entry.After : before, entry.After));
            }
            if (broken) continue;
            foreach (var (entry, before, after) in values)
                if (entry.Before != before)
                {
                    (entry.Values[entry.At], entry.Values[entry.At + 1]) = (before, after);
                    entry.Record.Changed = true;
                }
            cells.Add(new(key % size, key / size, (ushort)left, (ushort)without));
        }
        foreach (var record in records.Where(r => r.Changed)) record.Tunnel.Grounds[record.Index] = GroundRecord.WriteRuns(record.Runs);
        return cells;

        static IEnumerable<(int Index, List<GroundRecord.GroundRun> Runs, GroundRecord.GroundRun Run, bool IsPaint)> Runs(PlacedTunnel tunnel)
        {
            for (int i = 0; i < tunnel.Grounds.Count; i++)
            {
                var runs = GroundRecord.ReadRuns(tunnel.Grounds[i]).ToList();
                foreach (var run in runs)
                    if (run.Kind == 4) yield return (i, runs, run, i >= 2);
            }
        }
    }

    private sealed class Record(PlacedTunnel tunnel, int index, List<GroundRecord.GroundRun> runs)
    {
        internal readonly PlacedTunnel Tunnel = tunnel;
        internal readonly int Index = index;
        internal readonly List<GroundRecord.GroundRun> Runs = runs;
        internal bool Changed;
    }

    /// <summary>What one record has for a cell: the heights before and after, or the wanted height twice where the ground was as low already.</summary>
    private readonly record struct Entry(Record Record, int[] Values, int At)
    {
        internal int Before => Values[At];
        internal int After => Values[At + 1];
        internal bool Changes => Before != After;
    }

    // ---- the road through a tunnel, and the ground a tunnel needs ----

    /// <summary>
    /// Whether one of <paramref name="roads"/>, or several in a row, ran through the tunnel's line before it was built, by the paint in
    /// their records. Cells that already had road paint before the highway was laid over them are left out of the count.
    /// </summary>
    internal static bool RunsThrough(PlacedTunnel tunnel, IEnumerable<HighwayRoad> roads, int size)
    {
        var list = roads as IReadOnlyList<HighwayRoad> ?? [.. roads];
        var painted = PaintNear(tunnel, list, size);
        if (painted.Count == 0) return false;
        var middle = Middle(tunnel, size);
        int hits = middle.Count(painted.Contains);
        if (hits == 0) return false;
        if (hits >= RoadShare * middle.Count) return true;
        int skipped = OlderRoadCells(tunnel, list, middle, painted, size);
        int counted = middle.Count - skipped;
        return counted > 0 && hits >= RoadShare * counted;
    }

    /// <summary>Cells of <paramref name="middle"/> not in <paramref name="painted"/> that already had road paint where one of <paramref name="roads"/> ran.</summary>
    private static int OlderRoadCells(PlacedTunnel tunnel, IReadOnlyList<HighwayRoad> roads, HashSet<int> middle, HashSet<int> painted, int size)
    {
        if (tunnel.Grounds.Count <= 2) return 0;
        var hadRoad = new HashSet<int>();
        foreach (var run in GroundRecord.ReadRuns(tunnel.Grounds[2]).Where(r => r.Kind == 5))
            for (int i = 0; i < run.Count; i++)
                if (RoadPaint.IsRoad((byte)run.Values[2 * i])) hadRoad.Add(run.X0 + i + run.Z * size);
        if (hadRoad.Count == 0) return 0;
        var bounds = tunnel.Line.Aggregate(GridRect.Empty, (all, p) => all.Union(new((int)p.X, (int)p.Z, (int)p.X + 1, (int)p.Z + 1)));
        var paths = roads.Where(r => r.Points.Count >= 2 && r.Ground.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(r.Ground), bounds))
            .Select(r => (Line: RoadOp.Centreline([.. r.Points.Select(p => new System.Numerics.Vector2(p[0], p[1]))], RoadOp.CornerRounding(r.Type)), r.Radius)).ToList();
        if (paths.Count == 0) return 0;
        int skipped = 0;
        foreach (int key in middle)
            if (!painted.Contains(key) && hadRoad.Contains(key) && paths.Any(p => OnRoadPath(p.Line, p.Radius, key % size, key / size)))
                skipped++;
        return skipped;
    }

    private static bool OnRoadPath(List<System.Numerics.Vector2> line, float radius, int x, int z)
    {
        float radiusSq = radius * radius, px = x + 0.5f, pz = z + 0.5f;
        for (int i = 0; i < line.Count - 1; i++)
        {
            var a = line[i];
            var ab = line[i + 1] - a;
            float lenSq = ab.LengthSquared();
            float t = lenSq > 1e-6f ? Math.Clamp(((px - a.X) * ab.X + (pz - a.Y) * ab.Y) / lenSq, 0f, 1f) : 0f;
            float dx = px - (a.X + ab.X * t), dz = pz - (a.Y + ab.Y * t);
            if (dx * dx + dz * dz <= radiusSq) return true;
        }
        return false;
    }

    private static HashSet<int> Middle(PlacedTunnel tunnel, int size)
    {
        var line = new TunnelLine(tunnel.Line);
        var cells = new HashSet<int>();
        for (double along = tunnel.Start.Along; along <= tunnel.End.Along; along += 0.5)
        {
            var (x, z, _) = line.At(along);
            cells.Add((int)Math.Floor(x) + (int)Math.Floor(z) * size);
        }
        return cells;
    }

    private static HashSet<int> PaintNear(PlacedTunnel tunnel, IEnumerable<HighwayRoad> roads, int size)
    {
        var bounds = tunnel.Line.Aggregate(GridRect.Empty, (all, p) => all.Union(new((int)p.X, (int)p.Z, (int)p.X + 1, (int)p.Z + 1)));
        var cells = new HashSet<int>();
        foreach (var road in roads.Where(r => r.Ground.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(r.Ground), bounds)))
            foreach (var (z, x0, count) in GroundRecord.RoadRuns(road.Ground))
                if (z >= bounds.Z0 && z < bounds.Z1)
                    for (int x = Math.Max(x0, bounds.X0); x < Math.Min(x0 + count, bounds.X1); x++) cells.Add(x + z * size);
        return cells;
    }

    /// <summary>Whether new ground in <paramref name="region"/> takes the tunnel away: it touches its prefabs or its approaches.</summary>
    public static bool Touches(PlacedTunnel tunnel, GridRect region) => TunnelBuffer.Overlaps(TunnelBuffer.GroundOf(tunnel), region);
}

/// <summary>
/// The tunnels that stay while something older under their approaches comes down, such as a road that crossed there. The tunnel's record
/// takes over the ground from before it, so that deleting the tunnel later puts back that ground. Where a mountain was raised between the
/// two, the record stays as it is.
/// </summary>
internal sealed class StandingTunnels(World world, List<PlacedTunnel>? tunnels, EditSession session)
{
    /// <summary>An approach is the older road's ground too where their heights differ by less than this, in metres.</summary>
    private const double SameGround = 0.5;

    /// <summary>Call it before the older <paramref name="grounds"/> are restored. Returns the cells (x + z * the world's size) that keep their height.</summary>
    internal HashSet<int> HandOn(IReadOnlyList<byte[]> grounds)
    {
        if (tunnels is not { Count: > 0 }) return [];
        GridRect[] areas = [.. grounds.Where(g => g.Length > 0).Select(GroundRecord.BoundsOf)];
        var over = tunnels.Where(t => t.Grounds.Any(g => areas.Any(a => GroupGroundEdit.Overlaps(a, GroundRecord.BoundsOf(g))))).ToList();
        if (over.Count == 0) return [];
        // The paint of the older road goes with it.
        List<byte[]> heights = [.. grounds.Select(g => GroundRecord.WriteRuns(GroundRecord.ReadRuns(g).Where(r => r.Kind == 4)))];
        List<List<byte[]>> records = [.. over.Select(t => t.Grounds.Take(2).ToList())];
        var kept = GroundRecord.HandOn(world, heights, records);
        if (kept.Cells.Count > 0)
        {
            session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
            foreach (var (tunnel, changed) in over.Zip(records)) tunnel.Grounds = [.. changed, .. tunnel.Grounds.Skip(2)];
        }
        // An approach can have the older road's height by chance. That is the tunnel's ground all the same, and the tunnel only
        // puts back what is still as it left it.
        GridRect[] approaches = [.. records.SelectMany(r => r).Where(g => g.Length > 0).Select(GroundRecord.BoundsOf)];
        var older = GroundRecord.HeightsOver(grounds, approaches, world.Size);
        foreach (var run in records.SelectMany(r => r).SelectMany(GroundRecord.ReadRuns).Where(r => r.Kind == 4))
            for (int i = 0; i < run.Count; i++)
            {
                int key = run.X0 + i + run.Z * world.Size, height = run.Values[2 * i + 1];
                // A road far above or below has nothing to do with the tunnel's, so the paint here isn't its paint.
                bool isApart = older.TryGetValue(key, out int left) && Math.Abs(left - height) > SameGround * 257;
                if (!isApart && world.Height.Data[key] == height) kept.Cells.Add(key);
            }
        return kept.Cells;
    }
}
