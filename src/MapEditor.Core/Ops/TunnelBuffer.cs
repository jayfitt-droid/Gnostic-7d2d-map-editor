using System.Numerics;
using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>What a town keeps off: the buffers of the tunnels, where nothing is built, and the ground in them that no bank or blend may change.</summary>
public sealed record TunnelRoom(IReadOnlyList<GridRect> Buffer, IReadOnlyList<GridRect> Ground)
{
    public static TunnelRoom None { get; } = new([], []);

    public static TunnelRoom Of(IReadOnlyList<PlacedTunnel>? tunnels) =>
        tunnels is not { Count: > 0 } ? None : new(TunnelBuffer.AreasOf(tunnels), TunnelBuffer.GroundOf(tunnels));
}

/// <summary>
/// The ground kept clear round a tunnel's approaches and pieces, plus <see cref="Margin"/> m on all sides.
/// </summary>
public static class TunnelBuffer
{
    /// <summary>Extra clearance added on all sides of the approaches and boxes, in metres.</summary>
    public const int Margin = 10;

    /// <summary>Tile size for packing cells into rectangles, in metres: fine enough to hug slanted tunnels closely.</summary>
    private const int Tile = 16, TileShift = 4;

    private sealed record OuterBox(GridRect Bounds);

    private static readonly ConditionalWeakTable<IReadOnlyList<GridRect>, OuterBox> Outer = new();
    private static readonly ConditionalWeakTable<PlacedTunnel, CachedAreas> Cache = new();

    private sealed class CachedAreas
    {
        private byte[][]? _grounds;
        private GridRect[] _ground = [], _buffer = [];

        internal IReadOnlyList<GridRect> Of(PlacedTunnel tunnel, bool padded)
        {
            lock (this)
            {
                if (_grounds is null || !_grounds.SequenceEqual(tunnel.Grounds))
                {
                    var layout = new TunnelLayout(tunnel);
                    var areas = new List<GridRect>(layout.Boxes.Select(b => b.Cells));
                    // The first two records are those of the approaches.
                    foreach (var run in tunnel.Grounds.Take(2).SelectMany(GroundRecord.ReadRuns))
                        if (run.Kind is 4 or 6) areas.Add(new(run.X0, run.Z, run.X0 + run.Count, run.Z + 1));
                    _ground = Merge(areas);
                    _buffer = Pad(_ground);
                    _grounds = [.. tunnel.Grounds];
                }
                return padded ? _buffer : _ground;
            }
        }
    }

    /// <summary>The cached buffer rectangles. Take-down and undo can replace a tunnel's ground records.</summary>
    public static IReadOnlyList<GridRect> Of(PlacedTunnel tunnel) => Cache.GetOrCreateValue(tunnel).Of(tunnel, padded: true);

    /// <summary>The ground that a tunnel stands on or has changed: its pieces' boxes and its approaches, without the margin.</summary>
    internal static IReadOnlyList<GridRect> GroundOf(PlacedTunnel tunnel) => Cache.GetOrCreateValue(tunnel).Of(tunnel, padded: false);

    internal static IReadOnlyList<GridRect> GroundOf(IReadOnlyList<PlacedTunnel>? tunnels) =>
        tunnels is not { Count: > 0 } ? [] : [.. tunnels.SelectMany(GroundOf)];

    /// <summary>All buffer rectangles of <paramref name="tunnels"/>, or empty when there are none.</summary>
    public static IReadOnlyList<GridRect> AreasOf(IReadOnlyList<PlacedTunnel>? tunnels) =>
        tunnels is not { Count: > 0 } ? [] : [.. tunnels.SelectMany(Of)];

    /// <summary>Outer bounding box of <paramref name="rects"/>, cached per list.</summary>
    internal static GridRect BoundsOf(IReadOnlyList<GridRect> rects) =>
        rects.Count == 0 ? GridRect.Empty : Outer.GetValue(rects, static list =>
        {
            var bounds = GridRect.Empty;
            foreach (var r in list) bounds = bounds.Union(r);
            return new OuterBox(bounds);
        }).Bounds;

    public static bool Overlaps(PlacedTunnel tunnel, GridRect area) => Overlaps(Of(tunnel), area);

    public static bool Overlaps(IReadOnlyList<PlacedTunnel>? tunnels, GridRect area)
    {
        if (tunnels is not { Count: > 0 } || area.IsEmpty) return false;
        foreach (var tunnel in tunnels)
            if (Overlaps(Of(tunnel), area)) return true;
        return false;
    }

    internal static bool Overlaps(IReadOnlyList<GridRect> buffer, GridRect area)
    {
        if (buffer.Count == 0 || area.IsEmpty || !GroupGroundEdit.Overlaps(BoundsOf(buffer), area)) return false;
        for (int i = 0; i < buffer.Count; i++)
            if (GroupGroundEdit.Overlaps(buffer[i], area)) return true;
        return false;
    }

    internal static bool Overlaps(IReadOnlyList<GridRect> a, IReadOnlyList<GridRect> b)
    {
        if (a.Count == 0 || b.Count == 0 || !GroupGroundEdit.Overlaps(BoundsOf(a), BoundsOf(b))) return false;
        for (int i = 0; i < a.Count; i++)
        {
            var r = a[i];
            if (!GroupGroundEdit.Overlaps(r, BoundsOf(b))) continue;
            for (int j = 0; j < b.Count; j++)
                if (GroupGroundEdit.Overlaps(r, b[j])) return true;
        }
        return false;
    }

    internal static bool Overlaps(IReadOnlyList<PlacedTunnel>? tunnels, PlacedGroupSites.Site site, int blend)
    {
        if (tunnels is not { Count: > 0 }) return false;
        foreach (var tunnel in tunnels)
            if (Overlaps(Of(tunnel), site, blend)) return true;
        return false;
    }

    internal static bool Overlaps(IReadOnlyList<GridRect> buffer, PlacedGroupSites.Site site, int blend)
    {
        if (buffer.Count == 0 || !GroupGroundEdit.Overlaps(BoundsOf(buffer), site.BandBounds(blend))) return false;
        for (int i = 0; i < buffer.Count; i++)
            if (site.BandOverlaps(buffer[i], blend)) return true;
        return false;
    }

    internal static bool Contains(IReadOnlyList<GridRect> buffer, int x, int z)
    {
        if (buffer.Count == 0 || !BoundsOf(buffer).Contains(x, z)) return false;
        for (int i = 0; i < buffer.Count; i++)
            if (buffer[i].Contains(x, z)) return true;
        return false;
    }

    /// <summary>The square of the distance from <paramref name="cells"/> to the nearest of <paramref name="ground"/>.</summary>
    internal static long DistanceSquared(IReadOnlyList<GridRect> ground, GridRect cells)
    {
        long nearest = long.MaxValue;
        foreach (var rect in ground)
        {
            long dx = Math.Max(0, Math.Max(rect.X0 - cells.X1 + 1, cells.X0 - rect.X1 + 1));
            long dz = Math.Max(0, Math.Max(rect.Z0 - cells.Z1 + 1, cells.Z0 - rect.Z1 + 1));
            nearest = Math.Min(nearest, dx * dx + dz * dz);
        }
        return nearest;
    }

    internal static bool MeetsBlend(IReadOnlyList<GridRect> ground, GridRect cells, int blend) =>
        DistanceSquared(ground, cells) < blend * blend;

    internal static GridRect Expand(GridRect area, int by) =>
        new(area.X0 - by, area.Z0 - by, area.X1 + by, area.Z1 + by);

    /// <param name="fromKeptRoad">
    /// The road goes on from a kept road at the edge of a Keep area. If that comes out of a tunnel, the new one starts in its buffer,
    /// and only counts where it comes back after leaving that. It has to leave soon, and not over the tunnel.
    /// </param>
    /// <param name="toKeptRoad">The same for its other end.</param>
    internal static bool CrossesRoad(IReadOnlyList<PlacedTunnel>? tunnels, IReadOnlyList<Vector2> line, float radius, bool fromKeptRoad, bool toKeptRoad)
    {
        foreach (var tunnel in tunnels ?? [])
        {
            var points = Metres(line).ToList();
            var buffer = Of(tunnel);
            bool InBuffer(Vector2 p) => Overlaps(buffer, Around(p, radius));
            if (!points.Any(InBuffer)) continue;
            List<GridRect>? ground = null;
            if (fromKeptRoad && !Leaves()) return true;
            points.Reverse();
            if (toKeptRoad && !Leaves()) return true;
            if (points.Any(InBuffer)) return true;

            // Takes off the stretch that goes out of the buffer.
            bool Leaves()
            {
                // The road goes straight on for the first metres, where it can still lie on the end of the cutting.
                const int start = 3, longest = 60;
                int count = points.TakeWhile(InBuffer).Count();
                if (count == 0) return true;
                ground ??= [.. TunnelCutting.WithRoadsOut(tunnel)];
                var way = points.Take(count).Where(p => Vector2.Distance(p, points[0]) > start).ToList();
                if (way.Count > longest || way.Any(p => ground.Any(r => r.Contains((int)p.X, (int)p.Y)))) return false;
                points.RemoveRange(0, count);
                return true;
            }
        }
        return false;
    }

    internal static bool CrossesRoad(IReadOnlyList<GridRect> buffer, IReadOnlyList<Vector2> line, float radius) =>
        buffer.Count > 0 && Metres(line).Any(p => Overlaps(buffer, Around(p, radius)));

    private static GridRect Around(Vector2 p, float radius) => new((int)MathF.Floor(p.X - radius), (int)MathF.Floor(p.Y - radius),
        (int)MathF.Ceiling(p.X + radius), (int)MathF.Ceiling(p.Y + radius));

    /// <summary>A point for each metre along a road.</summary>
    internal static IEnumerable<Vector2> Metres(IReadOnlyList<Vector2> line)
    {
        for (int i = 1; i < line.Count; i++)
        {
            Vector2 a = line[i - 1], b = line[i];
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(a, b)));
            for (int s = 0; s <= steps; s++) yield return Vector2.Lerp(a, b, (float)s / steps);
        }
    }

    /// <summary>Whether a standing tunnel lies along the planned road <paramref name="road"/>.</summary>
    internal static bool IsSameRoad(TunnelField road, TunnelLayout standing)
    {
        var line = standing.Field.Line;
        double mid = (standing.Tunnel.Start.Along + standing.Tunnel.End.Along) / 2;
        foreach (double along in new[] { standing.Tunnel.Start.Along, mid, standing.Tunnel.End.Along })
        {
            var (x, z, floor) = line.At(along);
            if (!road.TryGet((int)Math.Floor(x), (int)Math.Floor(z), out var cell) || cell.Offset > 1.5 || cell.Beyond > 0
                || Math.Abs(cell.Floor - floor) > 1) return false;
        }
        return true;
    }

    internal static GridRect[] Planned(TunnelLayout layout, IEnumerable<(int X, int Z, ushort Height)> approaches) =>
        Pad(layout.Boxes.Select(b => b.Cells).Concat(approaches.Select(c => new GridRect(c.X, c.Z, c.X + 1, c.Z + 1))));

    /// <summary>The ground of a planned tunnel, as <see cref="GroundOf(PlacedTunnel)"/> gives it once it is built.</summary>
    internal static GridRect[] PlannedGround(TunnelLayout layout, IEnumerable<(int X, int Z)> approaches) =>
        Merge([.. layout.Boxes.Select(b => b.Cells), .. approaches.Select(c => new GridRect(c.X, c.Z, c.X + 1, c.Z + 1))]);

    private static GridRect[] Pad(IEnumerable<GridRect> areas)
    {
        var tiles = new Dictionary<(int Tx, int Tz), GridRect>();
        foreach (var area in areas) AddRect(tiles, area);
        return Merge([.. tiles.Values.Select(Padded)]);
    }

    private static void AddRect(Dictionary<(int Tx, int Tz), GridRect> tiles, GridRect rect)
    {
        if (rect.IsEmpty) return;
        int tx0 = rect.X0 >> TileShift, tx1 = (rect.X1 - 1) >> TileShift;
        int tz0 = rect.Z0 >> TileShift, tz1 = (rect.Z1 - 1) >> TileShift;
        for (int tz = tz0; tz <= tz1; tz++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                var part = new GridRect(Math.Max(rect.X0, tx << TileShift), Math.Max(rect.Z0, tz << TileShift),
                    Math.Min(rect.X1, (tx + 1) << TileShift), Math.Min(rect.Z1, (tz + 1) << TileShift));
                var key = (tx, tz);
                tiles[key] = tiles.TryGetValue(key, out var had) ? had.Union(part) : part;
            }
    }

    private static GridRect[] Merge(List<GridRect> areas)
    {
        if (areas.Count <= 1) return [.. areas];

        // Merge horizontally adjacent/overlapping rects with identical Z bounds.
        areas.Sort((a, b) => a.Z0 != b.Z0 ? a.Z0.CompareTo(b.Z0) : a.Z1 != b.Z1 ? a.Z1.CompareTo(b.Z1) : a.X0.CompareTo(b.X0));
        var horizontal = new List<GridRect>(areas.Count);
        foreach (var r in areas)
        {
            if (horizontal.Count > 0 && horizontal[^1] is var last && last.Z0 == r.Z0 && last.Z1 == r.Z1 && r.X0 <= last.X1)
                horizontal[^1] = last with { X1 = Math.Max(last.X1, r.X1) };
            else horizontal.Add(r);
        }

        // Merge vertically adjacent/overlapping rects with identical X bounds.
        horizontal.Sort((a, b) => a.X0 != b.X0 ? a.X0.CompareTo(b.X0) : a.X1 != b.X1 ? a.X1.CompareTo(b.X1) : a.Z0.CompareTo(b.Z0));
        var merged = new List<GridRect>(horizontal.Count);
        foreach (var r in horizontal)
        {
            if (merged.Count > 0 && merged[^1] is var last && last.X0 == r.X0 && last.X1 == r.X1 && r.Z0 <= last.Z1)
                merged[^1] = last with { Z1 = Math.Max(last.Z1, r.Z1) };
            else merged.Add(r);
        }
        return [.. merged];
    }

    private static GridRect Padded(GridRect r) => new(r.X0 - Margin, r.Z0 - Margin, r.X1 + Margin, r.Z1 + Margin);
}
