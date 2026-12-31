using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>
/// The painted roads that go right through a traced area, from outside to outside. They are followed along their paint, so it
/// doesn't matter who made them.
/// </summary>
/// <param name="Through">Each road once, well past the area on both sides, with its width, its surface and its heights.</param>
/// <param name="EndsInside">Roads that end or join another road inside the area.</param>
/// <param name="TooWide">Roads that go right through but are too wide for a tunnel.</param>
/// <param name="ChangesSurface">Whether a road goes right through but changes its surface inside. Its parts are in <paramref name="EndsInside"/>.</param>
public sealed record CrossingRoads(IReadOnlyList<TunnelRoad> Through, IReadOnlyList<TunnelRoad> EndsInside, IReadOnlyList<TunnelRoad> TooWide,
    bool ChangesSurface = false)
{
    public static CrossingRoads None { get; } = new([], [], []);

    /// <summary>The inside height of the tunnels, in metres.</summary>
    public const float InsideHeight = 6;

    /// <summary>The widest half of a road that a tunnel can take: its paint may reach onto the verge.</summary>
    private const float WidestHalf = TunnelTool.MaxWidth / 2 + (float)TunnelCutting.Verge;

    /// <summary>How far a road is followed outside the area, in metres.</summary>
    private const float Outside = 200;

    /// <summary>How far corners are rounded off, in metres. More would take the line off the middle of a road with sharp corners.</summary>
    private const float Rounding = 8;

    /// <summary>Lines closer in direction than this cosine run along each other.</summary>
    private const float SameWay = 0.866f;

    public static CrossingRoads Find(World world, MountainRange.Outline outline, CancellationToken cancel = default)
    {
        if (world.Roads is not { } paint) return None;
        var asphalt = new RoadMiddle(paint, asphaltOnly: true);
        var any = new RoadMiddle(paint, asphaltOnly: false);
        var lines = new List<Line>();
        foreach (var (x, z) in Mouths(paint, outline))
        {
            cancel.ThrowIfCancellationRequested();
            bool isAsphalt = paint[x, z] == (byte)RoadType.Asphalt;
            var middle = isAsphalt ? asphalt : any;
            if (middle.Climb(new(x + 0.5f, z + 0.5f)) is not { } start) continue;
            // The gravel shoulder of an asphalt road.
            if (!isAsphalt && RoadMiddle.At(paint, start) == (byte)RoadType.Asphalt) continue;
            var way = middle.Direction(start);
            // A gravel line can go on along asphalt, which is a road of its own.
            if (lines.Any(l => (!isAsphalt || l.Surface == RoadType.Asphalt) && l.IsAlong(start, way))) continue;
            if (Follow(paint, middle, start, way, outline, cancel) is { } line) lines.Add(line);
        }

        // Where roads run on together, that part belongs to the main road.
        List<TunnelRoad> through = [], ends = [], wide = [];
        var taken = new List<Line>();
        bool changes = false;
        foreach (var line in lines.OrderByDescending(l => l.Surface == RoadType.Asphalt).ThenByDescending(l => MathF.Round(l.Half)).ThenByDescending(l => l.Points.Count))
        {
            var paved = line.Surface == RoadType.Gravel ? PavedStretches(paint, asphalt, line, outline, cancel) : [];
            changes = changes || (line.Surface == RoadType.Gravel ? paved.Count > 0 && GoesThrough(line) : GoesOnAsGravel(line));
            foreach (var part in line.Without(taken, paved, outline).ToList())
            {
                cancel.ThrowIfCancellationRequested();
                if (!part.Any(p => IsInside(outline, p))) continue;
                bool goesThrough = !IsInside(outline, part[0]) && !IsInside(outline, part[^1]);
                (!goesThrough ? ends : line.Half > WidestHalf ? wide : through).Add(RoadOf(world, line, part));
                taken.Add(new(part, line.Half, line.Surface));
            }
        }
        return new(through, ends, wide, changes);

        bool GoesThrough(Line line) => !IsInside(outline, line.Points[0]) && !IsInside(outline, line.Points[^1]);

        // Between two stretches of asphalt no gravel is found at the edge of the area.
        bool GoesOnAsGravel(Line line)
        {
            if (GoesThrough(line)) return false;
            // A little before the end, where the road's width can still be measured.
            int at = IsInside(outline, line.Points[^1]) ? Math.Max(0, line.Points.Count - 4) : Math.Min(3, line.Points.Count - 1);
            return Follow(paint, any, line.Points[at], line.WayAt(at), outline, cancel) is { } whole && GoesThrough(whole);
        }
    }

    private static TunnelRoad RoadOf(World world, Line line, List<Vector2> points)
    {
        var centre = RoadOp.Centreline(points, Rounding);
        return new([.. centre.Select(p => new TunnelPoint(p.X, p.Y, World.HeightToMetres(
                world.Height[Math.Clamp((int)p.X, 0, world.Size - 1), Math.Clamp((int)p.Y, 0, world.Size - 1)])))],
            Math.Clamp(2 * line.Half, TunnelTool.MinWidth, TunnelTool.MaxWidth), InsideHeight, line.Surface);
    }

    /// <summary>The points of a gravel line where the road itself is asphalt for a while, and not only crosses an asphalt road.</summary>
    private static HashSet<int> PavedStretches(Grid<byte> paint, RoadMiddle asphalt, Line line, MountainRange.Outline outline, CancellationToken cancel)
    {
        var paved = new HashSet<int>();
        for (int from = 0, to; from < line.Points.Count; from = to + 1)
        {
            for (to = from; to < line.Points.Count && RoadMiddle.At(paint, line.Points[to]) == (byte)RoadType.Asphalt;) to++;
            cancel.ThrowIfCancellationRequested();
            // Another road can cross the stretch, and the ends of a crossing are measured less well, so most of the places decide.
            var stretch = Enumerable.Range(from, to - from).Where(i => IsInside(outline, line.Points[i])).ToList();
            if (2 * stretch.Count(i => !IsAnotherRoad(asphalt, line, i)) > stretch.Count) paved.UnionWith(stretch);
        }
        return paved;
    }

    /// <summary>
    /// Whether the asphalt at a point of a gravel line is a road that crosses it or ends at it. Such a road goes another way and
    /// leaves the line. Where the gravel road changes its surface, the asphalt goes the same way or ends on the line.
    /// </summary>
    private static bool IsAnotherRoad(RoadMiddle asphalt, Line line, int at)
    {
        if (asphalt.Climb(line.Points[at]) is not { } start) return false;
        var way = asphalt.Direction(start);
        // A road that joins or crosses at a slant isn't quite in line: 15 degrees or more.
        if (MathF.Abs(Vector2.Dot(way, line.WayAt(at))) >= 0.966f) return false;
        float half = asphalt.Room(start);
        return Leaves(way) || Leaves(-way);

        bool Leaves(Vector2 on)
        {
            const float step = 2;
            float clear = line.Half + half + 2;
            var q = start;
            for (float gone = 0; gone < 2 * Outside; gone += step)
            {
                if (line.Points.All(o => Vector2.Distance(o, q) > clear)) return true;
                if (asphalt.Next(q, on, half, 54) is not { } next) return false;
                q = asphalt.Recentre(q + next * step, next, half);
                on = Vector2.Normalize(on * 0.4f + next * 0.6f);
            }
            return false;
        }
    }

    internal static bool IsInside(MountainRange.Outline outline, Vector2 p) =>
        outline.DistanceAt((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y)) > 0;

    /// <summary>The road cells just inside the edge of the area.</summary>
    private static IEnumerable<(int X, int Z)> Mouths(Grid<byte> paint, MountainRange.Outline outline)
    {
        foreach (var (area, _) in outline.Tiles)
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                    if (RoadPaint.IsRoad(paint[x, z]) && outline.DistanceAt(x, z) is > 0 and <= 1) yield return (x, z);
    }

    // ---- following a road ----

    /// <summary>A followed road: the middle of it in points about 4 m apart, and half its width.</summary>
    private sealed record Line(List<Vector2> Points, float Half, RoadType Surface)
    {
        private Dictionary<(int X, int Z), List<int>>? _places;
        private const int Place = 16;

        /// <summary>Whether a road at <paramref name="p"/>, going <paramref name="way"/> or back, is this one.</summary>
        internal bool IsAlong(Vector2 p, Vector2 way)
        {
            if (_places is null)
            {
                _places = [];
                for (int i = 0; i + 1 < Points.Count; i++)
                {
                    var key = ((int)Points[i].X / Place, (int)Points[i].Y / Place);
                    if (!_places.TryGetValue(key, out var list)) _places[key] = list = [];
                    list.Add(i);
                }
            }
            float reach = MathF.Max(4, 0.8f * Half);
            var (px, pz) = ((int)p.X / Place, (int)p.Y / Place);
            for (int z = pz - 1; z <= pz + 1; z++)
                for (int x = px - 1; x <= px + 1; x++)
                    foreach (int i in _places.GetValueOrDefault((x, z)) ?? [])
                    {
                        Vector2 a = Points[i], along = Points[i + 1] - a;
                        if (along.LengthSquared() < 1e-4f) continue;
                        along = Vector2.Normalize(along);
                        var to = p - a;
                        if (MathF.Abs(Vector2.Dot(to, along)) <= 4 && MathF.Abs(to.X * along.Y - to.Y * along.X) <= reach
                            && MathF.Abs(Vector2.Dot(along, way)) >= SameWay) return true;
                    }
            return false;
        }

        /// <summary>The way the road goes at one of its points.</summary>
        internal Vector2 WayAt(int i) => Vector2.Normalize(Points[Math.Min(i + 1, Points.Count - 1)] - Points[Math.Max(i - 1, 0)]);

        /// <summary>
        /// The parts of the road that don't run along one of <paramref name="others"/> inside the area, and aren't one of its
        /// <paramref name="paved"/> points there.
        /// </summary>
        internal IEnumerable<List<Vector2>> Without(List<Line> others, HashSet<int> paved, MountainRange.Outline outline)
        {
            var part = new List<Vector2>();
            var shared = new List<Vector2>();
            bool isPaved = false;
            for (int i = 0; i < Points.Count; i++)
            {
                if (IsInside(outline, Points[i]) && (paved.Contains(i) || others.Any(o => o.IsAlong(Points[i], WayAt(i)))))
                {
                    isPaved |= paved.Contains(i);
                    shared.Add(Points[i]);
                    continue;
                }
                if (shared.Count > 0)
                {
                    // A crossing at a slant is shared for a few metres only.
                    if (!isPaved && 4 * shared.Count <= 4 * Half + 8) part.AddRange(shared);
                    else
                    {
                        if (part.Count >= 3) yield return part;
                        part = [];
                    }
                    shared = [];
                    isPaved = false;
                }
                part.Add(Points[i]);
            }
            if (part.Count >= 3) yield return part;
        }
    }

    private static Line? Follow(Grid<byte> paint, RoadMiddle middle, Vector2 start, Vector2 way, MountainRange.Outline outline, CancellationToken cancel)
    {
        List<float> widths = [], shouldered = [];
        var ahead = Walk(paint, middle, start, way, outline, null, widths, shouldered, cancel);
        var back = Walk(paint, middle, start, -way, outline, ahead, widths, shouldered, cancel);
        // Wide gravel all along belongs to the road. Beside only a part of it, it is a side road.
        if (widths.Count == 0) widths = shouldered;
        back.Reverse();
        List<Vector2> all = [.. back, start, .. ahead];
        if (all.Count < 8) return null;
        widths.Sort();
        // Without a width it is wider than can be measured.
        return new(Spaced(all), widths.Count == 0 ? RoadMiddle.Most : widths[widths.Count / 2], middle.AsphaltOnly ? RoadType.Asphalt : RoadType.Gravel);
    }

    /// <summary>Points 4 m apart along the line, with its last point.</summary>
    private static List<Vector2> Spaced(List<Vector2> points)
    {
        var spaced = new List<Vector2> { points[0] };
        float left = RoadOp.SampleSpacing;
        for (int i = 1; i < points.Count; i++)
        {
            Vector2 from = points[i - 1], to = points[i];
            for (float length = Vector2.Distance(from, to); length >= left; length = Vector2.Distance(from, to))
            {
                from = Vector2.Lerp(from, to, left / length);
                spaced.Add(from);
                left = RoadOp.SampleSpacing;
            }
            left -= Vector2.Distance(from, to);
        }
        if (Vector2.Distance(spaced[^1], points[^1]) > 1) spaced.Add(points[^1]);
        return spaced;
    }

    /// <summary>
    /// Follows the middle of the road until it ends, joins another road or is <see cref="Outside"/> m outside the area. Past side
    /// roads and crossings it goes straight on.
    /// </summary>
    /// <param name="before">The way already followed in the other direction, to stop on a ring road.</param>
    /// <param name="widths">Gets half the road's width at each step where it can be measured.</param>
    /// <param name="shouldered">The same where asphalt has wide gravel beside it.</param>
    private static List<Vector2> Walk(Grid<byte> paint, RoadMiddle middle, Vector2 start, Vector2 way, MountainRange.Outline outline, List<Vector2>? before,
        List<float> widths, List<float> shouldered, CancellationToken cancel)
    {
        const float step = 2;
        // How far back a turn is measured, in steps.
        const int turn = 12;
        var points = new List<Vector2>();
        var ways = new List<Vector2> { way };
        var passed = new HashSet<(int X, int Z, int Way)>();
        if (before is not null)
            for (int i = 10; i + 1 < before.Count; i++) passed.Add(Passed(before[i], before[i] - before[i + 1]));
        var p = start;
        float half = middle.Room(p), outside = 0;
        int straight = 0;
        var pinned = way;
        while (outside < Outside)
        {
            cancel.ThrowIfCancellationRequested();
            // Both sides open: a crossing, or the end at another road. Only straight on is this road.
            if (straight == 0 && middle.Sides(p, way, 3 * half + 6) is var (left, right) && Math.Min(left, right) > 2.2f * half + 2)
            {
                pinned = ways[Math.Max(0, ways.Count - 6)];
                straight = (int)(4 * half / step) + 4;
            }
            if (straight > 0) straight--;
            if (middle.Next(p, straight > 0 ? pinned : way, half, straight > 0 ? 12 : 54) is not { } next) break;
            var moved = middle.Recentre(p + next * step, next, half);
            if (middle.Room(moved) < 0.4f * half) break;
            var went = moved - p;
            if (went.LengthSquared() > 0.25f) way = Vector2.Normalize(way * 0.4f + Vector2.Normalize(went) * 0.6f);
            p = moved;
            points.Add(p);
            ways.Add(way);
            if (points.Count > turn && JoinsAnother(middle, p, way, ways[^turn], half, turn * step))
            {
                points.RemoveRange(points.Count - turn, turn);
                break;
            }
            if (points.Count > 10 && !passed.Add(Passed(points[^10], points[^9] - points[^10])) && points.Count > 40
                && Repeats(points, before, half)) break;
            outside = IsInside(outline, p) ? 0 : outside + step;

            var (l, r) = middle.Sides(p, way, 14);
            if (l < 14 && r < 14)
            {
                // The half-width that the middle is measured on grows and shrinks slowly with the road.
                half = Math.Clamp(half * 0.9f + (l + r) / 2 * 0.1f, 1, 12);
                var (wideL, wideR) = RoadMiddle.PaintedSides(paint, p, way, 14);
                (wideL < l + 2.5f && wideR < r + 2.5f ? widths : shouldered).Add((wideL + wideR) / 2);
            }
        }
        return points;

        static (int, int, int) Passed(Vector2 at, Vector2 way) =>
            ((int)at.X / 4, (int)at.Y / 4, (int)MathF.Round((MathF.Atan2(way.Y, way.X) + MathF.PI) / (MathF.PI / 4)) % 8);
    }

    /// <summary>Whether the walk has come back to where it was before, in the same direction, as on a ring road.</summary>
    private static bool Repeats(List<Vector2> points, List<Vector2>? before, float half)
    {
        Vector2 p = points[^1], way = Vector2.Normalize(p - points[^4]);
        for (int i = 3; i < points.Count - 30; i++)
            if (Vector2.Distance(points[i], p) < half && Vector2.Dot(Vector2.Normalize(points[i] - points[i - 3]), way) > SameWay) return true;
        for (int i = 3; i < (before?.Count ?? 0); i++)
            if (Vector2.Distance(before![i], p) < half && Vector2.Dot(Vector2.Normalize(before[i - 3] - before[i]), way) > SameWay) return true;
        return false;
    }

    /// <summary>
    /// Whether the last turn led onto another road. That one goes on behind the turn too, where a bend of the same road doesn't.
    /// </summary>
    private static bool JoinsAnother(RoadMiddle middle, Vector2 p, Vector2 way, Vector2 before, float half, float turned)
    {
        if (Vector2.Dot(way, before) > 0.9f) return false;
        float far = turned + 2.5f * half + 6;
        for (float back = turned; back <= far; back += 2)
            if (middle.Room(p - way * back) < 0.4f * half) return false;
        return true;
    }
}

/// <summary>How far each place on a road is from the road's edge, worked out where it is asked for. The middle has the most room.</summary>
internal sealed class RoadMiddle(Grid<byte> paint, bool asphaltOnly)
{
    private const int Tile = 32, Shift = 5;

    /// <summary>The most room that is measured, in metres.</summary>
    internal const int Most = 14;

    private readonly Dictionary<(int X, int Z), float[]> _tiles = [];

    internal bool AsphaltOnly => asphaltOnly;

    internal static byte At(Grid<byte> paint, Vector2 p)
    {
        int x = (int)MathF.Floor(p.X), z = (int)MathF.Floor(p.Y);
        return paint.Contains(x, z) ? paint[x, z] : (byte)0;
    }

    private bool IsRoad(int x, int z) => paint.Contains(x, z) && (asphaltOnly ? paint[x, z] == (byte)RoadType.Asphalt : RoadPaint.IsRoad(paint[x, z]));

    private float Cell(int x, int z)
    {
        if (!IsRoad(x, z)) return 0;
        var key = (x >> Shift, z >> Shift);
        if (!_tiles.TryGetValue(key, out var cells)) Array.Fill(_tiles[key] = cells = new float[Tile * Tile], -1);
        ref float room = ref cells[(x & (Tile - 1)) + (z & (Tile - 1)) * Tile];
        return room >= 0 ? room : room = Measure(x, z);
    }

    private float Measure(int x, int z)
    {
        int best = Most * Most;
        for (int ring = 1; ring * ring < best; ring++)
            for (int i = -ring; i <= ring; i++)
            {
                int distance = ring * ring + i * i;
                if (distance < best && (!IsRoad(x + i, z - ring) || !IsRoad(x + i, z + ring) || !IsRoad(x - ring, z + i) || !IsRoad(x + ring, z + i)))
                    best = distance;
            }
        return MathF.Sqrt(best) - 0.5f;
    }

    /// <summary>The distance to the road's edge, between the cells' middles. 0 beside the road.</summary>
    internal float Room(Vector2 p)
    {
        float fx = p.X - 0.5f, fz = p.Y - 0.5f;
        int x = (int)MathF.Floor(fx), z = (int)MathF.Floor(fz);
        (fx, fz) = (fx - x, fz - z);
        return (Cell(x, z) * (1 - fx) + Cell(x + 1, z) * fx) * (1 - fz) + (Cell(x, z + 1) * (1 - fx) + Cell(x + 1, z + 1) * fx) * fz;
    }

    /// <summary>Goes from a cell of the road to the middle of it.</summary>
    internal Vector2? Climb(Vector2 from)
    {
        var (x, z) = ((int)from.X, (int)from.Y);
        if (!IsRoad(x, z)) return null;
        for (int i = 0; i < 2 * Most; i++)
        {
            var (bx, bz) = (x, z);
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (Cell(x + dx, z + dz) > Cell(bx, bz) + 0.01f) (bx, bz) = (x + dx, z + dz);
            if ((bx, bz) == (x, z)) break;
            (x, z) = (bx, bz);
        }
        return new(x + 0.5f, z + 0.5f);
    }

    /// <summary>The way the road runs at a place in its middle.</summary>
    internal Vector2 Direction(Vector2 p)
    {
        float most = Room(p), best = -1;
        var found = Vector2.UnitX;
        for (int degrees = 0; degrees < 180; degrees += 4)
        {
            var way = Way(degrees);
            float score = 0;
            for (int d = 3; d <= 15; d += 3) score += Math.Min(most, Room(p + way * d)) + Math.Min(most, Room(p - way * d));
            if (score > best) (best, found) = (score, way);
        }
        return found;
    }

    /// <summary>The way on from a place, at most <paramref name="widest"/> degrees from <paramref name="way"/>, or null where the road ends.</summary>
    internal Vector2? Next(Vector2 p, Vector2 way, float half, int widest)
    {
        const int spread = 6;
        float best = 0;
        Vector2? found = null;
        for (int degrees = 0; degrees <= widest; degrees += spread)
            foreach (int side in degrees == 0 ? [1] : new[] { 1, -1 })
            {
                var turned = Way(side * degrees);
                var next = new Vector2(way.X * turned.X - way.Y * turned.Y, way.X * turned.Y + way.Y * turned.X);
                if (Room(p + next * 2) < 0.4f * half) continue;
                // Turning costs a little, so that it goes straight on where a crossing gives room on all sides.
                float score = half * (1 - 0.006f * degrees);
                for (int d = 3; d <= 12; d += 3) score += Math.Min(half, Room(p + next * d));
                if (score > best) (best, found) = (score, next);
            }
        return found;
    }

    /// <summary>Moves a place across the road to its middle, if that is near.</summary>
    internal Vector2 Recentre(Vector2 p, Vector2 way, float half)
    {
        var across = new Vector2(-way.Y, way.X);
        float best = Math.Min(half, Room(p));
        var found = p;
        for (float aside = 0.5f; aside <= Math.Max(2, half / 2); aside += 0.5f)
            foreach (float side in new[] { aside, -aside })
                if (Math.Min(half, Room(p + across * side)) is var room && room > best + 0.05f) (best, found) = (room, p + across * side);
        return found;
    }

    /// <summary>How far the road reaches to the left and right of a place, up to <paramref name="most"/>.</summary>
    internal (float Left, float Right) Sides(Vector2 p, Vector2 way, float most) => Sides(p, way, most, IsRoad);

    /// <summary>The same for asphalt and gravel together.</summary>
    internal static (float Left, float Right) PaintedSides(Grid<byte> paint, Vector2 p, Vector2 way, float most) =>
        Sides(p, way, most, (x, z) => paint.Contains(x, z) && RoadPaint.IsRoad(paint[x, z]));

    private static (float Left, float Right) Sides(Vector2 p, Vector2 way, float most, Func<int, int, bool> isRoad)
    {
        var across = new Vector2(-way.Y, way.X);
        return (Reach(1), Reach(-1));

        float Reach(int side)
        {
            float reach = 0;
            for (; reach < most; reach += 0.25f)
            {
                var at = p + across * (side * reach);
                if (!isRoad((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y))) break;
            }
            return reach;
        }
    }

    private static Vector2 Way(int degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * (MathF.PI / 180));
        return new(cos, sin);
    }
}
