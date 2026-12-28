using System.Buffers.Binary;
using System.Security.Cryptography;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

public sealed class MountainRangeTests
{
    private const int Size = 256;
    private static readonly (int X, int Z)[] Square = [(16, 16), (239, 16), (239, 239), (16, 239)];
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void Delta_is_zero_on_and_outside_the_outline()
    {
        (int X, int Z)[] triangle = [(10, 10), (90, 50), (10, 90)];
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(Size, triangle, new(), Cancel));

        Assert.Equal(0, delta.At(50, 30));
        Assert.Equal(0, delta.At(12, 11));
        Assert.Equal(0, delta.At(10, 51));
        Assert.Equal(0, delta.At(90, 50));
        Assert.Equal(0, delta.At(85, 80));
        Assert.Equal(0, delta.At(9, 50));
        Assert.True(delta.At(35, 50) > 0);
    }

    [Theory]
    [InlineData(MountainRangeType.Mountains, MountainRangeFoothills.Gentle)]
    [InlineData(MountainRangeType.Hills, MountainRangeFoothills.Steep)]
    [InlineData(MountainRangeType.Highland, MountainRangeFoothills.RockSteps)]
    [InlineData(MountainRangeType.Mountains, MountainRangeFoothills.Mixed)]
    public void Peak_matches_height_and_negative_height_mirrors_the_range(
        MountainRangeType type, MountainRangeFoothills foothills)
    {
        var settings = new MountainRangeSettings(type, foothills, Height: 91, SlopeWidth: 60);
        var positive = Plan(settings).Tiles.SelectMany(tile => tile).ToArray();
        var negative = Plan(settings with { Height = -91 }).Tiles.SelectMany(tile => tile).ToArray();

        Assert.InRange(positive.Max(), 90.99f, 91.01f);
        Assert.InRange(negative.Min(), -91.01f, -90.99f);
        Assert.True(positive.All(d => d >= 0));
        Assert.True(positive.Zip(negative, (a, b) => a == -b).All(same => same));
    }

    [Theory]
    [InlineData(MountainRangeType.Mountains)]
    [InlineData(MountainRangeType.Hills)]
    [InlineData(MountainRangeType.Highland)]
    public void Full_roughness_and_crags_never_lower_a_raised_range(MountainRangeType type)
    {
        for (int seed = 1; seed <= 12; seed++)
        {
            var settings = new MountainRangeSettings(type, MountainRangeFoothills.Gentle, Height: 120, SlopeWidth: 50,
                RidgeSpacing: MountainRangeSettings.MinRidgeSpacing, Roughness: 100, CraggyPeaks: 100, Seed: seed);
            var cells = Plan(settings).Tiles.SelectMany(tile => tile).ToArray();
            Assert.True(cells.All(d => d >= 0), $"seed {seed}: min {cells.Min()}");
            Assert.InRange(cells.Max(), 119.99f, 120.01f);
        }
    }

    [Fact]
    public void Seed_is_repeatable_and_changes_the_range()
    {
        var settings = new MountainRangeSettings(Seed: 27);
        var outline = Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(Size, Square, Cancel));
        var first = MountainRange.Plan(outline, settings, Cancel).Tiles.SelectMany(tile => tile).ToArray();
        var other = MountainRange.Plan(outline, settings with { Seed = -27 }, Cancel);
        Assert.True(first.SequenceEqual(Plan(settings).Tiles.SelectMany(tile => tile)));
        Assert.False(first.SequenceEqual(other.Tiles.SelectMany(tile => tile)));
        Assert.True(first.SequenceEqual(MountainRange.Plan(outline, settings, Cancel).Tiles.SelectMany(tile => tile)));
    }

    [Fact]
    public void Distance_is_euclidean_across_tile_seams_and_exterior_gaps()
    {
        (int X, int Z)[] trace = [(3, 6), (176, 41), (176, 101), (51, 85), (148, 166), (26, 182)];
        var outline = Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(Size, trace, Cancel));
        var distances = new Grid<float>(Size, Size);
        foreach (var (area, cells) in outline.Tiles)
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                    distances[x, z] = cells[z % EditSession.TileSize * EditSession.TileSize + x % EditSession.TileSize];

        var exterior = new List<(int X, int Z)>();
        for (int z = outline.Bounds.Z0; z < outline.Bounds.Z1; z++)
            for (int x = outline.Bounds.X0; x < outline.Bounds.X1; x++)
                if (distances[x, z] == 0) exterior.Add((x, z));

        for (int z = 15; z < 180; z += 7)
            for (int x = 14; x < 177; x += 7)
            {
                if (distances[x, z] == 0) continue;
                int nearest = int.MaxValue;
                foreach (var (qx, qz) in exterior)
                    nearest = Math.Min(nearest, (qx - x) * (qx - x) + (qz - z) * (qz - z));
                Assert.Equal(MathF.Sqrt(nearest), distances[x, z]);
            }
    }

    [Fact]
    public void Corner_to_corner_outline_only_allocates_tiles_with_interior_cells()
    {
        const int size = 16384;
        const int stripWidth = 12;
        (int X, int Z)[] outline = [(0, 0), (stripWidth, 0), (size - 1, size - 1 - stripWidth), (size - 1, size - 1)];
        var measured = Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(size, outline, Cancel));
        var delta = MountainRange.Plan(measured, new(), Cancel);

        Assert.Equal(new GridRect(0, 0, size, size), delta.Bounds);
        int capacity = 2 * (size / EditSession.TileSize) * EditSession.TileSize * EditSession.TileSize;
        Assert.InRange(measured.Tiles.Sum(tile => tile.Cells.Length), 1, capacity);
        Assert.InRange(delta.Tiles.Sum(tile => tile.Length), 1, capacity);
        Assert.All(measured.Tiles, tile => Assert.Contains(tile.Cells, distance => distance > 0));
        Assert.True(delta.At(size / 2 + 6, size / 2) > 0);
        Assert.Equal(0, delta.At(size / 2, size / 2));
        Assert.Equal(0, delta.At(size / 2 + 50, size / 2));
    }

    [Fact]
    public void Narrow_outline_between_profile_samples_still_reaches_the_requested_height()
    {
        (int X, int Z)[] trace = [(10, 10), (160, 10), (160, 12), (10, 12)];
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(Size, trace, new(Height: 30), Cancel));

        Assert.InRange(delta.Tiles.Max(tile => tile.Max()), 29.99f, 30.01f);
        Assert.True(delta.At(80, 11) > 0);
        Assert.Equal(0, delta.At(80, 10));
        Assert.Equal(0, delta.At(80, 12));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void Ground_under_roads_prefabs_bridges_and_water_is_protected(int height)
    {
        var world = MakeWorld();
        world.Roads = new(Size, Size);
        world.Roads[95, 80] = (byte)RoadType.Asphalt;
        world.Roads[105, 80] = (byte)RoadType.Gravel;
        world.Water = new(Size, Size);
        world.Water[125, 80] = 60;
        world.Prefabs.Add(new() { Name = "missing_tile", Position = new(world.GridToWorld(140), 50, world.GridToWorld(120)) });
        world.Prefabs.Add(new() { Name = BridgeOp.Tile, Position = new(world.GridToWorld(55), 50, world.GridToWorld(120)) });
        var stored = new StoredPrefabInfo("missing_tile", new(6, 5, 3), 0, 0, [], 0, false, false, true);
        var delta = Plan(new(Height: height, SlopeWidth: 50));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, [stored], cancel: Cancel);
        var unprotected = MountainRange.Prepare(MakeWorld(), PrefabLibrary.Empty, delta, cancel: Cancel);

        foreach (var (x, z) in new[] { (95, 80), (105, 80), (125, 80), (145, 122), (57, 122) })
        {
            Assert.NotEqual(world.Height[x, z], unprotected.ReadHeight(world.Height, x, z));
            Assert.Equal(world.Height[x, z], patch.ReadHeight(world.Height, x, z));
        }
        Assert.Equal(world.Height[96, 80], patch.ReadHeight(world.Height, 96, 80));
        Assert.Equal(world.Height[95, 86], patch.ReadHeight(world.Height, 95, 86));
        int near = Math.Abs(patch.ReadHeight(world.Height, 95, 110) - world.Height[95, 110]);
        int full = Math.Abs(unprotected.ReadHeight(world.Height, 95, 110) - world.Height[95, 110]);
        Assert.InRange(near, 1, full - 1);
    }

    [Fact]
    public void Protection_distances_include_road_cells_outside_the_outline_across_block_seams()
    {
        const int size = 768;
        var world = new World { Name = "Road outside range", Size = size, Height = new(size, size), Roads = new(size, size) };
        (int X, int Z)[] trace = [(260, 260), (660, 260), (660, 660), (260, 660)];
        (int X, int Z)[] roads = [(470, 240), (240, 575), (676, 514), (514, 681)];
        foreach (var (x, z) in roads) world.Roads[x, z] = (byte)RoadType.Gravel;
        var outline = Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(size, trace, Cancel));
        var protection = MountainRange.Protect(world, PrefabLibrary.Empty, outline, cancel: Cancel);

        for (int i = 0; i < outline.Tiles.Length; i++)
        {
            var (area, interior) = outline.Tiles[i];
            var distances = Assert.IsType<float[]>(protection.Distances[i].Roads);
            Assert.Null(protection.Distances[i].Other);
            for (int z = area.Z0; z < area.Z1; z += 5)
                for (int x = area.X0; x < area.X1; x += 5)
                {
                    int cell = z % EditSession.TileSize * EditSession.TileSize + x % EditSession.TileSize;
                    if (interior[cell] == 0) continue;
                    int nearest = roads.Min(p => (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z));
                    Assert.Equal(MathF.Sqrt(nearest), distances[cell]);
                }
        }
    }

    [Fact]
    public void Default_road_side_slope_preserves_the_original_heights()
    {
        var world = MakeWorld();
        PaintRoad(world, 95);
        world.Water = new(Size, Size);
        for (int z = 78; z < 83; z++)
            world.Water.Row(z).Slice(124, 5).Fill(60);
        var stored = AddFootprint(world, 93, 120);
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, Plan(new(Height: 120, SlopeWidth: 50)), [stored],
            cancel: Cancel);

        byte[] raw = new byte[Size * Size * sizeof(ushort)];
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan((z * Size + x) * sizeof(ushort)),
                    patch.ReadHeight(world.Height, x, z));

        // Recorded from the single-distance protection before the Side slope setting was added.
        Assert.Equal("7552102ADF2D42A032FD32A8ABFCDFCD0F889D49EF904D8A5951FE6CA463F4A8",
            Convert.ToHexString(SHA256.HashData(raw)));
    }

    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void Steep_road_sides_reach_the_range_sooner_and_preserve_the_shoulder(int height)
    {
        const int roadX = 95, row = 128;
        var world = TestWorlds.Flat(Size, 130);
        PaintRoad(world, roadX);
        var settings = new MountainRangeSettings(MountainRangeType.Highland, Height: height, SlopeWidth: 50, Roughness: 0);
        var delta = Plan(settings);
        var protection = MountainRange.Protect(world, PrefabLibrary.Empty, delta.Outline, cancel: Cancel);
        var gentle = MountainRange.Prepare(world, protection, delta, Cancel);
        var steep = MountainRange.Prepare(world, protection,
            MountainRange.Plan(delta.Outline, settings with { RoadSideSlope = 75 }, Cancel), Cancel);
        var unprotected = MountainRange.Prepare(TestWorlds.Flat(Size, 130), PrefabLibrary.Empty, delta, cancel: Cancel);

        for (int z = 0; z < Size; z++)
            for (int x = roadX - MountainRange.ProtectionShoulder; x <= roadX + MountainRange.ProtectionShoulder; x++)
                Assert.Equal(world.Height[x, z], steep.ReadHeight(world.Height, x, z));

        int full = Change(unprotected, roadX + 55);
        Assert.Equal(Math.Sign(height), Math.Sign(full));
        int gentleChange = Change(gentle, roadX + 55);
        Assert.InRange(Math.Abs(gentleChange), 1, Math.Abs(full) / 2);
        Assert.Equal(full, Change(steep, roadX + 55));

        int Change(MountainRange.HeightPatch patch, int x) => patch.ReadHeight(world.Height, x, row) - world.Height[x, row];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_and_footprints_keep_the_gentler_limit_even_beside_a_road(bool water)
    {
        const int roadX = 95;
        var world = TestWorlds.Flat(Size, 50);
        StoredPrefabInfo[] stored = [];
        if (water)
        {
            world.Water = new(Size, Size);
            for (int z = 120; z < 123; z++)
                world.Water.Row(z).Slice(roadX, 6).Fill(60);
        }
        else
            stored = [AddFootprint(world, roadX, 120)];

        var settings = new MountainRangeSettings(MountainRangeType.Highland, Height: 120, SlopeWidth: 50, Roughness: 0);
        var gentle = Plan(settings);
        var steep = MountainRange.Plan(gentle.Outline, settings with { RoadSideSlope = 75 }, Cancel);
        var otherOnly = MountainRange.Protect(world, PrefabLibrary.Empty, gentle.Outline, stored, cancel: Cancel);
        var gentleWithoutRoad = MountainRange.Prepare(world, otherOnly, gentle, Cancel);
        var steepWithoutRoad = MountainRange.Prepare(world, otherOnly, steep, Cancel);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                Assert.Equal(gentleWithoutRoad.ReadHeight(world.Height, x, z), steepWithoutRoad.ReadHeight(world.Height, x, z));

        PaintRoad(world, roadX);
        var withBoth = MountainRange.Prepare(world, PrefabLibrary.Empty, steep, stored, cancel: Cancel);
        var roadWorld = TestWorlds.Flat(Size, 50);
        PaintRoad(roadWorld, roadX);
        var roadOnly = MountainRange.Prepare(roadWorld, PrefabLibrary.Empty, steep, cancel: Cancel);
        // Here the road is closer, but the gentler protection still gives a lower limit.
        const int sampleX = 115, sampleZ = 145;
        Assert.True(roadOnly.ReadHeight(world.Height, sampleX, sampleZ) > withBoth.ReadHeight(world.Height, sampleX, sampleZ));
        Assert.Equal(steepWithoutRoad.ReadHeight(world.Height, sampleX, sampleZ), withBoth.ReadHeight(world.Height, sampleX, sampleZ));
        Assert.Equal(world.Height[roadX, 121], withBoth.ReadHeight(world.Height, roadX, 121));
    }

    [Fact]
    public void Steep_road_sides_meet_the_grade_across_tile_seams()
    {
        const int size = 768, roadX = 303, reach = 60, edge = size - 9;
        var world = TestWorlds.Flat(size, 50);
        PaintRoad(world, roadX);
        (int X, int Z)[] trace = [(8, 8), (edge, 8), (edge, edge), (8, edge)];
        var settings = new MountainRangeSettings(MountainRangeType.Highland, Height: 120, SlopeWidth: 250,
            Roughness: 0, RoadSideSlope: 75);
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(size, trace, settings, Cancel));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, cancel: Cancel);

        int maxRise = 0;
        for (int z = 0; z < size - 1; z++)
            for (int x = roadX - reach; x <= roadX + reach; x++)
            {
                int here = patch.ReadHeight(world.Height, x, z);
                maxRise = Math.Max(maxRise, Math.Abs(here - patch.ReadHeight(world.Height, x + 1, z)));
                maxRise = Math.Max(maxRise, Math.Abs(here - patch.ReadHeight(world.Height, x, z + 1)));
            }
        Assert.InRange(maxRise / 257f, 3.5f, MathF.Tan(75 * (MathF.PI / 180)) + 0.05f);
    }

    [Theory]
    [InlineData(int.MinValue, 33)]
    [InlineData(int.MaxValue, 75)]
    public void Road_side_slope_clamps_to_the_supported_range(int input, int expected)
    {
        var world = MakeWorld();
        PaintRoad(world, 95);
        var settings = new MountainRangeSettings(Height: 120, SlopeWidth: 50);
        var delta = Plan(settings with { RoadSideSlope = expected });
        var protection = MountainRange.Protect(world, PrefabLibrary.Empty, delta.Outline, cancel: Cancel);
        var clamped = MountainRange.Prepare(world, protection, delta, Cancel);
        var outside = MountainRange.Prepare(world, protection,
            MountainRange.Plan(delta.Outline, settings with { RoadSideSlope = input }, Cancel), Cancel);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                Assert.Equal(clamped.ReadHeight(world.Height, x, z), outside.ReadHeight(world.Height, x, z));
    }

    [Fact]
    public void Road_side_slope_of_34_degrees_is_steeper_than_the_default()
    {
        var world = MakeWorld();
        PaintRoad(world, 95);
        var settings = new MountainRangeSettings(Height: 120, SlopeWidth: 50);
        var delta = Plan(settings);
        var protection = MountainRange.Protect(world, PrefabLibrary.Empty, delta.Outline, cancel: Cancel);
        var gentle = MountainRange.Prepare(world, protection, delta, Cancel);
        var steeper = MountainRange.Prepare(world, protection,
            MountainRange.Plan(delta.Outline, settings with { RoadSideSlope = 34 }, Cancel), Cancel);

        Assert.True(steeper.ReadHeight(world.Height, 128, 128) > gentle.ReadHeight(world.Height, 128, 128));
    }

    [Theory]
    [InlineData(250, 5)]
    [InlineData(-200, 230)]
    public void Range_meets_a_road_at_a_gentle_grade(int height, int elevation)
    {
        const int size = 1280, roadX = 420, reach = 100, edge = size - 9;
        var ground = (ushort)World.MetresToHeight(elevation);
        var world = new World { Name = "Road through range", Size = size, Height = new(size, size), Roads = new(size, size) };
        world.Height.Data.AsSpan().Fill(ground);
        for (int z = 0; z < size; z++)
            world.Roads[roadX, z] = (byte)RoadType.Asphalt;
        (int X, int Z)[] trace = [(8, 8), (edge, 8), (edge, edge), (8, edge)];
        var settings = new MountainRangeSettings(MountainRangeType.Highland, Height: height, SlopeWidth: 650, Roughness: 0);
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(size, trace, settings, Cancel));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, cancel: Cancel);

        int maxRise = 0;
        for (int z = 0; z < size; z++)
        {
            Assert.Equal(ground, patch.ReadHeight(world.Height, roadX, z));
            for (int x = roadX - reach; x <= roadX + reach; x++)
            {
                int here = patch.ReadHeight(world.Height, x, z);
                if (x < roadX + reach)
                    maxRise = Math.Max(maxRise, Math.Abs(here - patch.ReadHeight(world.Height, x + 1, z)));
                if (z + 1 < size)
                    maxRise = Math.Max(maxRise, Math.Abs(here - patch.ReadHeight(world.Height, x, z + 1)));
            }
        }
        Assert.InRange(maxRise / 257f, 0.5f, 0.75f);

        int largestChange = 0;
        for (int z = 8; z <= edge; z++)
            for (int x = 8; x <= edge; x++)
                if (Math.Abs(x - roadX) > reach)
                    largestChange = Math.Max(largestChange, Math.Abs(patch.ReadHeight(world.Height, x, z) - ground));
        Assert.InRange(largestChange / 257f, Math.Abs(height) * 0.9f, Math.Abs(height));
    }

    [Theory]
    [InlineData(250, ushort.MaxValue)]
    [InlineData(-200, 0)]
    public void Preview_leaves_world_untouched_and_build_is_one_undo_step(int height, int clamped)
    {
        var world = MakeWorld();
        var original = (ushort[])world.Height.Data.Clone();
        var delta = Plan(new(Height: height, SlopeWidth: 60));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, cancel: Cancel);
        Assert.True(patch.HasChanges);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var renderer = new MapRenderer(world, BiomeTable.Vanilla);
        var rendered = new uint[Size * Size];
        var preview = new uint[Size * Size];
        renderer.RenderTile(0, 0, 0, MapLayers.All, rendered);
        renderer.RenderTile(0, 0, 0, MapLayers.All, preview, patch);
        Assert.False(rendered.AsSpan().SequenceEqual(preview));
        Assert.True(original.AsSpan().SequenceEqual(world.Height.Data));
        Assert.False(undo.CanUndo);

        Assert.True(runner.Run(world, "Mountain range", session => patch.Apply(world, session)));
        if (height > 0) Assert.Contains((ushort)clamped, world.Height.Data);
        else Assert.Equal(World.MetresToHeight(MountainRange.BasinFloorMetres), world.Height.Data.Min());
        renderer.RenderTile(0, 0, 0, MapLayers.All, rendered);
        Assert.True(rendered.AsSpan().SequenceEqual(preview));
        Assert.Equal("Mountain range", undo.Undo()?.Name);
        Assert.True(original.AsSpan().SequenceEqual(world.Height.Data));
        Assert.Null(undo.Undo());
    }

    [Fact]
    public void Planned_road_count_ignores_removed_roads_and_roads_beside_the_range()
    {
        var world = MakeWorld();
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, Plan(new()), cancel: Cancel);
        var through = PlannedRoute(new(50, 120), new(200, 120));
        var beside = PlannedRoute(new(50, 15), new(200, 15));
        var plan = new RoadPlan(1, false, [through, beside, through with { Removed = true }], [], []);

        Assert.Equal(1, patch.CountCoveredRoads(world.Height, plan, Cancel));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(256, 0)]
    [InlineData(257, 1)]
    public void Planned_road_count_requires_at_least_a_metre_of_actual_height_change(int availableRise, int expected)
    {
        var world = TestWorlds.Blank(Size, "Range");
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Set ground height", session =>
        {
            session.Touch(world.Height, new GridRect(0, 0, Size, Size));
            world.Height.Data.AsSpan().Fill((ushort)(ushort.MaxValue - availableRise));
        }));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, Plan(new()), cancel: Cancel);
        var plan = new RoadPlan(1, false, [PlannedRoute(new(0, 120), new(255, 120))], [], []);

        Assert.Equal(expected, patch.CountCoveredRoads(world.Height, plan, Cancel));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(-30)]
    public void Planned_road_count_samples_long_segments_through_a_narrow_range_or_basin(int height)
    {
        var world = MakeWorld();
        (int X, int Z)[] outline = [(10, 11), (160, 11), (160, 13), (10, 13)];
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(Size, outline, new(Height: height), Cancel));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, cancel: Cancel);
        var road = PlannedRoute(new(80, -5), new(80, 261));
        var plan = new RoadPlan(1, false, [road], [], []);

        Assert.Equal(1, patch.CountCoveredRoads(world.Height, plan, Cancel));
    }

    [Fact]
    public void No_road_plan_or_an_empty_plan_gives_no_warning()
    {
        var world = MakeWorld();
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, Plan(new()), cancel: Cancel);
        Assert.True(patch.HasChanges);

        Assert.Equal("", ToolCardText.MountainRangeRoadWarning(patch.CountCoveredRoads(world.Height, null, Cancel)));
        var empty = new RoadPlan(1, false, [], [], []);
        Assert.Equal("", ToolCardText.MountainRangeRoadWarning(patch.CountCoveredRoads(world.Height, empty, Cancel)));
    }

    [Fact]
    public void Covered_crossing_entries_count_separately_and_the_plan_survives_build_and_undo()
    {
        var world = MakeWorld();
        var first = PlannedRoute(new(0, 110), new(255, 110)) with { Crossing = 1 };
        var second = PlannedRoute(new(0, 120), new(255, 120)) with { Crossing = 1 };
        var plan = new RoadPlan(1, false, [first, second], [], []);
        var settings = new GeneratorSettings { RoadPlan = plan };
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, Plan(new()), cancel: Cancel);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        ushort original = world.Height[120, 120];
        ushort preview = patch.ReadHeight(world.Height, 120, 120);

        Assert.Equal(2, patch.CountCoveredRoads(world.Height, settings.RoadPlan, Cancel));
        Assert.True(runner.Run(world, "Mountain range", session => patch.Apply(world, session)));
        Assert.Equal(preview, world.Height[120, 120]);
        Assert.True(preview > original);
        Assert.Same(plan, settings.RoadPlan);
        Assert.Same(first, settings.RoadPlan!.Roads[0]);
        Assert.Same(second, settings.RoadPlan.Roads[1]);

        Assert.Equal("Mountain range", undo.Undo()?.Name);
        Assert.Equal(original, world.Height[120, 120]);
        Assert.Same(plan, settings.RoadPlan);
    }

    [Fact]
    public void Self_crossing_outline_fills_both_lobes_but_keeps_the_crossing_at_zero()
    {
        (int X, int Z)[] bow = [(20, 20), (200, 200), (20, 200), (200, 20)];
        var delta = Assert.IsType<MountainRange.Delta>(MountainRange.Plan(Size, bow, new(), Cancel));
        Assert.True(delta.At(110, 35) > 0);
        Assert.True(delta.At(110, 185) > 0);
        Assert.Equal(0, delta.At(110, 110));
        Assert.Equal(0, delta.At(30, 110));
    }

    [Fact]
    public void Basin_deeper_than_the_land_keeps_a_rounded_floor()
    {
        var world = new World { Name = "Low", Size = Size, Height = new(Size, Size) };
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = (ushort)World.MetresToHeight(x < 40 ? 3 : 30);
        var delta = Plan(new MountainRangeSettings(MountainRangeType.Highland, MountainRangeFoothills.Gentle, Height: -200, SlopeWidth: 50));
        var patch = MountainRange.Prepare(world, PrefabLibrary.Empty, delta, cancel: Cancel);

        var inside = new List<ushort>();
        for (int z = 17; z < 239; z++)
            for (int x = 17; x < 239; x++)
                inside.Add(patch.ReadHeight(world.Height, x, z));
        float floor = World.MetresToHeight(MountainRange.BasinFloorMetres);
        // Ground already below the floor stays where it is; nothing else goes below the floor.
        Assert.Equal(world.Height[20, 120], patch.ReadHeight(world.Height, 20, 120));
        Assert.True(inside.Where((_, i) => 17 + i % 222 >= 40).All(h => h >= floor));
        // The bottom reaches the floor through a rounded band (floor to floor + knee), not a sharp cut.
        var deep = inside.Where((_, i) => 17 + i % 222 >= 40).ToArray();
        Assert.InRange(deep.Min(), floor, floor + World.MetresToHeight(1));
        float knee = World.MetresToHeight(MountainRange.BasinFloorMetres + MountainRange.BasinKneeMetres);
        Assert.True(deep.Count(h => h > floor + World.MetresToHeight(1) && h < knee) > 100);
        Assert.True(patch.ReadHeight(world.Height, 120, 120) < World.MetresToHeight(30));
    }

    [Theory]
    [InlineData(30, 25, 25)]
    [InlineData(30, -100, 5)]
    [InlineData(3, -100, 3)]
    public void Basin_floor_curve(float currentMetres, float targetMetres, float expectedMetres)
    {
        var result = MountainRange.BasinFloor((ushort)World.MetresToHeight(currentMetres), (int)(targetMetres * 257));
        Assert.InRange(result / 257f, expectedMetres - 0.01f, expectedMetres + 0.01f);
    }

    [Fact]
    public void Tiny_and_degenerate_outlines_are_no_ops()
    {
        Assert.Null(MountainRange.Plan(Size, [(10, 10), (11, 10), (10, 11)], new(), Cancel));
        Assert.Null(MountainRange.Plan(Size, [(10, 10), (30, 30), (50, 50), (10, 10)], new(), Cancel));
        Assert.Null(MountainRange.Plan(Size, [(2, 2), (2, 2), (8, 8)], new(), Cancel));
    }

    private static MountainRange.Delta Plan(MountainRangeSettings settings) =>
        Assert.IsType<MountainRange.Delta>(MountainRange.Plan(Size, Square, settings, Cancel));

    private static PlannedRoad PlannedRoute(params RoadPlanPoint[] line) =>
        new(HighwayKind.Country, [], [.. line], StartsAtTown: false, EndsAtTown: false);

    private static StoredPrefabInfo AddFootprint(World world, int x, int z)
    {
        world.Prefabs.Add(new() { Name = "missing_tile", Position = new(world.GridToWorld(x), 50, world.GridToWorld(z)) });
        return new StoredPrefabInfo("missing_tile", new(6, 5, 3), 0, 0, [], 0, false, false, true);
    }

    private static void PaintRoad(World world, int x)
    {
        var roads = world.Roads = new(world.Size, world.Size);
        for (int z = 0; z < world.Size; z++)
            roads[x, z] = (byte)RoadType.Asphalt;
    }

    private static World MakeWorld()
    {
        var world = TestWorlds.Blank(Size, "Range");
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = (ushort)(World.MetresToHeight(50) + (x + z) % 257);
        return world;
    }
}
