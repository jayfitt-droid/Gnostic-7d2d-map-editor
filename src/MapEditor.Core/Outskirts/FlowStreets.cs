using System.Numerics;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// A flow field: at every place the ground has one way that streets run outwards and one that they run across, set by
/// the way to the town, the lie of the hillside and a slow drift. Streets are traced along the two, a set distance
/// apart, which gives long near-parallel curves with cross streets.
/// </summary>
internal static class FlowStreets
{
    private const int Outwards = 1, Across = 2;
    private const float OutwardGap = 105, AcrossGap = 125;

    public static void Lay(OutskirtSite site, Random rand)
    {
        var graph = site.Graph;
        var drift = new Ops.Noise(site.Options.Seed ^ 0x51ed270b);
        // The way out at a place, as a unit vector.
        Vector2 Out(Vector2 p)
        {
            // Out of the nearest side of the town close to it, out from its middle further off.
            var side = site.Core.MinBy(r => Geometry.Distance(r, p));
            var from = new Vector2(Math.Clamp(p.X, side.X0, side.X1), Math.Clamp(p.Y, side.Z0, side.Z1));
            var near = p - from;
            var far = Vector2.Normalize(p - site.Centre);
            float w = Math.Clamp(site.CoreDistance(p) / 260, 0, 1);
            var way = near.LengthSquared() < 1 ? far : Vector2.Normalize(Vector2.Normalize(near) * (1 - w) + far * w);
            way = Geometry.Turn(way, Geometry.Radians(34) * drift.Fbm(p.X / 420, p.Y / 420, 2) * w);
            // On a slope the streets follow it: whichever way is nearer the contour becomes the contour.
            var slope = site.Slope(p);
            float steep = Math.Clamp((slope.Length() - 0.03f) / 0.1f, 0, 1);
            if (steep <= 0) return way;
            var contour = Vector2.Normalize(new Vector2(-slope.Y, slope.X));
            var target = MathF.Abs(Vector2.Dot(contour, way)) > 0.707f ? contour : new Vector2(contour.Y, -contour.X);
            if (Vector2.Dot(target, way) < 0) target = -target;
            return Vector2.Normalize(way * (1 - steep) + target * steep);
        }

        var seeds = new Queue<(int Node, Vector2 Dir, int Tag)>();
        foreach (var s in site.Starts.Where(s => s.Exit)) seeds.Enqueue((s.Node, s.Dir, Outwards));
        foreach (var s in site.Starts.Where(s => !s.Exit)) seeds.Enqueue((s.Node, s.Dir, Across));
        var crossSeeds = new List<int>();
        for (int round = 0; round < 12; round++)
        {
            while (seeds.TryDequeue(out var seed)) Trace(seed.Node, seed.Dir, seed.Tag);
            // New streets start from the ones that are there, where the next one of their kind is far enough.
            foreach (var (a, b) in graph.Pieces().ToList())
            {
                int tag = graph.Tag(a, b);
                if (tag == 0 || graph.Next(a).Count > 2) continue;
                int other = tag == Outwards ? Across : Outwards;
                var at = graph.At(a);
                if (site.CoreDistance(at) < 55) continue;
                var along = Out(at);
                var way = other == Outwards ? along : new Vector2(-along.Y, along.X);
                float gap = other == Outwards ? OutwardGap : AcrossGap;
                if (graph.Nearest(at, gap, (c, d) => graph.Tag(c, d) != other) is not null) continue;
                Trace(a, way, other);
                Trace(a, -way, other);
            }
        }

        // Ends that nearly reach a street are led to it.
        foreach (int n in Enumerable.Range(0, graph.Count).Where(n => graph.Next(n).Count == 1 && !graph.Roots.Contains(n) && !graph.IsExisting(n)).ToList())
        {
            var at = graph.At(n);
            var dir = Vector2.Normalize(at - graph.At(graph.Next(n)[0]));
            var near = graph.Around(n, 7);
            if (graph.Crossing(at + dir * 0.5f, at + dir * 95) is { } hit && !near.Contains(hit.A) && !near.Contains(hit.B)
                && site.Allows((at + hit.Point) / 2)) graph.Join(n, hit.A, hit.B, hit.Point);
        }

        void Trace(int node, Vector2 dir, int tag)
        {
            site.Cancel.ThrowIfCancellationRequested();
            float gap = (tag == Outwards ? OutwardGap : AcrossGap) * 0.52f;
            float length = 700 + rand.NextSingle() * 500;
            for (float done = 0; done < length; done += StreetGraph.Step)
            {
                var at = graph.At(node);
                var along = Out(at + dir * 6);
                var way = tag == Outwards ? along : new Vector2(-along.Y, along.X);
                if (Vector2.Dot(way, dir) < 0) way = -way;
                way = done < 30 ? dir : Vector2.Normalize(dir + way);
                if (site.Steer(at, way, 50) is not { } go) return;
                var next = at + go * StreetGraph.Step;
                var near = graph.Around(node, 14);
                // Too near a street of its own kind: end on it if it turns in, else stop here.
                if (graph.Nearest(next, gap, (a, b) => graph.Tag(a, b) == (tag == Outwards ? Across : Outwards) || graph.IsExisting(a, b) && done < 40
                        || near.Contains(a) || near.Contains(b)) is { } close)
                {
                    graph.Join(node, close.A, close.B, close.Point, tag);
                    return;
                }
                // Streets of the other kind are crossed.
                if (graph.Crossing(at, next, node) is { } hit)
                {
                    var (result, joined) = graph.Join(node, hit.A, hit.B, hit.Point, tag);
                    if (result != StreetGraph.Growth.Joined || graph.IsExisting(joined)) return;
                    node = joined;
                    dir = go;
                    var beyond = graph.At(node) + go * StreetGraph.Step;
                    if (!site.Allows(beyond) || !graph.RoomFor(node, beyond)) return;
                    int past = graph.AddNode(beyond);
                    graph.Connect(node, past, tag);
                    node = past;
                    continue;
                }
                if (!graph.RoomFor(node, next)) return;
                int grown = graph.AddNode(next);
                graph.Connect(node, grown, tag);
                node = grown;
                dir = go;
            }
        }
    }
}
