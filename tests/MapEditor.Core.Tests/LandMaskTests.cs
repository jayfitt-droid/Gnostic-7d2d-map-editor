using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class LandMaskTests
{
    [Fact]
    public void Runs_round_trip()
    {
        sbyte[] cells = [0, 0, -1, 1, 1, 1, -1, -1, 0];
        var mask = LandMask.FromCells(cells, 3);
        Assert.Equal("n2W1L3W2n1", mask.Cells);
        Assert.Equal(cells, mask.Decode());
    }

    [Theory]
    [InlineData("L1W2")]
    [InlineData("n5")]
    [InlineData("X4")]
    [InlineData("L0n4")]
    [InlineData("L")]
    [InlineData("n99999999999999999999999")]
    [InlineData(null)]
    public void Invalid_runs_are_rejected(string? data) => Assert.Null(new LandMask(0, 2, data!).Decode());

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public void Mask_and_box_paint_in_order_and_skip_no_change_cells(int order, bool boxWins)
    {
        const int width = 32, size = width * LandField.Cell;
        int centre = 16 + 16 * width;
        var cells = new sbyte[width * width];
        cells[centre] = -1;
        cells[0] = 1;
        var drawing = new LandDrawing
        {
            Boxes = [new(128, 128, 896, 896, Order: 1)],
            Masks = [LandMask.FromCells(cells, width) with { Order = order }, new(4, width, "W1"), new(4, 1, "W1")],
        };
        var land = new bool[cells.Length];
        var forced = new sbyte[land.Length];
        Array.Fill(forced, (sbyte)-1);
        drawing.Rasterize(size, land, forced);

        Assert.Equal(boxWins, land[centre]);
        Assert.Equal(boxWins ? 0 : -1, forced[centre]);
        Assert.True(land[centre + 1]);
        Assert.True(land[0]);
        Assert.Equal(0, forced[0]);
    }

    [Fact]
    public void Mask_paints_after_a_stroke_with_the_same_order()
    {
        const int width = 8, size = width * LandField.Cell;
        var stroke = LandStroke.FromBrush(false, [new(16, 16)], 32, size)!;
        var drawing = new LandDrawing { Strokes = [stroke], Masks = [new(0, width, "W1n63")] };
        var land = new bool[width * width];
        drawing.Rasterize(size, land, new sbyte[land.Length]);
        Assert.False(land[0]);
        Assert.True(land[1]);
    }

    [Fact]
    public void A_mask_does_not_let_a_later_land_box_paint_inside_an_older_water_box()
    {
        const int width = 32, size = width * LandField.Cell;
        int centre = 16 + 16 * width;
        var cells = new sbyte[width * width];
        cells[centre] = -1;
        var water = new LandBox(128, 128, 896, 896, CutsWater: true, Order: 0);
        var drawing = new LandDrawing
        {
            Boxes = [water, water with { CutsWater = false, Order = 2 }],
            Masks = [LandMask.FromCells(cells, width) with { Order = 1 }],
        };
        var land = new bool[cells.Length];
        var forced = new sbyte[cells.Length];
        drawing.Rasterize(size, land, forced);
        Assert.False(land[centre]);
        Assert.Equal(-1, forced[centre]);
    }

    [Fact]
    public void Invalid_masks_leave_box_only_rasterization_unchanged()
    {
        const int width = 32, size = width * LandField.Cell;
        var box = new LandBox(128, 128, 896, 896, Order: 1);
        var water = box with { CutsWater = true, Order = 0 };
        var drawing = new LandDrawing { Boxes = [box, water] };
        var land = new bool[width * width];
        var forced = new sbyte[land.Length];
        drawing.Rasterize(size, land, forced);

        drawing.Masks.Add(new(3, width, "L1"));
        var actual = new bool[land.Length];
        var actualForced = new sbyte[land.Length];
        drawing.Rasterize(size, actual, actualForced);

        Assert.Equal(land, actual);
        Assert.Equal(forced, actualForced);
    }

    [Fact]
    public void Clone_has_its_own_list_and_same_land_checks_all_mask_fields()
    {
        var mask = new LandMask(1, 2, "L4");
        var drawing = new LandDrawing { Masks = [mask] };
        var clone = drawing.Clone();
        Assert.Same(mask, Assert.Single(clone.Masks));
        Assert.True(drawing.SameLand(clone));
        foreach (var changed in new[] { mask with { Order = 2 }, mask with { Width = 1 }, mask with { Cells = "W4" } })
        {
            clone.Masks[0] = changed;
            Assert.False(drawing.SameLand(clone));
        }
        Assert.False(drawing.SameLand(null));
        Assert.Equal(mask, Assert.Single(drawing.Masks));
    }

    [Fact]
    public void Adding_a_mask_is_one_undo_step_and_updates_next_order()
    {
        var history = new LandDrawingHistory(new() { Masks = [new(5, 2, "L4")] });
        Assert.Equal(6, history.NextOrder);
        history.AddMask(new(99, 2, "W4"));
        Assert.Equal("trace picture", history.UndoName);
        Assert.Equal(new LandMask(6, 2, "W4"), history.Snapshot().Masks[1]);
        Assert.Equal(7, history.NextOrder);
        Assert.True(history.Undo());
        Assert.Single(history.Snapshot().Masks);
        Assert.Equal(6, history.NextOrder);
        Assert.True(history.Redo());
        Assert.Equal("W4", history.Snapshot().Masks[1].Cells);
        Assert.Equal(7, history.NextOrder);
    }

    [Fact]
    public void Format_eight_keeps_good_masks_and_drops_invalid_ones()
    {
        const int size = 512, width = size / LandField.Cell;
        var mask = new LandMask(3, width, "n128L100W28");
        var generator = new GeneratorSettings();
        var shape = generator.Terrain.Shape;
        shape.Kind = LandShapeKind.Drawn;
        shape.Drawing = new() { Masks = [mask, new(4, 1, "L1"), new(5, width, "L1"), null!] };
        var world = new World { Name = "Mask", Size = size, Height = new Grid<ushort>(size, size) };
        world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        var directory = Directory.CreateTempSubdirectory("mapeditor-masks-");
        try
        {
            string path = Path.Combine(directory.FullName, "masks.7dmap");
            ProjectStore.Save(world, path, new() { Generator = generator });
            ProjectStore.Load(path, out var loaded);
            Assert.Equal(8, ProjectStore.FormatVersion);
            Assert.Equal(mask, Assert.Single(loaded.Generator!.Terrain.Shape.Drawing!.Masks));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
