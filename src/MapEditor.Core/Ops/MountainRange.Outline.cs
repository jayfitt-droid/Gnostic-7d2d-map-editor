using System.Numerics;
using MapEditor.Core.Edit;

namespace MapEditor.Core.Ops;

public static partial class MountainRange
{
    private const int ProfileStep = 8;
    private const int ProfileKnots = TileSize / ProfileStep + 3;
    private static readonly Vector4[] ProfileWeights = Enumerable.Range(0, ProfileStep).Select(i =>
    {
        float t = i / (float)ProfileStep, t2 = t * t, t3 = t2 * t;
        return new Vector4(-t + 2 * t2 - t3, 2 - 5 * t2 + 3 * t3,
            t + 4 * t2 - 3 * t3, -t2 + t3) * 0.5f;
    }).ToArray();

    private readonly record struct Edge(int Z0, int Z1, double X0, double Dx)
    {
        public double XAt(double z) => X0 + (z - Z0) * Dx;
    }

    private static bool IsCollinear(IReadOnlyList<(int X, int Z)> outline)
    {
        var a = outline[0];
        int second = 1;
        while (second < outline.Count && outline[second] == a) second++;
        if (second == outline.Count) return true;
        var b = outline[second];
        long dx = (long)b.X - a.X, dz = (long)b.Z - a.Z;
        for (int i = second + 1; i < outline.Count; i++)
            if (dx * ((long)outline[i].Z - a.Z) != dz * ((long)outline[i].X - a.X)) return false;
        return true;
    }

    private static DistanceTile[] Rasterize(IReadOnlyList<(int X, int Z)> outline, GridRect bounds,
        CancellationToken cancel)
    {
        var tiles = new Dictionary<(int X, int Z), float[]>();
        var edges = new List<Edge>(outline.Count);
        for (int i = 0; i < outline.Count; i++)
        {
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            if (a.Z == b.Z) continue;
            if (a.Z > b.Z) (a, b) = (b, a);
            edges.Add(new(a.Z, b.Z, a.X, ((double)b.X - a.X) / ((double)b.Z - a.Z)));
        }
        edges.Sort((a, b) => a.Z0.CompareTo(b.Z0));

        // Use half-open edges for the even-odd rule, so shared vertices are counted once.
        var active = new List<Edge>();
        var crossings = new List<double>();
        int next = 0;
        for (int z = bounds.Z0; z < bounds.Z1; z++)
        {
            cancel.ThrowIfCancellationRequested();
            active.RemoveAll(e => e.Z1 <= z);
            while (next < edges.Count && edges[next].Z0 <= z)
            {
                Edge edge = edges[next++];
                if (edge.Z1 > z) active.Add(edge);
            }
            crossings.Clear();
            foreach (var edge in active) crossings.Add(edge.XAt(z));
            crossings.Sort();
            for (int i = 0; i + 1 < crossings.Count; i += 2)
                Fill(z, (int)Math.Ceiling(crossings[i]), (int)Math.Floor(crossings[i + 1]), float.PositiveInfinity);
        }

        // Clear every cell the outline touches, even for shallow edges and self-crossings.
        for (int i = 0; i < outline.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var a = outline[i];
            var b = outline[(i + 1) % outline.Count];
            if (a.Z > b.Z) (a, b) = (b, a);
            if (a.Z == b.Z)
            {
                if (a.Z >= bounds.Z0 && a.Z < bounds.Z1) Fill(a.Z, Math.Min(a.X, b.X), Math.Max(a.X, b.X), 0);
                continue;
            }
            var edge = new Edge(a.Z, b.Z, a.X, ((double)b.X - a.X) / ((double)b.Z - a.Z));
            for (int z = Math.Max(bounds.Z0, a.Z); z <= Math.Min(bounds.Z1 - 1, b.Z); z++)
            {
                double left = edge.XAt(Math.Max(a.Z, z - 0.5)), right = edge.XAt(Math.Min(b.Z, z + 0.5));
                Fill(z, (int)Math.Ceiling(Math.Min(left, right) - 0.500000001),
                    (int)Math.Floor(Math.Max(left, right) + 0.500000001), 0);
            }
        }

        return tiles.Where(t => t.Value.AsSpan().ContainsAnyExcept(0f))
            .OrderBy(t => t.Key.Z).ThenBy(t => t.Key.X)
            .Select(t =>
            {
                int x = t.Key.X * TileSize, z = t.Key.Z * TileSize;
                var area = new GridRect(Math.Max(x, bounds.X0), Math.Max(z, bounds.Z0),
                    Math.Min(x + TileSize, bounds.X1), Math.Min(z + TileSize, bounds.Z1));
                return new DistanceTile(area, t.Value);
            }).ToArray();

        void Fill(int z, int first, int last, float value)
        {
            first = Math.Max(first, bounds.X0);
            last = Math.Min(last, bounds.X1 - 1);
            while (first <= last)
            {
                var key = TileKey(first, z);
                int end = Math.Min(last + 1, (key.X + 1) * TileSize);
                if (!tiles.TryGetValue(key, out var cells) && value != 0)
                    tiles.Add(key, cells = new float[TileCells]);
                cells?.AsSpan(TileIndex(first, z), end - first).Fill(value);
                first = end;
            }
        }
    }

    // The first pass measures horizontal distance to any exterior cell. The vertical pass
    // finds the lower envelope of those squared distances plus the squared row offset.
    private static bool MeasureDistance(DistanceTile[] tiles, GridRect bounds, CancellationToken cancel)
    {
        if (tiles.Length == 0) return false;
        var parallel = new ParallelOptions { CancellationToken = cancel };
        int interior = 0;
        Parallel.ForEach(tiles.GroupBy(t => t.Area.Z0 / TileSize), parallel, band =>
        {
            int count = MeasureRows(band.ToArray(), bounds);
            Interlocked.Add(ref interior, count);
        });
        if (interior < 4) return false;
        Parallel.ForEach(tiles.GroupBy(t => t.Area.X0 / TileSize), parallel, column =>
            MeasureColumns(column.ToArray(), bounds, cancel));
        return true;
    }

    private static int MeasureRows(DistanceTile[] tiles, GridRect bounds)
    {
        int interior = 0;
        for (int z = tiles[0].Area.Z0; z < tiles[0].Area.Z1; z++)
        {
            int outside = int.MinValue, previousEnd = bounds.X0;
            foreach (var (area, cells) in tiles)
            {
                // A gap between allocated tiles consists entirely of exterior cells.
                if (area.X0 > previousEnd) outside = area.X0 - 1;
                int start = TileIndex(area.X0, z) - area.X0;
                for (int x = area.X0; x < area.X1; x++)
                {
                    if (cells[start + x] == 0) outside = x;
                    else
                    {
                        interior++;
                        cells[start + x] = outside == int.MinValue ? float.PositiveInfinity : x - outside;
                    }
                }
                previousEnd = area.X1;
            }

            outside = int.MaxValue;
            int previousStart = bounds.X1;
            for (int i = tiles.Length - 1; i >= 0; i--)
            {
                var (area, cells) = tiles[i];
                if (area.X1 < previousStart) outside = area.X1;
                int start = TileIndex(area.X0, z) - area.X0;
                for (int x = area.X1 - 1; x >= area.X0; x--)
                {
                    if (cells[start + x] == 0) outside = x;
                    else if (outside != int.MaxValue) cells[start + x] = Math.Min(cells[start + x], outside - x);
                }
                previousStart = area.X0;
            }
        }
        return interior;
    }

    private static void MeasureColumns(DistanceTile[] tiles, GridRect bounds, CancellationToken cancel)
    {
        // Split at missing tiles. The first exterior row at either end of a run beats
        // every farther row across that gap, so the run only needs one row of padding.
        int capacity = tiles[^1].Area.Z1 - tiles[0].Area.Z0 + 2;
        var costs = new int[capacity];
        var sites = new int[capacity];
        var starts = new double[capacity];
        int fallback = Math.Max(bounds.X1 - bounds.X0, bounds.Z1 - bounds.Z0);
        for (int first = 0, last; first < tiles.Length; first = last)
        {
            last = first + 1;
            while (last < tiles.Length && tiles[last - 1].Area.Z1 == tiles[last].Area.Z0) last++;
            int z0 = tiles[first].Area.Z0, z1 = tiles[last - 1].Area.Z1;
            int length = z1 - z0 + 2;
            // A clipped map border does not create an extra outline edge.
            costs[0] = z0 == bounds.Z0 ? int.MaxValue : 0;
            costs[length - 1] = z1 == bounds.Z1 ? int.MaxValue : 0;

            for (int x = tiles[first].Area.X0; x < tiles[first].Area.X1; x++)
            {
                cancel.ThrowIfCancellationRequested();
                for (int i = first; i < last; i++)
                {
                    var (area, cells) = tiles[i];
                    int cell = TileIndex(x, area.Z0);
                    for (int z = area.Z0; z < area.Z1; z++, cell += TileSize)
                    {
                        float dx = cells[cell];
                        costs[z - z0 + 1] = float.IsPositiveInfinity(dx) ? int.MaxValue : (int)dx * (int)dx;
                    }
                }

                int count = BuildEnvelope(costs.AsSpan(0, length), sites, starts);
                int nearest = 0;
                for (int i = first; i < last; i++)
                {
                    var (area, cells) = tiles[i];
                    int cell = TileIndex(x, area.Z0);
                    for (int z = area.Z0; z < area.Z1; z++, cell += TileSize)
                    {
                        int row = z - z0 + 1;
                        if (costs[row] == 0) continue;
                        while (nearest + 1 < count && starts[nearest + 1] < row) nearest++;
                        int dy = row - sites[nearest];
                        cells[cell] = count == 0 ? fallback : MathF.Sqrt(costs[sites[nearest]] + dy * dy);
                    }
                }
            }
        }
    }

    private static int BuildEnvelope(ReadOnlySpan<int> costs, Span<int> sites, Span<double> starts)
    {
        int count = 0;
        for (int row = 0; row < costs.Length; row++)
        {
            if (costs[row] == int.MaxValue) continue;
            double start = double.NegativeInfinity;
            while (count > 0)
            {
                int previous = sites[count - 1];
                // Intersection of the two parabolas with the same curvature.
                start = (costs[row] - costs[previous]) / (2.0 * (row - previous)) + (row + previous) * 0.5;
                if (start > starts[count - 1]) break;
                count--;
            }
            sites[count] = row;
            starts[count++] = start;
        }
        return count;
    }

    // Filter the outline distance before applying the slope. The broad filter rounds the
    // creases where two edges are equidistant. The finer one keeps the foothills local.
    private static void BuildSlopeProfiles(Outline outline, CancellationToken cancel) =>
        Parallel.ForEach(outline.Tiles, new ParallelOptions { CancellationToken = cancel },
            tile => BuildSlopeProfile(outline, tile));

    private static void BuildSlopeProfile(Outline outline, DistanceTile tile)
    {
        const int reach = 16, size = ProfileKnots + reach * 2;
        int x0 = tile.Area.X0 / TileSize * TileSize - (reach + 1) * ProfileStep;
        int z0 = tile.Area.Z0 / TileSize * TileSize - (reach + 1) * ProfileStep;
        var bounds = outline.Bounds;
        Span<float> samples = stackalloc float[size * size];
        for (int j = 0; j < size; j++)
        {
            int z = Math.Clamp(z0 + j * ProfileStep, bounds.Z0, bounds.Z1 - 1);
            for (int i = 0; i < size; i++)
            {
                int x = Math.Clamp(x0 + i * ProfileStep, bounds.X0, bounds.X1 - 1);
                samples[j * size + i] = outline.TileIndices.TryGetValue(TileKey(x, z), out int index)
                    ? outline.Tiles[index].Cells[TileIndex(x, z)] : 0;
            }
        }

        // Store transposed results so the vertical filter can read contiguous columns.
        Span<float> fine = stackalloc float[size * ProfileKnots];
        Span<float> broad = stackalloc float[size * ProfileKnots];
        for (int i = 0; i < ProfileKnots; i++)
            for (int j = 0; j < size; j++)
            {
                int cell = j * size + i + reach;
                fine[i * size + j] = Blur(samples[cell - 2], samples[cell - 1], samples[cell], samples[cell + 1], samples[cell + 2]);
                broad[i * size + j] = BroadBlur(samples, cell, 4);
            }

        for (int i = 0; i < ProfileKnots; i++)
            for (int j = 0; j < ProfileKnots; j++)
            {
                int cell = i * size + j + reach;
                float local = Blur(fine[cell - 2], fine[cell - 1], fine[cell], fine[cell + 1], fine[cell + 2]);
                float smooth = BroadBlur(broad, cell, 4);
                float t = Math.Clamp((local - 14) / 95, 0, 1);
                tile.Profile[j * ProfileKnots + i] = float.Lerp(local, smooth, t * t * (3 - 2 * t));
            }
    }

    private static float BroadBlur(ReadOnlySpan<float> a, int i, int step) =>
        (a[i - 4 * step] + a[i + 4 * step] + 8 * (a[i - 3 * step] + a[i + 3 * step])
            + 28 * (a[i - 2 * step] + a[i + 2 * step]) + 56 * (a[i - step] + a[i + step]) + 70 * a[i]) / 256f;
}
