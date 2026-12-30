namespace MapEditor.Core.Ops;

/// <summary>A point in world metres, with Z measured from the south.</summary>
public readonly record struct LandPoint(int X, int Z)
{
    public LandPoint Clamp(int worldSize) => new(Math.Clamp(X, 0, worldSize), Math.Clamp(Z, 0, worldSize));
}

/// <summary>A closed outline or a round brush path that adds land or cuts water.</summary>
public sealed record LandStroke
{
    public const int MinBrushRadius = 16, MaxBrushRadius = 512;

    public LandStroke(bool cutsWater, IReadOnlyList<LandPoint>? points)
    {
        CutsWater = cutsWater;
        Points = Array.AsReadOnly(points?.ToArray() ?? []);
    }

    public bool CutsWater { get; }
    public IReadOnlyList<LandPoint> Points { get; }
    public int Order { get; init; }
    /// <summary>The brush radius in metres. Zero means a closed outline.</summary>
    public int Radius { get; init; }

    /// <summary>Fits a trace to the map and discards points less than eight metres apart.</summary>
    public static LandStroke? FromTrace(bool cutsWater, IEnumerable<LandPoint> trace, int worldSize)
    {
        var points = Thin(trace, worldSize);
        if (points.Count < 3) return null;
        var stroke = new LandStroke(cutsWater, points);
        // An outline that covers no cell centre would change nothing.
        return stroke.Spans(worldSize).Any() ? stroke : null;
    }

    /// <summary>The points of a trace, fitted to the map and at least eight metres apart.</summary>
    internal static List<LandPoint> Thin(IEnumerable<LandPoint> trace, int worldSize)
    {
        var points = new List<LandPoint>();
        foreach (var raw in trace)
        {
            var point = raw.Clamp(worldSize);
            if (points.Count > 0)
            {
                double dx = (double)point.X - points[^1].X, dz = (double)point.Z - points[^1].Z;
                if (dx * dx + dz * dz < 8 * 8) continue;
            }
            points.Add(point);
        }
        return points;
    }

    /// <summary>Fits a brush path to the map, thinning its points while keeping both ends.</summary>
    public static LandStroke? FromBrush(bool erase, IEnumerable<LandPoint> path, int radius, int worldSize)
    {
        radius = Math.Clamp(radius, MinBrushRadius, MaxBrushRadius);
        double spacing = Math.Max(4, radius / 4.0);
        var points = new List<LandPoint>();
        LandPoint last = default;
        foreach (var raw in path)
        {
            last = raw.Clamp(worldSize);
            if (points.Count > 0)
            {
                double dx = (double)last.X - points[^1].X, dz = (double)last.Z - points[^1].Z;
                if (dx * dx + dz * dz < spacing * spacing) continue;
            }
            points.Add(last);
        }
        if (points.Count == 0) return null;
        if (last != points[^1]) points.Add(last);
        var stroke = new LandStroke(erase, points) { Radius = radius };
        return stroke.BrushCells(worldSize).Any() ? stroke : null;
    }

    /// <summary>
    /// The number of 32 m cells the stroke fills on a world of <paramref name="worldSize"/> metres, counting no further
    /// than <paramref name="limit"/>.
    /// </summary>
    public int CellCount(int worldSize, int limit = int.MaxValue)
    {
        int count = 0;
        var seen = new bool[(worldSize / LandField.Cell) * (worldSize / LandField.Cell)];
        foreach (int cell in Cells(worldSize))
        {
            if (seen[cell]) continue;
            seen[cell] = true;
            if (++count >= limit) break;
        }
        return count;
    }

    /// <summary>True when any cell the stroke paints is land in <paramref name="field"/>, the drawing's land after cleanup.</summary>
    public bool KeepsLand(LandField field) =>
        Cells(field.WorldSize).Any(cell => field.IsLandCell(cell % field.Width, cell / field.Width));

    private IEnumerable<int> Cells(int worldSize)
    {
        if (Radius > 0) return BrushCells(worldSize);
        int width = worldSize / LandField.Cell;
        return Spans(worldSize).SelectMany(span => Enumerable.Range(span.Start, span.End - span.Start).Select(x => x + span.Z * width));
    }

    internal void Rasterize(int worldSize, int width, bool[] land, sbyte[] forced)
    {
        if (Radius > 0)
        {
            foreach (int cell in BrushCells(worldSize))
                Paint(cell);
            return;
        }

        foreach (var (z, start, end) in Spans(worldSize))
            for (int x = start; x < end; x++)
                Paint(x + z * width);

        void Paint(int cell)
        {
            land[cell] = !CutsWater;
            forced[cell] = CutsWater ? (sbyte)-1 : (sbyte)0;
        }
    }

    private IEnumerable<int> BrushCells(int worldSize)
    {
        if (Points.Count == 0) yield break;
        int cell = LandField.Cell, width = worldSize / cell;
        double radiusSquared = (double)Radius * Radius;
        var a = Points[0].Clamp(worldSize);
        // A single point is a segment of zero length.
        for (int i = Points.Count == 1 ? 0 : 1; i < Points.Count; i++)
        {
            var b = Points[i].Clamp(worldSize);
            double dx = (double)b.X - a.X, dz = (double)b.Z - a.Z;
            double lengthSquared = dx * dx + dz * dz;
            int firstRow = FirstCell(Math.Min(a.Z, b.Z) - (double)Radius);
            int lastRow = LastCell(Math.Max(a.Z, b.Z) + (double)Radius);
            for (int z = firstRow; z <= lastRow; z++)
            {
                double offsetZ = (z + 0.5) * cell - a.Z;
                // Only the part of the segment within one radius of this row can cover its cells.
                double t0 = dz == 0 ? 0 : Math.Clamp((offsetZ - Radius) / dz, 0, 1);
                double t1 = dz == 0 ? 1 : Math.Clamp((offsetZ + Radius) / dz, 0, 1);
                double x0 = a.X + t0 * dx, x1 = a.X + t1 * dx;
                int firstCol = FirstCell(Math.Min(x0, x1) - Radius);
                int lastCol = LastCell(Math.Max(x0, x1) + Radius);
                for (int x = firstCol; x <= lastCol; x++)
                {
                    double offsetX = (x + 0.5) * cell - a.X;
                    if (WithinRadius(offsetX, offsetZ, dx, dz, lengthSquared, radiusSquared))
                        yield return x + z * width;
                }
            }
            a = b;
        }

        int FirstCell(double metres) => Math.Max(0, (int)Math.Ceiling(metres / cell - 0.5));
        int LastCell(double metres) => Math.Min(width - 1, (int)Math.Floor(metres / cell - 0.5));
    }

    private static bool WithinRadius(double x, double z, double dx, double dz, double lengthSquared, double radiusSquared)
    {
        double projection = x * dx + z * dz;
        if (projection <= 0) return x * x + z * z <= radiusSquared;
        if (projection >= lengthSquared)
        {
            x -= dx;
            z -= dz;
            return x * x + z * z <= radiusSquared;
        }
        double cross = x * dz - z * dx;
        return cross * cross <= radiusSquared * lengthSquared;
    }

    /// <summary>The filled runs of cells, row by row, by the non-zero winding rule at cell centres.</summary>
    private IEnumerable<(int Z, int Start, int End)> Spans(int worldSize) => Spans(Points, worldSize, LandField.Cell);

    /// <summary>The same for any closed outline and cell size.</summary>
    internal static IEnumerable<(int Z, int Start, int End)> Spans(IReadOnlyList<LandPoint> points, int worldSize, int cell)
    {
        if (points.Count < 3) yield break;
        var edges = Edges(points.Select(point => point.Clamp(worldSize)).ToArray());
        if (edges.Count == 0) yield break;
        int width = worldSize / cell;
        int firstRow = edges.Min(edge => edge.Low.Z) / cell;
        int endRow = Math.Min(width, (edges.Max(edge => edge.High.Z) + cell - 1) / cell);
        var crossings = new List<(double X, int Step)>();
        for (int z = firstRow; z < endRow; z++)
        {
            Crossings(edges, (z + 0.5) * cell, crossings);
            int winding = 0;
            for (int i = 0; i < crossings.Count - 1; i++)
            {
                winding += crossings[i].Step;
                if (winding == 0) continue;
                int start = Math.Max(0, (int)Math.Ceiling(crossings[i].X / cell - 0.5));
                int end = Math.Min(width, (int)Math.Ceiling(crossings[i + 1].X / cell - 0.5));
                if (start < end) yield return (z, start, end);
            }
        }
    }

    private readonly record struct Edge(LandPoint Low, LandPoint High, int Step)
    {
        public double At(double z) =>
            (Low.X * (High.Z - z) + High.X * (z - Low.Z)) / ((double)High.Z - Low.Z);
    }

    private static List<Edge> Edges(IReadOnlyList<LandPoint> points)
    {
        var edges = new List<Edge>();
        var a = points[^1];
        foreach (var b in points)
        {
            if (a.Z < b.Z) edges.Add(new(a, b, 1));
            if (a.Z > b.Z) edges.Add(new(b, a, -1));
            a = b;
        }
        return edges;
    }

    private static void Crossings(List<Edge> edges, double z, List<(double X, int Step)> crossings)
    {
        crossings.Clear();
        foreach (var edge in edges)
            if (z >= edge.Low.Z && z < edge.High.Z)
                crossings.Add((edge.At(z), edge.Step));
        crossings.Sort((a, b) => a.X.CompareTo(b.X));
    }
}
