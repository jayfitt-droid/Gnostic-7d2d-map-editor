using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class EditingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-edit-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static float H(World w, int x, int z) => World.HeightToMetres(w.Height[x, z]);

    [Fact]
    public void Raise_lifts_the_centre_most_and_leaves_outside_alone()
    {
        var world = TestWorlds.Flat(256, name: "E");
        var session = new EditSession("Raise");
        TerrainBrush.Dab(world.Height, 100, 100, new BrushSettings(BrushMode.Raise, 20, 1), session);

        Assert.InRange(H(world, 100, 100), 43.9f, 44.1f);
        Assert.InRange(H(world, 110, 100), 40.1f, 43.9f);
        Assert.Equal(40, H(world, 125, 100), 2);
    }

    [Fact]
    public void Hard_square_brush_raises_its_whole_area_evenly()
    {
        var world = TestWorlds.Flat(256, name: "E");
        var settings = new BrushSettings(BrushMode.Raise, 20, 1, Shape: BrushShape.Square, Falloff: BrushFalloff.Hard);
        TerrainBrush.Dab(world.Height, 100, 100, settings, new EditSession("Raise"));

        // Corners of the square get the full step; a circle of the same radius would miss them.
        Assert.Equal(44, H(world, 100, 100), 1);
        Assert.Equal(44, H(world, 118, 118), 1);
        Assert.Equal(40, H(world, 121, 100), 1);

        // Rotated 45 degrees, the same corner falls outside while the tip along the axis reaches further out.
        var rotated = TestWorlds.Flat(256, name: "E");
        TerrainBrush.Dab(rotated.Height, 100, 100, settings with { RotationDegrees = 45 }, new EditSession("Raise"));
        Assert.Equal(40, H(rotated, 118, 118), 1);
        Assert.Equal(44, H(rotated, 126, 100), 1);
    }

    [Fact]
    public void Square_rotation_is_clockwise_on_the_map_like_stamps()
    {
        // Turned 30 degrees clockwise (x east, z north), the corner at (+20, +20) moves to about
        // (+27.3, +7.3) and the one at (-20, +20) to about (-7.3, +27.3).
        var tip = new BrushTip(20, BrushShape.Square, BrushFalloff.Hard, 30);
        Assert.True(tip.Distance(26, 7) < 1);
        Assert.True(tip.Distance(-7, 26) < 1);
        // A counter-clockwise turn would cover these instead.
        Assert.True(tip.Distance(26, -7) > 1);
        Assert.True(tip.Distance(7, 26) > 1);
    }

    [Fact]
    public void Linear_falloff_is_half_strength_halfway_out()
    {
        var world = TestWorlds.Flat(256, name: "E");
        TerrainBrush.Dab(world.Height, 100, 100, new BrushSettings(BrushMode.Raise, 20, 1, Falloff: BrushFalloff.Linear), new EditSession("r"));
        Assert.Equal(42, H(world, 110, 100), 1);
    }

    [Fact]
    public void Undo_and_redo_restore_exact_heights()
    {
        var world = TestWorlds.Flat(256, name: "E");
        var before = (ushort[])world.Height.Data.Clone();
        var stack = new UndoStack();
        var session = new EditSession("Lower");
        for (int i = 0; i < 5; i++)
            TerrainBrush.Dab(world.Height, 60 + i * 10, 70, new BrushSettings(BrushMode.Lower, 30, 0.5f), session);
        stack.Push(session);
        var after = (ushort[])world.Height.Data.Clone();

        var step = stack.Undo();
        Assert.NotNull(step);
        Assert.Equal(before, world.Height.Data);
        Assert.False(step.Bounds.IsEmpty);

        stack.Redo();
        Assert.Equal(after, world.Height.Data);
    }

    [Fact]
    public void Flatten_moves_toward_target_and_smooth_reduces_roughness()
    {
        var world = TestWorlds.Flat(256, name: "E");
        var noisy = new EditSession("n");
        TerrainBrush.Dab(world.Height, 128, 128, new BrushSettings(BrushMode.Noise, 80, 1, NoiseScale: 8), noisy);
        double Roughness() => Enumerable.Range(100, 50).Sum(x => Math.Abs(H(world, x, 128) - H(world, x + 1, 128)));
        double rough = Roughness();

        TerrainBrush.Dab(world.Height, 128, 128, new BrushSettings(BrushMode.Smooth, 80, 1), new EditSession("s"));
        Assert.True(Roughness() < rough * 0.7, "smoothing should reduce roughness");

        TerrainBrush.Dab(world.Height, 128, 128, new BrushSettings(BrushMode.Flatten, 40, 1, TargetHeight: 70), new EditSession("f"));
        Assert.InRange(H(world, 128, 128), 69.9f, 70.1f);
    }

    [Fact]
    public void Raw_stamp_channels_decode_like_the_game()
    {
        // 2x2 stamp: height 51 m everywhere, alpha ramps, water only in one pixel.
        var bytes = new byte[4 * 6];
        for (int i = 0; i < 4; i++)
        {
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 6), (ushort)(51 * 65535 / 255));
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 6 + 2), (ushort)(i * 20000));
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 6 + 4), (ushort)(i == 3 ? 65535 : 0));
        }
        string path = Path.Combine(_dir, "test_01.raw");
        File.WriteAllBytes(path, bytes);

        var stamp = StampLibrary.Load(_dir).Get("test_01");
        Assert.Equal(2, stamp.Size);
        Assert.Null(stamp.Height);
        Assert.Equal(51, stamp.HeightConst, 1);
        Assert.NotNull(stamp.Alpha);
        Assert.True(stamp.HasWater);
    }

    [Fact]
    public void Stamp_blends_toward_its_height_and_fills_water_below_the_surface()
    {
        var world = TestWorlds.Flat(512, name: "E");
        var stamp = new StampImage { Name = "pit", Size = 64, HeightConst = 20, AlphaConst = 1, Water = Enumerable.Repeat(255f, 64 * 64).ToArray() };

        StampOp.Apply(world, stamp, new StampPlacement(256, 256, 128, 0, ApplyWater: true), new EditSession("stamp"));

        Assert.Equal(20, H(world, 256, 256), 1);
        Assert.Equal(40, H(world, 50, 50), 1);
        Assert.Equal(StampOp.DefaultWaterLevel, world.Water![256, 256]);
        Assert.Equal(0, world.Water[50, 50]);
    }

    [Theory]
    [InlineData("lake_01", true)]
    [InlineData("River_02", true)]
    [InlineData("water_border_01", true)]
    [InlineData("mountains_01", false)]
    [InlineData(null, false)]
    public void Lake_river_and_water_stamps_are_water_stamps(string? name, bool water) =>
        Assert.Equal(water, StampOp.IsWaterStamp(name));

    [Fact]
    public void Stamp_measure_reports_the_cut_and_the_new_water()
    {
        // A soft bowl like the game's lakes: half strength toward 0 m, on 40 m ground, so the bed ends at 20 m (#24).
        var world = TestWorlds.Flat(512, name: "E");
        var lake = new StampImage { Name = "lake_test", Size = 64, HeightConst = 0, AlphaConst = 0.5f, Water = Enumerable.Repeat(29f, 64 * 64).ToArray() };

        var r = StampOp.ApplyAndMeasure(world, lake, new StampPlacement(256, 256, 128, 0, ApplyWater: true), new EditSession("stamp"));

        Assert.Equal(20, r.Lowered, 1);
        Assert.Equal(0, r.Raised, 1);
        Assert.Equal(128L * 128, r.WaterCells);
        Assert.False(r.Rect.IsEmpty);
    }

    [Fact]
    public void Stamp_measure_reports_no_water_on_high_ground_and_counts_old_water_once()
    {
        var world = TestWorlds.Flat(512, 100, name: "E");
        var lake = new StampImage { Name = "lake_test", Size = 64, HeightConst = 0, AlphaConst = 0.5f, Water = Enumerable.Repeat(29f, 64 * 64).ToArray() };
        var p = new StampPlacement(256, 256, 128, 0, ApplyWater: true);

        // 100 m ground only comes down to 50 m: above the 30 m surface, so no water stays.
        var high = StampOp.ApplyAndMeasure(world, lake, p, new EditSession("stamp"));
        Assert.Equal(50, high.Lowered, 1);
        Assert.Equal(0, high.WaterCells);

        // On low ground, a second stamp on the same spot adds no new water.
        var low = TestWorlds.Flat(512, name: "E");
        StampOp.ApplyAndMeasure(low, lake, p, new EditSession("stamp"));
        var again = StampOp.ApplyAndMeasure(low, lake, p, new EditSession("stamp"));
        Assert.Equal(0, again.WaterCells);
    }

    [Fact]
    public void Stamp_measure_reports_raised_ground()
    {
        var world = TestWorlds.Flat(512, name: "E");
        var hill = new StampImage { Name = "hill", Size = 64, HeightConst = 100, AlphaConst = 1 };

        var r = StampOp.ApplyAndMeasure(world, hill, new StampPlacement(256, 256, 128, 0), new EditSession("stamp"));

        Assert.Equal(60, r.Raised, 1);
        Assert.Equal(0, r.Lowered, 1);
        Assert.Equal(0, r.WaterCells);
    }

    [Fact]
    public void New_world_has_every_layer_and_round_trips()
    {
        var world = NewWorldGenerator.Create(
            new NewWorldOptions("Fresh", 1024, Edges: [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None]),
            StampLibrary.Empty, levelTemplate: [.. "ttw\0"u8, 32, .. "00000000000000000000000000000000"u8]);

        Assert.NotNull(world.Biomes);
        Assert.NotNull(world.Roads);
        Assert.NotNull(world.Water);
        Assert.Equal(1024 / 32, world.Radiation!.Width);
        Assert.Null(WorldXml.GetProperty(world.MapInfo, "GameVersion"));

        WorldWriter.Write(world, _dir);
        var loaded = WorldReader.Read(_dir);
        Assert.Empty(WorldComparer.Compare(world, loaded));
        Assert.Empty(loaded.Warnings);
    }

    [Fact]
    public void Stale_spawn_after_rollback_cannot_delete_the_restored_spawn()
    {
        var world = TestWorlds.Flat(512);
        var stale = new SpawnPoint { X = 20, Y = 41, Z = 30, RotationY = 90 };
        world.Spawns.Add(stale);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.False(edits.Run(world, "Failed edit", session =>
        {
            SpawnHelper.Delete(world, stale, session);
            throw new InvalidOperationException();
        }));
        var restored = Assert.Single(world.Spawns);
        Assert.NotSame(stale, restored);
        var rejected = new EditSession("Delete stale spawn", world);

        Assert.Throws<ArgumentException>("spawn", () => SpawnHelper.Delete(world, stale, rejected));
        Assert.True(rejected.Bounds.IsEmpty);
        Assert.Same(restored, Assert.Single(world.Spawns));
        Assert.Equal((20f, 41f, 30f, 90f), (restored.X, restored.Y, restored.Z, restored.RotationY));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void A_spawn_added_with_a_turned_rotation_keeps_it_in_one_undo_step()
    {
        var world = TestWorlds.Flat(512);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        float rotation = SpawnHelper.WrapRotation(-45);

        Assert.True(edits.Run(world, "Add spawn", session => SpawnHelper.Add(world, 100, 120, rotation, session)));
        Assert.Equal(315f, Assert.Single(world.Spawns).RotationY);

        Assert.Equal("Add spawn", undo.Undo()?.Name);
        Assert.Empty(world.Spawns);
        Assert.False(undo.CanUndo);

        undo.Redo();
        Assert.Equal(315f, Assert.Single(world.Spawns).RotationY);
    }

    [Theory]
    [InlineData(-45f, 315f)]
    [InlineData(405f, 45f)]
    [InlineData(360f, 0f)]
    public void Spawn_rotation_wraps_at_north(float degrees, float expected)
    {
        Assert.Equal(expected, SpawnHelper.WrapRotation(degrees));
    }

    [Fact]
    public void A_moved_spawn_is_found_again_after_undo_and_redo()
    {
        var world = TestWorlds.Flat(512, name: "E");
        var other = SpawnHelper.Add(world, 50, 60, 0, new EditSession("Add", world));
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        SpawnPoint spawn = null!;
        Assert.True(edits.Run(world, "Add spawn", session => spawn = SpawnHelper.Add(world, 100, 120, 90, session)));
        Assert.True(edits.Run(world, "Move spawn", session => SpawnHelper.Move(world, spawn, 200, 220, session)));
        Assert.Same(spawn, SpawnHelper.FindCurrent(world, spawn));

        undo.Undo();
        var undone = SpawnHelper.FindCurrent(world, spawn);
        Assert.NotNull(undone);
        Assert.Contains(undone, world.Spawns);
        Assert.Equal((world.GridToWorld(100), world.GridToWorld(120)), (undone.X, undone.Z));

        undo.Redo();
        var redone = SpawnHelper.FindCurrent(world, undone);
        Assert.NotNull(redone);
        Assert.Contains(redone, world.Spawns);
        Assert.Equal((world.GridToWorld(200), world.GridToWorld(220)), (redone.X, redone.Z));

        undo.Undo();
        undo.Undo();
        Assert.Null(SpawnHelper.FindCurrent(world, redone));
        Assert.NotNull(SpawnHelper.FindCurrent(world, other));
    }

    [Fact]
    public void A_default_spawn_is_undone_and_redone_separately_from_the_last_spawn_deletion()
    {
        var world = TestWorlds.Flat(512, name: "E");
        var original = new SpawnPoint { X = 20, Y = 41, Z = 30, RotationY = 90 };
        world.Spawns.Add(original);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);

        Assert.True(edits.Run(world, "Delete spawn", session => SpawnHelper.Delete(world, original, session)));
        Assert.Empty(world.Spawns);
        Assert.True(edits.Run(world, "Add spawn", session => SpawnHelper.EnsureOne(world, session)));
        var added = Assert.Single(world.Spawns);

        undo.Undo();
        Assert.Empty(world.Spawns);
        Assert.Equal("Add spawn", undo.RedoName);
        undo.Undo();
        var restored = Assert.Single(world.Spawns);
        Assert.Equal((original.X, original.Y, original.Z, original.RotationY),
            (restored.X, restored.Y, restored.Z, restored.RotationY));

        undo.Redo();
        Assert.Empty(world.Spawns);
        undo.Redo();
        restored = Assert.Single(world.Spawns);
        Assert.Equal((added.X, added.Y, added.Z, added.RotationY),
            (restored.X, restored.Y, restored.Z, restored.RotationY));
    }

    [Fact]
    public void A_default_spawn_lands_on_dry_ground_near_the_centre()
    {
        var world = TestWorlds.Flat(512, 20, name: "E");
        world.Water = new Grid<byte>(512, 512);
        // Flood the middle so the spawn has to move out to dry land.
        for (int z = 200; z < 312; z++)
            for (int x = 200; x < 312; x++) world.Water[x, z] = 30;
        for (int z = 0; z < 512; z++)
            for (int x = 0; x < 512; x++)
                if (x < 200 || x >= 312 || z < 200 || z >= 312) world.Height[x, z] = World.MetresToHeight(45);

        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        SpawnPoint? spawn = null;
        Assert.True(edits.Run(world, "Add spawn", session => spawn = SpawnHelper.EnsureOne(world, session)));

        Assert.NotNull(spawn);
        int gx = world.WorldToGrid((int)spawn.X), gz = world.WorldToGrid((int)spawn.Z);
        Assert.True(gx < 200 || gx >= 312 || gz < 200 || gz >= 312, "spawn should be out of the water");
        Assert.Equal(46, spawn.Y);
        var position = undo.Position;
        Assert.True(edits.Run(world, "Add spawn", session => Assert.Null(SpawnHelper.EnsureOne(world, session))));
        Assert.Same(position, undo.Position);
    }

    [Fact]
    public void A_default_spawn_lands_in_the_only_dry_corner()
    {
        var world = TestWorlds.Flat(512, 20, name: "E");
        world.Water = new Grid<byte>(512, 512);
        Array.Fill(world.Water.Data, (byte)30);
        for (int z = 0; z < 32; z++)
            for (int x = 0; x < 32; x++) world.Height[x, z] = World.MetresToHeight(45);

        var issues = WorldValidator.Validate(world, PrefabLibrary.Empty);
        Assert.Empty(world.Spawns);
        var edits = new EditRunner(new UndoStack());
        SpawnPoint? spawn = null;
        Assert.True(edits.Run(world, "Add spawn", session => spawn = SpawnHelper.EnsureOne(world, session)));

        Assert.NotNull(spawn);
        Assert.Same(spawn, Assert.Single(world.Spawns));
        Assert.Equal(world.GridToWorld(31), spawn.X);
        Assert.Equal(world.GridToWorld(31), spawn.Z);
        Assert.Equal(46, spawn.Y);
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Warning && i.Message.Contains("dry ground"));
    }

    [Fact]
    public void A_default_spawn_is_not_added_when_there_is_no_dry_ground()
    {
        var world = TestWorlds.Flat(512, 20, name: "E");
        world.Water = new Grid<byte>(512, 512);
        Array.Fill(world.Water.Data, (byte)30);

        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Add spawn", session => Assert.Null(SpawnHelper.EnsureOne(world, session))));
        Assert.False(undo.CanUndo);
        var issues = WorldValidator.Validate(world, PrefabLibrary.Empty);

        Assert.Empty(world.Spawns);
        Assert.Contains(issues, i => i.Severity == IssueSeverity.Error && i.Message.Contains("no dry ground"));
    }

    [Fact]
    public void Heightmap_export_import_round_trips_as_png_and_raw()
    {
        var world = TestWorlds.Flat(512, name: "E");
        TerrainBrush.Dab(world.Height, 30, 400, new BrushSettings(BrushMode.Raise, 25, 1), new EditSession("r"));

        foreach (var ext in new[] { ".png", ".raw" })
        {
            string path = Path.Combine(_dir, "height" + ext);
            HeightmapFile.Export(world.Height, path);
            Assert.Equal(world.Height.Data, HeightmapFile.Import(path, 512).Data);
        }
        Assert.Throws<InvalidDataException>(() => HeightmapFile.Import(Path.Combine(_dir, "height.png"), 1024));
    }

    [Fact]
    public void Game_stamps_and_borders_work_when_an_install_is_available()
    {
        var install = GameInstall.FindCandidates().FirstOrDefault();
        Assert.SkipWhen(install is null, "No 7 Days to Die install was found.");
        var stamps = StampLibrary.Load(GameInstall.Open(install));
        Assert.Contains(stamps.Names, n => n.StartsWith("mountains_"));

        var mountains = stamps.Get(stamps.WithPrefix("mountains_")[0]);
        Assert.Equal(512, mountains.Size);
        // Game terrain stamps keep a constant height (255 m) and carry their shape in alpha.
        Assert.Equal(255, mountains.HeightConst, 1);
        Assert.NotNull(mountains.Alpha);

        var world = NewWorldGenerator.Create(
            new NewWorldOptions("Borders", 2048, NoiseAmplitude: 0, Edges: [EdgeStyle.Water, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land]),
            stamps, levelTemplate: null);
        Assert.True(world.Water!.Data.Any(v => v > 0), "the water edge should hold water");
        Assert.True(world.Water[1024, 2047] > 0, "the north edge should be ocean");
        Assert.Equal(0, world.Water[1024, 1024]);
    }
}
