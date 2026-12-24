using System.Windows;
using System.Windows.Media;
using MapEditor.App.Editing;

namespace MapEditor.App;

/// <summary>Fixed line artwork for tool panel headers.</summary>
public static class ToolHeaderArtwork
{
    private const double Width = 176, Height = 63;
    private const int LandWidth = 324;

    public static Geometry Dots { get; } = BuildDots(Width);
    public static Geometry LandDots { get; } = BuildDots(LandWidth);
    public static Geometry LandRidges { get; } = BuildLandRidges();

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
    private static readonly Geometry Town = BuildTown();
    private static readonly Geometry Bridge = BuildBridge();
    private static readonly Geometry Trader = BuildTrader();
    private static readonly Geometry Prefabs = BuildPrefabs();
    private static readonly Geometry CameraPath = BuildCameraPath();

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
        EditorTool.Town => Town,
        EditorTool.Bridge => Bridge,
        EditorTool.Trader => Trader,
        EditorTool.Prefab => Prefabs,
        EditorTool.CameraPath => CameraPath,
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

    /// <summary>Lines from point to point, as x and y in turn.</summary>
    private static void Path(StreamGeometryContext drawing, params double[] points) =>
        Line(drawing, points.Length / 2, i => new Point(points[2 * i], points[2 * i + 1]));

    /// <summary>A skyline with lit windows, over streets that run to the horizon.</summary>
    private static Geometry BuildTown() => Build(drawing =>
    {
        const double ground = 42;
        (double X, double Width, double Top)[] blocks =
        [
            (4, 13, 30), (19, 11, 19), (32, 16, 26), (50, 12, 9), (64, 15, 22), (81, 13, 3),
            (96, 17, 17), (115, 11, 27), (128, 14, 12), (144, 12, 24), (158, 14, 31),
        ];
        foreach (var (x, width, top) in blocks)
        {
            Path(drawing, x, ground, x, top, x + width, top, x + width, ground);
            for (double y = top + 3; y < ground - 2; y += 4)
                for (double window = x + 2.5; window < x + width - 2; window += 3.5)
                    Path(drawing, window, y, window + 1.2, y);
        }
        for (double y = ground; y < Height; y = y * 1.09 + 0.6) Path(drawing, 0, y, Width, y);
        for (int street = -6; street <= 6; street++)
            Path(drawing, Width / 2 + street * 11, ground, Width / 2 + street * 31, Height);
    });

    /// <summary>A suspension bridge over water.</summary>
    private static Geometry BuildBridge() => Build(drawing =>
    {
        const double deck = 37, top = 6, left = 50, right = 126;
        foreach (double tower in (double[])[left, right])
        {
            Path(drawing, tower - 3, 52, tower - 1.5, top, tower + 1.5, top, tower + 3, 52);
            foreach (double brace in (double[])[14, 24, 31]) Path(drawing, tower - 2, brace, tower + 2, brace);
        }
        // The main span's cable sags to the deck's middle; the side spans run down to the banks.
        double Cable(double x) => x < left ? deck + (top - deck) * x / left
            : x > right ? deck + (top - deck) * (Width - x) / (Width - right)
            : deck - 4 - (deck - 4 - top) * Math.Pow((x - Width / 2) / ((right - left) / 2), 2);
        foreach (double lift in (double[])[0, 1.6])
            Line(drawing, (int)Width + 1, x => new Point(x, Cable(x) - lift));
        for (double x = 7; x < Width; x += 6.5) Path(drawing, x, Cable(x), x, deck);
        // The deck, with its truss.
        Path(drawing, 0, deck, Width, deck);
        Path(drawing, 0, deck + 4, Width, deck + 4);
        for (double x = 0; x < Width; x += 8) Path(drawing, x, deck + 4, x + 4, deck, x + 8, deck + 4);
        for (int wave = 0; wave < 5; wave++)
            Line(drawing, (int)Width + 1, x => new Point(x, 47 + wave * 3.6 + Math.Sin(x * 0.17 + wave * 2) * 1.2));
    });

    /// <summary>A trading stall with a striped awning, crates and barrels, on a flat mesh.</summary>
    private static Geometry BuildTrader()
    {
        var geometry = new GeometryGroup();
        geometry.Children.Add(Mesh(46, (_, _) => 0));
        geometry.Children.Add(Build(drawing =>
        {
            // The awning.
            Path(drawing, 62, 6, 114, 6, 124, 19, 52, 19, 62, 6);
            for (int stripe = 0; stripe <= 8; stripe++) Path(drawing, 62 + stripe * 6.5, 6, 52 + stripe * 9, 19);
            for (int scallop = 0; scallop < 8; scallop++)
            {
                double x = 52 + scallop * 9;
                Line(drawing, 7, i => new Point(x + i * 1.5, 19 + Math.Sin(i * Math.PI / 6) * 3.5));
            }
            // Posts and counter.
            Path(drawing, 57, 20, 57, 50);
            Path(drawing, 119, 20, 119, 50);
            Path(drawing, 57, 36, 119, 36, 119, 50, 57, 50, 57, 36);
            for (double x = 65; x < 119; x += 8) Path(drawing, x, 39, x, 50);
            // Crates to the left, barrels to the right.
            foreach (var (x, y, size) in new[] { (26.0, 38.0, 13.0), (40.0, 42.0, 9.0), (30.0, 29.0, 9.0) })
            {
                Path(drawing, x, y, x + size, y, x + size, y + size, x, y + size, x, y);
                Path(drawing, x, y, x + size, y + size);
            }
            foreach (double x in (double[])[132, 147])
            {
                Path(drawing, x, 37, x + 10, 37, x + 12, 44, x + 10, 51, x, 51, x - 2, 44, x, 37);
                Path(drawing, x - 1.5, 41, x + 11.5, 41);
                Path(drawing, x - 1.5, 47, x + 11.5, 47);
            }
        }));
        geometry.Freeze();
        return geometry;
    }

    /// <summary>Houses and a block seen from a corner.</summary>
    private static Geometry BuildPrefabs() => Build(drawing =>
    {
        // The front corner's foot, the lengths of the two walls, their height, and the roof's.
        void House(double x, double y, double left, double right, double wall, double roof)
        {
            Point At(double l, double r, double up) => new(x - l * 0.9 + r * 0.9, y - (l + r) * 0.45 - up);
            void Edge(params Point[] points) => Line(drawing, points.Length, i => points[i]);

            Edge(At(left, 0, 0), At(0, 0, 0), At(0, right, 0));
            foreach (var corner in new[] { At(left, 0, 0), At(0, 0, 0), At(0, right, 0) })
                Edge(corner, new Point(corner.X, corner.Y - wall));
            Edge(At(left, 0, wall), At(0, 0, wall), At(0, right, wall));
            if (roof <= 0) Edge(At(left, 0, wall), At(left, right, wall), At(0, right, wall));
            else
            {
                Point front = At(left / 2, 0, wall + roof), back = At(left / 2, right, wall + roof);
                Edge(At(0, 0, wall), front, At(left, 0, wall), At(left, right, wall), back, At(0, right, wall));
                Edge(front, back);
            }
            // Windows on both walls.
            for (double up = 5; up < wall - 3; up += 6)
            {
                for (double r = 5; r < right - 4; r += 8) Edge(At(0, r, up), At(0, r + 3, up));
                for (double l = 5; l < left - 4; l += 8) Edge(At(l, 0, up), At(l + 3, 0, up));
            }
        }

        House(36, 52, 22, 24, 13, 9);
        House(88, 58, 22, 22, 36, 0);
        House(130, 52, 20, 28, 12, 8);
        for (double y = 46; y < Height; y += 4) Path(drawing, 0, y + 12, Width, y + 12);
    });

    /// <summary>A dashed flight path through its points, with a camera at its end.</summary>
    private static Geometry BuildCameraPath()
    {
        var geometry = new GeometryGroup();
        geometry.Children.Add(Mesh(40, (u, v) => -6 * Bump(u, v)));
        geometry.Children.Add(Build(drawing =>
        {
            Point[] stops = [new(12, 50), new(48, 20), new(94, 34), new(140, 14)];
            Point At(int leg, double t)
            {
                Point from = stops[leg], to = stops[leg + 1];
                double ease = t * t * (3 - 2 * t);
                return new(from.X + (to.X - from.X) * t, from.Y + (to.Y - from.Y) * ease);
            }
            for (int leg = 0; leg < stops.Length - 1; leg++)
                for (double t = 0; t < 0.99; t += 0.14)
                    Line(drawing, 5, i => At(leg, t + i * 0.022));
            foreach (var stop in stops.Take(stops.Length - 1))
            {
                Line(drawing, 17, i => new Point(stop.X + 3 * Math.Cos(i * Math.PI / 8), stop.Y + 3 * Math.Sin(i * Math.PI / 8)));
                Path(drawing, stop.X, stop.Y + 4, stop.X, stop.Y + 12);
            }
            // The camera.
            Path(drawing, 140, 7, 160, 7, 160, 21, 140, 21, 140, 7);
            Path(drawing, 160, 11, 170, 6, 170, 22, 160, 17);
            Path(drawing, 143, 7, 145, 3, 152, 3, 154, 7);
            foreach (double radius in (double[])[2.5, 4.5])
                Line(drawing, 17, i => new Point(150 + radius * Math.Cos(i * Math.PI / 8), 14 + radius * Math.Sin(i * Math.PI / 8)));
        }));
        geometry.Freeze();
        return geometry;
    }

    private static Geometry BuildLandRidges() => Build(drawing =>
    {
        const int lines = 15;
        double Peak(double phase, int centre, int sharpness)
        {
            double distance = Math.Sin((phase - centre * Math.Tau / LandWidth) / 2);
            return Math.Exp(-sharpness * distance * distance);
        }

        for (int line = 0; line < lines; line++)
        {
            double depth = (double)line / (lines - 1);
            Line(drawing, LandWidth + 1, x =>
            {
                double phase = x * Math.Tau / LandWidth;
                double ridge = 25 * Peak(phase, 114, 27) + 37 * Peak(phase, 211, 17) + 13 * Peak(phase, 264, 25);
                double detail = 2 * Math.Sin(7 * phase + depth) + Math.Sin(15 * phase + 2 * depth)
                    + 0.65 * Math.Sin(31 * phase + depth);
                return new(x, 49 + 18 * depth - ridge * (1 - 0.47 * depth) + detail);
            });
        }
    });

    private static Geometry BuildDots(double width)
    {
        var geometry = new GeometryGroup();
        for (int y = 2; y < 39; y += 12)
        for (int x = 4; x < width; x += 12)
            geometry.Children.Add(new EllipseGeometry(new Point(x, y), 0.48, 0.48));

        geometry.Freeze();
        return geometry;
    }
}
