using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

public sealed class GameLinkSaveBackupTests : IDisposable
{
    private const string World = "Test World";
    private const string Save = "My Save";
    private static readonly DateTime Time = new(2026, 11, 29, 14, 25, 30);
    private readonly string _folder = Directory.CreateTempSubdirectory("gnostic-link-backup-").FullName;
    private string WorldDirectory => GameLinkSaveBackup.WorldDirectory(_folder, World);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void NamesTheFolderAfterTheSaveAndTheTime()
    {
        Assert.Equal(Path.Combine(_folder, "GnosticGameLink", "Backups", World), WorldDirectory);
        Assert.Equal("My Save 2026-11-29 142530", GameLinkSaveBackup.FolderName(Save, Time));
    }

    [Fact]
    public void KeepsTheBackupPathForTheDefaultUserDataRoot()
    {
        Assert.Equal(Path.Combine(GameLinkProtocol.RequestDirectory, "Backups", World),
            GameLinkSaveBackup.WorldDirectory(GameUserData.Default.Root, World));
    }

    [Fact]
    public void KeepsTheNewestThreeBackupsOfTheSave()
    {
        string[] names =
        [
            "My Save 2026-11-29 142530",
            "My Save 2026-11-27 090000",
            "my save 2026-11-28 120000",
            "My Save 2026-11-29 080000",
            "My Save 2026-10-01 000000",
        ];

        Assert.Equal(["My Save 2026-11-27 090000", "My Save 2026-10-01 000000"], GameLinkSaveBackup.ToRemove(names, Save, 3));
        Assert.Empty(GameLinkSaveBackup.ToRemove(names.Take(3), Save, 3));
    }

    [Fact]
    public void IgnoresFoldersThatAreNotBackupsOfTheSave()
    {
        string[] names =
        [
            "My Save 2026-11-29 142530",
            "My Save 2026-11-28 142530",
            "My Save 2026-11-27 142530",
            "Other Save 2020-01-01 000000",
            "My Save 2 2020-01-01 000000",
            "My Save 2020-01-01 000000 copy",
            "My Save 2020-13-01 000000",
            "My Save",
            "notes",
        ];

        Assert.Empty(GameLinkSaveBackup.ToRemove(names, Save, 3));
    }

    [Fact]
    public void RemovesCopiesThatNeverCompleted()
    {
        string[] names = ["My Save 2026-11-29 142530", "My Save 2026-11-20 101010.partial", "Other Save 2026-11-20 101010.partial"];

        Assert.Equal(["My Save 2026-11-20 101010.partial"], GameLinkSaveBackup.ToRemove(names, Save, 3));
    }

    [Fact]
    public void CopiesTheWholeSaveAndRemovesTheOldestBackup()
    {
        string save = Path.Combine(_folder, "Saves", World, Save);
        Directory.CreateDirectory(Path.Combine(save, "Region"));
        File.WriteAllText(Path.Combine(save, "main.ttw"), "world");
        File.WriteAllText(Path.Combine(save, "Region", "r.0.0.7rg"), "region");
        for (int day = 1; day <= 3; day++)
            Directory.CreateDirectory(Path.Combine(WorldDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day))));
        Directory.CreateDirectory(Path.Combine(WorldDirectory, "Other Save 2020-01-01 000000"));

        string backup = GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, TestContext.Current.CancellationToken);
        var problems = GameLinkSaveBackup.RemoveOld(WorldDirectory, Save, 3);

        Assert.Equal(Path.Combine(WorldDirectory, "My Save 2026-11-29 142530"), backup);
        Assert.Equal("world", File.ReadAllText(Path.Combine(backup, "main.ttw")));
        Assert.Equal("region", File.ReadAllText(Path.Combine(backup, "Region", "r.0.0.7rg")));
        Assert.Empty(problems);
        Assert.Equal(
            ["My Save 2026-11-27 142530", "My Save 2026-11-28 142530", "My Save 2026-11-29 142530", "Other Save 2020-01-01 000000"],
            Directory.GetDirectories(WorldDirectory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FailsWithoutTheSaveFolderOrWhenTheBackupFolderIsBlocked()
    {
        string save = Path.Combine(_folder, "Saves", World, Save);
        Assert.Throws<DirectoryNotFoundException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, TestContext.Current.CancellationToken));

        Directory.CreateDirectory(save);
        File.WriteAllText(Path.Combine(save, "main.ttw"), "world");
        Directory.CreateDirectory(Path.GetDirectoryName(WorldDirectory)!);
        File.WriteAllText(WorldDirectory, "a file where the world's backup folder goes");
        Assert.ThrowsAny<IOException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(WorldDirectory));
    }

    [Fact]
    public void ACancelBeforeTheBackupStartsMakesNoFolder()
    {
        string save = MakeSave();

        Assert.ThrowsAny<OperationCanceledException>(
            () => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, new CancellationToken(canceled: true)));

        Assert.False(Directory.Exists(WorldDirectory));
        AssertSaveUnchanged(save);
    }

    [Fact]
    public void ACancelPartWayThroughTheCopyDeletesTheIncompleteCopy()
    {
        string save = MakeSave();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        string[] partial = [];

        Assert.ThrowsAny<OperationCanceledException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, cancel.Token,
            file =>
            {
                if (Path.GetFileName(file) != "r.0.0.7rg") return;
                partial = Directory.GetFileSystemEntries(WorldDirectory, "*", SearchOption.AllDirectories);
                cancel.Cancel();
            }));

        // The copy had a file and a folder when the cancel came, and one file was still to copy.
        Assert.Contains(partial, path => path.EndsWith(Path.Combine(".partial", "main.ttw"), StringComparison.Ordinal));
        Assert.Contains(partial, path => path.EndsWith(Path.Combine(".partial", "Region", "r.0.0.7rg"), StringComparison.Ordinal));
        Assert.DoesNotContain(partial, path => path.EndsWith("r.1.0.7rg", StringComparison.Ordinal));
        Assert.Empty(Directory.GetFileSystemEntries(WorldDirectory));
        AssertSaveUnchanged(save);
    }

    [Fact]
    public void ACancelAfterTheLastFileMakesNoBackup()
    {
        string save = MakeSave();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int files = Directory.GetFiles(save, "*", SearchOption.AllDirectories).Length, copied = 0;

        Assert.ThrowsAny<OperationCanceledException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, cancel.Token,
            _ => { if (++copied == files) cancel.Cancel(); }));

        Assert.Equal(files, copied);
        Assert.Empty(Directory.GetFileSystemEntries(WorldDirectory));
        AssertSaveUnchanged(save);
    }

    [Fact]
    public void NeverRemovesTheBackupJustMadeWhenOlderBackupsHaveLaterTimes()
    {
        string made = GameLinkSaveBackup.FolderName(Save, Time);
        string[] names =
        [
            made,
            GameLinkSaveBackup.FolderName(Save, Time.AddDays(1)),
            GameLinkSaveBackup.FolderName(Save, Time.AddDays(2)),
            GameLinkSaveBackup.FolderName(Save, Time.AddDays(3)),
        ];

        Assert.Equal([made], GameLinkSaveBackup.ToRemove(names, Save, 3));
        Assert.Equal([names[1]], GameLinkSaveBackup.ToRemove(names, Save, 3, made));
        // Also with room for one only: every later backup goes and the new one stays.
        Assert.Equal(3, GameLinkSaveBackup.ToRemove(names, Save, 1, made).Count);
        Assert.DoesNotContain(made, GameLinkSaveBackup.ToRemove(names, Save, 1, made));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(10, 10)]
    [InlineData(0, 3)]
    [InlineData(-5, 3)]
    [InlineData(11, 10)]
    [InlineData(int.MaxValue, 10)]
    public void RemoveOldLeavesTheChosenNumberAndTheOtherSavesBackups(int keep, int left)
    {
        string made = GameLinkSaveBackup.FolderName(Save, Time);
        Directory.CreateDirectory(Path.Combine(WorldDirectory, made));
        for (int day = 1; day <= 12; day++)
            Directory.CreateDirectory(Path.Combine(WorldDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day))));
        string other = "Other Save 2020-01-01 000000";
        Directory.CreateDirectory(Path.Combine(WorldDirectory, other));

        Assert.Empty(GameLinkSaveBackup.RemoveOld(WorldDirectory, Save, keep, made));

        var expected = Enumerable.Range(0, left).Select(day => GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day)))
            .Append(other);
        Assert.Equal(expected.Order(StringComparer.Ordinal),
            Directory.GetDirectories(WorldDirectory).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
    }

    private string MakeSave()
    {
        string save = Path.Combine(_folder, "Saves", World, Save);
        Directory.CreateDirectory(Path.Combine(save, "Region"));
        File.WriteAllText(Path.Combine(save, "main.ttw"), "world");
        File.WriteAllText(Path.Combine(save, "Region", "r.0.0.7rg"), "region");
        File.WriteAllText(Path.Combine(save, "Region", "r.1.0.7rg"), "region 2");
        return save;
    }

    private static void AssertSaveUnchanged(string save)
    {
        Assert.Equal("world", File.ReadAllText(Path.Combine(save, "main.ttw")));
        Assert.Equal("region", File.ReadAllText(Path.Combine(save, "Region", "r.0.0.7rg")));
        Assert.Equal("region 2", File.ReadAllText(Path.Combine(save, "Region", "r.1.0.7rg")));
    }

    [Fact]
    public void DoesNotReplaceABackupWithTheSameName()
    {
        string save = Directory.CreateDirectory(Path.Combine(_folder, "Saves", World, Save)).FullName;
        string existing = Directory.CreateDirectory(Path.Combine(WorldDirectory, GameLinkSaveBackup.FolderName(Save, Time))).FullName;
        File.WriteAllText(Path.Combine(existing, "keep.txt"), "old");

        Assert.Throws<IOException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, TestContext.Current.CancellationToken));
        Assert.Equal("old", File.ReadAllText(Path.Combine(existing, "keep.txt")));
    }
}
