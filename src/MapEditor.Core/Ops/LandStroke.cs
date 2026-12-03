namespace MapEditor.Core.Ops;

/// <summary>A point in world metres, with Z measured from the south.</summary>
public readonly record struct LandPoint(int X, int Z)
{
    public LandPoint Clamp(int worldSize) => new(Math.Clamp(X, 0, worldSize), Math.Clamp(Z, 0, worldSize));
}

/// <summary>A closed outline that adds land or cuts water.</summary>
public sealed record LandStroke
{
    public LandStroke(bool cutsWater, IReadOnlyList<LandPoint>? points)
    {
        CutsWater = cutsWater;
        Points = Array.AsReadOnly(points?.ToArray() ?? []);
    }

    public bool CutsWater { get; }
    public IReadOnlyList<LandPoint> Points { get; }
    public int Order { get; init; }

    /// <summary>Fits a trace to the map and discards points less than eight metres apart.</summary>
    public static LandStroke? FromTrace(bool cutsWater, IEnumerable<LandPoint> trace, int worldSize)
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
        if (points.Count < 3) return null;
        var stroke = new LandStroke(cutsWater, points);
        // An outline that covers no cell centre would change nothing.
        return stroke.Spans(worldSize).Any() ? stroke : null;
    }

    /// <summary>The number of 32 m cells the outline fills on a world of <paramref name="worldSize"/> metres.</summary>
    public int CellCount(int worldSize) => Spans(worldSize).Sum(span => span.End - span.Start);

    internal void Rasterize(int worldSize, int width, bool[] land, sbyte[] forced)
    {
        foreach (var (z, start, end) in Spans(worldSize))
            for (int x = start; x < end; x++)
            {
                land[x + z * width] = !CutsWater;
                forced[x + z * width] = CutsWater ? (sbyte)-1 : (sbyte)0;
            }
    }

    /// <summary>The filled runs of cells, row by row, by the non-zero winding rule at cell centres.</summary>
    private IEnumerable<(int Z, int Start, int End)> Spans(int worldSize)
    {
        if (Points.Count < 3) yield break;
        var edges = Edges(Points.Select(point => point.Clamp(worldSize)).ToArray());
        if (edges.Count == 0) yield break;
        int cell = LandField.Cell, width = worldSize / cell;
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
