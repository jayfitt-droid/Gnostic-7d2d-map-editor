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

    [Fact]
    public void Import_takes_down_built_town_and_undo_restores_it()
    {
        var world = TestWorlds.Flat(600);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        var settings = new GeneratorSettings();
        settings.Sites.Add(new TownSite { Built = true, Cells = [[1, 1], [1, 2]] });
        settings.Done.Add(GeneratorStage.TownSites);
        var tile = new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(-150, 40, -150) };
        var poi = new PrefabInstance { Name = "town_poi", Position = new Int3(-100, 40, -100) };
        var part = new PrefabInstance { Name = "town_part", Position = new Int3(-98, 40, -98) };
        var handPoi = new PrefabInstance { Name = "hand_poi", Position = new Int3(-100, 40, 10) };
        var rwgTile = new PrefabInstance { Name = tile.Name, Position = new Int3(0, 40, 0) };
        world.Prefabs.AddRange([tile, poi, part, handPoi, rwgTile]);
        var before = world.Prefabs.Select(p => (p.Name, p.Position)).ToArray();
        var undo = new UndoStack();

        Assert.True(new EditRunner(undo).Run(world, "Import Heightmap",
            session => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));

        Assert.Equal([handPoi, rwgTile], world.Prefabs);
        var site = Assert.Single(settings.Sites);
        Assert.False(site.Built);
        Assert.Equal([(1, 1), (1, 2)], site.Core);
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.TownSites));
        Assert.Equal(imported.Data, world.Height.Data);

        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.Equal(before, world.Prefabs.Select(p => (p.Name, p.Position)));
        Assert.True(Assert.Single(settings.Sites).Built);
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(settings, GeneratorStage.TownSites));
        Assert.Equal(World.MetresToHeight(40), world.Height[150, 150]);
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

    [Fact]
    public void Import_clears_empty_town_and_spawn_marks_even_if_ground_is_unchanged()
    {
        var world = TestWorlds.Flat(64);
        var settings = new GeneratorSettings();
        settings.RanEmpty.UnionWith([GeneratorStage.TownSites, GeneratorStage.Spawns]);
        var undo = new UndoStack();

        Assert.True(new EditRunner(undo).Run(world, "Import Heightmap",
            session => HeightmapFile.ApplyImported(world, world.Height, settings, PrefabLibrary.Empty, session)));

        Assert.Empty(settings.RanEmpty);
        Assert.Equal("Import Heightmap", undo.Undo()?.Name);
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.TownSites));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Spawns));
    }
}
