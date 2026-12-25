using System.Diagnostics;
using System.IO.Compression;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class WorldRestoreTests : IDisposable
{
    private static readonly DateTime Time = new(2026, 3, 4, 5, 6, 8);
    private readonly string _root = Directory.CreateTempSubdirectory("gnostic-restore-").FullName;
    private string Worlds => Path.Combine(_root, "GeneratedWorlds");
    private string Saves => Path.Combine(_root, "Saves");
    private string Backups => Path.Combine(_root, "Backups");
    private GameLinkRebuildPending Pending => new(Path.Combine(_root, "pending"));
    private string World => Path.Combine(Worlds, "Valley");
    private string WorldSaves => Path.Combine(Saves, "Valley");
    private CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void RoundTripRestoresBytesEmptyFoldersAndTimesIntoExistingCasing()
    {
        RestoreZip zip = Backup();
        Directory.Move(World, Path.Combine(Worlds, "temp"));
        Directory.Move(Path.Combine(Worlds, "temp"), Path.Combine(Worlds, "VALLEY"));
        File.WriteAllText(Path.Combine(Worlds, "VALLEY", "dtm.raw"), "current");
        File.SetAttributes(Put(World, "read-only.txt", "old"), FileAttributes.ReadOnly);

        var result = Restore(zip);

        Assert.Equal("VALLEY", Path.GetFileName(result.WorldFolder));
        Assert.Equal("original world", File.ReadAllText(Path.Combine(result.WorldFolder!, "dtm.raw")));
        Assert.True(Directory.Exists(Path.Combine(result.WorldFolder!, "empty")));
        Assert.Equal(Time, File.GetLastWriteTime(Path.Combine(result.WorldFolder!, "dtm.raw")));
        Assert.Equal(Time, Directory.GetLastWriteTime(Path.Combine(result.WorldFolder!, "empty")));
        Assert.False(File.Exists(Path.Combine(result.WorldFolder!, "read-only.txt")));
        Assert.Null(result.LeftoverFolder);
        Clean();
    }

    [Fact]
    public void WorldOnlyKeepsSavesAndSafetyZipOmitsThem()
    {
        var zip = Backup();
        ChangeCurrent();

        var result = Restore(zip);

        Assert.Equal("original world", File.ReadAllText(Path.Combine(World, "dtm.raw")));
        Assert.Equal("current save", File.ReadAllText(Path.Combine(WorldSaves, "Current/main.ttw")));
        Assert.False(Directory.Exists(Path.Combine(WorldSaves, "First")));
        Assert.False(WorldRestore.Read(result.SafetyZip!, Token).HasSaves);
        Clean();
    }

    [Fact]
    public void ReplacingAWorldJunctionKeepsTheTargetFiles()
    {
        var zip = Backup();
        string target = Path.Combine(_root, "junction-target");
        Directory.Move(World, target);
        Put(target, "dtm.raw", "junction target world");
        Junction(World, target);

        var result = Restore(zip);

        Assert.Null(result.LeftoverFolder);
        Assert.Equal("junction target world", File.ReadAllText(Path.Combine(target, "dtm.raw")));
        Assert.Equal("original world", File.ReadAllText(Path.Combine(World, "dtm.raw")));
        Assert.Equal(0, (int)(File.GetAttributes(World) & FileAttributes.ReparsePoint));
        Clean();
    }

    [Fact]
    public void ReplacesAllSavesAndSafetyZipUndoesTheRestore()
    {
        var zip = Backup();
        ChangeCurrent();

        var result = Restore(zip, saves: true);

        Assert.False(Directory.Exists(Path.Combine(WorldSaves, "Current")));
        Assert.Equal("original save", File.ReadAllText(Path.Combine(WorldSaves, "First/main.ttw")));
        Assert.True(Directory.Exists(Path.Combine(WorldSaves, "Second")));
        var safety = WorldRestore.Read(result.SafetyZip!, Token);
        Assert.True(safety.IsBeforeRestore);
        Assert.Equal("Valley before restore 2026-03-04 050610.zip", Path.GetFileName(safety.Path));

        Restore(safety, saves: true);

        CurrentIntact();
        Assert.False(Directory.Exists(Path.Combine(WorldSaves, "First")));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void FailedMoveRollsBackInReverseOrder(int failAt)
    {
        var zip = Backup();
        ChangeCurrent();
        int moves = 0;

        Assert.Throws<IOException>(() => Restore(zip, saves: true, move: (from, to) =>
        {
            if (++moves == failAt) throw new IOException("Move failed");
            Directory.Move(from, to);
        }));

        CurrentIntact();
        // The copy of files that were not replaced goes away too.
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Fact]
    public void FailedRollbackKeepsStagingAndReportsBothRecoveryPaths()
    {
        var zip = Backup();
        ChangeCurrent();
        int moves = 0;

        var error = Assert.Throws<RestoreRollbackException>(() => Restore(zip, saves: true, move: (from, to) =>
        {
            if (++moves >= 2) throw new IOException("Move failed");
            Directory.Move(from, to);
        }));

        string staging = Assert.Single(Directory.GetDirectories(_root, "GnosticRestore-*"));
        string safetyZip = Assert.Single(WorldRestore.List(Backups, Token), item => item.IsBeforeRestore).Path;
        Assert.Contains(staging, error.Message);
        Assert.Contains(safetyZip, error.Message);
        Assert.Equal("current world", File.ReadAllText(Path.Combine(staging, "old/GeneratedWorlds/dtm.raw")));
    }

    [Fact]
    public void RefusesAFolderThatLinksToAnotherDrive()
    {
        const string saves = @"C:\Game\Saves", parent = @"C:\Game";

        var error = Assert.Throws<IOException>(() => WorldRestore.RequireSameDrive(saves, @"D:\Saves", parent));

        Assert.Contains("another drive", error.Message);
        WorldRestore.RequireSameDrive(saves, @"c:\Other\Saves", parent);
        WorldRestore.RequireSameDrive(saves, null, parent);
    }

    [Fact]
    public void SafetyBackupFailureLeavesCurrentFiles()
    {
        var zip = Backup();
        ChangeCurrent();
        string invalidFolder = Put(_root, "backup-is-file", "blocked");

        Assert.ThrowsAny<IOException>(() => WorldRestore.Restore(zip, Worlds, Saves, Pending, null, invalidFolder, true, Time,
            () => false, null, Token));

        CurrentIntact();
    }

    [Theory]
    [InlineData(RestorePhase.Checking)]
    [InlineData(RestorePhase.BackingUp)]
    public void CancelLeavesCurrentFiles(RestorePhase phase)
    {
        var zip = Backup();
        ChangeCurrent();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Assert.ThrowsAny<OperationCanceledException>(() => Restore(zip, saves: true, cancel: cancel.Token, progress: p =>
        {
            if (p.Phase == phase && p.BytesDone > 0) cancel.Cancel();
        }));

        CurrentIntact();
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RunningGameBlocksWorldOnlyRestoreAtStartOrAfterExtraction(bool runningAtStart)
    {
        var zip = Backup();
        ChangeCurrent();
        bool running = runningAtStart;

        Assert.Throws<IOException>(() => Restore(zip, gameRunning: () => running, progress: p =>
        {
            if (p.Phase == RestorePhase.Checking && p.BytesDone == p.BytesTotal && p.BytesTotal > 0) running = true;
        }));

        CurrentIntact();
    }

    [Fact]
    public void GameStartingDuringSafetyBackupBlocksTheSwap()
    {
        var zip = Backup();
        ChangeCurrent();
        bool running = false;

        Assert.Throws<IOException>(() => Restore(zip, gameRunning: () => running, progress: p =>
        {
            if (p.Phase == RestorePhase.BackingUp && p.BytesDone > 0) running = true;
        }));

        CurrentIntact();
        // The copy of files that were not replaced goes away too.
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(15)]
    public void ChecksExtractedSizeAndCombinedSpaceBeforeStaging(long free)
    {
        var zip = Backup();
        ChangeCurrent();
        var error = Assert.Throws<IOException>(() => Restore(zip, free: _ =>
        {
            Clean();
            return free;
        }));

        Assert.Contains("free disk space", error.Message);
        CurrentIntact();
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Fact]
    public void DamagedFileDataFailsEvenWhenLengthMatches()
    {
        string path = Zip("damaged.zip", ["GeneratedWorlds/Valley/dtm.raw"], "unique file data");
        byte[] bytes = File.ReadAllBytes(path);
        int offset = bytes.AsSpan().IndexOf("unique file data"u8);
        Assert.True(offset >= 0);
        bytes[offset] ^= 1;
        File.WriteAllBytes(path, bytes);
        var zip = WorldRestore.Read(path, Token);
        Put(World, "dtm.raw", "current world");
        Put(WorldSaves, "Current/main.ttw", "current save");

        var error = Assert.Throws<InvalidDataException>(() => Restore(zip));

        Assert.Contains("is damaged", error.Message);
        CurrentIntact();
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Theory]
    [InlineData("Other/Valley/dtm.raw")]
    [InlineData("/GeneratedWorlds/Valley/dtm.raw")]
    [InlineData("GeneratedWorlds/Valley/../dtm.raw")]
    [InlineData("GeneratedWorlds/Valley/./dtm.raw")]
    [InlineData("GeneratedWorlds/Valley//dtm.raw")]
    [InlineData("GeneratedWorlds/Valley/dtm.raw/")]
    [InlineData("GeneratedWorlds/Valley\\dtm.raw")]
    [InlineData("GeneratedWorlds/D:/dtm.raw")]
    [InlineData("GeneratedWorlds/CON.world/dtm.raw")]
    [InlineData("GeneratedWorlds/Valley/LPT1.txt.png")]
    [InlineData("GeneratedWorlds/Another/dtm.raw")]
    [InlineData("GeneratedWorlds/valley/DTM.RAW")]
    [InlineData("GeneratedWorlds/VALLEY/dtm.raw/extra")]
    public void UnsafeZipIsRejectedByReadAndRecheckedAtRestore(string entry)
    {
        var zip = Backup();
        ChangeCurrent();
        File.Delete(zip.Path);
        Zip(Path.GetFileName(zip.Path), ["GeneratedWorlds/Valley/dtm.raw", entry]);

        Assert.Throws<InvalidDataException>(() => WorldRestore.Read(zip.Path, Token));
        Assert.Throws<InvalidDataException>(() => Restore(zip, saves: true));

        CurrentIntact();
    }

    [Fact]
    public void EmptyZipIsRejected()
    {
        string path = Zip("empty.zip", []);
        Assert.Throws<InvalidDataException>(() => WorldRestore.Read(path, Token));
    }

    [Fact]
    public void MissingWorldCanBeRestoredAndOldSavesAreBackedUp()
    {
        var zip = Backup();
        ChangeCurrent();
        Directory.Delete(World, recursive: true);

        var result = Restore(zip, saves: true);
        var safety = WorldRestore.Read(result.SafetyZip!, Token);

        Assert.True(File.Exists(Path.Combine(World, "dtm.raw")));
        Assert.False(safety.HasWorld);
        Assert.True(safety.HasSaves);
        Assert.Equal(1, safety.Saves);

        var undo = Restore(safety);
        Assert.Null(undo.WorldFolder);
        Assert.Equal("original world", File.ReadAllText(Path.Combine(World, "dtm.raw")));
        Assert.Equal("current save", File.ReadAllText(Path.Combine(WorldSaves, "Current/main.ttw")));
        Assert.False(Directory.Exists(Path.Combine(WorldSaves, "First")));
        Assert.False(WorldRestore.Read(undo.SafetyZip!, Token).HasWorld);
        Clean();
    }

    [Fact]
    public void RestoringWithoutCurrentFilesSkipsSafetyZip()
    {
        var zip = Backup();
        Directory.Delete(Worlds, recursive: true);
        Directory.Delete(Saves, recursive: true);

        var result = Restore(zip, saves: true);

        Assert.Null(result.SafetyZip);
        Assert.Equal("original world", File.ReadAllText(Path.Combine(World, "dtm.raw")));
        Assert.Equal("original save", File.ReadAllText(Path.Combine(WorldSaves, "First/main.ttw")));
        Clean();
    }

    [Fact]
    public void ListSkipsOtherZipsAndUsesStampOrLastWriteTime()
    {
        Assert.Empty(WorldRestore.List(Backups, Token));
        var oldest = Backup();
        string middle = Zip("renamed.zip", ["GeneratedWorlds/Valley/"]);
        File.SetLastWriteTime(middle, Time.AddSeconds(1));
        var newest = Restore(oldest);
        Zip("other.zip", ["Test"]);
        Put(Backups, "unreadable.zip", "not a zip");

        var backups = WorldRestore.List(Backups, Token);

        Assert.Equal([newest.SafetyZip, middle, oldest.Path], backups.Select(zip => zip.Path));
        Assert.True(backups[0].IsBeforeRestore);
        Assert.Equal(Time.AddSeconds(1), backups[1].Time);
    }

    [Fact]
    public void PreviewComesFromZip()
    {
        Put(World, WorldFiles.Biomes, "backup");
        var zip = Backup();
        Put(World, WorldFiles.Biomes, "current");

        using var preview = WorldRestore.ReadThumbnail(zip, Token)!;

        Assert.Equal("backup"u8.ToArray(), preview.ToArray());
    }

    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private RestoreZip Backup()
    {
        string file = Put(World, "dtm.raw", "original world");
        string empty = Directory.CreateDirectory(Path.Combine(World, "empty")).FullName;
        File.SetLastWriteTime(file, Time);
        Directory.SetLastWriteTime(empty, Time);
        Put(WorldSaves, "First/main.ttw", "original save");
        Directory.CreateDirectory(Path.Combine(WorldSaves, "Second"));
        var completed = new List<BackupZip>();
        WorldBackup.Write(["Valley"], Worlds, Saves, Pending, Backups, true, Time, () => false, completed, null, Token);
        return WorldRestore.Read(Assert.Single(completed).Path, Token);
    }

    private RestoreResult Restore(RestoreZip zip, bool saves = false, Func<bool>? gameRunning = null,
        Action<RestoreProgress>? progress = null, CancellationToken? cancel = null, Func<string, long?>? free = null,
        Action<string, string>? move = null) =>
        WorldRestore.Restore(zip, Worlds, Saves, Pending, null, Backups, saves, Time.AddSeconds(2), gameRunning ?? (() => false),
            progress, cancel ?? Token, free ?? (_ => null), move ?? Directory.Move);

    private void ChangeCurrent()
    {
        Put(World, "dtm.raw", "current world");
        Directory.Delete(WorldSaves, recursive: true);
        Put(WorldSaves, "Current/main.ttw", "current save");
    }

    private void CurrentIntact()
    {
        Assert.Equal("current world", File.ReadAllText(Path.Combine(World, "dtm.raw")));
        Assert.Equal("current save", File.ReadAllText(Path.Combine(WorldSaves, "Current/main.ttw")));
        Clean();
    }

    private void Clean() => Assert.Empty(Directory.GetDirectories(_root, "GnosticRestore-*"));

    private string Zip(string name, string[] paths, string data = "x")
    {
        Directory.CreateDirectory(Backups);
        string path = Path.Combine(Backups, name);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (string entry in paths)
        {
            var file = archive.CreateEntry(entry, CompressionLevel.NoCompression);
            if (entry.EndsWith('/')) continue;
            using var writer = new StreamWriter(file.Open());
            writer.Write(data);
        }
        return path;
    }

    private static string Put(string folder, string file, string data)
    {
        string path = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, data);
        return path;
    }
}
