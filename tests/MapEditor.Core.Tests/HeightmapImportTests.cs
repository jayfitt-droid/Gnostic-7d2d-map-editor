using System.Buffers.Binary;
using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class HeightmapImportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-heightmap-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 3)]
    [InlineData(4, 2)]
    [InlineData(6, 4)]
    public void Import_preserves_16_bit_heights_and_flips_rows(int colorType, int channels)
    {
        string path = Path.Combine(_dir, "height16.png");
        WriteSubFilteredPng16(path, colorType, channels);

        var imported = HeightmapFile.Import(path, 2);

        Assert.Equal<ushort>([0x4738, 0x5A1D, 0x1294, 0x2BE6], imported.Data);
    }

    [Fact]
    public void Import_8_bit_rgba_uses_red_at_one_metre_per_step()
    {
        string path = Path.Combine(_dir, "height8.png");
        Png.WriteRgba(path, 2, 2, [18, 66, 77, 0, 43, 88, 99, 71, 71, 12, 34, 27, 90, 45, 67, 0]);

        var imported = HeightmapFile.Import(path, 2);

        Assert.Equal<ushort>([71 * 257, 90 * 257, 18 * 257, 43 * 257], imported.Data);
    }

    [Fact]
    public void Png_round_trip_reports_increasing_progress()
    {
        const int size = 514;
        var heights = new Grid<ushort>(size, size);
        for (int i = 0; i < heights.Data.Length; i++) heights.Data[i] = unchecked((ushort)i);
        string path = Path.Combine(_dir, "height.png");
        var written = new List<double>();
        var read = new List<double>();

        HeightmapFile.Export(heights, path, new SyncProgress(written.Add));
        var imported = HeightmapFile.Import(path, size, new SyncProgress(read.Add));

        Assert.Equal(heights.Data, imported.Data);
        foreach (var reports in new[] { written, read })
        {
            Assert.True(reports.Count >= 3);
            Assert.Equal(0, reports[0]);
            Assert.Equal(1, reports[^1]);
            Assert.All(reports.Zip(reports.Skip(1)), pair => Assert.True(pair.First < pair.Second));
        }
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private static void WriteSubFilteredPng16(string path, int colorType, int channels)
    {
        const int size = 2;
        int bytesPerPixel = channels * sizeof(ushort);
        ushort[] heights = [0x1294, 0x2BE6, 0x4738, 0x5A1D]; // North-up, in PNG row order.
        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            Span<byte> row = stackalloc byte[size * bytesPerPixel];
            Span<ushort> samples = stackalloc ushort[channels];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    samples[0] = heights[y * size + x];
                    if (colorType is 2 or 6)
                    {
                        samples[1] = 0x6BC8;
                        samples[2] = 0x3142;
                    }
                    if (colorType is 4 or 6)
                        samples[^1] = x == y ? (ushort)0 : (ushort)0xB7D9;

                    for (int c = 0; c < channels; c++)
                        BinaryPrimitives.WriteUInt16BigEndian(row[(x * bytesPerPixel + c * 2)..], samples[c]);
                }

                z.WriteByte(1); // Sub predicts each byte from the same byte of the previous pixel.
                for (int i = row.Length - 1; i >= bytesPerPixel; i--)
                    row[i] = unchecked((byte)(row[i] - row[i - bytesPerPixel]));
                z.Write(row);
            }
        }

        using var output = File.Create(path);
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> header = stackalloc byte[13];
        header.Clear();
        BinaryPrimitives.WriteInt32BigEndian(header, size);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], size);
        header[8] = 16;
        header[9] = (byte)colorType;
        WritePngChunk(output, "IHDR"u8, header);
        WritePngChunk(output, "IDAT"u8, compressed.ToArray());
        WritePngChunk(output, "IEND"u8, []);
    }

    private static void WritePngChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, data.Length);
        output.Write(number);
        output.Write(type);
        output.Write(data);

        uint crc = UpdatePngCrc(UpdatePngCrc(uint.MaxValue, type), data) ^ uint.MaxValue;
        BinaryPrimitives.WriteUInt32BigEndian(number, crc);
        output.Write(number);
    }

    private static uint UpdatePngCrc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) == 0 ? crc >> 1 : (crc >> 1) ^ 0xEDB88320u;
        }
        return crc;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_takes_down_generated_output_and_undo_restores_it(bool background)
    {
        var world = TestWorlds.Flat(600);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        var plan = new RoadPlan(1, false, [], [], []);
        var settings = new GeneratorSettings { RoadPlan = plan };
        settings.Sites.Add(new TownSite { Built = true, Cells = [[1, 1], [1, 2]] });
        settings.PlacedFeatures.Add(new Feature { Drawn = true });
        settings.PlacedSpawns.Add(new PlacedSpawn { X = 1, Y = 41, Z = 2 });
        settings.Done.UnionWith([GeneratorStage.TownSites, GeneratorStage.Features, GeneratorStage.Spawns]);
        world.Spawns.Add(new SpawnPoint { X = 1, Y = 41, Z = 2 });
        var tile = new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(-150, 40, -150) };
        var poi = new PrefabInstance { Name = "town_poi", Position = new Int3(-100, 40, -100) };
        var part = new PrefabInstance { Name = "town_part", Position = new Int3(-98, 40, -98) };
        var handPoi = new PrefabInstance { Name = "hand_poi", Position = new Int3(-100, 40, 10) };
        var rwgTile = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 40, 0) };
        world.Prefabs.AddRange([tile, poi, part, handPoi, rwgTile]);
        var before = world.Prefabs.Select(p => (p.Name, p.Position)).ToArray();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Thread? callingThread = null;
        Thread? prepareThread = null, editThread = null;
        bool preparedBeforeEdit = false;
        void WatchEdit(GridRect _)
        {
            editThread = Thread.CurrentThread;
            preparedBeforeEdit = prepareThread is not null;
        }
        world.Height.AddWatcher(WatchEdit);
        HeightmapImportResult? result = null;
        if (background)
        {
            // The dedicated calling thread can end before the queued edit starts, and .NET can then reuse its ID.
            // So compare the Thread objects, not the IDs.
            result = await Task.Factory.StartNew(() =>
            {
                callingThread = Thread.CurrentThread;
                return HeightmapFile.ApplyImportedAsync(edits, world, imported, settings, PrefabLibrary.Empty,
                    prepare: _ =>
                    {
                        prepareThread = Thread.CurrentThread;
                        // The generator capture must already hold the original mark.
                        settings.RanEmpty.Add(GeneratorStage.Highways);
                    });
            }, TestContext.Current.CancellationToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
            Assert.Same(callingThread, prepareThread);
            Assert.NotSame(callingThread, editThread);
            Assert.True(preparedBeforeEdit);
        }
        else
        {
            Assert.True(edits.Run(world, "Import Heightmap",
                session => result = HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));
        }
        world.Height.RemoveWatcher(WatchEdit);
        Assert.Equal(new HeightmapImportResult(1, 1), result);
        AssertImported();

        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.Equal(before, world.Prefabs.Select(p => (p.Name, p.Position)));
        Assert.True(Assert.Single(settings.Sites).Built);
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.Equal(1f, Assert.Single(settings.PlacedSpawns).X);
        Assert.Equal(41f, Assert.Single(world.Spawns).Y);
        Assert.Same(plan, settings.RoadPlan);
        Assert.Equal(3, settings.Done.Count);
        Assert.Empty(settings.RanEmpty);
        Assert.Equal(World.MetresToHeight(40), world.Height[150, 150]);

        Assert.Equal("Import Heightmap", undo.Redo()?.Name);
        AssertImported();

        void AssertImported()
        {
            Assert.Equal(new[] { handPoi.Name, rwgTile.Name }, world.Prefabs.Select(p => p.Name));
            var site = Assert.Single(settings.Sites);
            Assert.False(site.Built);
            Assert.Equal([(1, 1), (1, 2)], site.Core);
            Assert.Empty(settings.Done);
            Assert.Equal(background ? [GeneratorStage.Highways] : Array.Empty<GeneratorStage>(), settings.RanEmpty);
            Assert.Empty(settings.PlacedFeatures);
            Assert.Empty(settings.PlacedSpawns);
            Assert.Empty(world.Spawns);
            Assert.Null(settings.RoadPlan);
            Assert.Equal(imported.Data, world.Height.Data);
        }
    }

    [Fact]
    public async Task Background_import_rolls_back_after_a_failure_partway()
    {
        var world = TestWorlds.Flat(64, water: true);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        var plan = new RoadPlan(1, false, [], [], []);
        var settings = new GeneratorSettings { RoadPlan = plan };
        settings.Done.Add(GeneratorStage.Features);
        settings.RanEmpty.Add(GeneratorStage.Spawns);
        settings.PlacedFeatures.Add(new Feature { Drawn = true, Water = [[0, 0, 1]] });
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Assert.True(runner.Run(world, "Previous edit", session =>
        {
            session.Touch(world.Height, new GridRect(0, 0, 1, 1));
            world.Height[0, 0]++;
        }));
        Assert.NotNull(undo.Undo());
        var position = undo.Position;
        var error = new InvalidOperationException("Failed to change feature water.");
        world.Water!.AddWatcher(_ =>
        {
            Assert.Equal(imported.Data, world.Height.Data);
            Assert.Empty(settings.Done);
            Assert.Null(settings.RoadPlan);
            throw error;
        });
        Exception? failure = null;
        runner.Failed += (_, e) => failure = e.Error;

        Assert.Null(await HeightmapFile.ApplyImportedAsync(runner, world, imported, settings, PrefabLibrary.Empty));

        Assert.Same(error, failure);
        Assert.All(world.Height.Data, h => Assert.Equal(World.MetresToHeight(40), h));
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.Equal(GeneratorStage.Features, Assert.Single(settings.Done));
        Assert.Equal(GeneratorStage.Spawns, Assert.Single(settings.RanEmpty));
        Assert.Same(plan, settings.RoadPlan);
        Assert.Same(position, undo.Position);
        Assert.False(undo.CanUndo);
        Assert.Equal("Previous edit", undo.RedoName);
    }

    [Fact]
    public void Import_removes_generated_spawns_and_refits_other_spawns_with_undo()
    {
        var world = TestWorlds.Flat(64);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        var settings = new GeneratorSettings();
        settings.Done.Add(GeneratorStage.Spawns);
        settings.PlacedSpawns.AddRange([
            new PlacedSpawn { X = 1, Y = 41, Z = 2 },
            new PlacedSpawn { X = 3, Y = 41, Z = 4 },
        ]);
        var generated = new SpawnPoint { X = 1, Y = 41, Z = 2 };
        var moved = new SpawnPoint { X = 5, Y = 41, Z = 6 };
        var hand = new SpawnPoint { X = -0.5f, Y = 41, Z = -0.5f, RotationY = 90 };
        world.Spawns.AddRange([generated, moved, hand]);
        imported[31, 31] = World.MetresToHeight(71.5f);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        Assert.True(runner.Run(world, "Import Heightmap",
            session => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));

        Assert.Equal([moved, hand], world.Spawns);
        Assert.Empty(settings.PlacedSpawns);
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.Spawns));
        Assert.Equal(SpawnHelper.StandingHeight(world, 37, 38), moved.Y);
        Assert.Equal(SpawnHelper.StandingHeight(world, 31, 31), hand.Y);
        Assert.Equal((-0.5f, -0.5f, 90f), (hand.X, hand.Z, hand.RotationY));

        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.Equal([1f, 5f, -0.5f], world.Spawns.Select(s => s.X));
        Assert.All(world.Spawns, s => Assert.Equal(41f, s.Y));
        Assert.Equal([1f, 3f], settings.PlacedSpawns.Select(s => s.X));
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(settings, GeneratorStage.Spawns));

        Assert.False(runner.Run(world, "Cancel import", session =>
        {
            HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session);
            throw new OperationCanceledException();
        }));
        Assert.Equal([1f, 5f, -0.5f], world.Spawns.Select(s => s.X));
        Assert.All(world.Spawns, s => Assert.Equal(41f, s.Y));
        Assert.Equal([1f, 3f], settings.PlacedSpawns.Select(s => s.X));
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(settings, GeneratorStage.Spawns));
        Assert.Equal(World.MetresToHeight(40), world.Height[31, 31]);
    }

    [Fact]
    public void Import_without_generator_refits_all_spawns()
    {
        var world = TestWorlds.Flat(64);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        world.Spawns.AddRange([
            new SpawnPoint { X = 1, Y = 41, Z = 2 },
            new SpawnPoint { X = -3, Y = 41, Z = 4 },
        ]);
        var undo = new UndoStack();

        Assert.True(new EditRunner(undo).Run(world, "Import Heightmap",
            session => HeightmapFile.ApplyImported(world, imported, null, PrefabLibrary.Empty, session)));

        Assert.Equal([1f, -3f], world.Spawns.Select(s => s.X));
        Assert.All(world.Spawns, s => Assert.Equal(61f, s.Y));
        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.All(world.Spawns, s => Assert.Equal(41f, s.Y));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_clears_empty_town_and_spawn_marks_even_if_ground_is_unchanged(bool background)
    {
        var world = TestWorlds.Flat(64);
        var settings = new GeneratorSettings();
        settings.RanEmpty.UnionWith([GeneratorStage.TownSites, GeneratorStage.Spawns]);
        var undo = new UndoStack();

        var edits = new EditRunner(undo);
        if (background)
            Assert.NotNull(await HeightmapFile.ApplyImportedAsync(edits, world, world.Height, settings, PrefabLibrary.Empty));
        else
            Assert.True(edits.Run(world, "Import Heightmap",
                session => HeightmapFile.ApplyImported(world, world.Height, settings, PrefabLibrary.Empty, session)));

        Assert.Empty(settings.RanEmpty);
        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.TownSites));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Spawns));
        Assert.Equal("Import Heightmap", undo.Redo()?.Name);
        Assert.Empty(settings.RanEmpty);
    }
}
