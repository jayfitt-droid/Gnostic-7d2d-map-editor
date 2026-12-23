using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class WorldIoTests : IDisposable
{
    private const int Size = 512;
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-world-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static World MakeWorld()
    {
        var world = TestWorlds.Blank(Size, "Test");
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = World.MetresToHeight(40 + x * 0.1f + z * 0.05f);

        var biomes = new Grid<byte>(Size / 8, Size / 8);
        biomes[0, 0] = 1;
        world.Biomes = new IndexedLayer(biomes, [0x004000, 0xFFE477]);
        world.Roads = new Grid<byte>(Size, Size);
        world.Roads[10, 0] = (byte)RoadType.Asphalt;
        world.Roads[11, 0] = (byte)RoadType.Gravel;
        world.Water = new Grid<byte>(Size, Size);
        world.Water[0, 0] = 30;
        world.Radiation = new Grid<byte>(Size / 32, Size / 32);
        world.Radiation[0, 15] = 255;
        world.Prefabs.Add(new PrefabInstance { Name = "abandoned_house_01", Position = new Int3(-100, 37, 20), Rotation = 2 });
        world.Spawns.Add(new SpawnPoint { X = 12.5f, Y = 40, Z = -7, RotationY = 90 });
        TestWorlds.AddLevelFile(world);
        return world;
    }

    [Fact]
    public void World_round_trips_through_game_files()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        var copy = WorldReader.Read(_dir);

        Assert.Empty(WorldComparer.Compare(world, copy));
        Assert.Empty(copy.Warnings);
        Assert.Equal($"{Size},{Size}", WorldXml.GetProperty(copy.MapInfo, "HeightMapSize"));
    }

    /// <summary>Writes an RGBA image whose every pixel is the same colour.</summary>
    private static void WriteImage(string path, int width, int height, byte r, byte g, byte b) =>
        Png.WriteRows(path, width, height, PngPixelFormat.Rgba8, (_, row) =>
        {
            for (int x = 0; x < width; x++) { row[x * 4] = r; row[x * 4 + 1] = g; row[x * 4 + 2] = b; row[x * 4 + 3] = 255; }
        });

    [Fact]
    public void Biome_and_radiation_maps_that_dont_fit_the_world_are_kept_as_they_were()
    {
        WorldWriter.Write(MakeWorld(), _dir);
        // 512 m world: 100 doesn't divide it, and 30 x 20 isn't square.
        WriteImage(Path.Combine(_dir, WorldFiles.Biomes), 100, 100, 0x00, 0x40, 0x00);
        WriteImage(Path.Combine(_dir, WorldFiles.Radiation), 30, 20, 255, 0, 0);

        var world = WorldReader.Read(_dir);
        Assert.Null(world.Biomes);
        Assert.Null(world.Radiation);
        Assert.Equal(2, world.Warnings.Count(w => w.Contains("doesn't fit a 512 m world")));
        Assert.NotNull(LayerPaint.CantPaintBiome(world, 0x004000));
        Assert.NotNull(LayerPaint.CantPaintRadiation(world));
        Assert.Equal(GridRect.Empty, LayerPaint.PaintRadiation(world, 100, 100, new BrushTip(50), erase: false, new EditSession("r")));
        Assert.Null(world.Radiation);
        Assert.True(LayerPaint.PaintBiome(world, 100, 100, new BrushTip(50), LayerPaint.DefaultBiome, new EditSession("b")).IsEmpty);
        Assert.Null(world.Biomes);

        // Export writes both back exactly as they were.
        string export = Path.Combine(_dir, "export");
        WorldWriter.Write(world, export);
        foreach (string file in new[] { WorldFiles.Biomes, WorldFiles.Radiation })
        {
            var before = Png.ReadRgba(Path.Combine(_dir, file), out int w0, out int h0);
            var after = Png.ReadRgba(Path.Combine(export, file), out int w1, out int h1);
            Assert.Equal((w0, h0), (w1, h1));
            Assert.Equal(before, after);
        }

        // So does a project.
        string project = Path.Combine(_dir, "p" + ProjectStore.Extension);
        ProjectStore.Save(world, project);
        var loaded = ProjectStore.Load(project);
        Assert.Null(loaded.Radiation);
        Assert.Equal((30, 20), (loaded.PassthroughImages[WorldFiles.Radiation].Width, loaded.PassthroughImages[WorldFiles.Radiation].Height));
        Assert.Equal(100, loaded.PassthroughImages[WorldFiles.Biomes].Width);
    }

    [Theory]
    [InlineData(WorldFiles.Biomes, false)]
    [InlineData(WorldFiles.Biomes, true)]
    [InlineData(WorldFiles.Radiation, false)]
    [InlineData(WorldFiles.Radiation, true)]
    public void An_oversized_original_image_survives_project_save_and_export(string file, bool autosave)
    {
        const int worldSize = 4, imageSize = 8;
        var source = new World { Name = "Small", Size = worldSize, Height = new Grid<ushort>(worldSize, worldSize) };
        source.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        string folder = Path.Combine(_dir, "source");
        WorldWriter.Write(source, folder);
        var pixels = Enumerable.Range(0, imageSize * imageSize * 4).Select(i => (byte)(i + 1)).ToArray();
        Png.WriteRgba(Path.Combine(folder, file), imageSize, imageSize, pixels);
        var world = WorldReader.Read(folder);
        Assert.Contains(file, world.PassthroughImages.Keys);

        string project = Path.Combine(_dir, "oversized" + ProjectStore.Extension);
        if (autosave)
        {
            using var snapshot = WorldSnapshot.Take(world);
            ProjectStore.Save(snapshot, project);
        }
        else ProjectStore.Save(world, project);
        var loaded = ProjectStore.Load(project);

        string export = Path.Combine(_dir, "export");
        WorldWriter.Write(loaded, export);
        var exported = Png.ReadRgba(Path.Combine(export, file), out int width, out int height);
        Assert.Equal((imageSize, imageSize), (width, height));
        Assert.Equal(pixels, exported);
    }

    [Fact]
    public void A_project_saved_with_layers_that_dont_fit_keeps_them_as_images()
    {
        // As a project from before #16 could hold them.
        var world = MakeWorld();
        world.Biomes = new IndexedLayer(new Grid<byte>(100, 100), [0x004000]);
        world.Radiation = new Grid<byte>(30, 20);
        world.Radiation[0, 19] = 255;
        string project = Path.Combine(_dir, "old" + ProjectStore.Extension);
        ProjectStore.Save(world, project);

        var loaded = ProjectStore.Load(project);
        Assert.Null(loaded.Biomes);
        Assert.Null(loaded.Radiation);
        Assert.Equal(2, loaded.Warnings.Count);
        // Row 19 (north) is the image's top row.
        var radiation = loaded.PassthroughImages[WorldFiles.Radiation];
        Assert.Equal(255, radiation.Pixels[0]);
        Assert.Equal(0x40, loaded.PassthroughImages[WorldFiles.Biomes].Pixels[1]);
    }

    [Fact]
    public void Bad_prefab_and_spawn_entries_are_left_out_with_a_warning_and_the_rest_load()
    {
        WorldWriter.Write(MakeWorld(), _dir);
        File.WriteAllText(Path.Combine(_dir, WorldFiles.Prefabs), """
            <prefabs>
              <decoration type="model" name="good_house" position="10,40,20" rotation="1" />
              <decoration type="model" name="bad_rotation" position="10,40,20" rotation="east" />
              <decoration type="model" name="no_position" rotation="0" />
              <decoration type="model" name="short_position" position="10,40" rotation="0" />
              <decoration type="model" position="1,2,3" rotation="0" />
              <decoration type="model" name="huge" position="1e30,40,20" rotation="0" />
            </prefabs>
            """);
        File.WriteAllText(Path.Combine(_dir, WorldFiles.Spawns), """
            <spawnpoints>
              <spawnpoint position="5,41,6" rotation="0,90,0" />
              <spawnpoint rotation="0,90,0" />
              <spawnpoint position="7,42,8" />
            </spawnpoints>
            """);

        var world = WorldReader.Read(_dir);

        var prefab = Assert.Single(world.Prefabs);
        Assert.Equal("good_house", prefab.Name);
        Assert.Equal((new Int3(10, 40, 20), 1), (prefab.Position, prefab.Rotation));
        Assert.Equal([(5f, 90f), (7f, 0f)], world.Spawns.Select(s => (s.X, s.RotationY)));

        string prefabWarning = Assert.Single(world.Warnings, w => w.StartsWith(WorldFiles.Prefabs));
        Assert.Contains("5 decorations", prefabWarning);
        Assert.Contains("line 3 bad_rotation", prefabWarning);
        Assert.Contains("and 2 more", prefabWarning);
        string spawnWarning = Assert.Single(world.Warnings, w => w.StartsWith(WorldFiles.Spawns));
        Assert.Contains("1 spawn point couldn't be read", spawnWarning);
        Assert.Contains("line 3: no position", spawnWarning);
    }

    [Fact]
    public void Minus_signs_of_other_region_formats_are_read_and_written_back_as_plain_minus()
    {
        // As v2.3.0 and older wrote prefab positions with a Swedish (U+2212), Arabic (U+061C -), Hebrew (U+200E -) or
        // Persian (U+200E U+2212) region format (#316).
        const string Minus = "\u2212", ArabicMark = "\u061C", LeftToRight = "\u200E";
        WorldWriter.Write(MakeWorld(), _dir);
        File.WriteAllText(Path.Combine(_dir, WorldFiles.Prefabs), $"""
            <prefabs>
              <decoration type="model" name="swedish" position="{Minus}120,45,{Minus}300" rotation="1" />
              <decoration type="model" name="arabic" position="{ArabicMark}-121,46,{ArabicMark}-301" rotation="{Minus}0" />
              <decoration type="model" name="hebrew" position="{LeftToRight}-122,47,{LeftToRight}-302" rotation="2" />
              <decoration type="model" name="persian" position="{LeftToRight}{Minus}123,48,{LeftToRight}{Minus}303" rotation="3" />
            </prefabs>
            """);
        File.WriteAllText(Path.Combine(_dir, WorldFiles.Spawns), $"""
            <spawnpoints>
              <spawnpoint position="{Minus}5,41,{Minus}6" rotation="0,{Minus}90,0" />
            </spawnpoints>
            """);

        var world = WorldReader.Read(_dir);

        Assert.Empty(world.Warnings);
        Assert.Equal(
            [("swedish", new Int3(-120, 45, -300), 1), ("arabic", new Int3(-121, 46, -301), 0),
             ("hebrew", new Int3(-122, 47, -302), 2), ("persian", new Int3(-123, 48, -303), 3)],
            world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        var spawn = Assert.Single(world.Spawns);
        Assert.Equal((-5f, 41f, -6f, -90f), (spawn.X, spawn.Y, spawn.Z, spawn.RotationY));

        string export = Path.Combine(_dir, "export");
        WorldWriter.Write(world, export);
        string prefabs = File.ReadAllText(Path.Combine(export, WorldFiles.Prefabs));
        string spawns = File.ReadAllText(Path.Combine(export, WorldFiles.Spawns));
        Assert.Contains("position=\"-120,45,-300\"", prefabs);
        Assert.Contains("position=\"-123,48,-303\"", prefabs);
        Assert.Contains("position=\"-5,41,-6\"", spawns);
        Assert.Contains("rotation=\"0,-90,0\"", spawns);
        Assert.All(new[] { prefabs, spawns }, text => Assert.True(text.All(char.IsAscii), text));
    }

    [Fact]
    public void Pngs_are_written_north_up_and_raw_south_up()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);

        // Grid row 0 (south) must be the LAST image row in the PNG.
        var water = Png.ReadRgba(Path.Combine(_dir, WorldFiles.Water), out _, out _);
        int lastRow = (Size - 1) * Size * 4;
        Assert.Equal(30, water[lastRow + 2]);
        Assert.Equal(0, water[2]);

        var roads = Png.ReadRgba(Path.Combine(_dir, WorldFiles.Roads), out _, out _);
        Assert.Equal([255, 0, 0, 255], roads.AsSpan(lastRow + 10 * 4, 4).ToArray());
        Assert.Equal([0, 255, 0, 255], roads.AsSpan(lastRow + 11 * 4, 4).ToArray());

        // radiation[0, 15] is the top (north) row of a 16x16 image.
        var rad = Png.ReadRgba(Path.Combine(_dir, WorldFiles.Radiation), out _, out _);
        Assert.Equal(255, rad[0]);

        // dtm.raw row 0 is south: its first sample is height at x=0, z=0.
        var raw = File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Height));
        Assert.Equal(world.Height[0, 0], BitConverter.ToUInt16(raw, 0));
    }

    [Fact]
    public void Non_rwg_road_colours_survive_until_edited()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);

        // Paint a colour RWG never writes into splat3.
        string roadsPath = Path.Combine(_dir, WorldFiles.Roads);
        var pixels = Png.ReadRgba(roadsPath, out int w, out int h);
        pixels[0] = 10; pixels[1] = 20; pixels[2] = 30; pixels[3] = 40;
        Png.WriteRgba(roadsPath, w, h, pixels);

        var loaded = WorldReader.Read(_dir);
        Assert.Contains(loaded.Warnings, m => m.Contains("splat3"));

        string outDir = Path.Combine(_dir, "out");
        WorldWriter.Write(loaded, outDir);
        Assert.Equal(pixels, Png.ReadRgba(Path.Combine(outDir, WorldFiles.Roads), out _, out _));
    }

    /// <summary>Top-down splat pixels that hold every colour RWG writes (roads) or every water height, in every row.</summary>
    private static byte[] CanonicalSplat(string file, int size)
    {
        byte[][] roads = [[0, 0, 0, 0], [0, 255, 0, 255], [255, 0, 0, 255], [0, 0, 255, 255]];
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                byte[] pixel = file == WorldFiles.Roads ? roads[(x + y / 3) % 4] : [0, 0, (byte)(x + y * 7), 0];
                pixel.CopyTo(pixels, (y * size + x) * 4);
            }
        return pixels;
    }

    private static Grid<byte> DecodeSplat(string file, byte[] pixels, int size, out bool canonical) => file == WorldFiles.Roads
        ? LayerImages.DecodeRoads(pixels, size, size, out canonical)
        : LayerImages.DecodeWater(pixels, size, size, out canonical);

    [Theory]
    [InlineData(WorldFiles.Roads)]
    [InlineData(WorldFiles.Water)]
    public void A_canonical_splat_is_read_without_keeping_the_image(string file)
    {
        WorldWriter.Write(MakeWorld(), _dir);
        byte[] pixels = CanonicalSplat(file, Size);
        Png.WriteRgba(Path.Combine(_dir, file), Size, Size, pixels);

        var world = WorldReader.Read(_dir);

        var layer = (file == WorldFiles.Roads ? world.Roads : world.Water)!;
        Assert.Equal(DecodeSplat(file, pixels, Size, out bool canonical).Data, layer.Data);
        Assert.True(canonical);
        // Image row 0 is the north edge.
        byte[] northWest = file == WorldFiles.Roads
            ? [(byte)RoadType.None, (byte)RoadType.Gravel, (byte)RoadType.Asphalt, (byte)RoadType.Water]
            : [0, 1, 2, 3];
        Assert.Equal(northWest, layer.Row(Size - 1)[..4].ToArray());
        Assert.Empty(world.PassthroughImages);
        Assert.Empty(world.Warnings);
    }

    [Theory]
    [InlineData(WorldFiles.Roads, 0)]
    [InlineData(WorldFiles.Roads, Size / 2)]
    [InlineData(WorldFiles.Roads, Size - 1)]
    [InlineData(WorldFiles.Water, 0)]
    [InlineData(WorldFiles.Water, Size / 2)]
    [InlineData(WorldFiles.Water, Size - 1)]
    public void A_splat_with_other_colours_from_any_row_on_is_kept_exactly(string file, int firstRow)
    {
        WorldWriter.Write(MakeWorld(), _dir);
        byte[] pixels = CanonicalSplat(file, Size);
        byte[] other = [10, 20, 30, 40];
        other.CopyTo(pixels, (firstRow * Size + 5) * 4);
        Png.WriteRgba(Path.Combine(_dir, file), Size, Size, pixels);

        var world = WorldReader.Read(_dir);

        var layer = (file == WorldFiles.Roads ? world.Roads : world.Water)!;
        Assert.Equal(DecodeSplat(file, pixels, Size, out bool canonical).Data, layer.Data);
        Assert.False(canonical);
        var (keptFile, image) = Assert.Single(world.PassthroughImages);
        Assert.Equal((file, Size, Size), (keptFile, image.Width, image.Height));
        Assert.Equal(pixels, image.Pixels);
        Assert.StartsWith(file, Assert.Single(world.Warnings));

        string export = Path.Combine(_dir, "export");
        WorldWriter.Write(world, export);
        Assert.Equal(pixels, Png.ReadRgba(Path.Combine(export, file), out _, out _));
    }

    [Theory]
    [InlineData(WorldFiles.Roads)]
    [InlineData(WorldFiles.Water)]
    public void A_splat_of_another_size_than_the_world_is_refused(string file)
    {
        WorldWriter.Write(MakeWorld(), _dir);
        WriteImage(Path.Combine(_dir, file), Size, Size / 2, 0, 0, 255);

        var error = Assert.Throws<InvalidDataException>(() => WorldReader.Read(_dir));

        Assert.Equal($"{file} is {Size}x{Size / 2} but the heightmap is {Size}x{Size}.", error.Message);
    }

    [Theory]
    [InlineData(WorldFiles.Roads)]
    [InlineData(WorldFiles.Water)]
    public void Opening_a_canonical_splat_does_not_allocate_its_rgba_pixels(string file)
    {
        const int size = 2048;
        const long pixels = (long)size * size;
        var source = TestWorlds.Flat(size, water: file == WorldFiles.Water, roads: file == WorldFiles.Roads);
        TestWorlds.AddLevelFile(source);
        WorldWriter.Write(source, _dir);
        WorldReader.Read(_dir); // So that one-time allocations aren't counted.

        long before = GC.GetAllocatedBytesForCurrentThread();
        var world = WorldReader.Read(_dir);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Empty(world.PassthroughImages);
        // The heightmap takes 2 bytes per pixel and the layer 1. The RGBA pixels would add 4; half of that is the margin.
        Assert.True(allocated < pixels * (2 + 1 + 2), $"{allocated:N0} bytes allocated");
    }

    /// <summary>A world written once, with a backup folder holding an "original" heightmap, as an export cut off part way leaves it (#72).</summary>
    private (World World, string Backup, byte[] Original) WorldWithUnfinishedBackup()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        string backup = Path.Combine(_dir, WorldWriter.BackupDir);
        Directory.CreateDirectory(backup);
        byte[] original = [7, 7, 7];
        File.WriteAllBytes(Path.Combine(backup, WorldFiles.Height), original);
        return (world, backup, original);
    }

    [Fact]
    public void An_unfinished_backup_stops_the_export_and_is_kept()
    {
        var (world, backup, original) = WorldWithUnfinishedBackup();
        byte[] height = File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Height));

        var ex = Assert.Throws<IOException>(() => WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true }));
        Assert.Contains(backup, ex.Message);
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(backup, WorldFiles.Height)));
        // Nothing in the world folder was touched.
        Assert.Equal(height, File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Height)));
        Assert.False(Directory.Exists(Path.Combine(_dir, WorldWriter.StagingDir)));

        // Once the user has dealt with it, the export works.
        Directory.Delete(backup, recursive: true);
        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true });
    }

    [Fact]
    public void A_finished_or_empty_backup_is_cleared()
    {
        var (world, backup, _) = WorldWithUnfinishedBackup();
        File.WriteAllBytes(Path.Combine(backup, WorldWriter.BackupDoneMarker), []);
        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true });
        Assert.False(Directory.Exists(backup));

        Directory.CreateDirectory(backup);
        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true });
        Assert.False(Directory.Exists(backup));
    }

    [Fact]
    public void A_failed_export_puts_the_old_files_back()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        byte[] height = File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Height));
        string target = Path.Combine(_dir, WorldFiles.Prefabs);
        world.Height[0, 0] += 100;

        // Placing the new prefabs.xml fails, as a locked file would; putting the old files back works.
        bool placing = true;
        WorldWriter.FailMovesTo.Value = to => placing && to == target && !(placing = false);
        try
        {
            Assert.Throws<IOException>(() => WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true }));
        }
        finally
        {
            WorldWriter.FailMovesTo.Value = null;
        }
        Assert.Equal(height, File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Height)));
        Assert.True(File.Exists(target));
        Assert.False(Directory.Exists(Path.Combine(_dir, WorldWriter.BackupDir)));
    }

    [Fact]
    public void A_failed_restore_keeps_the_backup_and_names_it()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        byte[] prefabs = File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Prefabs));
        string target = Path.Combine(_dir, WorldFiles.Prefabs);
        string backup = Path.Combine(_dir, WorldWriter.BackupDir);

        // Every move into the world folder's prefabs.xml fails: placing the new one, then putting the old one back.
        WorldWriter.FailMovesTo.Value = to => to == target;
        try
        {
            var ex = Assert.Throws<WorldWriteIncompleteException>(() =>
                WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true }));
            Assert.Contains(backup, ex.Message);
        }
        finally
        {
            WorldWriter.FailMovesTo.Value = null;
        }
        Assert.Equal(prefabs, File.ReadAllBytes(Path.Combine(backup, WorldFiles.Prefabs)));
        Assert.False(File.Exists(Path.Combine(backup, WorldWriter.BackupDoneMarker)));

        // The next export doesn't delete it.
        Assert.Throws<IOException>(() => WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true }));
        Assert.Equal(prefabs, File.ReadAllBytes(Path.Combine(backup, WorldFiles.Prefabs)));
    }

    [Fact]
    public void Overwriting_removes_layers_the_world_no_longer_has_and_stale_caches()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        File.WriteAllText(Path.Combine(_dir, "checksums.txt"), "stale");
        File.WriteAllText(Path.Combine(_dir, "splat3_processed.png"), "stale");
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "the user's own file");

        Assert.Throws<IOException>(() => WorldWriter.Write(world, _dir));
        world.Water = null;
        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true });

        Assert.False(File.Exists(Path.Combine(_dir, WorldFiles.Water)));
        Assert.False(File.Exists(Path.Combine(_dir, "checksums.txt")));
        Assert.False(File.Exists(Path.Combine(_dir, "splat3_processed.png")));
        Assert.True(File.Exists(Path.Combine(_dir, "notes.txt")));
        Assert.Null(WorldReader.Read(_dir).Water);
    }

    [Fact]
    public void Overwriting_keeps_user_backups_and_removes_the_game_backup()
    {
        var world = MakeWorld();
        WorldWriter.Write(world, _dir);
        string prefabBackup = Path.Combine(_dir, "prefabs.xml.bak");
        string notesBackup = Path.Combine(_dir, "notes.bak");
        string gameBackup = Path.Combine(_dir, "main.ttw.bak");
        File.WriteAllText(prefabBackup, "original prefabs");
        File.WriteAllText(notesBackup, "original notes");
        File.WriteAllText(gameBackup, "stale");

        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true });

        Assert.Equal("original prefabs", File.ReadAllText(prefabBackup));
        Assert.Equal("original notes", File.ReadAllText(notesBackup));
        Assert.False(File.Exists(gameBackup));
    }

    [Fact]
    public void Reading_leaves_user_backups_out_of_extra_files()
    {
        WorldWriter.Write(MakeWorld(), _dir);
        File.WriteAllText(Path.Combine(_dir, "prefabs.xml.bak"), "original prefabs");

        var world = WorldReader.Read(_dir);

        Assert.DoesNotContain("prefabs.xml.bak", world.ExtraFiles.Keys);
    }

    [Fact]
    public void An_oversized_extra_file_is_left_out_so_the_project_still_opens()
    {
        WorldWriter.Write(MakeWorld(), _dir);
        using (var big = File.Create(Path.Combine(_dir, "huge.bin")))
            big.SetLength(ProjectStore.MaxExtraFileBytes + 1);
        File.WriteAllBytes(Path.Combine(_dir, "notes.txt"), [7]);

        var world = WorldReader.Read(_dir);
        Assert.False(world.ExtraFiles.ContainsKey("huge.bin"));
        Assert.Equal([7], world.ExtraFiles["notes.txt"]);
        Assert.Contains(world.Warnings, w => w.Contains("huge.bin"));

        string project = Path.Combine(_dir, "p" + ProjectStore.Extension);
        ProjectStore.Save(world, project);
        Assert.Equal([7], ProjectStore.Load(project).ExtraFiles["notes.txt"]);
    }

    [Fact]
    public void Missing_level_file_needs_a_template_and_the_refused_write_touches_nothing()
    {
        var world = MakeWorld();
        world.ExtraFiles.Remove(WorldFiles.Level);
        Assert.Throws<InvalidOperationException>(() => WorldWriter.Write(world, _dir));

        // Refused before anything is written: a world already in the folder is left as it was.
        string existing = Path.Combine(_dir, "existing");
        WorldWriter.Write(MakeWorld(), existing);
        byte[] dtm = File.ReadAllBytes(Path.Combine(existing, WorldFiles.Height));
        world.Height[0, 0] += 100;
        Assert.Throws<InvalidOperationException>(() => WorldWriter.Write(world, existing, new WorldWriteOptions { Overwrite = true }));
        Assert.Equal(dtm, File.ReadAllBytes(Path.Combine(existing, WorldFiles.Height)));

        string outDir = Path.Combine(_dir, "templated");
        WorldWriter.Write(world, outDir, new WorldWriteOptions { LevelTemplate = [9, 9] });
        Assert.Equal([9, 9], File.ReadAllBytes(Path.Combine(outDir, WorldFiles.Level)));
    }

    [Fact]
    public void New_level_guid_replaces_only_the_guid()
    {
        var world = MakeWorld();
        byte[] ttw = MakeLevel();
        world.ExtraFiles[WorldFiles.Level] = ttw;

        WorldWriter.Write(world, _dir, new WorldWriteOptions { NewLevelGuid = true });

        var written = File.ReadAllBytes(Path.Combine(_dir, WorldFiles.Level));
        Assert.Equal(ttw.Length, written.Length);
        Assert.Equal(ttw[..^32], written[..^32]);
        Assert.NotEqual(ttw[^32..], written[^32..]);
        Assert.True(LevelFile.EndsWithGuid(written));
        Assert.Equal(written, world.ExtraFiles[WorldFiles.Level]);
    }

    [Fact]
    public void Compare_can_ignore_a_new_level_guid_after_export()
    {
        var original = MakeWorld();
        original.ExtraFiles[WorldFiles.Level] = MakeLevel();
        var exported = MakeWorld();
        exported.ExtraFiles[WorldFiles.Level] = MakeLevel();
        WorldWriter.Write(exported, _dir, new WorldWriteOptions { NewLevelGuid = true });
        var copy = WorldReader.Read(_dir);

        Assert.Equal(["extra file main.ttw differs"], WorldComparer.Compare(original, copy));
        Assert.Empty(WorldComparer.Compare(original, copy, ignoreWorldId: true));
    }

    [Theory]
    [InlineData(19)] // Level body
    [InlineData(21)] // First GUID character, making the suffix invalid
    public void Compare_still_reports_level_byte_changes_outside_two_valid_guids(int offset)
    {
        var original = MakeWorld();
        original.ExtraFiles[WorldFiles.Level] = MakeLevel();
        var changed = MakeWorld();
        byte[] level = MakeLevel();
        level[offset] = 0;
        changed.ExtraFiles[WorldFiles.Level] = level;

        Assert.Equal(["extra file main.ttw differs"], WorldComparer.Compare(original, changed, ignoreWorldId: true));
    }

    [Fact]
    public void Compare_still_reports_different_level_lengths_with_guids()
    {
        var original = MakeWorld();
        original.ExtraFiles[WorldFiles.Level] = MakeLevel();
        var changed = MakeWorld();
        byte[] level = MakeLevel();
        changed.ExtraFiles[WorldFiles.Level] = [.. level[..^32], 32, .. level[^32..]];

        Assert.Equal(["extra file main.ttw differs"], WorldComparer.Compare(original, changed, ignoreWorldId: true));
    }

    [Fact]
    public void Compare_still_reports_a_missing_level_file()
    {
        var original = MakeWorld();
        original.ExtraFiles[WorldFiles.Level] = MakeLevel();
        var changed = MakeWorld();
        changed.ExtraFiles.Remove(WorldFiles.Level);

        Assert.Equal(["extra file main.ttw differs"], WorldComparer.Compare(original, changed, ignoreWorldId: true));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Export_back_to_original_folder_restores_its_guid(bool preserveExistingLevel)
    {
        string originalFolder = Path.Combine(_dir, "original");
        string copyFolder = Path.Combine(_dir, "copy");
        byte[] original = MakeLevel();
        var world = MakeWorld();
        world.ExtraFiles[WorldFiles.Level] = original;
        WorldWriter.Write(world, originalFolder);

        world = WorldReader.Read(originalFolder);
        WorldWriter.Write(world, copyFolder, new WorldWriteOptions { NewLevelGuid = true });
        byte[] copy = world.ExtraFiles[WorldFiles.Level];
        Assert.NotEqual(original[^32..], copy[^32..]);
        copy[^34] = 42; // A different level body must survive the GUID replacement.

        WorldWriter.Write(world, originalFolder + Path.DirectorySeparatorChar, new WorldWriteOptions
        {
            Overwrite = true, PreserveExistingLevel = preserveExistingLevel, NewLevelGuid = !preserveExistingLevel,
        });

        byte[] written = File.ReadAllBytes(Path.Combine(originalFolder, WorldFiles.Level));
        Assert.Equal(original[^32..], written[^32..]);
        Assert.Equal(copy[..^32], written[..^32]);
        Assert.Equal(written, world.ExtraFiles[WorldFiles.Level]);
        Assert.NotEqual(copy[^32..], written[^32..]);
    }

    [Theory]
    [InlineData(8, 127)] // Truncated game version
    [InlineData(11, '2')] // Different game version, same format
    [InlineData(4, 24)] // Different format, same game version
    [InlineData(0, 'x')] // Wrong magic, but a valid GUID suffix
    [InlineData(20, 0)] // Matching header, but no GUID suffix
    public void New_level_guid_ignores_an_incompatible_target_level(int offset, int value)
    {
        var world = MakeWorld();
        byte[] source = MakeLevel();
        world.ExtraFiles[WorldFiles.Level] = source;
        byte[] target = MakeLevel();
        target[offset] = (byte)value;
        string path = Path.Combine(_dir, WorldFiles.Level);
        File.WriteAllBytes(path, target);

        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true, NewLevelGuid = true });

        byte[] written = File.ReadAllBytes(path);
        Assert.Equal(source[..^32], written[..^32]);
        Assert.NotEqual(target[^32..], written[^32..]);
        Assert.True(LevelFile.EndsWithGuid(written));
        Assert.Equal(written, world.ExtraFiles[WorldFiles.Level]);
    }

    [Fact]
    public void Overwriting_keeps_the_chosen_level_when_it_has_no_guid()
    {
        var world = MakeWorld();
        byte[] target = MakeLevel();
        byte[] source = target[..^33];
        world.ExtraFiles[WorldFiles.Level] = source;
        string path = Path.Combine(_dir, WorldFiles.Level);
        File.WriteAllBytes(path, target);

        WorldWriter.Write(world, _dir, new WorldWriteOptions { Overwrite = true, NewLevelGuid = true });

        Assert.Equal(source, File.ReadAllBytes(path));
        Assert.Equal(source, world.ExtraFiles[WorldFiles.Level]);
    }

    private static byte[] MakeLevel() =>
        [.. "ttw\0"u8, 23, 0, 0, 0, 10, .. "V 3.0 (b1)"u8, 7, 32, .. "A6BA93844F7C91B4E9667E128C5C0BAC"u8];

    /// <summary>Set MAPEDITOR_TEST_WORLD to a real world folder to run this.</summary>
    [Fact]
    public void Real_world_round_trips_when_configured()
    {
        string? folder = Environment.GetEnvironmentVariable("MAPEDITOR_TEST_WORLD");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "Set MAPEDITOR_TEST_WORLD to a world folder to run this test.");

        var world = WorldReader.Read(folder);
        string outDir = Path.Combine(_dir, "real");
        WorldWriter.Write(world, outDir);
        Assert.Empty(WorldComparer.Compare(world, WorldReader.Read(outDir)));
        Assert.Equal(File.ReadAllBytes(Path.Combine(folder, WorldFiles.Height)), File.ReadAllBytes(Path.Combine(outDir, WorldFiles.Height)));
    }

    [Fact]
    public void Saved_games_are_found_by_world_folder_name()
    {
        string saves = Directory.CreateTempSubdirectory("mapeditor-saves-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(saves, "My World", "Game B", "Region"));
            Directory.CreateDirectory(Path.Combine(saves, "My World", "Game A", "Region"));
            Directory.CreateDirectory(Path.Combine(saves, "My World", "NotAGame"));
            Assert.Equal(["Game A", "Game B"], GameInstall.SavedGamesOn("My World", saves));
            Assert.Empty(GameInstall.SavedGamesOn("Other World", saves));
        }
        finally
        {
            Directory.Delete(saves, recursive: true);
        }
    }
}
