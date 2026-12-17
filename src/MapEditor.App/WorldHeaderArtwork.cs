using System.Windows;
using System.Windows.Media;

namespace MapEditor.App;

/// <summary>Fixed vector artwork for the World header.</summary>
public static class WorldHeaderArtwork
{
    public static Geometry Contours { get; } = BuildContours();

    private static Geometry BuildContours()
    {
        const int width = 300, height = 100, step = 4;
        var field = new double[width / step + 1, height / step + 1];
        for (int y = 0; y < field.GetLength(1); y++)
        for (int x = 0; x < field.GetLength(0); x++)
        {
            double u = x * step + 15 * Math.Sin(y * step / 29.0);
            double v = y * step + 10 * Math.Sin(x * step / 19.0);
            field[x, y] = Hill(u, v, 158, 49, 51, 40)
                + 0.8 * Hill(u, v, 265, 3, 55, 37)
                + 0.66 * Hill(u, v, 278, 102, 44, 30)
                + 0.57 * Hill(u, v, 84, 103, 55, 35);
        }

        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open())
        {
            for (int level = 1; level <= 21; level++)
            for (int y = 0; y < height / step; y++)
            for (int x = 0; x < width / step; x++)
            {
                var a = new Sample(new Point(x * step, y * step), field[x, y]);
                var b = new Sample(new Point((x + 1) * step, y * step), field[x + 1, y]);
                var c = new Sample(new Point((x + 1) * step, (y + 1) * step), field[x + 1, y + 1]);
                var d = new Sample(new Point(x * step, (y + 1) * step), field[x, y + 1]);
                double cutoff = level * 0.047;
                DrawTriangle(drawing, a, b, c, cutoff);
                DrawTriangle(drawing, a, c, d, cutoff);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static double Hill(double x, double y, double cx, double cy, double rx, double ry)
    {
        double dx = (x - cx) / rx;
        double dy = (y - cy) / ry;
        return Math.Exp(-dx * dx - dy * dy);
    }

    private static void DrawTriangle(StreamGeometryContext drawing, Sample a, Sample b, Sample c, double cutoff)
    {
        Span<Point> crossings = stackalloc Point[3];
        int count = 0;
        AddCrossing(a, b, cutoff, crossings, ref count);
        AddCrossing(b, c, cutoff, crossings, ref count);
        AddCrossing(c, a, cutoff, crossings, ref count);
        if (count != 2) return;

        drawing.BeginFigure(crossings[0], isFilled: false, isClosed: false);
        drawing.LineTo(crossings[1], isStroked: true, isSmoothJoin: false);
    }

    private static void AddCrossing(Sample start, Sample end, double cutoff, Span<Point> crossings, ref int count)
    {
        if ((start.Value < cutoff) == (end.Value < cutoff)) return;

        double fraction = (cutoff - start.Value) / (end.Value - start.Value);
        crossings[count++] = start.Position + fraction * (end.Position - start.Position);
    }

    private readonly record struct Sample(Point Position, double Value);
}
