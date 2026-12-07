using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.Tests;

public sealed class RecentThumbnailTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("mapeditor-recent-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void File_names_use_the_normalized_full_path()
    {
        var path = Path.Combine(_folder, "A World");
        var name = RecentThumbnail.FileName(path);

        Assert.Matches(@"^[0-9a-f]{32}\.png$", name);
        Assert.Equal(name, RecentThumbnail.FileName(path.ToUpperInvariant()));
        Assert.Equal(name, RecentThumbnail.FileName(path + Path.DirectorySeparatorChar));
        Assert.Equal(name, RecentThumbnail.FileName(Path.Combine(path, "..", "A World")));
        Assert.NotEqual(name, RecentThumbnail.FileName(Path.Combine(_folder, "Another World")));
    }

    [Fact]
    public void Box_filter_uses_fractional_coverage_and_crops_to_the_used_width()
    {
        uint[] bgra =
        [
            0xFF003060, 0xFF306090, 0xFF6090C0, 0,
            0xFF103050, 0xFF406080, 0xFF7090B0, 0,
        ];

        byte[] rgba = RecentThumbnail.ResizeToRgba(bgra, width: 3, height: 2, stride: 4, size: 2);

        Assert.Equal(new byte[] { 16, 64, 112, 255, 80, 128, 176, 255, 32, 64, 96, 255, 96, 128, 160, 255 }, rgba);
    }

    [Fact]
    public void A_one_pixel_world_fills_the_thumbnail()
    {
        var rgba = RecentThumbnail.ResizeToRgba([0xFF563412], width: 1, height: 1, stride: 1, size: RecentThumbnail.Size);

        Assert.Equal(Enumerable.Repeat(new byte[] { 0x56, 0x34, 0x12, 255 }, 64 * 64).SelectMany(pixel => pixel), rgba);
    }

    [Fact]
    public void Prune_keeps_recent_pinned_and_just_written_thumbnails()
    {
        var recentPath = Path.Combine(_folder, "recent");
        var pinnedPath = Path.Combine(_folder, "pinned");
        var writtenPath = Path.Combine(_folder, "written");
        var recent = RecentThumbnail.FileName(recentPath);
        var pinned = RecentThumbnail.FileName(pinnedPath);
        var written = RecentThumbnail.FileName(writtenPath);
        var obsolete = RecentThumbnail.FileName(Path.Combine(_folder, "obsolete"));
        foreach (string name in new[] { recent, pinned, written, obsolete, "other.png", "pending.tmp" })
            File.WriteAllText(Path.Combine(_folder, name), "");
        string subfolder = Path.Combine(_folder, RecentThumbnail.FileName(Path.Combine(_folder, "subfolder")));
        Directory.CreateDirectory(subfolder);

        RecentThumbnail.Prune(_folder, [recentPath], [pinnedPath], writtenPath);
        RecentThumbnail.Prune(Path.Combine(_folder, "missing"), [], [], writtenPath);

        Assert.Equal(new[] { recent, pinned, written, "other.png", "pending.tmp" }.Order(),
            Directory.EnumerateFiles(_folder).Select(Path.GetFileName).Order());
        Assert.True(Directory.Exists(subfolder));
    }

    [Fact]
    public void Png_round_trips_the_saved_map_after_further_edits()
    {
        const int size = 258;
        var world = new World
        {
            Name = "World",
            Size = size,
            Height = new Grid<ushort>(size, size),
            Biomes = new IndexedLayer(new Grid<byte>(size, size), [0x4F7A3A, 0xD6C08A]),
            Water = new Grid<byte>(size, size),
            Roads = new Grid<byte>(size, size),
            Radiation = new Grid<byte>(size, size),
        };
        Array.Fill(world.Height.Data, World.MetresToHeight(20));
        world.Water[0, size - 1] = 30;
        world.Roads[1, size - 1] = (byte)RoadType.Asphalt;
        Array.Fill(world.Radiation.Data, (byte)1);
        var renderer = new MapRenderer(world, BiomeTable.Vanilla);
        var buffer = renderer.RenderOverview(MapLayers.All & ~MapLayers.Radiation, out int used);
        var expected = RecentThumbnail.ResizeToRgba(buffer, used, used, MapRenderer.TileSize, RecentThumbnail.Size);
        using var snapshot = WorldSnapshot.TakeForRendering(world);
        var edit = new EditSession("Paint");
        var bounds = new GridRect(0, 0, size, size);
        edit.Touch(world.Height, bounds);
        edit.Touch(world.Biomes.Indices, bounds);
        edit.Touch(world.Water, bounds);
        edit.Touch(world.Roads, bounds);
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        Array.Fill(world.Biomes.Indices.Data, (byte)1);
        Array.Clear(world.Water.Data);
        Array.Clear(world.Roads.Data);

        var path = Path.Combine(_folder, "world.7dmap");
        RecentThumbnail.Write(_folder, path, RecentThumbnail.Render(snapshot, BiomeTable.Vanilla));

        var file = Assert.Single(Directory.EnumerateFiles(_folder));
        Assert.Equal(RecentThumbnail.FileName(path), Path.GetFileName(file));
        byte[] actual = Png.ReadRgba(file, out int width, out int height);
        Assert.Equal((64, 64), (width, height));
        Assert.Equal(expected, actual);
    }
}
