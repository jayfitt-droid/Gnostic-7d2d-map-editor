namespace MapEditor.Core.Ops;

/// <summary>
/// A tunnel road's centreline, measured along its length. Only basic arithmetic and square roots, which give the same bits
/// on every PC: the prefab files depend on it.
/// </summary>
internal sealed class TunnelLine
{
    private readonly IReadOnlyList<TunnelPoint> _points;
    private readonly double[] _along;

    internal TunnelLine(IReadOnlyList<TunnelPoint> points)
    {
        _points = points;
        _along = new double[points.Count];
        for (int i = 1; i < points.Count; i++)
        {
            double dx = (double)points[i].X - points[i - 1].X, dz = (double)points[i].Z - points[i - 1].Z;
            _along[i] = _along[i - 1] + Math.Sqrt(dx * dx + dz * dz);
        }
    }

    internal double Length => _along[^1];
    internal int Segments => _points.Count - 1;
    internal TunnelPoint Point(int i) => _points[i];
    internal double Along(int i) => _along[i];

    /// <summary>The segment that holds a place on the line.</summary>
    internal int SegmentAt(double along)
    {
        int low = 0, high = Segments - 1;
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (_along[middle] <= along) low = middle;
            else high = middle - 1;
        }
        return low;
    }

    internal (double X, double Z, double Floor) At(double along)
    {
        int i = SegmentAt(along);
        double length = _along[i + 1] - _along[i];
        double t = length > 0 ? Math.Clamp((along - _along[i]) / length, 0, 1) : 0;
        var (a, b) = (_points[i], _points[i + 1]);
        return (a.X + ((double)b.X - a.X) * t, a.Z + ((double)b.Z - a.Z) * t, a.Floor + ((double)b.Floor - a.Floor) * t);
    }

    /// <summary>The part of the line between two places on it.</summary>
    internal TunnelLine Part(double from, double to)
    {
        from = Math.Clamp(from, 0, Length);
        to = Math.Clamp(to, from, Length);
        var points = new List<TunnelPoint> { PointAt(from) };
        for (int i = 0; i < _points.Count; i++)
            if (_along[i] > from + 0.01 && _along[i] < to - 0.01) points.Add(_points[i]);
        points.Add(PointAt(to));
        return new(points);

        TunnelPoint PointAt(double along)
        {
            var (x, z, floor) = At(along);
            return new((float)x, (float)z, (float)floor);
        }
    }

    /// <summary>The direction of a segment, as a unit vector.</summary>
    internal (double X, double Z) Direction(int segment)
    {
        double length = _along[segment + 1] - _along[segment];
        if (length <= 0) return (0, 1);
        var (a, b) = (_points[segment], _points[segment + 1]);
        return (((double)b.X - a.X) / length, ((double)b.Z - a.Z) / length);
    }
}

/// <summary>
/// A cell's place beside a <see cref="TunnelLine"/>: how far along it the nearest point is, how far away, and the road's height
/// there. <paramref name="Beyond"/> is how far past the line's end the cell lies, and 0 beside the line.
/// </summary>
internal readonly record struct TunnelCell(double Along, double Offset, double Floor, int Segment, double Beyond);

/// <summary>The nearest point of a line for each cell within reach. Cells can lie outside the world.</summary>
internal sealed class TunnelField
{
    /// <summary>The grid tunnels are cut on, in metres.</summary>
    internal const int Tile = 32;
    private const int TileShift = 5;

    // Long segments are searched in parts, so a diagonal one doesn't visit its whole bounding box.
    private const double Part = 16;

    private readonly Dictionary<(int Z, int X), (double DistanceSq, int Segment)[]> _tiles = [];

    internal TunnelField(TunnelLine line, double reach)
    {
        (Line, Reach) = (line, reach);
        double reachSq = reach * reach;
        for (int i = 0; i < line.Segments; i++)
        {
            var (a, b) = (line.Point(i), line.Point(i + 1));
            double dx = (double)b.X - a.X, dz = (double)b.Z - a.Z, lengthSq = dx * dx + dz * dz;
            if (lengthSq <= 0) continue;
            int parts = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(lengthSq) / Part));
            for (int part = 0; part < parts; part++)
            {
                double from = (double)part / parts, to = (part + 1.0) / parts;
                int x0 = Low(a.X + dx * from, a.X + dx * to), x1 = High(a.X + dx * from, a.X + dx * to);
                int z0 = Low(a.Z + dz * from, a.Z + dz * to), z1 = High(a.Z + dz * from, a.Z + dz * to);
                for (int tz = z0 >> TileShift; tz <= z1 >> TileShift; tz++)
                    for (int tx = x0 >> TileShift; tx <= x1 >> TileShift; tx++)
                    {
                        if (!_tiles.TryGetValue((tz, tx), out var cells))
                        {
                            _tiles[(tz, tx)] = cells = new (double, int)[Tile * Tile];
                            Array.Fill(cells, (double.PositiveInfinity, -1));
                        }
                        int ox = tx << TileShift, oz = tz << TileShift;
                        for (int z = Math.Max(z0, oz); z <= Math.Min(z1, oz + Tile - 1); z++)
                            for (int x = Math.Max(x0, ox); x <= Math.Min(x1, ox + Tile - 1); x++)
                            {
                                double px = x + 0.5 - a.X, pz = z + 0.5 - a.Z;
                                double t = Math.Clamp((px * dx + pz * dz) / lengthSq, 0, 1);
                                double ex = px - dx * t, ez = pz - dz * t, distanceSq = ex * ex + ez * ez;
                                ref var cell = ref cells[x - ox + (z - oz) * Tile];
                                if (distanceSq < cell.DistanceSq && distanceSq <= reachSq) cell = (distanceSq, i);
                            }
                    }
            }
        }

        int Low(double u, double v) => (int)Math.Floor(Math.Min(u, v) - reach);
        int High(double u, double v) => (int)Math.Floor(Math.Max(u, v) + reach);
    }

    internal TunnelLine Line { get; }
    internal double Reach { get; }

    internal bool TryGet(int x, int z, out TunnelCell cell)
    {
        cell = default;
        if (!_tiles.TryGetValue((z >> TileShift, x >> TileShift), out var cells)) return false;
        var (distanceSq, segment) = cells[(x & (Tile - 1)) + (z & (Tile - 1)) * Tile];
        if (segment < 0) return false;
        cell = Measure(x, z, segment, distanceSq);
        return true;
    }

    /// <summary>All cells within reach, tile by tile in a fixed order.</summary>
    internal IEnumerable<(int X, int Z, TunnelCell Cell)> Cells()
    {
        foreach (var (key, cells) in _tiles.OrderBy(t => t.Key))
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i].Segment < 0) continue;
                int x = (key.X << TileShift) + i % Tile, z = (key.Z << TileShift) + i / Tile;
                yield return (x, z, Measure(x, z, cells[i].Segment, cells[i].DistanceSq));
            }
    }

    private TunnelCell Measure(int x, int z, int segment, double distanceSq)
    {
        var (a, b) = (Line.Point(segment), Line.Point(segment + 1));
        double dx = (double)b.X - a.X, dz = (double)b.Z - a.Z, lengthSq = dx * dx + dz * dz;
        double place = ((x + 0.5 - a.X) * dx + (z + 0.5 - a.Z) * dz) / lengthSq, t = Math.Clamp(place, 0, 1);
        double length = Line.Along(segment + 1) - Line.Along(segment);
        double beyond = segment == 0 && place < 0 ? -place * length
            : segment == Line.Segments - 1 && place > 1 ? (place - 1) * length : 0;
        return new(Line.Along(segment) + length * t, Math.Sqrt(distanceSq), a.Floor + ((double)b.Floor - a.Floor) * t, segment, beyond);
    }
}
