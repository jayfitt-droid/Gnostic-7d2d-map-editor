using System.Windows;
using System.Windows.Media;
using MapEditor.App.Editing;

namespace MapEditor.App;

/// <summary>Fixed line artwork for the tool panel's header, 176 x 63. A tool that gets a panel adds its own here.</summary>
public static class ToolHeaderArtwork
{
    private const double Width = 176, Height = 63;

    public static Geometry Dots { get; } = BuildDots();

    private static readonly Geometry Ridges = BuildRidges();

    // A raised and a sunk mesh, and a levelled one.
    private static readonly Geometry Raise = Mesh(24, (u, v) => -37 * Bump(u, v));
    private static readonly Geometry Lower = Mesh(10, (u, v) => 32 * Math.Pow(Bump(u, v), 1.5));
    private static readonly Geometry Flatten = Mesh(28, (u, v) => -22 * Press(Math.Max(Math.Abs(u - 0.5) / 0.19, Math.Abs(v - 0.45) / 0.22)));

    // Rough lines that turn into soft waves, and the reverse.
    private static readonly Geometry Smooth = Lines((x, depth) => Wave(x, depth) * x / Width + Jagged(x, depth) * (1 - x / Width));
    private static readonly Geometry Roughen = Lines((x, depth) => Wave(x, depth) * (1 - x / Width) + Jagged(x, depth) * x / Width);

    private static readonly Geometry Erode = BuildErode();

    // A square stamp pressed into a mesh.
    private static readonly Geometry Stamp = Mesh(18, (u, v) => 20 * Press(Math.Max(Math.Abs(u - 0.5) / 0.22, Math.Abs(v - 0.45) / 0.3)));

    private static readonly Geometry Biome = BuildBiome();
    private static readonly Geometry Radiation = BuildRadiation();
    private static readonly Geometry Water = BuildWater();
    private static readonly Geometry Road = BuildRoad();

    public static Geometry? For(EditorTool tool) => tool switch
    {
        EditorTool.MountainRange => Ridges,
        EditorTool.Raise => Raise,
        EditorTool.Lower => Lower,
        EditorTool.Flatten => Flatten,
        EditorTool.Smooth => Smooth,
        EditorTool.Noise => Roughen,
        EditorTool.Erode => Erode,
        EditorTool.Stamp => Stamp,
        EditorTool.Biome => Biome,
        EditorTool.Radiation => Radiation,
        EditorTool.Water => Water,
        EditorTool.Road => Road,
        _ => null,
    };

    private static double Bump(double u, double v) =>
        Math.Exp(-((u - 0.5) * (u - 0.5) / 0.04 + (v - 0.45) * (v - 0.45) / 0.12));

    /// <summary>1 inside a flat shape, 0 outside, with a short slope between.</summary>
    private static double Press(double distance) => Math.Clamp((1.3 - distance) / 0.45, 0, 1);

    private static double Wave(double x, double depth) => Math.Sin(x * 0.075 + depth * 3) * 4.5;

    private static double Jagged(double x, double depth) =>
        Math.Sin(x * 0.61 + depth * 9) * 2.6 + Math.Sin(x * 1.7 + depth * 23) * 1.8 + Math.Sin(x * 0.19 + depth * 5) * 2;

    private static Geometry Build(Action<StreamGeometryContext> draw)
    {
        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open()) draw(drawing);
        geometry.Freeze();
        return geometry;
    }

    private static void Line(StreamGeometryContext drawing, int points, Func<int, Point> at)
    {
        drawing.BeginFigure(at(0), isFilled: false, isClosed: false);
        for (int i = 1; i < points; i++) drawing.LineTo(at(i), isStroked: true, isSmoothJoin: false);
    }

    /// <summary>A mesh in perspective from <paramref name="back"/> down to the bottom; <paramref name="lift"/> moves it down.</summary>
    private static Geometry Mesh(double back, Func<double, double, double> lift) => Build(drawing =>
    {
        const int rows = 15, columns = 30, samples = 60;
        Point At(double u, double v) =>
            new(Width / 2 + (u - 0.5) * Width * (0.95 + 0.3 * v), back + (Height + 2 - back) * v + lift(u, v));
        for (int row = 0; row < rows; row++)
            Line(drawing, samples + 1, i => At((double)i / samples, (double)row / (rows - 1)));
        for (int column = 0; column <= columns; column++)
            Line(drawing, rows, i => At((double)column / columns, (double)i / (rows - 1)));
    });

    private static Geometry Lines(Func<double, double, double> offset) => Build(drawing =>
    {
        const int lines = 11;
        for (int line = 0; line < lines; line++)
        {
            double depth = (double)line / (lines - 1);
            Line(drawing, (int)Width + 1, x => new Point(x, 14 + 46 * depth + offset(x, depth)));
        }
    });

    /// <summary>Contour lines down a slope, notched by gullies that widen towards the foot.</summary>
    private static Geometry BuildErode() => Build(drawing =>
    {
        Point[] crest = [new(0, 34), new(22, 24), new(44, 30), new(72, 6), new(96, 22), new(128, 9), new(152, 27), new(176, 20)];
        double[] gullies = [20, 58, 86, 112, 146];
        const int lines = 16;

        double Ground(double x, double depth)
        {
            int segment = 0;
            while (x > crest[segment + 1].X) segment++;
            Point start = crest[segment], end = crest[segment + 1];
            double top = start.Y + (end.Y - start.Y) * (x - start.X) / (end.X - start.X);
            double notch = 0;
            foreach (double gully in gullies)
                notch += Math.Max(0, 1 - Math.Abs(x - gully - 6 * Math.Sin(depth * 8 + gully)) / (3 + 7 * depth));
            return top + (Height - top) * depth + notch * 7 * Math.Sin(depth * Math.PI);
        }

        for (int line = 0; line < lines; line++)
            Line(drawing, (int)Width + 1, x => new Point(x, Ground(x, (double)line / (lines - 1))));
        foreach (double gully in gullies)
            Line(drawing, lines, i =>
            {
                double depth = (double)i / (lines - 1), x = gully + 6 * Math.Sin(depth * 8 + gully);
                return new Point(x, Ground(x, depth));
            });
    });

    /// <summary>Conifers on contour lines.</summary>
    private static Geometry BuildBiome() => Build(drawing =>
    {
        double Ground(double x, double depth) => 40 + 24 * depth + Math.Sin(x * 0.045 + depth * 2.5) * 3.5 + Math.Sin(x * 0.11) * 1.5;

        for (int line = 0; line < 9; line++)
            Line(drawing, (int)Width + 1, x => new Point(x, Ground(x, line / 8.0)));

        (double X, double Height)[] trees = [(10, 18), (26, 29), (43, 22), (82, 23), (100, 38), (121, 30), (139, 25), (162, 19)];
        foreach (var (x, height) in trees)
        {
            double foot = Ground(x, 0.3), top = foot - height;
            Line(drawing, 2, i => new Point(x, i == 0 ? top : foot));
            int boughs = (int)(height / 3.2);
            for (int bough = 1; bough <= boughs; bough++)
            {
                double share = (double)bough / boughs;
                double y = top + (height - 5) * share, spread = 1.2 + height * 0.19 * share;
                Line(drawing, 3, i => new Point(x + (i - 1) * spread, i == 1 ? y - 1 : y + 2.8));
            }
        }
    });

    /// <summary>A radiation trefoil over rings on a flat mesh.</summary>
    private static Geometry BuildRadiation()
    {
        var geometry = new GeometryGroup();
        geometry.Children.Add(Mesh(47, (_, _) => 0));
        geometry.Children.Add(Build(drawing =>
        {
            var centre = new Point(Width / 2, 27);
            Point At(double radius, double degrees) => new(centre.X + radius * Math.Cos(degrees * Math.PI / 180),
                centre.Y - radius * Math.Sin(degrees * Math.PI / 180));

            foreach (double radius in (double[])[2, 4])
                Line(drawing, 25, i => At(radius, i * 15));
            // Three blades, one pointing up, drawn as close arcs and their edges.
            foreach (double blade in (double[])[90, 210, 330])
            {
                for (double radius = 7; radius <= 21; radius += 2)
                    Line(drawing, 13, i => At(radius, blade - 30 + i * 5));
                foreach (double edge in (double[])[blade - 30, blade + 30])
                    Line(drawing, 2, i => At(i == 0 ? 7 : 21, edge));
            }
            // Rings that spread over the ground.
            foreach (double reach in (double[])[34, 52, 70])
                Line(drawing, 61, i => new Point(centre.X + reach * Math.Cos(i * Math.PI / 30), 53 + reach * 0.14 * Math.Sin(i * Math.PI / 30)));
        }));
        geometry.Freeze();
        return geometry;
    }

    /// <summary>A basin with level lines of water between two shores.</summary>
    private static Geometry BuildWater() => Build(drawing =>
    {
        const double surface = 29;
        double Ground(double x)
        {
            double from = Math.Min(1, Math.Abs(x - Width / 2) / 76);
            return 56 - 42 * from * from * from + Math.Sin(x * 0.13) * 1.8 + Math.Sin(x * 0.37) * 0.8;
        }

        // The ground, as contour lines under its surface.
        for (int line = 0; line < 6; line++)
            Line(drawing, (int)Width + 1, x => new Point(x, Ground(x) + line * line * 0.9 + line * 1.6));

        for (double level = surface; level < 55; level += level < 37 ? 2.6 : 3.6)
        {
            int left = 0, right = (int)Width;
            while (left < right && Ground(left) <= level) left++;
            while (right > left && Ground(right) <= level) right--;
            if (right - left < 4) continue;
            double depth = level - surface;
            Line(drawing, right - left + 1, i => new Point(left + i,
                Math.Min(Ground(left + i), level + Math.Sin((left + i) * 0.16 + depth) * Math.Min(0.8, depth * 0.3))));
        }
    });

    /// <summary>A road that runs to the horizon over a mesh, with a dashed centre line.</summary>
    private static Geometry BuildRoad() => Build(drawing =>
    {
        const double horizon = 17, centre = Width / 2;
        double Depth(double y) => (y - horizon) / (Height - horizon);
        double Half(double y) => 2 + 40 * Depth(y);

        // Hills behind the horizon.
        Line(drawing, (int)Width + 1, x => new Point(x,
            horizon - Math.Max(0, Math.Abs(x - centre) - 14) * (0.09 + 0.05 * Math.Sin(x * 0.11) + 0.03 * Math.Sin(x * 0.29))));

        // The road's edges and its centre line.
        foreach (int side in (int[])[-1, 1])
            foreach (double inset in (double[])[1, 0.9])
                Line(drawing, 2, i => new Point(centre + side * Half(i == 0 ? horizon : Height) * inset, i == 0 ? horizon : Height));
        for (double from = 0.04; from < 1; from = from * 1.55 + 0.04)
        {
            double top = horizon + (Height - horizon) * from, foot = horizon + (Height - horizon) * Math.Min(1, from * 1.28);
            foreach (double offset in (double[])[-1, 0, 1])
                Line(drawing, 2, i => new Point(centre + offset * 1.1 * Depth(i == 0 ? top : foot), i == 0 ? top : foot));
        }

        // The mesh on both sides.
        for (int side = -1; side <= 1; side += 2)
        {
            for (double depth = 0.02; depth <= 1; depth = depth * 1.3 + 0.025)
            {
                double y = horizon + (Height - horizon) * depth, edge = centre + side * (Half(y) + 3);
                Line(drawing, 2, i => new Point(i == 0 ? edge : side < 0 ? 0 : Width, y));
            }
            for (int ray = 1; ray <= 7; ray++)
                Line(drawing, 2, i => new Point(centre + side * (i == 0 ? 3 : 42 + ray * ray * 6.5), i == 0 ? horizon : Height));
        }
    });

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
                for (int x = 0; x <= Width; x++)
                {
                    while (x > skyline[segment + 1].X) segment++;
                    Point start = skyline[segment], end = skyline[segment + 1];
                    double height = start.Y + (end.Y - start.Y) * (x - start.X) / (end.X - start.X);
                    double detail = Math.Sin(x * 0.57) * 0.7 + Math.Sin(x * 1.64) * 0.42;
                    double folds = Math.Sin(x * 0.12 + depth * 4) * 5;
                    var point = new Point(x, (height + detail) * (1 - depth) + Height * depth + folds * depth * (1 - depth));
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
        for (int x = 4; x < Width; x += 12)
            geometry.Children.Add(new EllipseGeometry(new Point(x, y), 0.48, 0.48));

        geometry.Freeze();
        return geometry;
    }
}
