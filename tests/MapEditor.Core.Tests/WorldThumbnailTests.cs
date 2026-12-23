using System.Buffers.Binary;
using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class WorldThumbnailTests : IDisposable
{
    private const int Size = 512;
    private readonly string _root = Directory.CreateTempSubdirectory("mapeditor-thumbnail-").FullName;
    private string Folder => Path.Combine(_root, "World");
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private string Cache => Path.Combine(_root, "Cache");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Folder_and_zip_match_the_shaded_recent_picture()
    {
        var world = MakeWorld();
        using var snapshot = WorldSnapshot.TakeForRendering(world);
        byte[] expected = RecentThumbnail.Render(snapshot, BiomeTable.Vanilla);
        var source = new WorldThumbnail(Folder);
        byte[] actual = source.Render(Cancel);
        Assert.Equal(expected.Length, actual.Length);
        for (int y = 0; y < RecentThumbnail.Size; y++)
        for (int x = 0; x < RecentThumbnail.Size; x++)
        for (int channel = 0; channel < 4; channel++)
        {
            int index = (y * RecentThumbnail.Size + x) * 4 + channel;
            // Clamped slope samples at the south and east edges can differ by up to two channel values.
            int tolerance = x == RecentThumbnail.Size - 1 || y == RecentThumbnail.Size - 1 ? 2 : 0;
            Assert.InRange(Math.Abs(expected[index] - actual[index]), 0, tolerance);
        }

        var backup = MakeBackup();
        Assert.Equal(actual, new WorldThumbnail(backup).Render(Cancel));
        File.Delete(backup.Path);
        Assert.False(File.Exists(backup.Path));
    }

    [Fact]
    public void An_off_sample_one_pixel_road_survives_and_asphalt_has_priority()
    {
        var world = MakeWorld();
        Array.Clear(world.Roads!.Data);
        string path = Path.Combine(Folder, WorldFiles.Roads);
        File.Delete(path);
        var source = new WorldThumbnail(Folder);
        byte[] bare = source.Render(Cancel);
        world.Roads.Row(Size - 2).Fill((byte)RoadType.Asphalt);
        WriteRoads(world.Roads);
        byte[] asphalt = source.Render(Cancel);
        Assert.NotEqual(bare, asphalt);

        world.Roads.Row(Size - 1).Fill((byte)RoadType.Gravel);
        WriteRoads(world.Roads);
        Assert.Equal(asphalt, source.Render(Cancel));

        for (int x = 0; x < Size; x += 2) world.Roads[x, Size - 2] = (byte)RoadType.Gravel;
        WriteRoads(world.Roads);
        Assert.Equal(asphalt, source.Render(Cancel));
    }

    [Fact]
    public void Missing_layers_and_unusable_biomes_render_without_those_layers()
    {
        var world = MakeWorld();
        foreach (string layer in new[] { WorldFiles.Biomes, WorldFiles.Roads, WorldFiles.Water })
            File.Delete(Path.Combine(Folder, layer));
        world.Biomes = null;
        world.Roads = null;
        world.Water = null;
        using var snapshot = WorldSnapshot.TakeForRendering(world);
        var source = new WorldThumbnail(Folder);
        byte[] bare = source.Render(Cancel);
        byte[] expected = RecentThumbnail.Render(snapshot, BiomeTable.Vanilla);
        Assert.True(bare.Zip(expected).Max(pair => Math.Abs(pair.First - pair.Second)) <= 2);

        string path = Path.Combine(Folder, WorldFiles.Biomes);
        Png.WriteRgba(path, 3, 3, new byte[3 * 3 * 4]);
        Assert.Equal(bare, source.Render(Cancel));
        byte[] pixels = new byte[Size * Size * 4];
        for (int x = 0; x < 256; x++) pixels[(x + 1) * 4] = (byte)x;
        Png.WriteRgba(path, Size, Size, pixels);
        Assert.Equal(bare, source.Render(Cancel));
    }

    [Theory]
    [InlineData(WorldFiles.Roads)]
    [InlineData(WorldFiles.Water)]
    public void A_wrong_size_splat_fails_for_a_folder_and_zip(string layer)
    {
        MakeWorld();
        Png.WriteRgba(Path.Combine(Folder, layer), 2, 2, new byte[16]);
        Assert.Throws<InvalidDataException>(() => new WorldThumbnail(Folder).Render(Cancel));
        Assert.Throws<InvalidDataException>(() => new WorldThumbnail(MakeBackup()).Render(Cancel));
    }

    [Fact]
    public void Missing_height_fails_and_cancellation_does_not_write_the_cache()
    {
        MakeWorld();
        var source = new WorldThumbnail(Folder);
        Assert.Throws<OperationCanceledException>(() => source.RenderAndCache(Cache, new CancellationToken(true)));
        Assert.False(Directory.Exists(Cache));
        File.Delete(Path.Combine(Folder, WorldFiles.Height));
        Assert.Throws<FileNotFoundException>(() => source.Render(Cancel));
    }

    [Fact]
    public void A_zip_png_chunk_cannot_run_past_the_entry()
    {
        MakeWorld();
        string path = Path.Combine(Folder, WorldFiles.Roads);
        byte[] png = File.ReadAllBytes(path);
        BinaryPrimitives.WriteInt32BigEndian(png.AsSpan(33), int.MaxValue);
        File.WriteAllBytes(path, png);
        Assert.Throws<InvalidDataException>(() => new WorldThumbnail(MakeBackup()).Render(Cancel));
    }

    [Fact]
    public void Streaming_png_cancels_between_rows()
    {
        MakeWorld();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        using var stream = File.OpenRead(Path.Combine(Folder, WorldFiles.Roads));
        int rows = 0;
        Assert.Throws<OperationCanceledException>(() => Png.ReadRows(stream, stream.Length, PngPixelFormat.Rgba8, null,
            (_, _) =>
            {
                rows++;
                cancel.Cancel();
            }, cancel.Token));
        Assert.Equal(1, rows);
    }

    [Fact]
    public void Cache_reuses_the_same_picture_and_replaces_it_after_a_layer_changes()
    {
        MakeWorld();
        var source = new WorldThumbnail(Folder);
        Assert.Null(source.CachedPicture(Cache));
        byte[] before = source.RenderAndCache(Cache, Cancel);
        string file = Assert.Single(Directory.GetFiles(Cache));
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(file, new WorldThumbnail(Folder + Path.DirectorySeparatorChar).CachedPicture(Cache));
        Assert.Equal(before, Png.ReadRgba(file, out _, out _));
        Assert.Equal(2020, File.GetLastWriteTimeUtc(file).Year);

        File.Delete(Path.Combine(Folder, WorldFiles.Roads));
        Assert.Null(source.CachedPicture(Cache));
        Assert.NotEqual(before, source.RenderAndCache(Cache, Cancel));
        Assert.False(File.Exists(file));
        Assert.Equal(Assert.Single(Directory.GetFiles(Cache)), source.CachedPicture(Cache));
    }

    [Fact]
    public void Stale_start_screen_picture_is_ignored()
    {
        MakeWorld();
        var source = new WorldThumbnail(Folder);
        string recent = Path.Combine(_root, "Recent");
        RecentThumbnail.Write(recent, Folder, source.Render(Cancel));
        string file = Path.Combine(recent, RecentThumbnail.FileName(Folder));
        var now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(file, now.AddMinutes(1));
        Assert.Equal(file, source.CurrentRecentPicture(recent));
        File.SetLastWriteTimeUtc(Path.Combine(Folder, WorldFiles.Water), now.AddMinutes(2));
        Assert.Null(source.CurrentRecentPicture(recent));
    }

    [Fact]
    public void Prune_keeps_the_newest_500_cache_thumbnails()
    {
        Directory.CreateDirectory(Cache);
        var oldest = DateTime.UtcNow.AddDays(-1);
        for (int i = 0; i < 503; i++)
        {
            string file = Path.Combine(Cache, $"{0:x32}-{i:x32}.png");
            File.WriteAllBytes(file, []);
            File.SetLastWriteTimeUtc(file, oldest.AddSeconds(i));
        }
        string other = Path.Combine(Cache, "other.png");
        File.WriteAllBytes(other, []);
        WorldThumbnail.Prune(Cache);
        Assert.Equal(501, Directory.GetFiles(Cache).Length);
        Assert.True(File.Exists(other));
        for (int i = 0; i < 503; i++)
            Assert.Equal(i >= 3, File.Exists(Path.Combine(Cache, $"{0:x32}-{i:x32}.png")));
    }

    private World MakeWorld()
    {
        Directory.CreateDirectory(Folder);
        var height = new Grid<ushort>(Size, Size);
        var water = new Grid<byte>(Size, Size);
        var roads = new Grid<byte>(Size, Size);
        var biomes = new IndexedLayer(new Grid<byte>(8, 8), [0x004000, 0xFFE477]);
        for (int z = 0; z < Size; z++)
        for (int x = 0; x < Size; x++)
        {
            height[x, z] = World.MetresToHeight(25 + 8 * MathF.Sin(x / 19f) + 6 * MathF.Cos(z / 24f));
            if (x is > 120 and < 245 && z is > 90 and < 205) water[x, z] = 33;
        }
        for (int z = 0; z < 8; z++)
        for (int x = 0; x < 8; x++) biomes.Indices[x, z] = (byte)((x + z) % 2);
        for (int x = 100; x < 450; x++) roads[x, 156] = (byte)RoadType.Asphalt;
        for (int z = 20; z < 440; z++) roads[181, z] = (byte)RoadType.Gravel;
        HeightRaw.Write(Path.Combine(Folder, WorldFiles.Height), height);
        Png.WriteRows(Path.Combine(Folder, WorldFiles.Water), Size, Size, PngPixelFormat.Rgba8,
            (y, row) => LayerImages.EncodeWaterRow(water, y, row));
        Png.WriteRows(Path.Combine(Folder, WorldFiles.Biomes), 8, 8, PngPixelFormat.Rgba8,
            (y, row) => LayerImages.EncodeBiomesRow(biomes, y, row));
        WriteRoads(roads);
        return new World { Name = "World", Size = Size, Height = height, Biomes = biomes, Roads = roads, Water = water };
    }

    private void WriteRoads(Grid<byte> roads) =>
        Png.WriteRows(Path.Combine(Folder, WorldFiles.Roads), Size, Size, PngPixelFormat.Rgba8,
            (y, row) => LayerImages.EncodeRoadsRow(roads, y, row));

    private RestoreZip MakeBackup()
    {
        string path = Path.Combine(_root, "World.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (string file in Directory.EnumerateFiles(Folder))
                zip.CreateEntryFromFile(file, $"GeneratedWorlds/World/{Path.GetFileName(file)}");
        }
        return WorldRestore.Read(path, Cancel);
    }
}
