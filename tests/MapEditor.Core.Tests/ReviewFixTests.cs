using System.Text.Json.Nodes;
using MapEditor.Core.IO;
using static MapEditor.Core.Tests.CraftedFiles;

namespace MapEditor.Core.Tests;

/// <summary>Cases from the code review of v1.1.1: failed writes, crafted projects, broken images.</summary>
public sealed class ReviewFixTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-review-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Folder(string name) => Path.Combine(_dir, name);

    [Fact]
    public void A_failed_write_leaves_the_existing_world_as_it_was()
    {
        string folder = Folder("world");
        WorldWriter.Write(MakeWorld(40), folder);
        var before = Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);

        // Another program holds prefabs.xml open, so it can't be replaced.
        using (new FileStream(Path.Combine(folder, WorldFiles.Prefabs), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => WorldWriter.Write(MakeWorld(55), folder, new WorldWriteOptions { Overwrite = true }));

        var after = Directory.GetFiles(folder).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes);
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (name, bytes) in before) Assert.Equal(bytes, after[name]);
        Assert.Empty(Directory.GetDirectories(folder));
    }

    [Theory]
    [InlineData("../escaped.txt")]
    [InlineData("sub/file.txt")]
    [InlineData(@"C:\escaped.txt")]
    [InlineData("dtm.raw")]
    [InlineData("NUL.txt")]
    public void Extra_files_must_be_plain_names(string name)
    {
        var world = MakeWorld();
        world.ExtraFiles[name] = [9];
        string folder = Folder("out");
        Assert.Throws<InvalidOperationException>(() => WorldWriter.Write(world, folder));
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.txt")));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void A_project_with_an_escaping_extra_file_is_refused()
    {
        string path = CraftedProject(_dir, j => j["ExtraFiles"] = new JsonArray("../escaped.txt"));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Load(path));
    }

    [Fact]
    public void A_project_whose_image_size_overflows_is_refused()
    {
        // 65537 × 16384 × 4 wraps to 65536 in 32-bit arithmetic.
        string path = CraftedProject(_dir, j => j["Passthrough"] = new JsonArray(new JsonObject
        {
            ["File"] = WorldFiles.Roads, ["Width"] = 65537, ["Height"] = 16384,
        }));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Load(path));
    }

    [Fact]
    public void A_project_with_an_impossible_world_size_is_refused()
    {
        Assert.Throws<InvalidDataException>(() => ProjectStore.Load(CraftedProject(_dir, j => j["Size"] = 1_000_000)));
        Assert.Throws<InvalidDataException>(() => ProjectStore.Load(CraftedProject(_dir, j => j["Radiation"] = new JsonObject { ["Width"] = 99999, ["Height"] = 2 })));
    }

    [Fact]
    public void Png_writer_checks_the_buffer_without_overflowing()
    {
        Assert.Throws<ArgumentException>(() => Png.WriteRgba(Path.Combine(_dir, "x.png"), 65537, 16384, new byte[65536]));
    }

    [Fact]
    public void Png_chunk_longer_than_the_file_is_refused()
    {
        string path = Path.Combine(_dir, "small.png");
        Png.WriteRgba(path, 2, 2, new byte[16]);
        var bytes = File.ReadAllBytes(path);
        // The first chunk after the 8-byte signature is IHDR; claim it is 1 GB long.
        bytes[8] = 0x40;
        File.WriteAllBytes(path, bytes);
        Assert.Throws<InvalidDataException>(() => Png.ReadRgba(path, out _, out _));
    }
}
