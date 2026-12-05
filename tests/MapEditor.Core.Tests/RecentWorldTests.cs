using System.Globalization;
using System.IO.Compression;
using MapEditor.Core.IO;
using Xunit;

namespace MapEditor.Core.Tests;

public sealed class RecentWorldTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory();
    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void ReadsProjectSizeFromManifestWithoutLoadingLayers()
    {
        string path = Path.Combine(_folder.FullName, "My Project.7DMAP");
        WriteProject(path, """{"Format":1,"Name":"My Project","Size":6144,"Settings":{"Size":2048}}""");
        var date = new DateTime(2026, 4, 12, 15, 0, 0);
        File.SetLastWriteTime(path, date);

        var recent = RecentWorld.FromPath(path).ReadMetadata();

        Assert.Equal("My Project", recent.Name);
        Assert.Equal(6144, recent.Size);
        Assert.Equal(date, recent.LastWriteTime);
        Assert.Equal("Project", recent.TypeText);
        Assert.Equal("6144 m", recent.SizeText);
        Assert.Equal(date.ToString("d", CultureInfo.CurrentCulture), recent.DateText);
        Assert.Equal("Project, 6144 m, 4/12/2026", recent.FormatDetails(Culture));
    }

    [Fact]
    public void ReadsSizeFromAProjectTheEditorSaved()
    {
        string path = Path.Combine(_folder.FullName, "Saved" + ProjectStore.Extension);
        ProjectStore.Save(new MapEditor.Core.Model.World { Name = "Saved", Size = 512, Height = new MapEditor.Core.Model.Grid<ushort>(512, 512) }, path);

        Assert.Equal(512, RecentWorld.FromPath(path).ReadMetadata().Size);
    }

    [Fact]
    public void ReadsProjectSizeFromAManifestWithAByteOrderMark()
    {
        string path = Path.Combine(_folder.FullName, "Edited.7dmap");
        WriteProject(path, (char)0xFEFF +"""{"Format":1,"Size":4096}""");

        Assert.Equal(4096, RecentWorld.FromPath(path).ReadMetadata().Size);
    }

    [Fact]
    public void ReadsFolderSizeFromHeightFileLengthAndUsesFolderDate()
    {
        string path = _folder.CreateSubdirectory("My World").FullName;
        using (var height = File.Create(Path.Combine(path, "dtm.raw")))
            height.SetLength(2L * 2048 * 2048);
        var date = new DateTime(2026, 4, 13, 15, 0, 0);
        Directory.SetLastWriteTime(path, date);

        var recent = RecentWorld.FromPath(path + Path.DirectorySeparatorChar).ReadMetadata();

        Assert.Equal("My World", recent.Name);
        Assert.Equal(2048, recent.Size);
        Assert.Equal(date, recent.LastWriteTime);
        Assert.Equal("World folder", recent.TypeText);
        Assert.Equal("World folder, 2048 m, 4/13/2026", recent.FormatDetails(Culture));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"Size":"6144"}""")]
    [InlineData("""{"Size":99999}""")]
    [InlineData("""{"Settings":{"Size":6144}}""")]
    public void OmitsUnreadableProjectSizeAndKeepsDate(string manifest)
    {
        string path = Path.Combine(_folder.FullName, "Unreadable.7dmap");
        WriteProject(path, manifest);
        File.SetLastWriteTime(path, new DateTime(2026, 4, 12, 15, 0, 0));

        var recent = RecentWorld.FromPath(path).ReadMetadata();

        Assert.Null(recent.Size);
        Assert.Equal("Project, 4/12/2026", recent.FormatDetails(Culture));
    }

    [Fact]
    public void MissingProjectKeepsItsNameAndType()
    {
        string path = Path.Combine(_folder.FullName, "Missing.7dmap");

        var recent = RecentWorld.FromPath(path).ReadMetadata();

        Assert.Equal("Missing", recent.Name);
        Assert.Null(recent.Size);
        Assert.Null(recent.LastWriteTime);
        Assert.Empty(recent.SizeText);
        Assert.Empty(recent.DateText);
        Assert.Equal("Project", recent.FormatDetails(Culture));
    }

    [Fact]
    public void OmitsSizeForIncompleteFolderHeightmap()
    {
        string path = _folder.CreateSubdirectory("My World").FullName;
        File.WriteAllBytes(Path.Combine(path, "dtm.raw"), [1, 2, 3]);

        var recent = RecentWorld.FromPath(path).ReadMetadata();

        Assert.Null(recent.Size);
        Assert.NotNull(recent.LastWriteTime);
    }

    private static void WriteProject(string path, string manifest)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var writer = new StreamWriter(zip.CreateEntry("project.json").Open());
        writer.Write(manifest);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
