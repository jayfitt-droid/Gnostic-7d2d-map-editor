using System.IO.Compression;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

/// <summary>
/// What a backup and a restore do to a world's list of chunks to rebuild (#838). The test world is 128 m square:
/// chunks -4 to 3, and grid cell (40, 40) is in chunk (-2, -2).
/// </summary>
public sealed class RestoreRebuildListTests : IDisposable
{
    private const int Size = 128;
    private static readonly DateTime Time = new(2026, 3, 4, 5, 6, 8);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([new("poi", "", new(20, 8, 10), -3, 0, 0, [], null)]);
    private readonly string _root = Directory.CreateTempSubdirectory("gnostic-restore-list-").FullName;
    private int _restores;
    private string Worlds => Path.Combine(_root, "GeneratedWorlds");
    private string Saves => Path.Combine(_root, "Saves");
    private string Backups => Path.Combine(_root, "Backups");
    private string Store => Path.Combine(_root, "pending");
    private string Folder => Path.Combine(Worlds, "Valley");
    private string WorldSaves => Path.Combine(Saves, "Valley");
    private GameLinkRebuildPending Pending => new(Store);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static World MakeWorld(int size = Size)
    {
        var world = TestWorlds.Flat(size, roads: true, name: "Valley");
        world.Biomes = new IndexedLayer(new Grid<byte>(32, 32), [0x004000, 0xC0C0C0]);
        TestWorlds.AddLevelFile(world);
        return world;
    }

    private void Write(World world) => WorldWriter.Write(world, Folder, new() { Overwrite = true, Prefabs = Library });

    private void MakeSave() => Directory.CreateDirectory(Path.Combine(WorldSaves, "Game", "Region"));

    private RestoreZip Backup(bool saves = true)
    {
        var completed = new List<BackupZip>();
        WorldBackup.Write(["Valley"], Worlds, Saves, Pending, Backups, saves, Time, () => false, completed, null, Token);
        return WorldRestore.Read(Assert.Single(completed).Path, Token);
    }

    private RestoreResult Restore(RestoreZip zip, bool saves, PrefabLibrary? library = null, Action<RestoreProgress>? progress = null,
        Action<string, string>? move = null, GameLinkRebuildPending? pending = null, CancellationToken? cancel = null) =>
        WorldRestore.Restore(zip, Worlds, Saves, pending ?? Pending, library ?? Library, Backups, saves,
            Time.AddSeconds(++_restores), () => false, progress, cancel ?? Token, _ => null, move ?? Directory.Move);

    private static string Comment(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        return zip.Comment;
    }

    private static void SetComment(string zipPath, string comment)
    {
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
        zip.Comment = comment;
    }

    private void AssertChunks(params (int X, int Z)[] expected)
    {
        var pending = Pending.Read(Folder);
        Assert.False(pending.WholeMap);
        Assert.Equal(expected.Order(), pending.Chunks.Order());
    }

    // ---- what a restore sets -------------------------------------------------

    [Fact]
    public void WorldAndSavesGetTheListInTheZip()
    {
        Write(MakeWorld());
        MakeSave();
        Pending.Add(Folder, [(1, 1), (2, 1)]);
        var zip = Backup();
        Pending.Set(Folder, new(false, [(3, 3)]));

        Assert.Null(Restore(zip, saves: true).ListError);

        AssertChunks((1, 1), (2, 1));
    }

    [Fact]
    public void WorldAndSavesCanGetAnEmptyOrWholeMapList()
    {
        Write(MakeWorld());
        MakeSave();
        var empty = Backup();
        Pending.Set(Folder, GameLinkPendingChunks.All);
        var whole = Backup();

        Restore(empty, saves: true);
        Assert.True(Pending.Read(Folder).IsEmpty);

        Restore(whole, saves: true);
        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Made by another program")]
    [InlineData("gnostic-rebuild-pending 1\n5\n1 1+1\n")]
    public void WorldAndSavesWithNoUsableListGetTheWholeMap(string comment)
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        SetComment(zip.Path, comment);

        Restore(zip, saves: true);

        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Fact]
    public void WorldOnlyAddsTheChunksThatDiffer()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        var zip = Backup();
        world.Height.Row(40)[40] += 257;
        Write(world);
        Pending.Add(Folder, [(3, 3)]);

        Restore(zip, saves: false);

        AssertChunks((-2, -2), (3, 3));
    }

    [Fact]
    public void WorldOnlyCountsTheWholeFootprintOfAChangedPoi()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        var zip = Backup();
        world.Prefabs.Add(new() { Name = "poi", Position = new(0, 37, 0) });
        Write(world);

        Restore(zip, saves: false);

        AssertChunks((0, 0), (1, 0));
    }

    [Fact]
    public void WorldOnlyWithAChangedPoiOfUnknownSizeGetsTheWholeMap()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        var zip = Backup();
        world.Prefabs.Add(new() { Name = "poi", Position = new(0, 37, 0) });
        Write(world);

        Restore(zip, saves: false, library: PrefabLibrary.Empty);

        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorldOnlyThatCannotBeComparedGetsTheWholeMap(bool otherSize)
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        if (otherSize) Write(MakeWorld(256));
        else File.WriteAllText(Path.Combine(Folder, WorldFiles.Prefabs), "damaged");

        Restore(zip, saves: false);

        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Fact]
    public void ABackupThatIsNotAReadableWorldIsStillRestored()
    {
        Write(MakeWorld());
        MakeSave();
        File.WriteAllText(Path.Combine(Folder, WorldFiles.Prefabs), "damaged");
        var zip = Backup();
        Write(MakeWorld());

        Restore(zip, saves: false);

        Assert.Equal("damaged", File.ReadAllText(Path.Combine(Folder, WorldFiles.Prefabs)));
        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Fact]
    public void AMissingWorldGetsTheWholeMap()
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Directory.Delete(Folder, recursive: true);

        Restore(zip, saves: false);

        Assert.True(Pending.Read(Folder).WholeMap);
        Assert.True(Pending.IsRestored(Folder));
    }

    [Fact]
    public void SavesOnlyGetTheWholeMap()
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Directory.Delete(Folder, recursive: true);
        // The backup of the replaced files holds only the saves, because there was no world.
        var savesOnly = WorldRestore.Read(Restore(zip, saves: true).SafetyZip!, Token);
        Assert.False(savesOnly.HasWorld);
        Assert.Equal("", Comment(savesOnly.Path));
        Pending.ForgetRestored(Folder);
        Assert.True(Pending.Read(Folder).IsEmpty);

        Restore(savesOnly, saves: false);

        Assert.True(Pending.Read(Folder).WholeMap);
        Assert.False(Pending.IsRestored(Folder));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WithNoSaveAfterTheRestoreTheListIsCleared(bool restoreSaves)
    {
        Write(MakeWorld());
        // A save folder with no Region folder holds no chunks.
        Directory.CreateDirectory(Path.Combine(WorldSaves, "Game"));
        Pending.Add(Folder, [(1, 1)]);
        var zip = Backup();
        if (restoreSaves) MakeSave();

        Restore(zip, restoreSaves);

        Assert.True(Pending.Read(Folder).IsEmpty);
        Assert.True(Pending.IsRestored(Folder));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedRollbackGetsTheWholeMap(bool savesStayInTheRestoreFolder)
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Pending.Add(Folder, [(1, 1)]);
        int moves = 0, failFrom = savesStayInTheRestoreFolder ? 4 : 2;

        Assert.Throws<RestoreRollbackException>(() => Restore(zip, saves: true, move: (from, to) =>
        {
            if (++moves >= failFrom) throw new IOException("Move failed");
            Directory.Move(from, to);
        }));

        Assert.Equal(!savesStayInTheRestoreFolder, Directory.Exists(WorldSaves));
        Assert.True(Pending.Read(Folder).WholeMap);
        Assert.True(Pending.IsRestored(Folder));
    }

    // ---- a restore that replaced nothing, and a list that can't be written ---

    [Theory]
    [InlineData(RestorePhase.Checking)]
    [InlineData(RestorePhase.Comparing)]
    [InlineData(RestorePhase.BackingUp)]
    public void ACancelledRestoreKeepsTheList(RestorePhase phase)
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Pending.Add(Folder, [(1, 1)]);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        Assert.ThrowsAny<OperationCanceledException>(() => Restore(zip, saves: false, cancel: cancel.Token,
            progress: p => { if (p.Phase == phase) cancel.Cancel(); }));

        AssertChunks((1, 1));
        Assert.False(Pending.IsRestored(Folder));
        Assert.Single(Directory.GetFiles(Backups));
    }

    [Fact]
    public void AFailedRestoreThatPutEverythingBackKeepsTheList()
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Pending.Add(Folder, [(1, 1)]);
        int moves = 0;

        Assert.Throws<IOException>(() => Restore(zip, saves: true, move: (from, to) =>
        {
            if (++moves == 3) throw new IOException("Move failed");
            Directory.Move(from, to);
        }));

        AssertChunks((1, 1));
        Assert.False(Pending.IsRestored(Folder));
    }

    [Fact]
    public void AListThatCannotBeWrittenIsReportedAndTheRestoreSucceeds()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        byte[] original = File.ReadAllBytes(Path.Combine(Folder, WorldFiles.Height));
        var zip = Backup();
        world.Height.Row(40)[40] += 257;
        Write(world);
        string blocked = Path.Combine(_root, "blocked");
        File.WriteAllText(blocked, "");

        var result = Restore(zip, saves: false, pending: new(blocked));

        Assert.NotNull(result.ListError);
        Assert.Contains("a later rebuild can miss them", RestorePickerText.Completed(result));
        Assert.DoesNotContain("a later rebuild can miss them", RestorePickerText.Completed(result with { ListError = null }));
        Assert.Equal(original, File.ReadAllBytes(Path.Combine(Folder, WorldFiles.Height)));
    }

    // ---- the list in the zip -------------------------------------------------

    [Fact]
    public void TheZipCommentHoldsEveryKindOfList()
    {
        foreach (var list in new[] { GameLinkPendingChunks.None, GameLinkPendingChunks.All, new(false, [(-3, 2), (-2, 2), (5, -7)]) })
        {
            Pending.Set(Folder, list);
            Assert.Equal(list.WholeMap, Pending.Read(Folder).WholeMap);
            var read = GameLinkRebuildPending.FromZipComment(Pending.ToZipComment(Folder)!);
            Assert.Equal(list.WholeMap, read.WholeMap);
            Assert.Equal(list.Chunks.Order(), read.Chunks.Order());
        }
    }

    [Fact]
    public void AListThatIsTooLongOrCannotBeReadIsNotStored()
    {
        Write(MakeWorld());
        MakeSave();
        // Chunks that don't touch each other take the most text.
        Pending.Add(Folder, [.. Enumerable.Range(0, 200).SelectMany(z => Enumerable.Range(0, 200).Select(x => (x * 2, z)))]);
        Assert.Equal("", Comment(Backup().Path));

        using (new FileStream(Assert.Single(Directory.GetFiles(Store)), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal("", Comment(Backup().Path));
    }

    [Fact]
    public void OnlyAZipWithTheWorldAndItsSavesHoldsTheListAndNoZipHasOtherEntries()
    {
        Write(MakeWorld());
        MakeSave();
        Pending.Add(Folder, [(1, 1)]);
        string both = Backup().Path, worldOnly = Backup(saves: false).Path;

        Assert.StartsWith("gnostic-rebuild-pending 1\n1\n", Comment(both));
        Assert.Equal("", Comment(worldOnly));
        using var zip = ZipFile.OpenRead(both);
        Assert.Equal(["GeneratedWorlds", "Saves"], zip.Entries.Select(entry => entry.FullName.Split('/')[0]).Distinct().Order());
    }

    [Fact]
    public void TheSafetyZipGivesTheOldListBack()
    {
        Write(MakeWorld());
        MakeSave();
        var zip = Backup();
        Pending.Add(Folder, [(1, 1)]);

        var result = Restore(zip, saves: true);
        Assert.True(Pending.Read(Folder).IsEmpty);
        Restore(WorldRestore.Read(result.SafetyZip!, Token), saves: true);

        AssertChunks((1, 1));
    }

    // ---- the "restored" note and the two cases of the issue ------------------

    [Fact]
    public async Task TheNoteOffersARebuildUntilTheNextSuccessfulExport()
    {
        var world = MakeWorld();
        Write(world);
        var (install, status) = Game();
        string? Reason() => GameLinkRebuild.UnavailableReason(Folder, install, status, Folder, exportHasChanges: false,
            hasPending: Pending.CanNeedRebuild);
        Assert.StartsWith("There are no map changes", Reason());

        Restore(Backup(), saves: false);
        Assert.True(Pending.Read(Folder).IsEmpty);
        Assert.Null(Reason());
        Assert.True(Pending.IsRestored(Folder.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.False(Pending.IsRestored(Path.Combine(Worlds, "Other")));
        Assert.False(Pending.IsRestored("invalid\0folder"));

        // The writer refuses to replace the files without Overwrite.
        await Assert.ThrowsAsync<IOException>(() => Export(world, overwrite: false));
        Assert.Null(Reason());

        Assert.Null(await Export(world));
        Assert.StartsWith("There are no map changes", Reason());
        Assert.Empty(Directory.GetFiles(Store));
    }

    [Fact]
    public async Task Case1ARestoredSaveIsRebuiltAgain()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        world.Height.Row(40)[40] += 257;
        await Export(world);
        var zip = Backup();
        Pending.Remove(Folder, [(-2, -2)]);
        Assert.False(Pending.CanNeedRebuild(Folder));

        Restore(zip, saves: true);

        Assert.True(Pending.CanNeedRebuild(Folder));
        await Export(world);
        AssertChunks((-2, -2));
    }

    [Fact]
    public async Task Case2AProjectThatWasNotOpenCanRebuildAfterARestore()
    {
        var world = MakeWorld();
        Write(world);
        MakeSave();
        var zip = Backup();
        world.Height.Row(40)[40] += 257;
        await Export(world);
        Pending.Remove(Folder, [(-2, -2)]);

        Restore(zip, saves: true);

        var (install, status) = Game();
        Assert.Null(GameLinkRebuild.UnavailableReason(Folder, install, status, Folder, exportHasChanges: false,
            hasPending: Pending.CanNeedRebuild));
        await Export(world);
        AssertChunks((-2, -2));
    }

    private Task<Exception?> Export(World world, bool overwrite = true) => GameLinkWorldExport.WriteAsync(Folder, world,
        new() { Overwrite = overwrite, Prefabs = Library }, null, Pending, null, Worlds, Saves);

    /// <summary>A game that uses the test's folders, with a save of the world open.</summary>
    private (GameInstall Install, GameLinkStatus Status) Game()
    {
        string game = Path.Combine(_root, "Game"), config = Path.Combine(game, "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "");
        return (GameInstall.Open(game, _root), GameLinkRebuildTests.Ready with { World = "Valley" });
    }
}
