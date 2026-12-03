using System.IO.Compression;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class LandGuideTests : IDisposable
{
    private const int Size = 512;
    // A 2 x 3 greyscale JPEG.
    private const string Jpeg =
        "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/" +
        "wAALCAADAAIBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAACP/EABQQAQAAAAAAAAAAAAAAAAAAAAD/2gAIAQEAAD8AP7//2Q==";
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-guide-").FullName;
    private string ProjectPath => Path.Combine(_dir, "guide.7dmap");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Reads_png_size_from_file()
    {
        var guide = MakePng(3, 2);
        Assert.Equal(("png", 3, 2), (guide.Format, guide.PixelWidth, guide.PixelHeight));
        Assert.Equal(50, guide.Opacity);
        Assert.True(guide.Visible);
    }

    [Fact]
    public void Reads_jpeg_size()
    {
        byte[] bytes = Convert.FromBase64String(Jpeg);
        var guide = LandGuide.FromBytes(bytes);
        Assert.Equal(("jpg", 2, 3), (guide.Format, guide.PixelWidth, guide.PixelHeight));

        ProjectStore.Save(MakeWorld(), ProjectPath, new() { LandGuide = guide });
        using (var zip = ZipFile.OpenRead(ProjectPath))
            Assert.NotNull(zip.GetEntry("land/guide.jpg"));
        ProjectStore.Load(ProjectPath, out var settings);
        Assert.Equal(bytes, Assert.IsType<LandGuide>(settings.LandGuide).Image);
    }

    [Fact]
    public void Rejects_invalid_and_oversized_pictures()
    {
        Assert.Contains("PNG or JPEG", Assert.Throws<InvalidDataException>(() => LandGuide.FromBytes([1, 2, 3])).Message);

        string path = Path.Combine(_dir, "large.jpg");
        using (var stream = File.Create(path))
            stream.SetLength(LandGuide.MaxImageBytes + 1L);
        Assert.Contains("64 MB", Assert.Throws<InvalidDataException>(() => LandGuide.FromFile(path)).Message);

        var bytes = Convert.FromBase64String(Jpeg);
        int frame = bytes.AsSpan().IndexOf(new byte[] { 0xff, 0xc0 });
        bytes[frame + 5] = 0x40; // Change the height from 3 to 16387.
        Assert.Contains("16384 pixels", Assert.Throws<InvalidDataException>(() => LandGuide.FromBytes(bytes)).Message);
    }

    [Theory]
    [InlineData(4, 2, 0, 128, 512, 256)]
    [InlineData(2, 4, 128, 0, 256, 512)]
    public void Fit_centres_the_whole_picture(int width, int height, double x, double z, double metres, double depth)
    {
        var guide = MakePng(width, height);
        guide.FitToMap(Size);
        Assert.Equal((x, z, metres, depth), (guide.X0, guide.Z0, guide.Width, guide.Height));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_keeps_the_original_picture_and_its_settings(bool snapshotSave)
    {
        var guide = MakePng(3, 2);
        guide.X0 = 10.5;
        guide.Z0 = -4.25;
        guide.Width = 100.75;
        guide.Opacity = 84;
        guide.Visible = false;
        var world = MakeWorld();
        var settings = new ProjectStore.ProjectSettings { LandGuide = guide, Generator = new GeneratorSettings() };
        settings.Generator.Terrain.Shape.Kind = LandShapeKind.Drawn;
        if (snapshotSave)
        {
            using var snapshot = WorldSnapshot.Take(world);
            ProjectStore.Save(snapshot, ProjectPath, settings.Clone());
        }
        else ProjectStore.Save(world, ProjectPath, settings);

        using (var zip = ZipFile.OpenRead(ProjectPath))
            Assert.NotNull(zip.GetEntry("land/guide.png"));
        ProjectStore.Load(ProjectPath, out var saved);
        var copy = Assert.IsType<LandGuide>(saved.LandGuide);
        Assert.Equal(guide.Image, copy.Image);
        Assert.Equal((guide.Format, guide.PixelWidth, guide.PixelHeight), (copy.Format, copy.PixelWidth, copy.PixelHeight));
        Assert.Equal((guide.X0, guide.Z0, guide.Width, guide.Opacity, guide.Visible),
            (copy.X0, copy.Z0, copy.Width, copy.Opacity, copy.Visible));
    }

    [Fact]
    public void A_project_without_a_picture_loads_with_no_guide()
    {
        ProjectStore.Save(MakeWorld(), ProjectPath);
        ProjectStore.Load(ProjectPath, out var saved);
        Assert.Null(saved.LandGuide);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Drops_a_missing_or_damaged_picture(bool damaged)
    {
        var guide = MakePng(3, 2);
        ProjectStore.Save(MakeWorld(), ProjectPath, new() { LandGuide = guide });
        using (var zip = ZipFile.Open(ProjectPath, ZipArchiveMode.Update))
        {
            zip.GetEntry("land/guide.png")!.Delete();
            if (damaged)
            {
                using var stream = zip.CreateEntry("land/guide.png").Open();
                var bytes = guide.Image.ToArray();
                bytes[24] ^= 1; // Damage a byte in IHDR without changing the checksum.
                stream.Write(bytes);
            }
        }

        var world = ProjectStore.Load(ProjectPath, out var saved);
        Assert.Null(saved.LandGuide);
        Assert.Contains(world.Warnings, warning => warning.Contains("guide picture"));
    }

    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(1e300, 0)]
    [InlineData(100, 1e300)]
    [InlineData(100, -1e300)]
    public void Fits_a_picture_with_a_bad_size_or_position(double width, double x0)
    {
        var guide = MakePng(3, 2);
        guide.Width = width;
        guide.X0 = x0;
        guide.Opacity = 110;
        var world = MakeWorld();
        ProjectStore.Save(world, ProjectPath, new() { LandGuide = guide });
        ProjectStore.Load(ProjectPath, out var saved);
        var copy = Assert.IsType<LandGuide>(saved.LandGuide);
        var fitted = MakePng(3, 2);
        fitted.FitToMap(world.Size);
        Assert.Equal((fitted.X0, fitted.Z0, fitted.Width), (copy.X0, copy.Z0, copy.Width));
        Assert.Equal(100, copy.Opacity);
        Assert.Empty(ProjectStore.Load(ProjectPath, out _).Warnings);
    }

    [Fact]
    public void Cloned_settings_keep_independent_placement()
    {
        var guide = MakePng(3, 2);
        var copy = Assert.IsType<LandGuide>(new ProjectStore.ProjectSettings { LandGuide = guide }.Clone().LandGuide);
        guide.Opacity = 100;
        Assert.Equal(50, copy.Opacity);
        Assert.Same(guide.Image, copy.Image);
    }

    [Fact]
    public void Export_omits_the_guide_picture()
    {
        ProjectStore.Save(MakeWorld(), ProjectPath, new() { LandGuide = MakePng(3, 2) });
        var world = ProjectStore.Load(ProjectPath, out var saved);
        Assert.NotNull(saved.LandGuide);

        string folder = Path.Combine(_dir, "export");
        WorldWriter.Write(world, folder);
        Assert.DoesNotContain(Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories),
            file => Path.GetFileName(file).StartsWith("guide.", StringComparison.OrdinalIgnoreCase));
    }

    private LandGuide MakePng(int width, int height)
    {
        string path = Path.Combine(_dir, "picture.png");
        Png.WriteRgba(path, width, height, new byte[width * height * 4]);
        return LandGuide.FromFile(path);
    }

    private static World MakeWorld()
    {
        var world = new World { Name = "Guide", Size = Size, Height = new Grid<ushort>(Size, Size) };
        world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        return world;
    }
}
