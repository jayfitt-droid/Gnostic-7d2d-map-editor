using System.Diagnostics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class ErosionTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Moves_material_downhill(bool water, bool weather)
    {
        var world = weather ? Ridge(64) : Watershed(64);
        ushort[] before = (ushort[])world.Height.Data.Clone();
        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(world, "Erode", session =>
            Erosion.Run(world, PrefabLibrary.Empty, new(1, Water: water, Weather: weather), session)));

        Assert.True(world.Height[32, 32] < before[32 + 32 * 64]);
        if (weather)
        {
            Assert.True(world.Height[12, 32] > before[12 + 32 * 64]);
            Assert.True(world.Height[32, 32] - world.Height[31, 32] < before[32 + 32 * 64] - before[31 + 32 * 64]);
            Assert.InRange(world.Height.Data.Sum(h => (long)h) - before.Sum(h => (long)h), -4096, 4096);
        }
        else
            Assert.Contains(Enumerable.Range(0, before.Length), i => world.Height.Data[i] > before[i]);
        Assert.NotNull(undo.Undo());
        Assert.True(world.Height.Data.AsSpan().SequenceEqual(before));
        Assert.Null(undo.Undo());
    }

    [Fact]
    public void A_shallow_sink_never_becomes_a_mound()
    {
        var world = Surface(64, (x, z) => 40 + 0.10f * Math.Max(Math.Abs(x - 32), Math.Abs(z - 32)));
        var before = world.Height.Clone();
        Run(world, new(1, Weather: false));

        // Sediment can shift the lowest sample within the basin. The floor should stay below
        // its rim, and the deposit should span more than the single lowest cell.
        int deposited = 0;
        for (int z = 31; z <= 33; z++)
            for (int x = 31; x <= 33; x++)
            {
                Assert.True(world.Height[x, z] <= before[36, 32],
                    $"Sample {x}, {z} rose to {World.HeightToMetres(world.Height[x, z]):F3} m.");
                if (world.Height[x, z] > before[x, z]) deposited++;
            }
        Assert.True(deposited >= 2);
    }

    [Fact]
    public void Sediment_settles_on_flat_ground_with_a_bounded_depth()
    {
        var world = Surface(128, (x, _) => 40 + 0.8f * Math.Max(0, 56 - x));
        Run(world, new(1, Weather: false));

        ushort flat = TerrainBrush.ToRaw(40);
        ushort ceiling = TerrainBrush.ToRaw(40.08f);
        int deposits = 0;
        for (int z = 8; z < 120; z++)
            for (int x = 57; x < 120; x++)
            {
                ushort height = world.Height[x, z];
                Assert.True(height <= ceiling);
                if (height > flat) deposits++;
            }
        Assert.True(deposits > 10, $"Only {deposits} flat cells received sediment.");
    }

    [Fact]
    public void A_bilinear_deposit_respects_a_pit_corner_below_the_other_corners()
    {
        var source = new Grid<ushort>(16, 16);
        source.Data.AsSpan().Fill(TerrainBrush.ToRaw(40));
        source[7, 7] = TerrainBrush.ToRaw(39);
        source[10, 10] = TerrainBrush.ToRaw(38);
        float[] ground = Array.ConvertAll(source.Data, World.HeightToMetres);

        // The bottom-right corner is a pit. The diagonally opposite corner has a flat ceiling.
        int pit = 7 * 16 + 7;
        HydraulicErosion.Deposit(ground, null, pit - 17, 16, 0.5f, 0.5f, 8, source, 6, 6);

        Assert.InRange(ground[pit], 39.99f, 40 - 1f / 257);
        Assert.InRange(ground[pit - 17], 40.079f, 40.081f);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Erosion_respects_the_project_sea_level_and_preserves_already_low_ground(bool water, bool weather)
    {
        const byte seaLevel = 50;
        var world = Surface(128, (x, _) => x % 8 == 0 ? 50.8f : 49.4f);
        var original = world.Height.Clone();
        var unguarded = world.Clone();
        var settings = new ErosionSettings(1, Water: water, Weather: weather);
        Run(unguarded, settings);
        Run(world, settings with { SeaLevel = seaLevel });

        ushort floor = (ushort)Math.Ceiling((seaLevel + 0.5) * 257);
        Assert.Contains(Enumerable.Range(0, original.Data.Length), i =>
            unguarded.Height.Data[i] < Math.Min(original.Data[i], floor));
        for (int i = 0; i < original.Data.Length; i++)
            Assert.True(world.Height.Data[i] >= Math.Min(original.Data[i], floor));
    }

    [Fact]
    public void Only_tiles_with_changed_rounded_heights_are_captured_for_undo()
    {
        var world = Surface(192, (x, z) => 40 + Math.Max(0, 15 - Math.Abs(x - 96) - Math.Abs(z - 96)) * 2);
        var before = world.Height.Clone();
        var session = new EditSession("Erode", world);
        var region = new GridRect(24, 37, 153, 152);

        Erosion.Run(world, PrefabLibrary.Empty, new(1, Water: false), session, region,
            cancel: TestContext.Current.CancellationToken);

        Assert.Equal(new GridRect(64, 64, 128, 128), session.Bounds);
        Assert.Equal(64 * 64 * sizeof(ushort), session.ToStep().Bytes);
        session.Rollback();
        Assert.True(world.Height.Data.AsSpan().SequenceEqual(before.Data));
    }

    [Fact]
    public void Rolling_weather_rows_match_two_passes_with_a_full_height_buffer()
    {
        const int size = 259;
        var world = Surface(size, (x, z) => 40 + 9 * MathF.Sin(x / 4f) * MathF.Cos(z / 5f));
        float[] expected = Array.ConvertAll(world.Height.Data, World.HeightToMetres);
        for (int pass = 0; pass < 2; pass++)
        {
            var next = new float[expected.Length];
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                {
                    int i = z * size + x;
                    float change = Transfer(x - 1, z) + Transfer(x + 1, z);
                    change += Transfer(x, z - 1) + Transfer(x - 1, z - 1) + Transfer(x + 1, z - 1);
                    change += Transfer(x, z + 1) + Transfer(x - 1, z + 1) + Transfer(x + 1, z + 1);
                    next[i] = expected[i] + change * 0.1f;

                    float Transfer(int nx, int nz)
                    {
                        if ((uint)nx >= size || (uint)nz >= size) return 0;
                        bool diagonal = nx != x && nz != z;
                        float talus = diagonal ? 0.7f * 1.41421356f : 0.7f;
                        float drop = expected[nz * size + nx] - expected[i];
                        float excess = MathF.CopySign(Math.Max(0, Math.Abs(drop) - talus), drop);
                        return diagonal ? excess * 0.70710678f : excess;
                    }
                }
            expected = next;
        }

        var session = new EditSession("Erode", world);
        Erosion.Run(world, PrefabLibrary.Empty, new(1, Water: false), session, maxWorkers: 7,
            cancel: TestContext.Current.CancellationToken);
        Assert.True(world.Height.Data.AsSpan().SequenceEqual(Array.ConvertAll(expected, TerrainBrush.ToRaw)));
    }

    [Fact]
    public void Changing_the_seed_changes_droplet_paths_for_a_dab_at_the_same_position()
    {
        ushort[] Dab(int seed)
        {
            var world = Watershed(128);
            Assert.True(new EditRunner(new UndoStack()).Run(world, "Erode", session =>
                Erosion.Dab(world, PrefabLibrary.Empty, 28, 56, new(24), new(1, seed, Weather: false), session)));
            return world.Height.Data;
        }

        var first = Dab(1);
        Assert.True(first.AsSpan().SequenceEqual(Dab(1)));
        Assert.False(first.AsSpan().SequenceEqual(Dab(2)));
    }

    [Fact]
    public void Runoff_crosses_road_paint_but_stops_at_water_without_writing_a_berm()
    {
        var plain = Surface(96, (x, _) => 100 - 0.4f * x);
        var road = plain.Clone();
        var lake = plain.Clone();
        road.Roads = new(96, 96);
        lake.Water = new(96, 96);
        for (int z = 0; z < 96; z++)
        {
            road.Roads.Row(z)[48..58].Fill((byte)RoadType.Asphalt);
            lake.Water.Row(z)[48..58].Fill(90);
        }

        Run(road, new(1, Weather: false));
        Run(lake, new(1, Weather: false));
        for (int z = 8; z < 88; z++)
        {
            Assert.True(plain.Height.Row(z)[48..58].SequenceEqual(road.Height.Row(z)[48..58]));
            Assert.True(plain.Height.Row(z)[48..58].SequenceEqual(lake.Height.Row(z)[48..58]));
            Assert.True(road.Height[47, z] - plain.Height[47, z] < TerrainBrush.ToRaw(0.12f));
            Assert.True(lake.Height[47, z] - plain.Height[47, z] < TerrainBrush.ToRaw(0.12f));
        }
        // The same drops start on the dry ground downstream in each run. A difference past
        // the blend band requires the incoming flow to behave differently at the two barriers.
        double downstreamDifference = Enumerable.Range(10, 76)
            .Average(z => Enumerable.Range(66, 9)
                .Average(x => Math.Abs(road.Height[x, z] - lake.Height[x, z])));
        Assert.True(downstreamDifference > TerrainBrush.ToRaw(0.1f));
    }

    [Theory]
    [InlineData(BrushFalloff.Hard)]
    [InlineData(BrushFalloff.Smooth)]
    public void Brush_leaves_a_fan_on_flatter_ground_without_a_rim(BrushFalloff falloff)
    {
        var world = Surface(128, (x, z) =>
            40 + 30 * MathF.Exp(-MathF.Pow((x - 39) / 14f, 2)) + 0.0015f * MathF.Pow(z - 64, 2));
        var before = world.Height.Clone();
        var tip = new BrushTip(30, BrushShape.Square, falloff);
        var runner = new EditRunner(new UndoStack());
        var brush = new Erosion.Stroke(world, PrefabLibrary.Empty);
        Assert.True(runner.Run(world, "Erode", session =>
        {
            for (int i = 0; i < 4; i++)
                brush.Dab(60, 64, tip, new(1, i, Weather: false), session);
        }));

        var fan = new GridRect(62, 54, 78, 74);
        int deposits = 0;
        for (int z = fan.Z0; z < fan.Z1; z++)
            for (int x = fan.X0; x < fan.X1; x++)
                if (world.Height[x, z] - before[x, z] >= TerrainBrush.ToRaw(0.05f)) deposits++;
        Assert.True(deposits >= 12, $"Only {deposits} samples gained sediment on the lower slope.");
        for (int z = 36; z < 92; z++)
        {
            Assert.Equal(before[90, z], world.Height[90, z]);
            Assert.True(world.Height[89, z] - before[89, z] < TerrainBrush.ToRaw(0.5f));
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Larger_regions_keep_the_same_erosion_depth(bool water, bool weather)
    {
        const int size = 1152;
        var world = new World { Name = "Resolution", Size = size, Height = new Grid<ushort>(size, size) };
        var row = new ushort[size];
        for (int x = 0; x < size; x++)
            row[x] = TerrainBrush.ToRaw(40 + 90 * MathF.Exp(-MathF.Pow((x % 256 - 128) / 40f, 2)));
        for (int z = 0; z < 96; z++) row.CopyTo(world.Height.Row(z));
        var settings = new ErosionSettings(Water: water, Weather: weather);
        Run(world, settings, new(0, 12, 300, 84));
        double smallDepth = AverageDepth(world);
        for (int z = 0; z < 96; z++) row.CopyTo(world.Height.Row(z));
        Run(world, settings, new(0, 12, size, 84));
        double largeDepth = AverageDepth(world);
        Assert.True(smallDepth > 0);
        Assert.InRange(largeDepth / smallDepth, 0.8, 1.25);

        double AverageDepth(World terrain) => Enumerable.Range(22, 52)
            .Average(z => Enumerable.Range(100, 57).Average(x => Math.Max(0, row[x] - terrain.Height[x, z])));
    }

    [Fact]
    public void Default_pass_deepens_channels_and_builds_fans()
    {
        var world = Surface(256, (x, z) =>
            38 + 95 * MathF.Exp(-x * x / 3600f) + 0.004f * MathF.Pow(z % 64 - 32, 2));
        ushort[] before = (ushort[])world.Height.Data.Clone();
        Run(world, new(Weather: false));

        Assert.Contains(Enumerable.Range(25, 70), x => before[32 * 256 + x] - world.Height[x, 32] > 257 / 2);
        Assert.Contains(Enumerable.Range(90, 60), x => world.Height[x, 32] - before[32 * 256 + x] > 257 / 4);
    }

    [Fact]
    public void Water_cuts_channels_across_an_initially_smooth_contour()
    {
        var world = Surface(256, (x, z) => 180 - 0.52f * x + 0.06f * MathF.Cos(z * 0.21f));
        double Spread()
        {
            var sorted = Enumerable.Range(8, 56).Select(i => i * 4)
                .Select(z => Enumerable.Range(z, 4).Average(k => (double)World.HeightToMetres(world.Height[120, k])))
                .Order().ToArray();
            return sorted[^6] - sorted[5];
        }

        double before = Spread();
        Run(world, new(Weather: false));

        Assert.InRange(before, 0, 0.2);
        Assert.True(Spread() > before + 1, $"Contour spread changed from {before:F2} m to {Spread():F2} m.");
    }

    [Fact]
    public void Dab_protects_built_and_wet_ground_and_blends_at_edges()
    {
        var world = Ridge(64);
        var before = world.Height.Clone();
        var roads = world.Roads = new Grid<byte>(64, 64);
        var water = world.Water = new Grid<byte>(64, 64);
        roads.Row(10).Fill((byte)RoadType.Asphalt);
        roads.Row(28).Fill((byte)RoadType.Water);
        water.Row(50)[26..42].Fill(80);
        var poi = new PrefabInfo("test_tile", "", new Int3(5, 5, 7), 0, 0, 0, [], null);
        world.Prefabs.Add(new() { Name = poi.Name, Position = new(world.GridToWorld(29), 50, world.GridToWorld(35)), Rotation = 1 });
        world.Prefabs.Add(new() { Name = BridgeOp.Tile, Position = new(world.GridToWorld(5), 50, world.GridToWorld(35)) });
        var stored = new StoredPrefabInfo("missing_tile", new(6, 5, 3), 0, 0, [], 0, false, false, true);
        world.Prefabs.Add(new() { Name = stored.Name, Position = new(world.GridToWorld(29), 50, world.GridToWorld(58)) });
        var library = PrefabLibrary.Of([poi]);
        var runner = new EditRunner(new UndoStack());
        // A square hard brush gives the same unmasked strength on every row.
        Assert.True(runner.Run(world, "Erode", session => Erosion.Dab(world, library, 32, 32,
            new BrushTip(33, BrushShape.Square, BrushFalloff.Hard), new(1, Water: false), session, [stored])));

        Assert.True(before.Row(10).SequenceEqual(world.Height.Row(10)));
        Assert.True(before.Row(50)[26..42].SequenceEqual(world.Height.Row(50)[26..42]));
        for (int z = 35; z < 40; z++)
            Assert.True(before.Row(z)[29..36].SequenceEqual(world.Height.Row(z)[29..36]));
        for (int z = 35; z < 44; z++)
            Assert.True(before.Row(z)[5..19].SequenceEqual(world.Height.Row(z)[5..19]));
        for (int z = 58; z < 61; z++)
            Assert.True(before.Row(z)[29..35].SequenceEqual(world.Height.Row(z)[29..35]));
        int atEdge = before[32, 11] - world.Height[32, 11];
        int away = before[32, 20] - world.Height[32, 20];
        Assert.InRange(atEdge, 1, away - 1);
        Assert.Equal(away, before[32, 28] - world.Height[32, 28]);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(576)]
    public void Seeded_water_pass_repeats_exactly(int size)
    {
        ushort[] Erode(int seed, int workers)
        {
            var world = Ridge(size);
            world.Roads = new(size, size);
            world.Water = new(size, size);
            world.Roads.Row(size / 2).Fill((byte)RoadType.Gravel);
            world.Water.Row(size / 3).Fill(80);
            Assert.True(new EditRunner(new UndoStack()).Run(world, "Erode", session =>
                Erosion.Run(world, PrefabLibrary.Empty, new(1, seed), session, maxWorkers: workers)));
            return world.Height.Data;
        }

        var first = Erode(42, 1);
        Assert.True(first.AsSpan().SequenceEqual(Erode(42, 8)));
        Assert.False(first.AsSpan().SequenceEqual(Erode(43, 8)));
    }

    [Fact]
    public void Brush_stays_inside_its_tip_and_one_undo_restores_the_stroke()
    {
        var world = Ridge(64);
        var before = world.Height.Clone();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var stroke = runner.Begin(world, "Erode");
        var tip = new BrushTip(12);
        var brush = new Erosion.Stroke(world, PrefabLibrary.Empty);
        Assert.True(runner.Step(stroke, s => brush.Dab(30, 32, tip, new(1), s)));
        Assert.True(runner.Step(stroke, s => brush.Dab(34, 32, tip, new(1), s)));
        Assert.True(runner.Commit(stroke));
        Assert.True(world.Height[32, 32] < before[32, 32]);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                if (tip.Distance(x - 30, z - 32) >= 1 && tip.Distance(x - 34, z - 32) >= 1)
                    Assert.Equal(before[x, z], world.Height[x, z]);
        Assert.NotNull(undo.Undo());
        Assert.True(before.Data.AsSpan().SequenceEqual(world.Height.Data));
        Assert.Null(undo.Undo());
    }

    [Fact]
    public void Reused_stroke_buffers_match_fresh_buffers_after_a_smaller_dab()
    {
        var first = Ridge(256);
        var second = first.Clone();
        var runner = new EditRunner(new UndoStack());
        var brush = new Erosion.Stroke(first, PrefabLibrary.Empty);
        Assert.True(runner.Run(first, "Erode", s =>
        {
            brush.Dab(100, 82, new(100), new(), s);
            brush.Dab(96, 142, new(18, BrushShape.Square, RotationDegrees: 30), new(), s);
        }));
        Assert.True(runner.Run(second, "Erode", s =>
        {
            Erosion.Dab(second, PrefabLibrary.Empty, 100, 82, new(100), new(), s);
            Erosion.Dab(second, PrefabLibrary.Empty, 96, 142, new(18, BrushShape.Square, RotationDegrees: 30), new(), s);
        }));
        Assert.True(first.Height.Data.AsSpan().SequenceEqual(second.Height.Data));
    }

    [Fact]
    public void A_brush_with_water_and_weather_off_does_not_create_an_undo_step()
    {
        var world = Ridge(64);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var stroke = runner.Begin(world, "Erode");
        Assert.True(runner.Step(stroke, s =>
            Assert.True(Erosion.Dab(world, PrefabLibrary.Empty, 32, 32, new(20),
                new(Water: false, Weather: false), s).IsEmpty)));
        Assert.False(runner.Commit(stroke));
        Assert.Null(undo.Undo());
    }

    [Fact]
    public void Protection_tiles_share_solid_water_and_blend_across_tile_edges()
    {
        var world = Ridge(320);
        var water = world.Water = new(320, 320);
        for (int z = 0; z < 192; z++) water.Row(z)[..63].Fill(100);
        for (int z = 0; z < 192; z++) water.Row(z)[128..].Fill(100);
        var bounds = new GridRect(0, 0, 320, 320);
        var footprints = new ErosionFootprints(world, PrefabLibrary.Empty, world.Prefabs, null);
        var mask = ErosionProtection.Build(world, footprints, bounds, TestContext.Current.CancellationToken, true)!;
        Assert.True(mask.IsProtected(62, 20));
        Assert.Equal(4, mask.TileAt(64, 20)![20 * ErosionProtection.Tile]);
        Assert.Same(mask.TileAt(192, 40), mask.TileAt(192, 104));
        Assert.Null(mask.TileAt(192, 270));
    }

    [Fact]
    public void Regional_pass_keeps_the_boundary_and_the_ground_outside()
    {
        var world = Ridge(64);
        var before = world.Height.Clone();
        var region = new GridRect(8, 16, 56, 48);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Erode", session =>
            Erosion.Run(world, PrefabLibrary.Empty, new(1, Water: false), session, region, feather: 8)));
        Assert.True(world.Height[32, 32] < before[32, 32]);
        Assert.Equal(before[32, 16], world.Height[32, 16]);
        Assert.InRange(before[32, 17] - world.Height[32, 17], 1, before[32, 32] - world.Height[32, 32] - 1);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                if (!region.Contains(x, z)) Assert.Equal(before[x, z], world.Height[x, z]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Whole_map_erosion_clears_the_plan_and_records_history_only_when_ground_changes(bool changesGround)
    {
        var world = changesGround ? Ridge(64) : Surface(64, (_, _) => 40);
        var before = world.Height.Clone();
        var undo = new UndoStack();
        var history = new ProjectHistory(undo, []);
        var runner = new EditRunner(undo);
        runner.Committed += (_, edit) => history.RecordEdit(edit);
        var plan = new RoadPlan(1, false, [], [], []);
        var generator = new GeneratorSettings { RoadPlan = plan };

        var result = await Erosion.RunWholeMapAsync(runner, world, PrefabLibrary.Empty, new(1, Water: false),
            generator, cancel: TestContext.Current.CancellationToken);
        var bounds = Assert.IsType<GridRect>(result);
        Assert.Equal(changesGround, !bounds.IsEmpty);
        if (changesGround)
        {
            Assert.False(world.Height.Data.AsSpan().SequenceEqual(before.Data));
            Assert.Null(generator.RoadPlan);
            Assert.Equal("Erode whole map", Assert.Single(history.Entries).Text);
            Assert.Equal("Erode whole map", history.Undo()?.Name);
        }
        else
        {
            Assert.Empty(history.Entries);
            Assert.False(undo.CanUndo);
        }
        Assert.Equal(before.Data, world.Height.Data);
        Assert.Same(plan, generator.RoadPlan);
    }

    [Fact]
    public async Task Cancel_after_write_rolls_back_every_cell()
    {
        var world = Ridge(256);
        var before = world.Height.Clone();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var plan = new RoadPlan(1, false, [], [], []);
        var generator = new GeneratorSettings { RoadPlan = plan };
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Exception? error = null;
        bool wrote = false;
        runner.Failed += (_, e) => error = e.Error;
        var progress = new SyncProgress(value =>
        {
            if (value <= 0.75) return;
            wrote = !before.Row(32).SequenceEqual(world.Height.Row(32));
            cancel.Cancel();
        });
        Assert.Null(await Erosion.RunWholeMapAsync(runner, world, PrefabLibrary.Empty, new(1), generator, progress,
            cancel.Token));
        Assert.True(wrote);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.True(world.Height.Data.AsSpan().SequenceEqual(before.Data));
        Assert.Same(plan, generator.RoadPlan);
        Assert.Null(undo.Undo());
    }

    internal static World Ridge(int size)
    {
        var world = new World { Name = "Ridge", Size = size, Height = new Grid<ushort>(size, size) };
        var row = new ushort[size];
        for (int x = 0; x < size; x++)
            row[x] = TerrainBrush.ToRaw(30 + 2 * Math.Max(0, 20 - Math.Abs(x % 64 - 32)));
        for (int z = 0; z < size; z++) row.AsSpan().CopyTo(world.Height.Row(z));
        return world;
    }

    private static World Watershed(int size) => Surface(size, (x, _) =>
        40 + 26 * MathF.Exp(-MathF.Pow((x - 32) / 11f, 2)));

    private static World Surface(int size, Func<int, int, float> metres)
    {
        var world = new World { Name = "Terrain", Size = size, Height = new Grid<ushort>(size, size) };
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++) world.Height[x, z] = TerrainBrush.ToRaw(metres(x, z));
        return world;
    }

    private static void Run(World world, ErosionSettings settings, GridRect? region = null) =>
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Erode", session =>
            Erosion.Run(world, PrefabLibrary.Empty, settings, session, region, cancel: TestContext.Current.CancellationToken)));

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ErosionTimingCollection
{
    public const string Name = "Erosion timing";
}

/// <summary>Runs alone: other test classes running at the same time would starve the parallel pass of threads.</summary>
[Collection(ErosionTimingCollection.Name)]
public sealed class ErosionTimingTests
{
    [Fact]
    public void Pass_on_two_kilometre_map_finishes_within_budget()
    {
        var world = ErosionTests.Ridge(2048);
        var timer = Stopwatch.StartNew();
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Erode", session =>
            Erosion.Run(world, PrefabLibrary.Empty, new(1), session, cancel: TestContext.Current.CancellationToken)));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(30), $"Erosion took {timer.Elapsed}.");
    }
}
