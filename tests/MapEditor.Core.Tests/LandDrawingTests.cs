using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class LandDrawingTests
{
    private static LandShape Shape(params LandBox[] boxes) => new()
        { Kind = LandShapeKind.Drawn, Drawing = new LandDrawing { Boxes = [.. boxes] } };

    private static LandField Build(params LandBox[] boxes) => LandShapes.Build(4096, Shape(boxes))!;

    private static LandField BuildDrawing(LandDrawing drawing) =>
        LandShapes.Build(4096, new LandShape { Kind = LandShapeKind.Drawn, Drawing = drawing })!;

    private static LandStroke Square(int low, int high, bool cutsWater = false) =>
        new(cutsWater, [new(low, low), new(high, low), new(high, high), new(low, high)]);

    [Fact]
    public void Outline_fills_triangle_at_cell_centres()
    {
        var triangle = new LandStroke(false, [new(512, 512), new(2064, 512), new(512, 2064)]);
        var field = BuildDrawing(new() { Strokes = [triangle] });
        Assert.True(field.IsLandCell(47, 32));
        Assert.False(field.IsLandCell(48, 32));
        Assert.False(field.IsLandCell(15, 20));
        Assert.True(field.IsLandCell(16, 20));
    }

    [Fact]
    public void Water_outline_cuts_a_box_and_a_later_outline_restores_land()
    {
        var box = new LandBox(256, 256, 3840, 3840);
        var water = Square(1280, 2816, cutsWater: true);
        var land = Square(1664, 2432);
        var field = BuildDrawing(new() { Boxes = [box], Strokes = [water, land] });
        Assert.True(field.IsLand(2048, 2048));
        Assert.False(field.IsLand(1536, 2048));
        Assert.True(field.IsLand(3000, 2048));
        Assert.False(BuildDrawing(new() { Boxes = [box], Strokes = [land, water] }).IsLand(2048, 2048));
        var smallCut = Square(1984, 2112, cutsWater: true);
        Assert.False(BuildDrawing(new() { Boxes = [box], Strokes = [smallCut] }).IsLand(2048, 2048));
        Assert.True(BuildDrawing(new() { Boxes = [box], Strokes = [smallCut, Square(1984, 2112)] }).IsLand(2048, 2048));
    }

    [Theory]
    [InlineData(true, 1, 2, false)]
    [InlineData(true, 2, 1, true)]
    [InlineData(false, 1, 2, true)]
    [InlineData(false, 2, 1, false)]
    public void Later_item_wins_where_a_box_and_outline_overlap(bool waterBox, int strokeOrder, int boxOrder,
        bool expectedLand)
    {
        var box = new LandBox(1024, 1024, 3072, 3072, CutsWater: waterBox, Order: boxOrder);
        var stroke = Square(512, 3584, cutsWater: !waterBox) with { Order = strokeOrder };
        var field = BuildDrawing(new() { Boxes = [box], Strokes = [stroke] });
        Assert.Equal(expectedLand, field.IsLand(2048, 2048));
    }

    [Fact]
    public void Earlier_water_box_blocks_a_later_land_box_even_if_it_found_only_sea()
    {
        var water = new LandBox(1280, 1280, 2816, 2816, CutsWater: true, Order: 1);
        var outline = Square(0, 1024) with { Order = 2 };
        var land = new LandBox(256, 256, 3840, 3840, Order: 3);
        var field = BuildDrawing(new() { Boxes = [land, water], Strokes = [outline] });
        Assert.False(field.IsLand(2048, 2048));
        Assert.True(field.IsLand(1312, 1312)); // Inside the water box's bounds, outside its rounded shape.
    }

    [Fact]
    public void Water_box_blocks_a_land_box_with_the_same_order_before_it_cuts()
    {
        const int width = 128;
        var box = new LandBox(1024, 1024, 3072, 3072);
        var drawing = new LandDrawing { Boxes = [box, box with { CutsWater = true }], Strokes = [Square(0, 768)] };
        var land = new bool[width * width];
        var forced = new sbyte[land.Length];

        drawing.Rasterize(width * LandField.Cell, land, forced);

        int center = 64 + 64 * width;
        Assert.False(land[center]);
        Assert.Equal(0, forced[center]); // The water box found sea, so it did not force a cut.
    }

    [Fact]
    public void Undoing_and_redoing_a_water_box_restores_the_coast_and_next_order()
    {
        var draft = new LandDrawingHistory(null);
        Assert.Equal(1, draft.NextOrder);
        draft.AddStroke(Square(512, 3584) with { Order = 99 });
        Assert.Equal(2, draft.NextOrder);
        var water = new LandBox(1024, 1024, 3072, 3072, CutsWater: true);
        draft.Add(water);
        Assert.Equal(2, Assert.Single(draft.Boxes).Order);
        Assert.Equal(3, draft.NextOrder);
        Assert.False(BuildDrawing(draft.Snapshot()).IsLand(2048, 2048));

        Assert.True(draft.Undo());
        Assert.Equal(2, draft.NextOrder);
        Assert.True(BuildDrawing(draft.Snapshot()).IsLand(2048, 2048));
        Assert.True(draft.Redo());
        Assert.Equal(3, draft.NextOrder);
        Assert.False(BuildDrawing(draft.Snapshot()).IsLand(2048, 2048));

        draft.Replace(0, water with { Fill = 40, Order = 99 }, "change fill");
        Assert.Equal(water with { Fill = 40, Order = 2 }, Assert.Single(draft.Boxes));
        Assert.Equal(3, draft.NextOrder);
    }

    [Fact]
    public void Doubled_and_self_crossing_outlines_fill_by_non_zero_winding()
    {
        var square = Square(512, 2048);
        var doubled = new LandStroke(false, [.. square.Points, .. square.Points]);
        Assert.Equal(Cells(BuildDrawing(new() { Strokes = [square] })), Cells(BuildDrawing(new() { Strokes = [doubled] })));
        var bow = LandStroke.FromTrace(false, [new(512, 512), new(2560, 2560), new(512, 2560), new(2560, 512)], 4096);
        Assert.NotNull(bow);
        var crossed = BuildDrawing(new() { Strokes = [bow] });
        Assert.True(crossed.IsLand(1536, 768));
        Assert.True(crossed.IsLand(1536, 2304));
        Assert.False(crossed.IsLand(768, 1536));
    }

    [Fact]
    public void Empty_and_degenerate_outlines_leave_box_distances_unchanged()
    {
        var land = new LandBox(256, 256, 3840, 3840);
        var water = new LandBox(1280, 1280, 2816, 2816, CutsWater: true);
        var baseline = Cells(Build(land, water));
        var drawing = new LandDrawing { Boxes = [land, water], Strokes = [], Masks = [] };
        Assert.Equal(baseline, Cells(BuildDrawing(drawing)));

        drawing.Strokes.Add(new(false, [new(1024, 1024), new(2048, 2048), new(3072, 3072)]));
        drawing.Strokes.Add(new(true, [new(1024, 2048), new(3072, 2048)]));
        Assert.Equal(baseline, Cells(BuildDrawing(drawing)));
    }

    [Fact]
    public void Same_land_compares_outline_points_and_order()
    {
        var a = Square(512, 2048);
        var b = Square(768, 1280, cutsWater: true);
        var drawing = new LandDrawing { Strokes = [a, b] };
        Assert.True(drawing.SameLand(new() { Strokes = [Square(512, 2048), Square(768, 1280, true)] }));
        Assert.False(drawing.SameLand(new() { Strokes = [b, a] }));
        Assert.False(drawing.SameLand(new() { Strokes = [Square(512, 2047), b] }));
        Assert.False(drawing.SameLand(new() { Strokes = [a, Square(768, 1280)] }));
        Assert.False(drawing.SameLand(new() { Strokes = [a with { Order = 1 }, b] }));
        Assert.False(drawing.SameLand(null));
        Assert.False(Shape().SameLand(new LandShape { Kind = LandShapeKind.Drawn, Drawing = drawing }));
        Assert.False(new LandShape { Kind = LandShapeKind.Drawn }.SameLand(
            new LandShape { Kind = LandShapeKind.Drawn, Drawing = drawing }));
    }

    [Fact]
    public void Draft_undo_and_redo_restore_outlines_without_moving_them_with_boxes()
    {
        var saved = Shape(new LandBox(0, 0, 2048, 2048)).Drawing!;
        var draft = new LandDrawingHistory(saved);
        var land = Square(512, 2048) with { Order = 1 };
        var water = Square(768, 1280, cutsWater: true) with { Order = 2 };
        draft.AddStroke(land);
        Assert.Equal("draw outline", draft.UndoName);
        draft.AddStroke(water);
        Assert.Equal("cut outline", draft.UndoName);
        draft.Replace(0, draft.Boxes[0] with { X1 = 1024 }, "resize box");
        Assert.Equal(new[] { land, water }, draft.Snapshot().Strokes);
        Assert.True(draft.Undo());
        Assert.True(draft.Undo());
        Assert.Equal(land, Assert.Single(draft.Snapshot().Strokes));
        Assert.True(draft.Redo());
        Assert.Equal(new[] { land, water }, draft.Snapshot().Strokes);
        Assert.Empty(saved.Strokes);
    }

    [Fact]
    public void Trace_clamps_and_thins_points_and_rejects_sub_cell_loops()
    {
        Assert.Null(LandStroke.FromTrace(false, [new(0, 0), new(16, 0), new(16, 16), new(0, 16)], 64));
        Assert.Null(LandStroke.FromTrace(false, [new(0, 0), new(4, 0), new(8, 0)], 64));
        var outline = LandStroke.FromTrace(true,
            [new(-10, -10), new(3, 3), new(72, 0), new(64, 7), new(64, 70), new(0, 64)], 64);
        Assert.NotNull(outline);
        Assert.True(outline.CutsWater);
        Assert.Equal(new LandPoint[] { new(0, 0), new(64, 0), new(64, 64), new(0, 64) }, outline.Points);
    }

    [Fact]
    public void Trace_rejects_a_long_sliver_that_covers_no_cell_centre_and_counts_cells()
    {
        // 3000 m long but only 10 m wide, between two rows of cell centres: more than a cell of area, but no cells.
        Assert.Null(LandStroke.FromTrace(false, [new(0, 36), new(3000, 36), new(3000, 46), new(0, 46)], 4096));
        var square = LandStroke.FromTrace(false, [new(0, 0), new(320, 0), new(320, 320), new(0, 320)], 4096)!;
        Assert.Equal(100, square.CellCount(4096));
        Assert.Equal(30, square.CellCount(4096, limit: 30));
    }

    [Fact]
    public void A_small_stroke_keeps_land_only_when_it_joins_other_land()
    {
        const int size = 2048;
        var box = new LandBox(256, 256, 1280, 1280, Seed: 7, Fill: 80, Order: 1);
        var field = LandShapes.Build(size, new LandShape { Kind = LandShapeKind.Drawn, Drawing = new() { Boxes = [box] } })!;
        var inside = LandStroke.FromBrush(false, [new(768, 768)], 64, size)! with { Order = 2 };
        var alone = LandStroke.FromBrush(false, [new(1800, 1800)], 64, size)! with { Order = 2 };

        LandField With(LandStroke stroke) => LandShapes.Build(size,
            new LandShape { Kind = LandShapeKind.Drawn, Drawing = new() { Boxes = [box], Strokes = [stroke] } })!;

        Assert.True(field.IsLand(768, 768));
        Assert.True(inside.KeepsLand(With(inside)));
        Assert.False(alone.KeepsLand(With(alone)));
    }

    [Fact]
    public void Land_is_inside_the_boxes_and_sea_is_outside()
    {
        var field = Build(new(512, 512, 1792, 1792), new(2304, 2304, 3584, 3584));
        Assert.True(field.IsLand(1152, 1152));
        Assert.True(field.IsLand(2944, 2944));
        Assert.False(field.IsLand(2048, 2048));
        Assert.False(field.IsLand(100, 100));
        Assert.Equal(2, field.Islands().Islands.Count);
        Assert.Equal(0, Build().LandShare());
        Assert.Equal(0, Build(new LandBox(512, 512, 768, 768)).LandShare());
    }

    [Fact]
    public void A_water_box_cuts_land_even_if_it_was_drawn_first_or_is_a_small_inland_sea()
    {
        var land = new LandBox(512, 512, 3584, 3584);
        var cut = new LandBox(1920, 1920, 2176, 2176, CutsWater: true);
        Assert.True(Build(land).IsLand(2048, 2048));
        var lake = Build(cut, land);
        Assert.False(lake.IsLand(2048, 2048));
        Assert.True(lake.IsLand(2400, 2048));
        Assert.Equal(Cells(lake), Cells(Build(land, cut)));
    }

    [Fact]
    public void Overlapping_coasts_merge_but_overlapping_empty_corners_do_not()
    {
        var first = new LandBox(384, 480, 1664, 1760);
        var second = new LandBox(1216, 480, 2496, 1760);
        var third = new LandBox(2432, 1696, 3712, 2976);
        Assert.Single(Build(first, second).Islands().Islands);
        Assert.Equal(2, Build(first, second, third).Islands().Islands.Count);
    }

    [Theory]
    [InlineData(0, 1024, 1280, 2304, 0, 1664)]
    [InlineData(2816, 1024, 4096, 2304, 4096, 1664)]
    [InlineData(1024, 0, 2304, 1280, 1664, 0)]
    [InlineData(1024, 2816, 2304, 4096, 1664, 4096)]
    public void A_box_on_an_edge_runs_off_the_map(int x0, int z0, int x1, int z1, int x, int z)
    {
        var field = Build(new LandBox(x0, z0, x1, z1));
        Assert.True(field.IsLand(x, z));
        Assert.False(field.IsLand(0, 0));
        Assert.False(field.IsLand(4096, 4096));
    }

    [Fact]
    public void Moving_an_interior_box_translates_its_land()
    {
        var box = new LandBox(512, 512, 1792, 1792, Seed: 38, Roughness: 100);
        var moved = box with { X0 = 1536, X1 = 2816, Z0 = 2048, Z1 = 3328 };
        var before = Build(box);
        var after = Build(moved);
        for (int z = box.Z0; z < box.Z1; z += LandField.Cell)
            for (int x = box.X0; x < box.X1; x += LandField.Cell)
                Assert.Equal(before[x / LandField.Cell, z / LandField.Cell],
                    after[(x + 1024) / LandField.Cell, (z + 1536) / LandField.Cell]);
    }

    [Fact]
    public void A_seed_repeats_its_coast_and_a_new_seed_changes_it()
    {
        var box = new LandBox(512, 512, 1792, 1792, Seed: 38, Roughness: 100);
        var original = Cells(Build(box));
        Assert.Equal(original, Cells(Build(box)));
        Assert.NotEqual(original, Cells(Build(box with { Seed = 42 })));
    }

    [Fact]
    public void High_fill_is_capped_and_leaves_a_rounded_shore()
    {
        var box = new LandBox(512, 512, 3584, 3584, Roughness: 100, Fill: LandBox.MaxFill);
        var high = Build(box);
        Assert.Equal(Cells(high), Cells(Build(box with { Fill = 1000 })));
        Assert.True(high.LandShare() > Build(box with { Fill = 30 }).LandShare());
        Assert.True(high.IsLand(2048, 2048));
        for (int cell = 16; cell < 112; cell++)
        {
            Assert.False(high.IsLandCell(16, cell));
            Assert.False(high.IsLandCell(111, cell));
            Assert.False(high.IsLandCell(cell, 16));
            Assert.False(high.IsLandCell(cell, 111));
        }
        Assert.False(high.IsLand(800, 800)); // A corner is still water well inside the box.
    }

    [Fact]
    public void Same_land_compares_drawings_and_ignores_inactive_shape_settings()
    {
        var land = new LandBox(512, 512, 2048, 2048);
        var water = new LandBox(768, 768, 1280, 1280, CutsWater: true);
        var shape = Shape(land, water);
        Assert.True(Shape().SameLand(new LandShape { Kind = LandShapeKind.Drawn }));
        Assert.False(shape.SameLand(new LandShape { Kind = LandShapeKind.Island }));
        var same = Shape(water, land);
        same.Seed++;
        same.LandPercent++;
        Assert.True(shape.SameLand(same));
        Assert.False(shape.SameLand(Shape(land)));
        Assert.False(shape.SameLand(Shape(land, water with { Fill = 25 })));
        Assert.False(shape.SameLand(Shape(land with { Seed = 10 }, water)));

        var copy = shape.Clone();
        copy.Drawing!.Boxes.Clear();
        Assert.Equal(2, shape.Drawing!.Boxes.Count);
        Assert.False(shape.SameLand(copy));
    }

    [Fact]
    public void Draft_undo_and_redo_restore_add_move_resize_seed_and_delete_steps()
    {
        var land = new LandBox(512, 512, 1792, 1792);
        var saved = Shape(land).Drawing!;
        var water = land with { CutsWater = true, Order = 1 };
        var moved = water with { X0 = 1024, X1 = 2304 };
        var resized = moved with { X1 = 2048 };
        var rerolled = resized with { Seed = 100 };
        var draft = new LandDrawingHistory(saved);
        draft.Add(water);
        draft.Replace(1, moved, "move box");
        draft.Replace(1, resized, "resize box");
        draft.Replace(1, rerolled, "re-roll coast");
        draft.Delete(1);
        Assert.Equal("delete box", draft.UndoName);
        Assert.Single(draft.Boxes);
        foreach (var restored in new[] { rerolled, resized, moved, water })
        {
            Assert.True(draft.Undo());
            Assert.Equal(restored, draft.Boxes[1]);
        }
        Assert.True(draft.Undo());
        Assert.False(draft.Undo());
        Assert.Single(draft.Boxes);
        Assert.True(draft.Redo());
        Assert.Equal(water, draft.Boxes[1]);
        draft.Replace(1, water, "no change");
        Assert.Equal("move box", draft.RedoName);
        draft.Delete(1);
        Assert.False(draft.Redo());
        Assert.Equal(land, Assert.Single(saved.Boxes));
        draft.Snapshot().Boxes.Clear();
        Assert.Single(draft.Boxes);
    }

    [Fact]
    public async Task A_terrain_build_uses_the_drawing_and_undo_restores_the_ocean_and_drawing()
    {
        var shape = Shape();
        var shares = BiomeLayout.DefaultShares(BiomeTable.Vanilla);
        var plan = new BiomePlan(BiomeLayoutKind.Line, shares);
        var world = NewWorldGenerator.Create(new NewWorldOptions("Drawn", 2048, NoiseAmplitude: 0, Shape: shape, BiomePlan: plan),
            StampLibrary.Empty, null);
        var settings = GeneratorSettings.ForNewWorld(1, [], 35, shape, BiomeLayoutSettings.From(plan, 1, shape));
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var options = settings.Terrain.Clone();
        var drawing = new LandDrawing { Strokes = [new(false, [new(0, 256), new(1536, 256), new(1536, 1792), new(0, 1792)])] };
        options.Shape.Drawing = drawing;
        Assert.Equal(StampOp.DefaultWaterLevel, world.Water![640, 1024]);
        Assert.True(await edits.RunInBackgroundAsync(world, "Build World", session =>
        {
            var result = TerrainStage.Run(world, options, StampLibrary.Empty, RwgMixer.Empty, null, null, session,
                cancel: TestContext.Current.CancellationToken, replanBiomes: settings.Biomes);
            Assert.True(result.BiomesPlanned);
        }, session =>
        {
            session.TouchState(settings, () => settings.Terrain.Shape.Drawing,
                value => settings.Terrain.Shape.Drawing = (LandDrawing?)value, ReferenceEquals);
            settings.Terrain.Shape.Drawing = drawing;
        }, cancel: TestContext.Current.CancellationToken));
        Assert.Equal(0, world.Water[640, 1024]);
        Assert.Equal(StampOp.DefaultWaterLevel, world.Water[1900, 1024]);
        Assert.True(settings.BiomesOutOfDate);
        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Empty(settings.Terrain.Shape.Drawing!.Strokes);
        Assert.Equal(StampOp.DefaultWaterLevel, world.Water[640, 1024]);
        Assert.NotNull(undo.Redo());
        Assert.True(drawing.SameLand(settings.Terrain.Shape.Drawing));
        Assert.Equal(0, world.Water[640, 1024]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Project_round_trips_drawing_order_and_opens_format_seven_without_it(bool formatSeven)
    {
        var box = new LandBox(64, 64, 992, 992);
        var water = new LandBox(256, 256, 768, 768, CutsWater: true);
        var shape = Shape(box with { Order = 1 }, water with { Order = 4 });
        shape.Drawing!.Strokes.AddRange([Square(-32, 832) with { Order = 2 },
            Square(320, 608, cutsWater: true) with { Order = 3 }]);
        var world = NewWorldGenerator.Create(new NewWorldOptions("Outlines", 1024, NoiseAmplitude: 0, Shape: shape), StampLibrary.Empty, null);
        var plan = new BiomePlan(BiomeLayoutKind.Line, BiomeLayout.DefaultShares(BiomeTable.Vanilla));
        var generator = GeneratorSettings.ForNewWorld(3, [], 35, shape, BiomeLayoutSettings.From(plan, 3, shape));
        var directory = Directory.CreateTempSubdirectory("mapeditor-outlines-");
        try
        {
            string path = Path.Combine(directory.FullName, "outlines" + ProjectStore.Extension);
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = generator });
            if (formatSeven)
            {
                using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
                var entry = zip.GetEntry("project.json")!;
                JsonNode manifest;
                using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
                manifest["Format"] = 7;
                var savedGenerator = manifest["DrawnWorldSettings"]!["Generator"]!;
                foreach (var drawing in new[] { savedGenerator["Terrain"]!["Shape"]!["Drawing"]!,
                    savedGenerator["Biomes"]!["PlannedFor"]!["Drawing"]! })
                {
                    drawing.AsObject().Remove("Strokes");
                    foreach (var savedBox in drawing["Boxes"]!.AsArray())
                        savedBox!.AsObject().Remove("Order");
                }
                entry.Delete();
                using var output = zip.CreateEntry("project.json").Open();
                JsonSerializer.Serialize(output, manifest);
            }
            ProjectStore.Load(path, out var settings);
            var loaded = Assert.IsType<GeneratorSettings>(settings.Generator);
            var expected = formatSeven ? Shape(box, water) : shape.Clone();
            if (!formatSeven)
                expected.Drawing!.Strokes[0] = Square(0, 832) with { Order = 2 };
            Assert.True(expected.SameLand(loaded.Terrain.Shape));
            Assert.True(expected.SameLand(loaded.Biomes!.PlannedFor!));
            Assert.Equal(Cells(LandShapes.Build(1024, expected)!), Cells(LandShapes.Build(1024, loaded.Terrain.Shape)!));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Land_and_water_boxes_round_trip_in_a_project()
    {
        var shape = Shape(new(0, 64, 800, 992, Seed: 104, Fill: 66, Roughness: 75),
            new(320, 352, 608, 640, CutsWater: true, Seed: 227, Fill: 55, Roughness: 30));
        var world = NewWorldGenerator.Create(new NewWorldOptions("Drawn", 1024, NoiseAmplitude: 0, Shape: shape), StampLibrary.Empty, null);
        var plan = new BiomePlan(BiomeLayoutKind.Line, BiomeLayout.DefaultShares(BiomeTable.Vanilla));
        var generator = GeneratorSettings.ForNewWorld(3, [], 35, shape, BiomeLayoutSettings.From(plan, 3, shape));
        var directory = Directory.CreateTempSubdirectory("mapeditor-drawing-");
        try
        {
            string path = Path.Combine(directory.FullName, "drawing" + ProjectStore.Extension);
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = generator }.Clone());
            using (var zip = ZipFile.OpenRead(path))
            using (var manifest = JsonDocument.Parse(zip.GetEntry("project.json")!.Open()))
            {
                var root = manifest.RootElement;
                Assert.Equal(ProjectStore.FormatVersion, root.GetProperty("Format").GetInt32());
                // A format 4 reader sees no new enum in Settings before it can reject the format.
                Assert.Equal(JsonValueKind.Null, root.GetProperty("Settings").ValueKind);
                Assert.Equal("Drawn", root.GetProperty("DrawnWorldSettings").GetProperty("Generator")
                    .GetProperty("Terrain").GetProperty("Shape").GetProperty("Kind").GetString());
            }
            var reopened = ProjectStore.Load(path, out var settings);
            Assert.Equal(world.Water!.Data, reopened.Water!.Data);
            var loaded = Assert.IsType<GeneratorSettings>(settings.Generator);
            Assert.Equal(shape.Drawing!.Boxes, loaded.Terrain.Shape.Drawing!.Boxes);
            Assert.True(shape.SameLand(loaded.Terrain.Shape));
            Assert.False(loaded.BiomesOutOfDate);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(80)]
    [InlineData(240)]
    public void Brush_paints_exact_cell_centres_along_a_dot_or_line(int endX)
    {
        const int size = 256, width = size / LandField.Cell, radius = 32;
        LandPoint[] path = endX == 80 ? [new(80, 80)] : [new(80, 80), new(144, 80), new(endX, 80)];
        var stroke = Assert.IsType<LandStroke>(LandStroke.FromBrush(false, path, radius, size));
        var land = new bool[width * width];
        var forced = Enumerable.Repeat((sbyte)-1, land.Length).ToArray();
        stroke.Rasterize(size, width, land, forced);

        for (int i = 0; i < land.Length; i++)
        {
            int x = i % width * 32 + 16, z = i / width * 32 + 16;
            int dx = x - Math.Clamp(x, 80, endX), dz = z - 80;
            bool expected = dx * dx + dz * dz <= radius * radius;
            Assert.Equal(expected, land[i]);
            Assert.Equal(expected ? (sbyte)0 : (sbyte)-1, forced[i]);
        }
        Assert.Equal(land.Count(cell => cell), stroke.CellCount(size));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Erase_cuts_older_land_and_brush_restores_it(bool outline)
    {
        var drawing = new LandDrawing();
        if (outline) drawing.Strokes.Add(Square(512, 3584));
        else drawing.Boxes.Add(new(512, 512, 3584, 3584));
        LandPoint[] path = [new(1500, 2048), new(2600, 2048)];
        var history = new LandDrawingHistory(drawing);

        Assert.True(BuildDrawing(history.Snapshot()).IsLand(2048, 2048));
        history.AddStroke(LandStroke.FromBrush(true, path, 192, 4096)!);
        Assert.Equal("erase land", history.UndoName);
        Assert.False(BuildDrawing(history.Snapshot()).IsLand(2048, 2048));
        history.AddStroke(LandStroke.FromBrush(false, path, 192, 4096)!);
        Assert.True(BuildDrawing(history.Snapshot()).IsLand(2048, 2048));
        Assert.Equal("brush land", history.UndoName);

        Assert.True(history.Undo());
        Assert.Equal("brush land", history.RedoName);
        Assert.False(BuildDrawing(history.Snapshot()).IsLand(2048, 2048));
        Assert.True(history.Redo());
        Assert.True(BuildDrawing(history.Snapshot()).IsLand(2048, 2048));
    }

    [Fact]
    public void Brush_factory_thins_and_clamps_and_rejects_paths_that_paint_nothing()
    {
        var stroke = Assert.IsType<LandStroke>(LandStroke.FromBrush(true,
            [new(-20, -20), new(4, 0), new(160, 0), new(200, 0), new(999, 0), new(256, 36)],
            int.MaxValue, 256));
        Assert.Equal(LandStroke.MaxBrushRadius, stroke.Radius);
        Assert.True(stroke.CutsWater);
        Assert.Equal(new LandPoint[] { new(0, 0), new(160, 0), new(256, 36) }, stroke.Points);

        var dot = Assert.IsType<LandStroke>(LandStroke.FromBrush(false, [new(16, 16)], 0, 256));
        Assert.Equal(LandStroke.MinBrushRadius, dot.Radius);
        Assert.Null(LandStroke.FromBrush(false, [], 32, 256));
        Assert.Null(LandStroke.FromBrush(false, [new(0, 0)], LandStroke.MinBrushRadius, 256));
    }

    [Fact]
    public void Stroke_equality_and_same_land_include_radius()
    {
        var stroke = new LandStroke(false, [new(16, 16)]) { Radius = 32 };
        var wider = stroke with { Radius = 64 };
        Assert.NotEqual(stroke, wider);
        Assert.False(new LandDrawing { Strokes = [stroke] }.SameLand(new LandDrawing { Strokes = [wider] }));
    }

    [Fact]
    public void Format_eight_loads_brush_radii_and_treats_missing_radius_as_an_outline()
    {
        var shape = Shape();
        shape.Drawing!.Strokes.AddRange([
            Square(32, 800) with { Order = 1 },
            new(true, [new(400, 400)]) { Order = 2, Radius = 192 },
            new(false, [new(1200, 400)]) { Order = 3, Radius = 600 },
        ]);
        var world = NewWorldGenerator.Create(new NewWorldOptions("Brush strokes", 1024, NoiseAmplitude: 0, Shape: shape),
            StampLibrary.Empty, null);
        var plan = new BiomePlan(BiomeLayoutKind.Line, BiomeLayout.DefaultShares(BiomeTable.Vanilla));
        var generator = GeneratorSettings.ForNewWorld(3, [], 35, shape, BiomeLayoutSettings.From(plan, 3, shape));
        var directory = Directory.CreateTempSubdirectory("mapeditor-brushes-");
        try
        {
            string path = Path.Combine(directory.FullName, "drawing" + ProjectStore.Extension);
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = generator });
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("project.json")!;
                JsonNode manifest;
                using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
                Assert.Equal(8, manifest["Format"]!.GetValue<int>());
                var strokes = manifest["DrawnWorldSettings"]!["Generator"]!["Terrain"]!["Shape"]!["Drawing"]!["Strokes"]!;
                Assert.Equal(192, strokes[1]!["Radius"]!.GetValue<int>());
                strokes[0]!.AsObject().Remove("Radius");
                entry.Delete();
                using var output = zip.CreateEntry("project.json").Open();
                JsonSerializer.Serialize(output, manifest);
            }
            ProjectStore.Load(path, out var settings);
            var loaded = settings.Generator!.Terrain.Shape.Drawing!.Strokes;
            Assert.Equal(3, loaded.Count);
            Assert.Equal(0, loaded[0].Radius);
            Assert.Equal(4, loaded[0].Points.Count);
            Assert.Equal(192, loaded[1].Radius);
            Assert.True(loaded[1].CutsWater);
            Assert.Equal(LandStroke.MaxBrushRadius, loaded[2].Radius);
            Assert.Equal(3, loaded[2].Order);
            Assert.Equal(new LandPoint(1024, 400), Assert.Single(loaded[2].Points));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static float[] Cells(LandField field) =>
        [.. Enumerable.Range(0, field.Width * field.Width).Select(i => field[i % field.Width, i / field.Width])];
}
