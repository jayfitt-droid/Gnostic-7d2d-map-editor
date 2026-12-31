using System.Numerics;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Building by building: each POI takes the best free spot, on easy ground and near what is there, and is joined to the
/// nearest street by the cheapest way over the ground. The next ones build along that way or lengthen it, so the ways
/// that many share become the streets. Nothing is planned, as in an old village.
/// </summary>
internal static class BuildingStreets
{
    public static void Lay(OutskirtSite site, LotFinder lots, Random rand)
    {
        var graph = site.Graph;
        const float radius = 4.5f;
        foreach (var (a, b) in graph.Pieces().ToList())
            // The first stretch out of town can be as wide as the exit.
            if (!graph.IsExisting(a, b)) lots.MarkStreet(graph.At(a), graph.At(b), site.WidestExit);
        // A little of each street at the start, so that the first POIs have something to stand beside.
        foreach (var s in site.Starts)
        {
            int node = s.Node;
            var dir = s.Dir;
            for (int i = 0; i < 4 && site.Steer(graph.At(node), dir) is { } go; i++)
            {
                var before = graph.At(node);
                var (result, next) = graph.Grow(node, before + go * StreetGraph.Step, 20);
                if (result == StreetGraph.Growth.Blocked) break;
                lots.MarkStreet(before, graph.At(next), radius);
                if (result == StreetGraph.Growth.Joined) break;
                (node, dir) = (next, go);
            }
        }

        var router = new StreetRouter(site, p => lots.InLot(p, radius), lots.NearStreet);
        int links = 0;
        var failed = new List<Vector2>();
        Fill();
        if (site.Options.AvoidRepeats)
        {
            lots.AllowRepeats = true;
            // A place can have failed only because no POI was left that the town doesn't have.
            failed.Clear();
            Fill();
        }

        void Fill()
        {
            // Where the ground is too rough for more, looking on only takes time.
            for (int attempt = 0, last = 0, had = lots.Lots.Count; attempt < 4000 && attempt - last < 250 && lots.Lots.Count < site.Options.MaxPois; attempt++)
            {
                site.Cancel.ThrowIfCancellationRequested();
                if (lots.Lots.Count > had) (last, had) = (attempt, lots.Lots.Count);
                // Half of them fill gaps along the streets that are there, the others build further out.
                if (rand.NextSingle() < 0.5f) Beside();
                else Alone();
                if (lots.Lots.Count > links * 7 + 10)
                {
                    links++;
                    ShortCut();
                }
            }
        }

        void Beside()
        {
            var pieces = graph.Pieces().Where(p => !graph.IsExisting(p.A, p.B)).ToList();
            if (pieces.Count == 0) return;
            var (a, b) = pieces[rand.Next(pieces.Count)];
            var along = Vector2.Normalize(graph.At(b) - graph.At(a));
            var side = new Vector2(-along.Y, along.X) * (rand.Next(2) * 2 - 1);
            lots.TryBeside(Vector2.Lerp(graph.At(a), graph.At(b), rand.NextSingle()), side, radius, mainStreet: false);
        }

        void Alone()
        {
            Vector2 best = default;
            float bestCost = float.MaxValue;
            for (int i = 0; i < 24; i++)
            {
                var p = new Vector2(site.Area.X0 + rand.NextSingle() * (site.Area.X1 - site.Area.X0), site.Area.Z0 + rand.NextSingle() * (site.Area.Z1 - site.Area.Z0));
                if (!site.Allows(p) || failed.Any(f => Vector2.DistanceSquared(f, p) < 30 * 30) || graph.Nearest(p, 210) is not { Distance: > 48 } near) continue;
                float cost = near.Distance + site.Slope(p).Length() * 1400 + site.Outness(p) * 160 + rand.NextSingle() * 90;
                if (cost < bestCost) (best, bestCost) = (p, cost);
            }
            if (bestCost == float.MaxValue || graph.Nearest(best, 220) is not { } street) return;
            if (lots.TryAlone(best, street.Point, radius, (gate, way, _) =>
            {
                // The way to the nearest street; it starts across the POI's front rather than straight at it.
                var route = router.Find(gate, p => graph.Nearest(p, 7) is not null, 420);
                if (route is null || route.Count < 3 || graph.Nearest(route[^1], 9) is not { } end) return false;
                route[^1] = end.Point;
                var line = StreetRouter.Smoothed(route);
                if (line.Count < 2 || line.Skip(1).SkipLast(1).Any(p => lots.InLot(p, radius - 1))) return false;
                int target = graph.Split(end.A, end.B, end.Point);
                line[^1] = graph.At(target);
                if (!graph.RoomFor(target, line[^2])) return false;
                Lay(line, target);
                return true;
            }) is null) failed.Add(best);
        }

        // Two places near each other but far apart by street get a way between them.
        void ShortCut()
        {
            var nodes = Enumerable.Range(0, graph.Count).Where(n => graph.Next(n).Count > 0 && !graph.IsExisting(n) && !graph.Roots.Contains(n)).ToList();
            for (int i = 0; i < 40 && nodes.Count > 0; i++)
            {
                int from = nodes[rand.Next(nodes.Count)];
                var near = graph.Around(from, 22);
                if (graph.Nearest(graph.At(from), 170, (a, b) => near.Contains(a) || near.Contains(b)) is not { Distance: > 45 } end) continue;
                var route = router.Find(graph.At(from), p => Vector2.Distance(p, end.Point) < 7, end.Distance * 1.8f, end.Point);
                if (route is null || route.Count < 3) continue;
                route[^1] = end.Point;
                var line = StreetRouter.Smoothed(route);
                if (line.Count < 3 || line.Skip(1).SkipLast(1).Any(p => lots.InLot(p, radius - 1)) || !graph.RoomFor(from, line[1])) continue;
                int target = graph.Split(end.A, end.B, end.Point);
                line[^1] = graph.At(target);
                line[0] = graph.At(from);
                if (!graph.RoomFor(target, line[^2])) continue;
                Lay(line, target, from);
                return;
            }
        }

        void Lay(List<Vector2> line, int target, int from = -1)
        {
            graph.Lay(from, line, end: target);
            for (int i = 1; i < line.Count; i++) lots.MarkStreet(line[i - 1], line[i], radius);
        }
    }
}
