using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

/// <summary>
/// The chunks an export changes (#311). The test world is 128 m square: blocks -64 to 63, chunks -4 to 3. Grid cell
/// (x, z) is block (x - 64, z - 64).
/// </summary>
public sealed class GameLinkMapChangesTests : IDisposable
{
    private const int Size = 128;
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([new("poi", "", new(20, 8, 10), -3, 0, 0, [], null)]);
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
    private string Folder => Path.Combine(_root, "Test World");
    private string GeneratedWorlds => Path.Combine(_root, "GeneratedWorlds");
    private string Saves => Path.Combine(_root, "Saves");
    private GameLinkRebuildPending Pending => new(Path.Combine(_root, "Pending"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static World MakeWorld()
    {
        var world = TestWorlds.Flat(Size, roads: true, name: "Test World");
        world.Water = new Grid<byte>(Size, Size);
        world.Radiation = new Grid<byte>(32, 32);
        world.Biomes = new IndexedLayer(new Grid<byte>(32, 32), [0x004000, 0xC0C0C0]);
        TestWorlds.AddLevelFile(world);
        return world;
    }

    private static PrefabInstance Poi(int x, int z, int rotation = 0) =>
        new() { Name = "poi", Position = new(x, 37, z), Rotation = rotation };

    private void Export(World world) =>
        WorldWriter.Write(world, Folder, new WorldWriteOptions { Overwrite = true, Prefabs = Library });

    private HashSet<(int X, int Z)> Changes(World world, bool hasSaves = false) =>
        GameLinkMapChanges.Find(Folder, world, Library, () => hasSaves);

    /// <summary>Rewrites a layer file that the export wrote, as the game's generator could have written it.</summary>
    private void Rewrite(string file, Action<byte[]> change)
    {
        string path = Path.Combine(Folder, file);
        byte[] rgba = Png.ReadRgba(path, out int width, out int height);
        change(rgba);
        Png.WriteRgba(path, width, height, rgba);
    }

    private static void EachPixel(byte[] rgba, Action<Span<byte>> change)
    {
        for (int i = 0; i < rgba.Length; i += 4) change(rgba.AsSpan(i, 4));
    }

    private static (int X, int Z)[] AllChunks() =>
        [.. Enumerable.Range(-4, 8).SelectMany(z => Enumerable.Range(-4, 8).Select(x => (x, z)))];

    [Fact]
    public async Task AnExportToGeneratedWorldsRecordsChangesWithoutAnInstall()
    {
        string folder = Path.Combine(GeneratedWorlds, "Test World");
        var world = MakeWorld();
        WorldWriter.Write(world, folder);
        world.Height.Row(40)[40] += 257;

        Assert.Null(await GameLinkWorldExport.WriteAsync(folder, world, new() { Overwrite = true },
            null, Pending, null, GeneratedWorlds, Saves));

        Assert.Equal((-2, -2), Assert.Single(Pending.Read(folder).Chunks));
    }

    [Fact]
    public async Task AnExportToAUserModWorldRecordsChangesWithoutAnInstall()
    {
        string userMods = Path.Combine(_root, "UserMods");
        string folder = Path.Combine(userMods, "Map Mod", "Worlds", "Test World");
        var world = MakeWorld();
        WorldWriter.Write(world, folder);
        world.Height.Row(40)[40] += 257;

        Assert.Null(await GameLinkWorldExport.WriteAsync(folder, world, new() { Overwrite = true },
            null, Pending, null, GeneratedWorlds, Saves, userMods));

        Assert.Equal((-2, -2), Assert.Single(Pending.Read(folder).Chunks));
    }

    [Fact]
    public async Task AFirstExportWithAnExistingSaveRecordsAllChunksWithoutAnInstall()
    {
        string folder = Path.Combine(GeneratedWorlds, "Test World");
        Directory.CreateDirectory(Path.Combine(Saves, "Test World", "Existing Save", "Region"));

        Assert.Null(await GameLinkWorldExport.WriteAsync(folder, MakeWorld(), new(),
            null, Pending, null, GeneratedWorlds, Saves));

        Assert.True(Pending.Read(folder).Chunks.ToHashSet().SetEquals(AllChunks()));
    }

    [Fact]
    public async Task AWriteRejectedBeforeCommitKeepsOnlyEarlierChunks()
    {
        var world = MakeWorld();
        Export(world);
        string height = Path.Combine(Folder, WorldFiles.Height);
        byte[] before = File.ReadAllBytes(height);
        world.Height.Row(40)[40] += 257;
        Pending.Add(Folder, [(1, 1)]);

        // The writer refuses to replace the files without Overwrite.
        await Assert.ThrowsAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world, new(),
            null, Pending, [(-2, -2)], GeneratedWorlds, Saves));

        Assert.Equal(before, File.ReadAllBytes(height));
        Assert.Equal((1, 1), Assert.Single(Pending.Read(Folder).Chunks));
    }

    [Fact]
    public async Task AFailedWorldWriteLeavesADamagedPendingListInPlace()
    {
        var world = MakeWorld();
        Export(world);
        Pending.Add(Folder, [(1, 1)]);
        string list = Assert.Single(Directory.GetFiles(Path.Combine(_root, "Pending")));
        File.WriteAllText(list, "Damaged list");

        await Assert.ThrowsAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world, new(),
            null, Pending, [(-2, -2)], GeneratedWorlds, Saves));

        Assert.Equal("Damaged list", File.ReadAllText(list));
        Assert.True(Pending.Read(Folder).WholeMap);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFailedCommitKeepsNewChunksOnlyWhenTheWorldCannotBeRestored(bool failRestore)
    {
        var world = MakeWorld();
        Export(world);
        string height = Path.Combine(Folder, WorldFiles.Height);
        byte[] before = File.ReadAllBytes(height);
        world.Height.Row(40)[40] += 257;
        Pending.Add(Folder, [(1, 1), (2, 2)]);

        // Fail the move into the world as if the destination were locked.
        bool placing = true;
        WorldWriter.FailMovesTo.Value = to =>
        {
            if (to != height || (!placing && !failRestore)) return false;
            placing = false;
            return true;
        };
        try
        {
            var error = await Assert.ThrowsAnyAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world,
                new() { Overwrite = true }, null, Pending, [(2, 2), (-2, -2)], GeneratedWorlds, Saves));
            if (failRestore)
            {
                Assert.Contains("could not be put back", error.Message);
                Assert.IsType<IOException>(error.InnerException);
                Assert.Equal(before, File.ReadAllBytes(Path.Combine(Folder, WorldWriter.BackupDir, WorldFiles.Height)));
                Assert.True(Pending.Read(Folder).Chunks.ToHashSet().SetEquals([(1, 1), (2, 2), (-2, -2)]));
            }
            else
            {
                Assert.Equal($"Test: can't move to '{height}'.", error.Message);
                Assert.Equal(before, File.ReadAllBytes(height));
                Assert.False(Directory.Exists(Path.Combine(Folder, WorldWriter.BackupDir)));
                Assert.True(Pending.Read(Folder).Chunks.ToHashSet().SetEquals([(1, 1), (2, 2)]));
            }
        }
        finally
        {
            WorldWriter.FailMovesTo.Value = null;
        }
    }

    [Fact]
    public async Task AFailedCommitKeepsNewChunksWhenANewFileCannotBeRemoved()
    {
        var world = MakeWorld();
        world.Roads = null;
        Export(world);
        world.Roads = new Grid<byte>(Size, Size);
        string placedRoads = Path.Combine(Folder, WorldFiles.Roads);
        string stagedRoads = Path.Combine(Folder, WorldWriter.StagingDir, WorldFiles.Roads);
        string placedLevel = Path.Combine(Folder, WorldFiles.Level);
        bool placing = true;
        WorldWriter.FailMovesTo.Value = to =>
        {
            if (to == stagedRoads) return true;
            if (to != placedLevel || !placing) return false;
            placing = false;
            return true;
        };
        try
        {
            var error = await Assert.ThrowsAnyAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world,
                new() { Overwrite = true }, null, Pending, [(-2, -2)], GeneratedWorlds, Saves));
            Assert.True(File.Exists(placedRoads));
            Assert.Equal((-2, -2), Assert.Single(Pending.Read(Folder).Chunks));
            Assert.Contains("new files could not be removed", error.Message);
        }
        finally
        {
            WorldWriter.FailMovesTo.Value = null;
        }
    }

    [Fact]
    public async Task AFailedPendingCleanupLogsTheErrorAndRethrowsTheOriginal()
    {
        var world = MakeWorld();
        Export(world);
        string pendingFolder = Path.Combine(_root, "Pending");
        var original = new IOException("Export failed.");
        Exception? logged = null;
        FileStream? locked = null;
        WorldWriter.FailMovesTo.Value = _ =>
        {
            locked = new FileStream(Assert.Single(Directory.GetFiles(pendingFolder)), FileMode.Open,
                FileAccess.Read, FileShare.None);
            throw original;
        };
        try
        {
            var error = await Assert.ThrowsAsync<IOException>(() => GameLinkWorldExport.WriteAsync(Folder, world,
                new() { Overwrite = true }, null, Pending, [(-2, -2)], GeneratedWorlds, Saves,
                logError: ex => logged = ex));
            Assert.Same(original, error);
            Assert.IsAssignableFrom<IOException>(logged);
        }
        finally
        {
            locked?.Dispose();
            WorldWriter.FailMovesTo.Value = null;
        }
        Assert.Equal((-2, -2), Assert.Single(Pending.Read(Folder).Chunks));
    }

    [Fact]
    public async Task ACancelledWriteKeepsThePendingChunks()
    {
        var world = MakeWorld();
        Export(world);
        WorldWriter.FailMovesTo.Value = _ => throw new OperationCanceledException();
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => GameLinkWorldExport.WriteAsync(Folder, world,
                new() { Overwrite = true }, null, Pending, [(-2, -2)], GeneratedWorlds, Saves));
        }
        finally
        {
            WorldWriter.FailMovesTo.Value = null;
        }
        Assert.Equal((-2, -2), Assert.Single(Pending.Read(Folder).Chunks));
    }

    [Fact]
    public async Task AFailedListWriteStillLetsTheWorldWriteFinish()
    {
        var world = MakeWorld();
        Export(world);
        string height = Path.Combine(Folder, WorldFiles.Height);
        byte[] before = File.ReadAllBytes(height);
        world.Height.Row(40)[40] += 257;
        string blockedStore = Path.Combine(_root, "Blocked");
        File.WriteAllText(blockedStore, "");

        var error = await GameLinkWorldExport.WriteAsync(Folder, world, new() { Overwrite = true },
            null, new(blockedStore), [(-2, -2)], GeneratedWorlds, Saves);

        Assert.NotNull(error);
        Assert.False(before.AsSpan().SequenceEqual(File.ReadAllBytes(height)));
    }

    [Theory]
    [InlineData(@"Game\Data\Worlds\Test World", true)]
    [InlineData(@"Game\Mods\Map Mod\Worlds\Test World", true)]
    [InlineData(@"Elsewhere\Test World", false)]
    public async Task AnExportWithAnInstallRecordsChangesOnlyInGameWorldFolders(string relative, bool expected)
    {
        string game = Path.Combine(_root, "Game");
        string config = Path.Combine(game, "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "");
        string folder = Path.Combine(_root, relative);
        var world = MakeWorld();
        WorldWriter.Write(world, folder);
        world.Height.Row(40)[40] += 257;

        Assert.Null(await GameLinkWorldExport.WriteAsync(folder, world, new() { Overwrite = true },
            GameInstall.Open(game), Pending, null, GeneratedWorlds, Saves));

        Assert.Equal(expected, Pending.Read(folder).Chunks.Contains((-2, -2)));
    }

    [Fact]
    public void AnUnchangedExportChangesNoChunks()
    {
        var world = MakeWorld();
        world.Prefabs.Add(Poi(-40, -40));
        Export(world);

        Assert.Empty(Changes(world));
    }

    [Theory]
    [InlineData(40, 40, new[] { -2 })]
    [InlineData(48, 40, new[] { -2, -1 })] // Block -16 starts chunk -1, so the block next to it is in chunk -2.
    [InlineData(127, 40, new[] { 3 })]     // The margin stops at the map edge.
    public void AHeightChangeMarksItsChunkAndTheChunkNextToAnEdge(int x, int z, int[] chunkXs)
    {
        var world = MakeWorld();
        Export(world);
        world.Height.Row(z)[x] += 257;

        Assert.True(Changes(world).SetEquals(chunkXs.Select(cx => (cx, -2))));
    }

    [Fact]
    public void PaintAndWaterChangesMarkTheirChunks()
    {
        var world = MakeWorld();
        Export(world);
        world.Roads!.Row(10)[100] = (byte)RoadType.Asphalt; // Block (36, -54).
        world.Water!.Row(127)[0] = 5;                        // Block (-64, 63).

        Assert.True(Changes(world).SetEquals([(2, -4), (-4, 3)]));
    }

    [Fact]
    public void CoarseRadiationAndBiomePixelsMarkTheChunksTheyCover()
    {
        var world = MakeWorld();
        Export(world);
        world.Radiation!.Row(0)[31] = 1;    // Blocks 60 to 63, -64 to -61.
        world.Biomes!.Indices.Row(16)[0] = 1; // Blocks -64 to -61, 0 to 3.

        Assert.True(Changes(world).SetEquals([(3, -4), (-4, 0)]));
    }

    [Fact]
    public void AMissingWaterFileCountsAsNoWater()
    {
        var world = MakeWorld();
        world.Water = null;
        Export(world);
        world.Water = new Grid<byte>(Size, Size);
        world.Water.Row(70)[70] = 5; // Block (6, 6).

        Assert.True(Changes(world).SetEquals([(0, 0)]));
    }

    [Fact]
    public void AMovedOrTurnedPoiMarksItsOldAndNewFootprints()
    {
        var world = MakeWorld();
        world.Prefabs.Add(Poi(-40, -40));
        world.Prefabs.Add(Poi(0, 0));
        Export(world);
        world.Prefabs[0] = Poi(20, 20);           // From chunks -3 and -2 on both axes to x 1 and 2 at z 1.
        world.Prefabs[1] = Poi(0, 0, rotation: 1); // 10 by 20 blocks after the turn.

        Assert.True(Changes(world).SetEquals(
            [(-3, -3), (-2, -3), (-3, -2), (-2, -2), (1, 1), (2, 1), (0, 0), (1, 0), (0, 1)]));
    }

    [Fact]
    public void AnAddedOrRemovedPoiMarksItsFootprint()
    {
        var world = MakeWorld();
        Export(world);
        world.Prefabs.Add(Poi(20, 20));
        Assert.True(Changes(world).SetEquals([(1, 1), (2, 1)]));

        Export(world);
        world.Prefabs.Clear();
        Assert.True(Changes(world).SetEquals([(1, 1), (2, 1)]));
    }

    [Fact]
    public void AChangedChunkAddsEveryPoiOnItWhole()
    {
        var world = MakeWorld();
        world.Prefabs.Add(Poi(0, 0));  // Chunks 0 and 1.
        world.Prefabs.Add(Poi(30, 4)); // Chunks 1 to 3: shares chunk 1 with the first POI.
        Export(world);
        world.Height.Row(68)[68] += 257; // Block (4, 4).

        Assert.True(Changes(world).SetEquals([(0, 0), (1, 0), (2, 0), (3, 0)]));
    }

    [Fact]
    public void PrefabsWrittenWithRwgHeightsMatchTheSameLayoutAtGroundLevel()
    {
        var world = MakeWorld();
        world.Prefabs.Add(Poi(-40, -40));
        Export(world);
        // RWG writes the bottom of the box, with no ground-level flag.
        WorldXml.WritePrefabs(Path.Combine(Folder, WorldFiles.Prefabs), world.Prefabs);

        Assert.Empty(Changes(world));
        world.Prefabs[0].Position = world.Prefabs[0].Position with { Y = 38 };
        Assert.Equal(4, Changes(world).Count);
    }

    [Fact]
    public void LayerImagesAreComparedByWhatTheGameReads()
    {
        var world = MakeWorld();
        world.Roads!.Row(70)[70] = (byte)RoadType.Asphalt;
        world.Water!.Row(70)[70] = 9;
        Export(world);
        // Channels the game doesn't read, as the game's generator can write them.
        Rewrite(WorldFiles.Biomes, rgba => EachPixel(rgba, p => p[3] = 0));
        Rewrite(WorldFiles.Radiation, rgba => EachPixel(rgba, p => { p[1] = 7; p[2] = 7; p[3] = 128; }));
        Rewrite(WorldFiles.Water, rgba => EachPixel(rgba, p => { p[1] = 3; p[3] = 255; }));
        Rewrite(WorldFiles.Roads, rgba => EachPixel(rgba, p => p[3] = p[0] > 0 ? (byte)128 : (byte)255));
        Assert.Empty(Changes(world));

        world.Radiation!.Row(0)[31] = 1; // Blocks 60 to 63, -64 to -61.
        Assert.True(Changes(world).SetEquals([(3, -4)]));
    }

    [Fact]
    public void AFolderWithNoEarlierExportChangesNothingUnlessTheGameHasSavesOfIt()
    {
        var world = MakeWorld();

        Assert.Empty(Changes(world));
        Assert.True(Changes(world, hasSaves: true).SetEquals(AllChunks()));
    }

    [Fact]
    public void SavesAreListedOnlyWithNoEarlierExportAndAnErrorCountsAsSaves()
    {
        var world = MakeWorld();
        Assert.True(GameLinkMapChanges.Find(Folder, world, Library, () => throw new IOException("busy"), cancel: TestContext.Current.CancellationToken).SetEquals(AllChunks()));

        Export(world);
        bool asked = false;
        Assert.Empty(GameLinkMapChanges.Find(Folder, world, Library, () => asked = true, cancel: TestContext.Current.CancellationToken));
        Assert.False(asked);
    }

    [Fact]
    public void ANewMapSizeOrAnUnreadableOldFileChangesTheWholeMap()
    {
        var small = CraftedFiles.MakeWorld();
        WorldWriter.Write(small, Folder);
        Assert.True(Changes(MakeWorld()).SetEquals(AllChunks()));

        var world = MakeWorld();
        Export(world);
        File.WriteAllBytes(Path.Combine(Folder, WorldFiles.Roads), [1, 2, 3]);
        Assert.True(Changes(world).SetEquals(AllChunks()));
    }

    [Fact]
    public void ADamagedPrefabsFileChangesTheWholeMapAndTheRebuildStillPlansIt()
    {
        var world = MakeWorld();
        world.Prefabs.Add(Poi(0, 0));
        Export(world);
        File.WriteAllText(Path.Combine(Folder, WorldFiles.Prefabs), "<prefabs><decoration name=");

        var changes = Changes(world);
        Assert.True(changes.SetEquals(AllChunks()));
        var area = GameLinkRebuild.ExportArea(Folder, world, Library, new GameLinkPlayer(0, 0, 0), changes);
        Assert.Equal(64, area.Summary.ChunkCount);
    }
}
