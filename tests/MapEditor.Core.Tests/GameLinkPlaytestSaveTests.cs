using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.Tests;

/// <summary>Starting the playtest save new: the backup and the delete of the old save (#373).</summary>
public sealed class GameLinkPlaytestSaveTests : IDisposable
{
    private const string World = "Test World";
    private const string Save = World + " Playtest";
    private static readonly DateTime Time = new(2026, 11, 29, 14, 25, 30);
    private readonly string _folder = Directory.CreateTempSubdirectory("gnostic-playtest-save-").FullName;
    private string Saves => Path.Combine(_folder, "Saves");
    private string Link => Path.Combine(_folder, "GnosticGameLink");
    private string PlaytestFolder => Path.Combine(Saves, World, Save);
    private string BackupDirectory => GameLinkSaveBackup.WorldDirectory(_folder, World);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BacksUpThePlaytestSaveInTheSelectedUserDataRoot(bool hasUndeadLegacy)
    {
        var userData = new GameUserData(_folder + Path.DirectorySeparatorChar,
            GameUserDataSource.UserOverride, hasUndeadLegacy);
        string saveFolder = Path.Combine(userData.SavesDir, World, Save);
        MakeSave(saveFolder);

        var reset = GameLinkPlaytest.StartNew(World, Time, 3, TestContext.Current.CancellationToken, userData);

        Assert.Null(reset.Error);
        Assert.Equal(Path.Combine(Link, "Backups", World, "Test World Playtest 2026-11-29 142530"), reset.Backup);
        Assert.Equal("world", File.ReadAllText(Path.Combine(reset.Backup!, "main.ttw")));
        Assert.False(Directory.Exists(saveFolder));
    }

    [Fact]
    public void TheSaveFolderIsThePlaytestSaveOfTheWorldInTheSavesFolder()
    {
        Assert.Equal(PlaytestFolder, GameLinkPlaytest.SaveDirectory(Saves, World));
        Assert.Equal(PlaytestFolder, GameLinkPlaytest.SaveDirectory(Saves + Path.DirectorySeparatorChar, World));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(@"..\Other")]
    [InlineData("Other/World")]
    [InlineData(@"C:\World")]
    [InlineData("World.")]
    public void RefusesAWorldNameThatIsNotAFolderName(string world)
    {
        Assert.Throws<ArgumentException>(() => GameLinkPlaytest.SaveDirectory(Saves, world));
        Assert.False(GameLinkPlaytest.SaveExists(Saves, world));
        Assert.Throws<ArgumentException>(() => GameLinkPlaytest.StartNew(Saves, _folder, world, Time, 3, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void BacksUpThePlaytestSaveAndThenDeletesIt()
    {
        MakeSave(PlaytestFolder);
        Assert.True(GameLinkPlaytest.SaveExists(Saves, World));

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.Null(reset.Error);
        Assert.Empty(reset.Problems);
        Assert.Equal(PlaytestFolder, reset.Folder);
        Assert.False(Directory.Exists(PlaytestFolder));
        Assert.False(GameLinkPlaytest.SaveExists(Saves, World));
        Assert.Equal(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time)), reset.Backup);
        Assert.Equal("world", File.ReadAllText(Path.Combine(reset.Backup!, "main.ttw")));
        Assert.Equal("player", File.ReadAllText(Path.Combine(reset.Backup!, "Player", "player.ttp")));
        Assert.True(Directory.Exists(Path.Combine(Saves, World)));
    }

    [Fact]
    public void KeepsTheNewestBackupsOfThePlaytestSave()
    {
        for (int day = 1; day <= GameLinkSaveBackup.DefaultKeep; day++)
            Directory.CreateDirectory(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day))));
        MakeSave(PlaytestFolder);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.Null(reset.Error);
        Assert.Equal(GameLinkSaveBackup.DefaultKeep, Directory.GetDirectories(BackupDirectory).Length);
        Assert.False(Directory.Exists(Path.Combine(BackupDirectory,
            GameLinkSaveBackup.FolderName(Save, Time.AddDays(-GameLinkSaveBackup.DefaultKeep)))));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(10, 6)]
    public void KeepsTheChosenNumberOfBackups(int keep, int left)
    {
        for (int day = 1; day <= 5; day++)
            Directory.CreateDirectory(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day))));
        MakeSave(PlaytestFolder);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, keep, TestContext.Current.CancellationToken);

        Assert.Null(reset.Error);
        Assert.Equal(left, Directory.GetDirectories(BackupDirectory).Length);
        Assert.True(Directory.Exists(reset.Backup));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACancelOrAFailedBackupDeletesNoOldBackupAlsoWithALowerNumber(bool cancel)
    {
        var old = Enumerable.Range(1, 3).Select(day => Directory.CreateDirectory(
                Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day)))).FullName)
            .Order(StringComparer.Ordinal).ToArray();
        MakeSave(PlaytestFolder);
        // The backup of this time is already there, so the new backup fails.
        if (!cancel) Directory.CreateDirectory(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time)));
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 1, source.Token,
            _ => { if (cancel) source.Cancel(); });

        Assert.Equal(cancel, reset.Cancelled);
        Assert.Equal(!cancel, reset.Error is not null);
        AssertSaveUnchanged();
        Assert.All(old, backup => Assert.True(Directory.Exists(backup)));
    }

    [Fact]
    public void DoesNothingWithoutAPlaytestSave()
    {
        string other = Path.Combine(Saves, World, "My Save");
        MakeSave(other);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.Null(reset.Error);
        Assert.Null(reset.Backup);
        Assert.False(Directory.Exists(Path.Combine(Link, "Backups")));
        Assert.True(File.Exists(Path.Combine(other, "main.ttw")));
    }

    [Fact]
    public void DeletesNothingWhenTheBackupFails()
    {
        MakeSave(PlaytestFolder);
        Directory.CreateDirectory(Link);
        File.WriteAllText(Path.Combine(Link, "Backups"), "a file where the backup folder goes");

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.NotNull(reset.Error);
        Assert.Contains(PlaytestFolder, reset.Error);
        Assert.Null(reset.Backup);
        Assert.Equal("world", File.ReadAllText(Path.Combine(PlaytestFolder, "main.ttw")));
        Assert.Equal("player", File.ReadAllText(Path.Combine(PlaytestFolder, "Player", "player.ttp")));
    }

    [Fact]
    public void ACancelBeforeTheStepStartsChangesNothing()
    {
        MakeSave(PlaytestFolder);
        string old = Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-1)));
        Directory.CreateDirectory(old);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, new CancellationToken(canceled: true));

        Assert.True(reset.Cancelled);
        Assert.Null(reset.Backup);
        Assert.Null(reset.Error);
        AssertSaveUnchanged();
        Assert.Equal([old], Directory.GetFileSystemEntries(BackupDirectory));
    }

    [Fact]
    public void ACancelAtTheEndOfTheCopyKeepsTheSaveAndEveryOldBackup()
    {
        var old = Enumerable.Range(1, GameLinkSaveBackup.DefaultKeep)
            .Select(day => Directory.CreateDirectory(
                Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(-day)))).FullName)
            .Order(StringComparer.Ordinal).ToArray();
        MakeSave(PlaytestFolder);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int files = Directory.GetFiles(PlaytestFolder, "*", SearchOption.AllDirectories).Length, copied = 0;

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, cancel.Token,
            _ => { if (++copied == files) cancel.Cancel(); });

        Assert.Equal(files, copied);
        Assert.True(reset.Cancelled);
        Assert.Null(reset.Backup);
        Assert.Null(reset.Error);
        AssertSaveUnchanged();
        Assert.Equal(old, Directory.GetFileSystemEntries(BackupDirectory).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void KeepsTheNewBackupWhenOlderBackupsHaveLaterTimes()
    {
        // For example after the clock was set back.
        for (int day = 1; day <= GameLinkSaveBackup.DefaultKeep; day++)
            Directory.CreateDirectory(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(day))));
        MakeSave(PlaytestFolder);

        var reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.Null(reset.Error);
        Assert.False(reset.Cancelled);
        Assert.False(Directory.Exists(PlaytestFolder));
        Assert.Equal("world", File.ReadAllText(Path.Combine(reset.Backup!, "main.ttw")));
        Assert.Equal(GameLinkSaveBackup.DefaultKeep, Directory.GetDirectories(BackupDirectory).Length);
        Assert.False(Directory.Exists(Path.Combine(BackupDirectory, GameLinkSaveBackup.FolderName(Save, Time.AddDays(1)))));
    }

    private void AssertSaveUnchanged()
    {
        Assert.Equal("world", File.ReadAllText(Path.Combine(PlaytestFolder, "main.ttw")));
        Assert.Equal("player", File.ReadAllText(Path.Combine(PlaytestFolder, "Player", "player.ttp")));
    }

    [Fact]
    public void TouchesNoOtherSaveOrWorld()
    {
        string sameWorld = Path.Combine(Saves, World, "My Save");
        string otherWorld = Path.Combine(Saves, "Other World", Save);
        string similar = Path.Combine(Saves, World, Save + " 2");
        MakeSave(PlaytestFolder);
        MakeSave(sameWorld);
        MakeSave(otherWorld);
        MakeSave(similar);

        Assert.Null(GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken).Error);

        Assert.False(Directory.Exists(PlaytestFolder));
        Assert.True(File.Exists(Path.Combine(sameWorld, "main.ttw")));
        Assert.True(File.Exists(Path.Combine(otherWorld, "main.ttw")));
        Assert.True(File.Exists(Path.Combine(similar, "main.ttw")));
        Assert.Single(Directory.GetDirectories(BackupDirectory));
    }

    [Fact]
    public void KeepsTheSaveAndReportsTheBackupWhenTheDeleteFails()
    {
        MakeSave(PlaytestFolder);
        string locked = Path.Combine(PlaytestFolder, "main.ttw");

        GameLinkPlaytestReset reset;
        // The backup can read the file, but the delete cannot remove it.
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.Read))
            reset = GameLinkPlaytest.StartNew(Saves, _folder, World, Time, 3, TestContext.Current.CancellationToken);

        Assert.NotNull(reset.Error);
        Assert.Contains(PlaytestFolder, reset.Error);
        Assert.NotNull(reset.Backup);
        Assert.Contains(reset.Backup!, reset.Error);
        Assert.True(File.Exists(locked));
        Assert.Equal("world", File.ReadAllText(Path.Combine(reset.Backup!, "main.ttw")));
    }

    private static void MakeSave(string folder)
    {
        Directory.CreateDirectory(Path.Combine(folder, "Player"));
        File.WriteAllText(Path.Combine(folder, "main.ttw"), "world");
        File.WriteAllText(Path.Combine(folder, "Player", "player.ttp"), "player");
    }
}
