using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Keep areas as the map shows them, and how they are drawn, moved and resized (#1006).</summary>
public sealed class KeepAreaShapeTests
{
    private const int Size = 1024, Cell = 8;

    private static KeepArea Box(int x0, int z0, int x1, int z1) => KeepArea.Box(new(x0, z0, x1, z1));
    private static KeepArea Line(params (int X, int Z)[] points) => KeepArea.Outline([.. points.Select(p => new LandPoint(p.X, p.Z))]);
    private static KeepAreaShape Shape(KeepArea area) => new(area, Size, Cell);

    /// <summary>The cells inside the edge lines by the even-odd rule, as the map fills them.</summary>
    private static HashSet<(int, int)> Filled(KeepAreaShape shape)
    {
        var lines = shape.Edges();
        var cells = new HashSet<(int, int)>();
        for (int z = 0; z < Size / Cell; z++)
            for (int x = 0; x < Size / Cell; x++)
            {
                double px = (x + 0.5) * Cell, pz = (z + 0.5) * Cell;
                bool inside = false;
                foreach (var line in lines)
                    for (int i = 0; i < line.Count; i++)
                    {
                        var (a, b) = (line[i], line[(i + 1) % line.Count]);
                        Assert.True((a.X == b.X) != (a.Z == b.Z), "Each edge is straight and has a length.");
                        if (a.X == b.X && a.X > px && Math.Min(a.Z, b.Z) < pz && Math.Max(a.Z, b.Z) > pz) inside = !inside;
                    }
                if (inside) cells.Add((x, z));
            }
        return cells;
    }

    private static HashSet<(int, int)> Kept(KeepArea area) =>
        [.. area.Spans(Size, Cell).SelectMany(s => Enumerable.Range(s.Start, s.End - s.Start).Select(x => (x, s.Z)))];

    [Fact]
    public void The_edge_of_a_rectangle_has_its_four_corners()
    {
        var shape = Shape(Box(80, 160, 240, 400));
        var line = Assert.Single(shape.Edges());
        Assert.Equal([new(80, 160), new(80, 400), new(240, 160), new(240, 400)], line.OrderBy(p => p.X).ThenBy(p => p.Z));
        Assert.Equal(new GridRect(80, 160, 240, 400), shape.Bounds);
    }

    public static TheoryData<KeepArea, int> Outlines => new()
    {
        { Line((100, 100), (700, 130), (300, 800)), 1 },
        // A figure of eight.
        { Line((100, 100), (500, 500), (500, 100), (100, 500)), 0 },
        // A ring: out, round and back along the inside.
        { Line((100, 100), (500, 100), (500, 500), (100, 500), (100, 108), (200, 108), (200, 400), (400, 400), (400, 200), (108, 200), (108, 100)), 0 },
        { Line((0, 0), (1024, 0), (1024, 1024)), 1 },
    };

    [Theory, MemberData(nameof(Outlines))]
    public void The_edges_go_round_the_cells_that_stay(KeepArea area, int lines)
    {
        var shape = Shape(area);
        Assert.Equal(Kept(area).Order(), Filled(shape).Order());
        Assert.Equal(Kept(area).Count, shape.Cells);
        if (lines > 0) Assert.Equal(lines, shape.Edges().Count);
    }

    /// <summary>Random blobs give holes and cells that touch only at a corner.</summary>
    [Fact]
    public void The_edges_are_right_for_tangled_outlines()
    {
        var random = new Random(5);
        for (int n = 0; n < 40; n++)
        {
            var area = Line([.. Enumerable.Range(0, 14).Select(_ => (random.Next(100, 400), random.Next(100, 400)))]);
            Assert.True(Kept(area).SetEquals(Filled(Shape(area))), $"Outline {n}");
        }
    }

    [Fact]
    public void The_size_is_that_of_the_cells()
    {
        Assert.Equal($"{640:N0} × {512:N0} m", Shape(Box(100, 100, 740, 612)).SizeText);
        Assert.Equal($"outline, {0.3:N1} km²", Shape(Line((100, 100), (740, 100), (740, 612), (100, 612))).SizeText);
        Assert.Equal($"outline, {6400:N0} m²", Shape(Line((80, 80), (160, 80), (160, 160), (80, 160))).SizeText);
    }

    [Fact]
    public void The_number_goes_inside_the_area()
    {
        Assert.Equal(new LandPoint(160, 276), Shape(Box(80, 160, 240, 400)).Middle);
        // The middle of the box round this L is outside it.
        var l = Shape(Line((100, 100), (800, 100), (800, 180), (180, 180), (180, 800), (100, 800)));
        Assert.True(l.Contains(l.Middle));
        Assert.False(l.Contains(new(450, 450)));
    }

    [Fact]
    public void A_click_picks_the_smallest_area()
    {
        KeepAreaShape[] areas = [Shape(Box(200, 200, 300, 300)), Shape(Box(100, 100, 600, 600)), Shape(Box(500, 500, 900, 900))];
        Assert.Equal(0, KeepAreaShape.SmallestAt(areas, new(250, 250)));
        Assert.Equal(1, KeepAreaShape.SmallestAt(areas, new(400, 400)));
        Assert.Equal(2, KeepAreaShape.SmallestAt(areas, new(550, 550)));
        Assert.Equal(-1, KeepAreaShape.SmallestAt(areas, new(50, 50)));
    }

    [Fact]
    public void A_drag_in_any_direction_draws_whole_cells_on_the_map()
    {
        var area = KeepAreaEdit.Rectangle(new(303, 1500), new(98, 499), Size, Cell)!;
        Assert.True(area.IsBox);
        Assert.Equal([new(96, 496), new(304, 1024)], area.Points);
        Assert.Null(KeepAreaEdit.Rectangle(new(100, 100), new(400, 101), Size, Cell));
    }

    [Fact]
    public void A_traced_line_is_thinned_out_and_a_tiny_one_is_nothing()
    {
        var circle = Enumerable.Range(0, 2000).Select(i => new LandPoint((int)(500 + 200 * Math.Cos(i * Math.PI / 1000)), (int)(500 + 200 * Math.Sin(i * Math.PI / 1000))));
        var area = KeepAreaEdit.Outline(circle, Size, Cell)!;
        Assert.False(area.IsBox);
        Assert.InRange(area.Points.Count, 8, 400);
        Assert.InRange(Shape(area).Cells * Cell * Cell, 0.97 * Math.PI * 40000, 1.03 * Math.PI * 40000);
        Assert.Null(KeepAreaEdit.Outline([new(100, 100), new(101, 100), new(101, 101)], Size, Cell));
    }

    [Fact]
    public void A_moved_area_keeps_its_cells_and_stays_on_the_map()
    {
        var area = Line((101, 103), (305, 120), (211, 402));
        var moved = KeepAreaEdit.Move(area, 45, -20, Size, Cell);
        Assert.Equal(area.Id, moved.Id);
        // 45 m is nearest to 6 cells and -20 m to -2 or -3.
        var (dx, dz) = ((moved.Points[0].X - 101) / Cell, (moved.Points[0].Z - 103) / Cell);
        Assert.Equal(6, dx);
        Assert.InRange(dz, -3, -2);
        Assert.True(Kept(moved).SetEquals(Kept(area).Select(c => (c.Item1 + dx, c.Item2 + dz))));

        foreach (var (byX, byZ) in new[] { (-5000, -5000), (5000, 5000) })
        {
            var far = KeepAreaEdit.Move(area, byX, byZ, Size, Cell);
            Assert.All(far.Points, p => Assert.True(p is { X: >= 0 and <= Size, Z: >= 0 and <= Size }));
            Assert.Equal(Kept(area).Count, Kept(far).Count);
        }
        Assert.Same(area, KeepAreaEdit.Move(area, 3, -3, Size, Cell));
    }

    [Theory]
    [InlineData(-1, 0, 40, 40, 200, 160, 320, 320)]
    [InlineData(1, 1, 40, -40, 160, 160, 360, 280)]
    [InlineData(0, -1, 99, -5000, 160, 0, 320, 320)]
    [InlineData(1, 0, 5000, 0, 160, 160, 1024, 320)]
    [InlineData(-1, 0, 5000, 0, 312, 160, 320, 320)]
    [InlineData(0, 1, 0, -5000, 160, 160, 320, 168)]
    public void A_handle_moves_its_sides(int sideX, int sideZ, int byX, int byZ, int x0, int z0, int x1, int z1)
    {
        var area = Box(160, 160, 320, 320);
        var sized = KeepAreaEdit.Resize(area, sideX, sideZ, byX, byZ, Size, Cell);
        Assert.Equal(area.Id, sized.Id);
        Assert.Equal([new(x0, z0), new(x1, z1)], sized.Points);
    }

    [Fact]
    public void A_handle_that_goes_nowhere_changes_nothing()
    {
        var area = Box(160, 160, 320, 320);
        Assert.Same(area, KeepAreaEdit.Resize(area, 1, 1, 3, -3, Size, Cell));
        var outline = Line((101, 103), (305, 120), (211, 402));
        Assert.Same(outline, KeepAreaEdit.Resize(outline, 1, 1, 80, 80, Size, Cell));
    }
}
