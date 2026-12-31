using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Plans the outskirts of a town built from street tiles: streets that grow out of its open exits and off the roads
/// that leave it, with POIs beside them (#699). Nothing in the world changes until <see cref="OutskirtBuilder.Apply"/>.
/// </summary>
public static class OutskirtPlanner
{
    /// <summary>Half the width of each class of street, in metres, shoulders included.</summary>
    internal const float MainRadius = 5.5f;
    private const float StreetRadius = 4.5f, LaneRadius = 4f, GravelRadius = 3.5f;

    /// <summary>A street that carries at least this much street beyond it, in metres, is a main street.</summary>
    private const float MainFlow = 900;

    /// <summary>The first stretch keeps the width of the road it leaves for this far, then narrows over the next stretch, in metres.</summary>
    private const float SameWidth = 20, Narrowing = 40;

    private const float TurningCircle = 8;

    /// <param name="roads">Roads near the town that streets branch off and join, such as its highways.</param>
    public static OutskirtPlan Plan(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, HighwayStage.Town town,
        IReadOnlyList<RoadPath> roads, OutskirtOptions options, CancellationToken cancel = default)
    {
        var views = new Dictionary<(string, int), PrefabTopView?>();
        float ExitRadius(HighwayStage.Exit exit)
        {
            var prefab = world.Prefabs.FirstOrDefault(p => library.Find(p.Name) is { IsStreetTile: true }
                && PrefabPlacer.Footprint(world, p, library) == exit.Tile.Rect);
            return prefab is null ? StreetRadius : TownGenerator.StreetAt(library, prefab, exit.Dir, views)?.Radius ?? StreetRadius;
        }

        var rand = new Random(options.Seed);
        var site = new OutskirtSite(world, town, library, roads, ExitRadius, options) { Cancel = cancel };
        var lots = new LotFinder(site, library, mixer, biomes, new Random(SeedHash.Mix(options.Seed, 1)));
        var graph = site.Graph;
        // Every road there is, also where it runs beyond the outskirts' own streets.
        foreach (var road in roads)
            for (int i = 1; i < road.Points.Count; i++) lots.MarkStreet(road.Points[i - 1], road.Points[i], road.Radius);
        switch (options.Method)
        {
            case OutskirtMethod.Flow: FlowStreets.Lay(site, rand); break;
            case OutskirtMethod.Buildings: BuildingStreets.Lay(site, lots, rand); break;
            default: throw new ArgumentOutOfRangeException(nameof(options), options.Method, null);
        }
        var plan = new OutskirtPlan { Options = options, Tiles = site.Tiles };
        // Building by building has its lots already, and its streets were made to fit them.
        if (options.Method != OutskirtMethod.Buildings)
        {
            graph.OpenSmallLoops(260);
            graph.Tidy(shortest: 40);
            graph.Smooth(8, site.Allows);
            var all = Classify(site, StreetHeights.Solve(site));
            foreach (var street in all) AddStreet(plan, site, street, all, [], lots);
            foreach (var road in plan.Streets)
                for (int i = 1; i < road.Line.Count; i++) lots.MarkStreet(road.Line[i - 1], road.Line[i], road.Radius);
            plan.Streets.Clear();
            FillStreets(site, lots, all, options.MaxPois);
            if (options.AvoidRepeats)
            {
                lots.AllowRepeats = true;
                FillStreets(site, lots, all, options.MaxPois);
            }
        }
        cancel.ThrowIfCancellationRequested();
        List<Vector2> meets = [.. lots.Lots.SelectMany(l => l.Drives).Select(d => d.Street)];
        // Every street out of the town's tiles goes on for a little, even if no POI stands there.
        graph.Trim([.. meets, .. site.Starts.Where(s => s.Exit).Select(s => graph.At(s.Node))], options.Method == OutskirtMethod.Buildings ? null : site.Outness);
        graph.Tidy(shortest: 0);
        // Where streets went, the corners they leave are rounded off, less and less towards a connecting road.
        graph.Smooth(12, p => site.Allows(p) && !lots.InLot(p, MainRadius),
            p => meets.Count == 0 ? 1 : Math.Clamp((meets.Min(m => Vector2.Distance(m, p)) - 12) / 40, 0, 1));

        var streets = Classify(site, StreetHeights.Solve(site));
        foreach (var street in streets) AddStreet(plan, site, street, streets, meets, lots);
        CountShape(plan, graph);

        var ground = new RoadHeights(streets);
        foreach (var lot in lots.Lots)
        {
            cancel.ThrowIfCancellationRequested();
            AddLot(plan, world, library, lot, ground);
        }
        return plan;
    }

    /// <summary>A street between two junctions or ends, with its smooth line and surface heights.</summary>
    internal sealed record Street(List<int> Run, List<Vector2> Line, List<float> Heights, float Radius, RoadType Type, bool Main);

    /// <summary>Gives each street a width and surface by how much of the network lies beyond it.</summary>
    private static List<Street> Classify(OutskirtSite site, float[] heights)
    {
        var graph = site.Graph;
        var flow = Flow(graph);
        var streets = new List<Street>();
        foreach (var run in graph.Runs())
        {
            if (graph.IsExisting(run[0], run[1])) continue;
            float carried = 0;
            for (int i = 1; i < run.Count; i++) carried = Math.Max(carried, Math.Min(flow[run[i - 1]], flow[run[i]]));
            bool end = DeadEnd(graph, run);
            bool main = carried >= MainFlow;
            var (line, surface) = Curve([.. run.Select(graph.At)], [.. run.Select(n => heights[n])]);
            streets.Add(new Street(run, line, surface, main ? MainRadius : end && carried < 260 ? LaneRadius : StreetRadius, RoadType.Asphalt, main));
        }
        // Only a few lanes at the very edge are gravel.
        foreach (var lane in streets.Where(s => !s.Main && s.Radius == LaneRadius && DeadEnd(graph, s.Run) && site.Outness(s.Line[s.Line.Count / 2]) > 0.55f)
                     .OrderByDescending(s => site.Outness(s.Line[s.Line.Count / 2])).Take(site.Options.GravelLanes).ToList())
            streets[streets.IndexOf(lane)] = lane with { Type = RoadType.Gravel, Radius = GravelRadius };
        return streets;
    }

    private static bool DeadEnd(StreetGraph graph, List<int> run) =>
        new[] { run[0], run[^1] }.Any(n => graph.Next(n).Count == 1 && !graph.Roots.Contains(n));

    /// <summary>How much street lies beyond each node on the shortest ways to the town, in metres.</summary>
    private static float[] Flow(StreetGraph graph)
    {
        var distance = Enumerable.Repeat(float.MaxValue, graph.Count).ToArray();
        var parent = Enumerable.Repeat(-1, graph.Count).ToArray();
        var open = new PriorityQueue<int, float>();
        for (int n = 0; n < graph.Count; n++)
            if (graph.Roots.Contains(n) || graph.IsExisting(n)) open.Enqueue(n, distance[n] = 0);
        var order = new List<int>();
        var done = new bool[graph.Count];
        while (open.TryDequeue(out int n, out _))
        {
            if (done[n]) continue;
            done[n] = true;
            order.Add(n);
            foreach (int m in graph.Next(n))
            {
                float d = distance[n] + Vector2.Distance(graph.At(n), graph.At(m));
                if (d >= distance[m]) continue;
                distance[m] = d;
                parent[m] = n;
                open.Enqueue(m, d);
            }
        }
        var flow = new float[graph.Count];
        for (int i = order.Count - 1; i >= 0; i--)
            if (parent[order[i]] is >= 0 and var p) flow[p] += flow[order[i]] + Vector2.Distance(graph.At(order[i]), graph.At(p));
        return flow;
    }

    /// <summary>A curve through the points every 3 m (Catmull-Rom), with heights that go along.</summary>
    internal static (List<Vector2> Line, List<float> Heights) Curve(List<Vector2> points, List<float> heights)
    {
        var line = new List<Vector2> { points[0] };
        var surface = new List<float> { heights[0] };
        for (int i = 1; i < points.Count; i++)
        {
            var (a, b) = (points[i - 1], points[i]);
            var before = i > 1 ? points[i - 2] : a - (b - a);
            var after = i + 1 < points.Count ? points[i + 1] : b + (b - a);
            int steps = Math.Max(1, (int)MathF.Round(Vector2.Distance(a, b) / 3));
            for (int s = 1; s <= steps; s++)
            {
                float t = s / (float)steps;
                line.Add(0.5f * (2 * a + (b - before) * t + (2 * before - 5 * a + 4 * b - after) * t * t + (3 * a - before - 3 * b + after) * t * t * t));
                surface.Add(heights[i - 1] + (heights[i] - heights[i - 1]) * t);
            }
        }
        var smooth = surface.ToArray();
        for (int pass = 0; pass < 6; pass++)
        {
            var copy = (float[])smooth.Clone();
            for (int i = 1; i < smooth.Length - 1; i++) smooth[i] = copy[i] * 0.5f + (copy[i - 1] + copy[i + 1]) * 0.25f;
        }
        return (line, [.. smooth]);
    }

    /// <summary>Adds a street's road: with a first stretch as wide as the exit it leaves, and a turning circle at a dead end.</summary>
    private static void AddStreet(OutskirtPlan plan, OutskirtSite site, Street street, List<Street> all, List<Vector2> drives, LotFinder lots)
    {
        var (line, heights) = (street.Line, street.Heights);
        var graph = site.Graph;
        int root = graph.Roots.Contains(street.Run[0]) ? street.Run[0] : graph.Roots.Contains(street.Run[^1]) ? street.Run[^1] : -1;
        if (root >= 0 && !graph.IsExisting(root) && site.ExitRadius(root) is { } radius && MathF.Abs(radius - street.Radius) >= 0.5f)
        {
            if (street.Run[0] != root)
            {
                line = [.. line.AsEnumerable().Reverse()];
                heights = [.. heights.AsEnumerable().Reverse()];
            }
            float done = 0;
            int from = 0;
            for (int i = 1; i < line.Count; i++)
            {
                done += Vector2.Distance(line[i - 1], line[i]);
                if (done > SameWidth + Narrowing) break;
                // One piece for the stretch of the same width, then a narrower one every few metres.
                if (done < SameWidth && i < line.Count - 1) continue;
                float t = Math.Clamp((done - SameWidth) / Narrowing, 0, 1);
                plan.Streets.Add(new OutskirtRoad(line.GetRange(from, i - from + 1), heights.GetRange(from, i - from + 1),
                    MathF.Round((radius + (street.Radius - radius) * t) * 2) / 2, street.Type));
                from = i;
            }
            if (from < line.Count - 1) plan.Streets.Add(new OutskirtRoad(line.GetRange(from, line.Count - from), heights.GetRange(from, line.Count - from), street.Radius, street.Type));
        }
        else plan.Streets.Add(new OutskirtRoad(line, heights, street.Radius, street.Type));

        if (street.Type != RoadType.Asphalt) return;
        foreach (int end in new[] { street.Run[0], street.Run[^1] })
        {
            if (graph.Next(end).Count != 1 || graph.Roots.Contains(end)) continue;
            int i = end == street.Run[0] ? 0 : street.Line.Count - 1, j = i == 0 ? 1 : i - 1;
            // A drive at the end is room enough to turn.
            if (drives.Any(d => Vector2.Distance(d, street.Line[i]) < 20) || lots.InLot(street.Line[i], TurningCircle)) continue;
            // Not where the circle would run into another street.
            if (all.Any(s => s != street && s.Line.Any(p => Vector2.Distance(p, street.Line[i]) < TurningCircle + s.Radius + 4))) continue;
            plan.Streets.Add(new OutskirtRoad([street.Line[j], street.Line[i]], [street.Heights[i], street.Heights[i]], TurningCircle, street.Type));
        }
    }

    private static void CountShape(OutskirtPlan plan, StreetGraph graph)
    {
        var used = Enumerable.Range(0, graph.Count).Where(n => graph.Next(n).Count > 0).ToList();
        var pieces = graph.Pieces().ToList();
        plan.Junctions = used.Count(n => graph.Next(n).Count > 2);
        plan.DeadEnds = used.Count(n => graph.Next(n).Count == 1 && !graph.Roots.Contains(n) && !graph.IsExisting(n));
        // Every way into the outskirts counts as joined up through the town.
        var group = Enumerable.Range(0, graph.Count).ToArray();
        int Find(int i) => group[i] == i ? i : group[i] = Find(group[i]);
        int loops = 0;
        foreach (var (a, b) in pieces)
            if (Find(a) == Find(b)) loops++;
            else group[Find(a)] = Find(b);
        plan.Loops = loops;
    }

    /// <summary>Stands POIs along both sides of the streets, the ones nearest the town first.</summary>
    private static void FillStreets(OutskirtSite site, LotFinder lots, List<Street> streets, int most)
    {
        foreach (var street in streets.OrderBy(s => site.CoreDistance(s.Line[s.Line.Count / 2])))
            foreach (int side in new[] { 1, -1 })
                // Two passes: the second finds room for smaller POIs in the gaps.
                foreach (int step in new[] { 2, 1 })
                    for (int i = 1; i < street.Line.Count - 1; i += step)
                    {
                        if (lots.Lots.Count >= most) return;
                        site.Cancel.ThrowIfCancellationRequested();
                        var along = Vector2.Normalize(street.Line[i + 1] - street.Line[i - 1]);
                        if (lots.TryBeside(street.Line[i], new Vector2(-along.Y, along.X) * side, street.Radius, street.Main) is { } lot)
                            i += Math.Max(1, Math.Min(lot.Rect.X1 - lot.Rect.X0, lot.Rect.Z1 - lot.Rect.Z0) / 6);
                    }
    }

    private static void AddLot(OutskirtPlan plan, World world, PrefabLibrary library, PlacedLot lot, RoadHeights roads)
    {
        var (_, first, _) = lot.Drives[0];
        if (roads.At(first) is not { } street) return;
        int ground = (int)MathF.Round(street.Height);
        // A street that climbs past a corner of the lot would leave a bank there.
        if (Math.Max(roads.MostOff(lot.Rect, ground), PrefabPlacer.RoadMismatch(world, lot.Rect, ground)) > PrefabPlacer.RoadStep) return;
        // The finished streets are wider near the town's exits, and rounded off, so one can reach a lot found before that.
        if (plan.Streets.Any(s => s.Line.Any(p => Geometry.Distance(lot.Rect, p) < s.Radius + 1))) return;
        int y = PrefabPlacer.PrefabY(lot.Info, ground);
        // The game keeps the lowest blocks of the world for bedrock.
        if (y < 3) return;
        var drives = new List<OutskirtRoad>();
        foreach (var (gate, meets, entrance) in lot.Drives)
        {
            if (roads.At(meets) is not { } at) continue;
            float length = Vector2.Distance(gate, meets), climb = MathF.Abs(at.Height - ground);
            if (climb > 0.15f * Math.Max(1, length - at.Radius)) continue;
            var line = Geometry.Resample([gate, meets], 1.5f);
            // Level with the POI at its edge and with the street at the street's.
            var heights = line.Select(p =>
            {
                float t = Math.Clamp((Vector2.Distance(gate, p) - 2) / Math.Max(1, length - at.Radius - 2), 0, 1);
                return ground + (at.Height - ground) * t * t * (3 - 2 * t);
            }).ToList();
            drives.Add(new OutskirtRoad(line, heights, Math.Clamp(entrance.Width / 2f, 1.5f, 4.5f), entrance.Surface));
        }
        if (drives.Count == 0) return;
        // Nor may the connecting road of one lot pass another at a different height.
        if (plan.Lots.Any(l => TooFarOff(l.Drives, lot.Rect, ground) || TooFarOff(drives, l.Cells, l.Ground))) return;
        var poi = new PrefabInstance
        {
            Name = lot.Info.Name, Rotation = lot.Rotation,
            Position = new Int3(world.GridToWorld(lot.Rect.X0), y, world.GridToWorld(lot.Rect.Z0)),
        };
        plan.Lots.Add(new OutskirtLot(poi, lot.Rect, ground, lot.District, drives));
        if (!plan.Options.AddParts) return;
        var spot = new PrefabSpot(poi.Position.X, y, poi.Position.Z, lot.Rotation);
        foreach (var part in PrefabPlacer.MarkerParts(library, lot.Info, spot, SeedHash.Mix(plan.Options.Seed, spot.X, spot.Z, 9), lot.District))
        {
            // The connecting road takes the place of the driveway across a town's pavement, and nothing else stands off the lot.
            var cells = PrefabPlacer.Footprint(world, part, library);
            if (part.Name.Contains("driveway", StringComparison.OrdinalIgnoreCase)
                || cells.X0 < lot.Rect.X0 || cells.Z0 < lot.Rect.Z0 || cells.X1 > lot.Rect.X1 || cells.Z1 > lot.Rect.Z1) continue;
            plan.Parts.Add(part);
        }
    }

    private static bool TooFarOff(IEnumerable<OutskirtRoad> roads, GridRect lot, float ground) => roads.Any(r => r.Line.Where((p, i) =>
        MathF.Abs(r.Heights[i] - ground) > PrefabPlacer.RoadStep && Geometry.Distance(lot, p) <= r.Radius + PrefabPlacer.RoadTouch).Any());

    /// <summary>The surface height of the street at a place.</summary>
    private sealed class RoadHeights(List<Street> streets)
    {
        /// <summary>How far the streets that touch a lot stray above or below its ground at worst, in metres.</summary>
        public float MostOff(GridRect lot, float ground)
        {
            float worst = 0;
            foreach (var s in streets)
                for (int i = 0; i < s.Line.Count; i++)
                    if (Geometry.Distance(lot, s.Line[i]) <= s.Radius + PrefabPlacer.RoadTouch) worst = Math.Max(worst, MathF.Abs(s.Heights[i] - ground));
            return worst;
        }

        public (float Height, float Radius)? At(Vector2 p)
        {
            (float, float)? best = null;
            float nearest = 12;
            foreach (var s in streets)
                for (int i = 1; i < s.Line.Count; i++)
                {
                    var q = Geometry.NearestOn(s.Line[i - 1], s.Line[i], p);
                    float d = Vector2.Distance(p, q);
                    if (d >= nearest) continue;
                    nearest = d;
                    float t = Vector2.Distance(s.Line[i - 1], q) / Math.Max(1e-3f, Vector2.Distance(s.Line[i - 1], s.Line[i]));
                    best = (s.Heights[i - 1] + (s.Heights[i] - s.Heights[i - 1]) * t, s.Radius);
                }
            return best;
        }
    }
}

/// <summary>Gives every street node a surface height: near the ground, smooth, no steeper than allowed, and level with the roads that were there.</summary>
internal static class StreetHeights
{
    public static float[] Solve(OutskirtSite site)
    {
        var graph = site.Graph;
        int n = graph.Count;
        var ground = new float[n];
        var fixedAt = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var p = graph.At(i);
            fixedAt[i] = graph.Roots.Contains(i) || graph.IsExisting(i);
            ground[i] = fixedAt[i] ? RoadGround(site.World, p) : site.HeightAt(p);
        }
        var height = (float[])ground.Clone();
        var next = new float[n];
        for (int pass = 0; pass < 60; pass++)
        {
            for (int i = 0; i < n; i++)
            {
                var around = graph.Next(i);
                next[i] = fixedAt[i] || around.Count == 0 ? height[i]
                    : (ground[i] * 0.25f + around.Sum(m => height[m])) / (0.25f + around.Count);
            }
            (height, next) = (next, height);
        }
        // Then pull neighbours together wherever the climb between them is too steep.
        var pieces = graph.Pieces().Where(p => !graph.IsExisting(p.A, p.B)).ToList();
        for (int pass = 0; pass < 800; pass++)
        {
            float worst = 0;
            foreach (var (a, b) in pieces)
            {
                float most = site.Options.SteepestStreet * Vector2.Distance(graph.At(a), graph.At(b));
                float climb = height[b] - height[a], over = MathF.Abs(climb) - most;
                if (over <= 0 || fixedAt[a] && fixedAt[b]) continue;
                worst = Math.Max(worst, over);
                float share = over * MathF.Sign(climb);
                if (fixedAt[a]) height[b] -= share;
                else if (fixedAt[b]) height[a] += share;
                else
                {
                    height[a] += share / 2;
                    height[b] -= share / 2;
                }
            }
            if (worst < 0.01f) break;
        }
        return height;
    }

    private static float RoadGround(World world, Vector2 p) =>
        World.HeightToMetres(world.Height[Math.Clamp((int)p.X, 0, world.Size - 1), Math.Clamp((int)p.Y, 0, world.Size - 1)]);
}
