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
        Assert.Equal(Path.Combine(_folder, "Backups", World), WorldDirectory);
        Assert.Equal("My Save 2026-11-29 142530", GameLinkSaveBackup.FolderName(Save, Time));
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

        Assert.Equal(["My Save 2026-11-27 090000", "My Save 2026-10-01 000000"], GameLinkSaveBackup.ToRemove(names, Save));
        Assert.Empty(GameLinkSaveBackup.ToRemove(names.Take(3), Save));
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

        Assert.Empty(GameLinkSaveBackup.ToRemove(names, Save));
    }

    [Fact]
    public void RemovesCopiesThatNeverCompleted()
    {
        string[] names = ["My Save 2026-11-29 142530", "My Save 2026-11-20 101010.partial", "Other Save 2026-11-20 101010.partial"];

        Assert.Equal(["My Save 2026-11-20 101010.partial"], GameLinkSaveBackup.ToRemove(names, Save));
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
        var problems = GameLinkSaveBackup.RemoveOld(WorldDirectory, Save);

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
        Directory.CreateDirectory(Path.Combine(_folder, "Backups"));
        File.WriteAllText(WorldDirectory, "a file where the world's backup folder goes");
        Assert.ThrowsAny<IOException>(() => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(WorldDirectory));
    }

    [Fact]
    public void ACancelledCopyLeavesNoIncompleteBackup()
    {
        string save = Path.Combine(_folder, "Saves", World, Save);
        Directory.CreateDirectory(Path.Combine(save, "Region"));
        File.WriteAllText(Path.Combine(save, "main.ttw"), "world");
        File.WriteAllText(Path.Combine(save, "Region", "r.0.0.7rg"), "region");

        Assert.ThrowsAny<OperationCanceledException>(
            () => GameLinkSaveBackup.Create(save, WorldDirectory, Save, Time, new CancellationToken(canceled: true)));

        Assert.Empty(Directory.GetFileSystemEntries(WorldDirectory));
        Assert.Equal("world", File.ReadAllText(Path.Combine(save, "main.ttw")));
        Assert.Equal("region", File.ReadAllText(Path.Combine(save, "Region", "r.0.0.7rg")));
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
