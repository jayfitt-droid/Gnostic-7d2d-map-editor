using System.Numerics;
using MapEditor.Core.Edit;

namespace MapEditor.Core.Ops;

/// <summary>
/// A tunnel seen from above, in grid metres: the road between its two openings and the portals, for the map and for clicks.
/// The road ends at the portals, so on a slanted road one edge is longer at an opening than the other.
/// </summary>
public sealed class TunnelOutline
{
    /// <summary>The portal's wall is two blocks deep, with the opening's plane in the middle.</summary>
    private const float WallReach = 1;

    /// <summary>A click this close to the middle of the road counts, in screen DIPs, as for the ramps of a bridge.</summary>
    private const double GrabDips = 4;

    private readonly float _half;

    public TunnelOutline(PlacedTunnel tunnel)
    {
        Tunnel = tunnel;
        _half = tunnel.Width / 2;
        var line = new TunnelLine(tunnel.Line);
        Middle = Points(line.Part(tunnel.Start.Along, tunnel.End.Along));
        var (left, right) = (Edge(line, tunnel, _half), Edge(line, tunnel, -_half));
        (Left, Right) = (left, right);
        StartPortal = Portal(tunnel.Start, left[0], right[0]);
        EndPortal = Portal(tunnel.End, left[^1], right[^1]);
        double half = (tunnel.Start.Along + (double)tunnel.End.Along) / 2;
        var (x, z, _) = line.At(half);
        var (dx, dz) = line.Direction(line.SegmentAt(half));
        MiddleOfRoad = (new((float)x, (float)z), new((float)-dz, (float)dx));
        MaxSlope = SteepestPart(line.Part(tunnel.Start.Along, tunnel.End.Along));

        Vector2[] all = [.. left, .. right, StartPortal.From, StartPortal.To, EndPortal.From, EndPortal.To];
        var (low, high) = (all.Aggregate(Vector2.Min), all.Aggregate(Vector2.Max));
        Bounds = new((int)MathF.Floor(low.X), (int)MathF.Floor(low.Y), (int)MathF.Ceiling(high.X), (int)MathF.Ceiling(high.Y));
    }

    public PlacedTunnel Tunnel { get; }

    /// <summary>The middle of the road, from the start's opening to the end's.</summary>
    public IReadOnlyList<Vector2> Middle { get; }

    /// <summary>The road's edge on the left when you go from the start to the end, between the two openings.</summary>
    public IReadOnlyList<Vector2> Left { get; }

    public IReadOnlyList<Vector2> Right { get; }

    /// <summary>The portal's wall at the start: a line along the map grid, from the lower to the higher coordinate.</summary>
    public (Vector2 From, Vector2 To) StartPortal { get; }

    public (Vector2 From, Vector2 To) EndPortal { get; }

    /// <summary>The point halfway through, and the way from there to the left edge as a unit vector.</summary>
    public (Vector2 At, Vector2 Left) MiddleOfRoad { get; }

    /// <summary>The steepest part of the road between the openings, in metres per metre.</summary>
    public float MaxSlope { get; }

    public GridRect Bounds { get; }

    /// <summary>Whether a grid point is on the road between the openings, or on the wall of a portal.</summary>
    public bool Contains(Vector2 point) =>
        Near(point, WallReach) && (DistanceToPortals(point) <= WallReach || OnRoad(point));

    /// <summary>
    /// Whether a point is close enough to a tunnel that is narrow on screen. <paramref name="scale"/> is the number of screen
    /// DIPs per grid metre.
    /// </summary>
    internal bool IsNearMiss(Vector2 point, double scale)
    {
        float grab = (float)(GrabDips / scale);
        if (!Near(point, grab)) return false;
        return grab > _half && Distance(Middle, point) <= grab || grab > WallReach && DistanceToPortals(point) <= grab;
    }

    private bool Near(Vector2 p, float reach) =>
        p.X >= Bounds.X0 - reach && p.X <= Bounds.X1 + reach && p.Y >= Bounds.Z0 - reach && p.Y <= Bounds.Z1 + reach;

    private float DistanceToPortals(Vector2 p) =>
        MathF.Min(Distance(StartPortal.From, StartPortal.To, p), Distance(EndPortal.From, EndPortal.To, p));

    private bool OnRoad(Vector2 p)
    {
        bool inside = false;
        int count = Left.Count + Right.Count;
        var a = Corner(count - 1);
        for (int i = 0; i < count; i++)
        {
            var b = Corner(i);
            if (a.Y > p.Y != b.Y > p.Y && p.X < a.X + (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y)) inside = !inside;
            a = b;
        }
        return inside;

        Vector2 Corner(int i) => i < Left.Count ? Left[i] : Right[count - 1 - i];
    }

    private static float Distance(IReadOnlyList<Vector2> line, Vector2 p)
    {
        float best = float.PositiveInfinity;
        for (int i = 1; i < line.Count; i++) best = MathF.Min(best, Distance(line[i - 1], line[i], p));
        return best;
    }

    private static float Distance(Vector2 a, Vector2 b, Vector2 p)
    {
        var way = b - a;
        float lengthSq = way.LengthSquared(), t = lengthSq > 0 ? Math.Clamp(Vector2.Dot(p - a, way) / lengthSq, 0, 1) : 0;
        return Vector2.Distance(p, a + way * t);
    }

    private static Vector2[] Points(TunnelLine line) =>
        [.. Enumerable.Range(0, line.Segments + 1).Select(i => new Vector2(line.Point(i).X, line.Point(i).Z))];

    private static (Vector2 From, Vector2 To) Portal(TunnelOpening opening, Vector2 left, Vector2 right)
    {
        var (a, b) = opening.AlongZ ? (left.X, right.X) : (left.Y, right.Y);
        float low = MathF.Min(a, b) - TunnelPortal.Jamb, high = MathF.Max(a, b) + TunnelPortal.Jamb;
        return opening.AlongZ ? (new(low, opening.At), new(high, opening.At)) : (new(opening.At, low), new(opening.At, high));
    }

    private static float SteepestPart(TunnelLine line)
    {
        // Where the line was cut at an opening, a very short segment gives no slope to trust.
        const double shortest = 1;
        double steepest = 0;
        for (int i = 0; i < line.Segments; i++)
        {
            double length = line.Along(i + 1) - line.Along(i);
            if (length >= shortest) steepest = Math.Max(steepest, Math.Abs((double)line.Point(i + 1).Floor - line.Point(i).Floor) / length);
        }
        return (float)steepest;
    }

    /// <summary>The line moved <paramref name="aside"/> metres to its left, and cut at the planes of the two openings.</summary>
    private static Vector2[] Edge(TunnelLine line, PlacedTunnel tunnel, double aside)
    {
        var places = new List<(Vector2 At, double Along)>();
        // Beside a slanted road the edge meets the plane before or after the middle does, also where the line ends at the opening.
        double extra = 2 * tunnel.Width;
        int[] segments = [.. Enumerable.Range(0, line.Segments).Where(i => line.Along(i + 1) > line.Along(i))];
        for (int k = 0; k <= segments.Length; k++)
        {
            var (inX, inZ) = line.Direction(segments[Math.Max(0, k - 1)]);
            var (outX, outZ) = line.Direction(segments[Math.Min(segments.Length - 1, k)]);
            // At a bend the edge's corner lies on the bisector, a little farther out than the road is wide.
            double share = aside / Math.Max(0.5, 1 + inX * outX + inZ * outZ);
            int i = k < segments.Length ? segments[k] : segments[^1] + 1;
            var p = line.Point(i);
            double x = p.X - (inZ + outZ) * share, z = p.Z + (inX + outX) * share, along = line.Along(i);
            if (k == 0) Put(x - outX * extra, z - outZ * extra, along - extra);
            Put(x, z, along);
            if (k == segments.Length) Put(x + inX * extra, z + inZ * extra, along + extra);
        }
        var (from, to) = (Cross(places, tunnel.Start), Cross(places, tunnel.End));
        return [from.At, .. places.Where(p => p.Along > from.Along + 0.01 && p.Along < to.Along - 0.01).Select(p => p.At), to.At];

        void Put(double x, double z, double along) => places.Add((new((float)x, (float)z), along));
    }

    /// <summary>Where an edge crosses the plane of an opening. A bent road can cross it again farther on, so the nearest place counts.</summary>
    private static (Vector2 At, double Along) Cross(List<(Vector2 At, double Along)> edge, TunnelOpening opening)
    {
        (Vector2 At, double Along)? best = null;
        for (int i = 1; i < edge.Count; i++)
        {
            var (a, b) = (edge[i - 1], edge[i]);
            float before = Off(a.At), after = Off(b.At);
            if (before > 0 == after > 0 && before != 0) continue;
            float t = before == after ? 0 : before / (before - after);
            double along = a.Along + (b.Along - a.Along) * t;
            if (best is null || Math.Abs(along - opening.Along) < Math.Abs(best.Value.Along - opening.Along))
                best = (Vector2.Lerp(a.At, b.At, t), along);
        }
        return best ?? edge.MinBy(p => Math.Abs(p.Along - opening.Along));

        float Off(Vector2 p) => (opening.AlongZ ? p.Y : p.X) - opening.At;
    }
}
