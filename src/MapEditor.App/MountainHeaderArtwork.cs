using System.Windows;
using System.Windows.Media;

namespace MapEditor.App;

/// <summary>Fixed wireframe ridges for the Mountain range panel header.</summary>
public static class MountainHeaderArtwork
{
    public static Geometry Ridges { get; } = BuildRidges();

    public static Geometry Dots { get; } = BuildDots();

    private static Geometry BuildRidges()
    {
        Point[] skyline =
        [
            new(0, 42), new(12, 43), new(25, 36), new(34, 39), new(48, 18),
            new(61, 36), new(69, 33), new(82, 18), new(91, 2), new(96, 6),
            new(105, 24), new(112, 34), new(128, 22), new(136, 32), new(144, 33),
            new(151, 39), new(163, 35), new(176, 39),
        ];

        const int ridgeCount = 25;
        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open())
        {
            for (int ridge = 0; ridge < ridgeCount; ridge++)
            {
                double depth = (double)ridge / (ridgeCount - 1);
                int segment = 0;
                for (int x = 0; x <= 176; x++)
                {
                    while (x > skyline[segment + 1].X) segment++;
                    Point start = skyline[segment], end = skyline[segment + 1];
                    double height = start.Y + (end.Y - start.Y) * (x - start.X) / (end.X - start.X);
                    double detail = Math.Sin(x * 0.57) * 0.7 + Math.Sin(x * 1.64) * 0.42;
                    double folds = Math.Sin(x * 0.12 + depth * 4) * 5;
                    var point = new Point(x, (height + detail) * (1 - depth) + 63 * depth + folds * depth * (1 - depth));
                    if (x == 0) drawing.BeginFigure(point, isFilled: false, isClosed: false);
                    else drawing.LineTo(point, isStroked: true, isSmoothJoin: false);
                }
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static Geometry BuildDots()
    {
        var geometry = new GeometryGroup();
        for (int y = 2; y < 39; y += 12)
        for (int x = 4; x < 176; x += 12)
            geometry.Children.Add(new EllipseGeometry(new Point(x, y), 0.48, 0.48));

        geometry.Freeze();
        return geometry;
    }
}
