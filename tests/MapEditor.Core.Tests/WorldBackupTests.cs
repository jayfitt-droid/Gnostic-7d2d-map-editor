using System.IO.Compression;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class WorldBackupTests : IDisposable
{
    private static readonly DateTime Time = new(2026, 3, 4, 5, 6, 7);
    private const string Stamp = "2026-03-04 050607";

    private readonly string _root = Directory.CreateTempSubdirectory("gnostic-backup-").FullName;

    private string Worlds => Path.Combine(_root, "data", "GeneratedWorlds");
    private string Saves => Path.Combine(_root, "data", "Saves");
    private string Backups => Path.Combine(_root, "backups");
    private GameLinkRebuildPending Pending => new(Path.Combine(_root, "pending"));

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string Put(string folder, string file, string text = "x")
    {
        string path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private void MakeWorld(string name)
    {
        string world = Path.Combine(Worlds, name);
        Put(world, "dtm.raw", "height " + name);
        Put(world, "checksums.txt", "cache");
        Put(world, "dtm_processed.raw", "cache");
        Put(world, "extra/notes.txt", "note");
        Put(world, ".mapeditor-backup/prefabs.xml", "old");
        Put(world, ".mapeditor-staging/prefabs.xml", "staged");
        File.SetAttributes(Put(world, "hidden.dat"), FileAttributes.Hidden);
        Directory.CreateDirectory(Path.Combine(world, "empty"));
        Put(Path.Combine(Saves, name), "First/main.ttw", "save");
        Directory.CreateDirectory(Path.Combine(Saves, name, "Second"));
    }

    private List<BackupZip> Backup(string[] worlds, bool saves = false, Func<bool>? running = null,
        Action<BackupProgress>? progress = null, CancellationTokenSource? cancel = null, List<BackupZip>? completed = null)
    {
        completed ??= [];
        WorldBackup.Write(worlds, Worlds, Saves, Pending, Backups, saves, Time, running ?? (() => false), completed, progress, cancel?.Token ?? TestContext.Current.CancellationToken);
        return completed;
    }

    private string[] Files() => Directory.Exists(Backups)
        ? [.. Directory.GetFiles(Backups).Select(f => Path.GetFileName(f)).Order()]
        : [];

    private static string[] Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return [.. archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal)];
    }

    private string[] Snapshot() => [.. Directory.EnumerateFileSystemEntries(Path.Combine(_root, "data"), "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
        .Select(path => $"{path}|{File.GetLastWriteTimeUtc(path):O}|{(File.Exists(path) ? Convert.ToBase64String(File.ReadAllBytes(path)) : "")}")];

    [Fact]
    public void ListsWorldsWithTheirSizesAndSavesNewestFirst()
    {
        MakeWorld("Old");
        Put(Path.Combine(Worlds, "New"), "map_info.xml", "12345");
        Put(Path.Combine(Worlds, ".stfolder"), "marker.txt");
        Directory.SetLastWriteTime(Path.Combine(Worlds, "Old"), new DateTime(2020, 1, 1));

        var worlds = WorldBackup.List(Worlds, Saves, TestContext.Current.CancellationToken);

        Assert.Equal(["New", "Old"], worlds.Select(w => w.Name));
        Assert.Equal((5L, 0L, 0), (worlds[0].Bytes, worlds[0].SaveBytes, worlds[0].Saves));
        long bytes = Directory.EnumerateFiles(Path.Combine(Worlds, "Old"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.Equal((bytes, 4L, 2), (worlds[1].Bytes, worlds[1].SaveBytes, worlds[1].Saves));
        Assert.Equal(Path.Combine(Worlds, "Old"), worlds[1].Path);
    }

    [Fact]
    public void MissingFolderListsNothing() => Assert.Empty(WorldBackup.List(Worlds, Saves, TestContext.Current.CancellationToken));

    [Fact]
    public void ZipHoldsEveryFileAndSavesOnlyWhenAsked()
    {
        MakeWorld("Navezgane Two");
        string[] world =
        [
            "GeneratedWorlds/Navezgane Two/.mapeditor-backup/prefabs.xml",
            "GeneratedWorlds/Navezgane Two/.mapeditor-staging/prefabs.xml",
            "GeneratedWorlds/Navezgane Two/checksums.txt",
            "GeneratedWorlds/Navezgane Two/dtm.raw",
            "GeneratedWorlds/Navezgane Two/dtm_processed.raw",
            "GeneratedWorlds/Navezgane Two/empty/",
            "GeneratedWorlds/Navezgane Two/extra/notes.txt",
            "GeneratedWorlds/Navezgane Two/hidden.dat",
        ];

        var without = Backup(["Navezgane Two"]);
        Assert.Equal(Path.Combine(Backups, $"Navezgane Two {Stamp}.zip"), without[0].Path);
        Assert.Equal(world, Entries(without[0].Path));

        var with = Backup(["Navezgane Two"], saves: true);
        Assert.Equal([.. world, "Saves/Navezgane Two/First/main.ttw", "Saves/Navezgane Two/Second/"], Entries(with[0].Path));

        string restored = Path.Combine(_root, "restored");
        ZipFile.ExtractToDirectory(with[0].Path, restored);
        Assert.Equal("height Navezgane Two", File.ReadAllText(Path.Combine(restored, "GeneratedWorlds", "Navezgane Two", "dtm.raw")));
        Assert.Equal("save", File.ReadAllText(Path.Combine(restored, "Saves", "Navezgane Two", "First", "main.ttw")));
    }

    [Fact]
    public void KeepsAnExistingZipAndALeftOverPartialFile()
    {
        MakeWorld("A");
        Put(Backups, $"A {Stamp}.zip", "old zip");
        Put(Backups, $"A {Stamp} (2).zip.partial", "old partial");

        var made = Backup(["A"]);

        Assert.Equal($"A {Stamp} (3).zip", Path.GetFileName(made[0].Path));
        Assert.Equal("old zip", File.ReadAllText(Path.Combine(Backups, $"A {Stamp}.zip")));
        Assert.Equal("old partial", File.ReadAllText(Path.Combine(Backups, $"A {Stamp} (2).zip.partial")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelLeavesNoZipOrPartialFile(bool afterTheLastByte)
    {
        MakeWorld("A");
        using var cancel = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => Backup(["A"], cancel: cancel, progress: p =>
        {
            if (!afterTheLastByte || p.BytesDone == p.BytesTotal) cancel.Cancel();
        }));
        Assert.Empty(Files());
    }

    [Fact]
    public void CancelKeepsTheZipsThatWereComplete()
    {
        MakeWorld("A");
        MakeWorld("B");
        using var cancel = new CancellationTokenSource();
        var completed = new List<BackupZip>();

        Assert.Throws<OperationCanceledException>(() => Backup(["A", "B"], cancel: cancel, completed: completed, progress: p =>
        {
            if (p.World == "B") cancel.Cancel();
        }));

        Assert.Equal("A", Assert.Single(completed).World);
        Assert.Equal([$"A {Stamp}.zip"], Files());
    }

    [Fact]
    public void ProgressRunsToTheTotalOfAllWorlds()
    {
        MakeWorld("A");
        MakeWorld("B");
        var seen = new List<BackupProgress>();

        Backup(["A", "B"], saves: true, progress: seen.Add);

        long total = Directory.EnumerateFiles(Path.Combine(_root, "data"), "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        Assert.All(seen, p => Assert.Equal(total, p.BytesTotal));
        Assert.Equal(total, seen[^1].BytesDone);
        Assert.Equal("B", seen[^1].World);
    }

    [Fact]
    public void ALockedSourceFileFailsAndLeavesNothing()
    {
        MakeWorld("A");
        using var writer = new FileStream(Path.Combine(Worlds, "A", "extra", "notes.txt"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        Assert.Throws<IOException>(() => Backup(["A"]));
        Assert.Empty(Files());
    }

    [Fact]
    public void TooLittleFreeSpaceWritesNothing()
    {
        MakeWorld("A");
        var e = Assert.Throws<IOException>(() => WorldBackup.Write(["A"], Worlds, Saves, Pending, Backups, false, Time, () => false, [],
            null, TestContext.Current.CancellationToken, _ => 3));
        Assert.Contains("free disk space", e.Message);
        Assert.False(Directory.Exists(Backups));
    }

    [Fact]
    public void UnknownFreeSpaceGoesOn()
    {
        MakeWorld("A");
        WorldBackup.Write(["A"], Worlds, Saves, Pending, Backups, false, Time, () => false, [], null, TestContext.Current.CancellationToken, _ => null);
        Assert.Single(Files());
    }

    [Fact]
    public void RunningGameRefusesOnlyABackupWithSaves()
    {
        MakeWorld("A");
        var e = Assert.Throws<IOException>(() => Backup(["A"], saves: true, running: () => true));
        Assert.Contains("game is running", e.Message);
        Assert.False(Directory.Exists(Backups));

        Assert.Single(Backup(["A"], running: () => true));
    }

    [Theory]
    [InlineData(2)] // before the first world
    [InlineData(3)] // before the first world's rename
    [InlineData(4)] // before the second world
    [InlineData(5)] // before the second world's rename
    public void AGameThatStartsMidwayFailsThatWorld(int startsAtCheck)
    {
        MakeWorld("A");
        MakeWorld("B");
        var completed = new List<BackupZip>();
        int checks = 0;

        Assert.Throws<IOException>(() => Backup(["A", "B"], saves: true, running: () => ++checks >= startsAtCheck, completed: completed));

        Assert.Equal(startsAtCheck < 4 ? [] : ["A"], completed.Select(zip => zip.World));
        Assert.Equal(completed.Select(zip => Path.GetFileName(zip.Path)), Files());
    }

    [Theory]
    [InlineData("GeneratedWorlds")]
    [InlineData("GeneratedWorlds/A/backups")]
    [InlineData("generatedworlds/")]
    [InlineData("SAVES\\")]
    [InlineData("Saves/A")]
    [InlineData("SavesBackup/../Saves/x")]
    public void RefusesAFolderInTheGamesData(string relative)
    {
        MakeWorld("A");
        string folder = Path.Combine(_root, "data") + Path.DirectorySeparatorChar + relative;
        var before = Snapshot();

        Assert.NotNull(WorldBackup.FolderError(folder, Worlds, Saves));
        Assert.Throws<ArgumentException>(() => WorldBackup.Write(["A"], Worlds, Saves, Pending, folder, false, Time, () => false, [],
            null, TestContext.Current.CancellationToken));
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("backups")]
    [InlineData("\\backups")]
    [InlineData("C:backups")]
    [InlineData("C:\\back|ups")]
    [InlineData("C:\\back\0ups")]
    public void RefusesAnEmptyRelativeOrMalformedFolder(string? folder) =>
        Assert.NotNull(WorldBackup.FolderError(folder, Worlds, Saves));

    [Fact]
    public void AllowsASiblingOfTheGamesFolders()
    {
        Assert.Null(WorldBackup.FolderError(Path.Combine(_root, "data", "SavesBackup"), Worlds, Saves));
        Assert.Null(WorldBackup.FolderError(Path.Combine(_root, "data"), Worlds, Saves));
    }

    [Fact]
    public void ABackupLeavesTheGamesFoldersAsTheyWere()
    {
        MakeWorld("A");
        var before = Snapshot();
        Backup(["A"], saves: true);
        Assert.Equal(before, Snapshot());
    }

    [Theory]
    [InlineData(1601, 1980)]
    [InlineData(2200, 2107)]
    public void FileTimesOutsideTheZipRangeAreClamped(int fileYear, int entryYear)
    {
        MakeWorld("A");
        File.SetLastWriteTime(Path.Combine(Worlds, "A", "dtm.raw"), new DateTime(fileYear, 6, 1));

        var made = Backup(["A"]);

        using var archive = ZipFile.OpenRead(made[0].Path);
        Assert.Equal(entryYear, archive.GetEntry("GeneratedWorlds/A/dtm.raw")!.LastWriteTime.Year);
    }

    [Fact]
    public void DefaultFolderFallsBackToTheUserProfile()
    {
        Assert.Equal(Path.Combine("docs", WorldBackup.FolderName),
            WorldBackup.DefaultFolder(f => f == Environment.SpecialFolder.MyDocuments ? "docs" : "home"));
        Assert.Equal(Path.Combine("home", WorldBackup.FolderName),
            WorldBackup.DefaultFolder(f => f == Environment.SpecialFolder.MyDocuments ? "" : "home"));
    }
}
