using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using Footprint = MapEditor.Core.GameLink.GameLinkRebuildArea.Footprint;

namespace MapEditor.Core.Tests;

public class GameLinkRebuildTests : IDisposable
{
    private const string Id = "0123456789abcdef";
    private const string World = "Test World";
    private const string Save = "Test Save";
    private static readonly Footprint Bounds = new(-1024, -1024, 1024, 1024);
    internal static readonly GameLinkStatus Ready = new(World, true, GameLinkState.Ready, "1.2.0", new(-0.25f, 21, 0))
    {
        Save = Save,
    };
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-gamelink-rebuild-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void GrowKeepsPoisWholeAndDropsChunksOutsideTheWorld()
    {
        var keys = GameLinkRebuildArea.Grow([(-1, -1), (-1, 0), (0, -1), (0, 0), (64, 0), (0, -65)], Bounds,
        [
            new(12, 4, 32, 16),    // Crosses the first chunks' edge.
            new(-10, -10, -1, -1), // Already inside.
            new(31, 4, 44, 15),    // Shares a chunk with the first POI.
            new(48, 4, 64, 16),    // Outside, with no shared chunks.
        ]);
        Assert.True(keys.SetEquals([(-1, -1), (-1, 0), (0, -1), (0, 0), (1, 0), (2, 0)]));
    }

    [Fact]
    public void DecorationBlocksAreTheBlocksOfTheChunksInTheGamesOrder()
    {
        // A decoration block is 128 m: 8 by 8 chunks. Chunk -1 is in block -1, chunk 8 in block 1.
        var blocks = GameLinkRebuildArea.DecorationBlocks([(8, 0), (7, 7), (0, 0), (-1, 0), (-8, -1), (-9, 0), (9, 1), (0, -8)]);
        Assert.Equal([(-1, -1), (0, -1), (-2, 0), (-1, 0), (0, 0), (1, 0)], blocks);
    }

    [Fact]
    public void GrowClipsAPoiToTheWorld()
    {
        var keys = GameLinkRebuildArea.Grow([(-64, 63)], Bounds, [new(-1060, 1000, -1000, 1040)]);
        Assert.True(keys.SetEquals([(-64, 62), (-64, 63), (-63, 62), (-63, 63)]));
    }

    [Fact]
    public void OverlapTellsWhetherAVolumeLiesWhollyPartlyOrNotInTheChunks()
    {
        var chunks = new HashSet<(int X, int Z)> { (-1, -1), (-1, 0), (0, -1), (0, 0), (1, 0) };
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.Whole, GameLinkRebuildArea.Overlap(new(-16, -16, 16, 16), chunks));
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.Whole, GameLinkRebuildArea.Overlap(new(20, 2, 30, 9), chunks));
        // The upper bounds are exclusive: block 32 is in chunk 2, which is not in the set.
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.Part, GameLinkRebuildArea.Overlap(new(20, 2, 33, 9), chunks));
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.Part, GameLinkRebuildArea.Overlap(new(-20, -20, -10, -10), chunks));
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.None, GameLinkRebuildArea.Overlap(new(32, 0, 48, 16), chunks));
        Assert.Equal(GameLinkRebuildArea.ChunkOverlap.None, GameLinkRebuildArea.Overlap(new(4, 4, 4, 8), chunks));
    }

    [Theory]
    // Wholly in the chunks: removed, also when a new POI has a volume with the same bounds.
    [InlineData(20, 30, false, false, true)]
    [InlineData(20, 30, false, true, true)]
    [InlineData(20, 30, true, true, true)]
    // Partly in: a sleeper or trigger volume only when no POI has it, a wall volume never.
    [InlineData(20, 40, false, false, true)]
    [InlineData(20, 40, false, true, false)]
    [InlineData(20, 40, true, false, false)]
    // Not in: never.
    [InlineData(40, 50, false, false, false)]
    public void RebuildRemovesVolumesInTheChunks(int minX, int maxX, bool isWall, bool hasOwner, bool removed)
    {
        var chunks = new HashSet<(int X, int Z)> { (0, 0), (1, 0) };
        bool asked = false;
        Assert.Equal(removed, GameLinkRebuildArea.RemovesVolume(new(minX, 2, maxX, 9), chunks, isWall, () =>
        {
            asked = true;
            return hasOwner;
        }));
        // The game searches its POIs for the owner, so this happens only for a sleeper or trigger volume partly in the chunks.
        Assert.Equal(maxX == 40 && !isWall, asked);
    }

    [Fact]
    public void SummaryCountsSeparateAreasAndMeasuresTheFarthest()
    {
        // Chunks that touch at a corner are one area. The farthest area's nearest corner is block (-304, -304).
        var summary = GameLinkRebuildArea.Summarize([(0, 0), (1, 1), (10, 0), (-20, -20)], 8, 8, Bounds);
        Assert.Equal((4, 3), (summary.ChunkCount, summary.AreaCount));
        Assert.Equal((int)Math.Ceiling(Math.Sqrt(2) * 312), summary.FarthestMetres);

        var around = GameLinkRebuildArea.Summarize([(0, 0), (1, 0)], 8, 8, Bounds);
        Assert.Equal((2, 1, 0), (around.ChunkCount, around.AreaCount, around.FarthestMetres));
        Assert.Equal(16384, around.MapChunkCount);
        Assert.False(around.IsMostOfMap);
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public void SummaryFlagsMostOfTheMapAboveHalfItsChunks(int count, bool most)
    {
        var chunks = Enumerable.Range(0, count).Select(i => (i % 4, i / 4)).ToArray();
        var summary = GameLinkRebuildArea.Summarize(chunks, 0, 0, new Footprint(0, 0, 64, 64));
        Assert.Equal(16, summary.MapChunkCount);
        Assert.Equal(most, summary.IsMostOfMap);
    }

    [Fact]
    public void ChunkRowsRoundTripAsRuns()
    {
        var chunks = new HashSet<(int X, int Z)> { (-3, -1), (-2, -1), (-1, -1), (5, -1), (0, 4), (4096, 4096) };
        var text = new StringWriter();
        GameLinkRebuildArea.WriteRows(text, chunks);
        Assert.Equal("-1 -3+3 5+1\n4 0+1\n4096 4096+1\n", text.ToString().ReplaceLineEndings("\n"));

        Assert.True(GameLinkRebuildArea.TryReadRows(new StringReader(text.ToString()), 6, out var read));
        Assert.True(read.SetEquals(chunks));
    }

    [Theory]
    [InlineData("1 0+2", 3)]          // Fewer chunks than the count.
    [InlineData("1 0+2\n2 0+2", 3)]   // More.
    [InlineData("2 0+1\n1 0+1", 2)]   // Rows out of order.
    [InlineData("1 0+1\n1 2+1", 2)]   // A row twice.
    [InlineData("1 2+1 0+1", 2)]      // Runs out of order.
    [InlineData("1 0+2 1+1", 3)]      // Runs that overlap.
    [InlineData("1 0+1 1+1", 2)]      // Runs that touch.
    [InlineData("1 0+0", 0)]
    [InlineData("1", 0)]
    [InlineData("1 0+01", 1)]
    [InlineData("01 0+1", 1)]
    [InlineData("+1 0+1", 1)]
    [InlineData("1 0+1 ", 1)]
    [InlineData("1 4096+2", 2)]       // Past the largest chunk coordinate.
    [InlineData("-4097 0+1", 1)]
    [InlineData("1 0+1\n\n", 1)]      // An empty line.
    public void ChunkRowsRejectAnythingButTheExactForm(string rows, int count) =>
        Assert.False(GameLinkRebuildArea.TryReadRows(new StringReader(rows), count, out _));

    [Fact]
    public void ChunkRowsRefuseMoreChunksThanTheLargestMap()
    {
        var (count, rows) = TooManyChunks();
        Assert.False(GameLinkRebuildArea.TryReadRows(new StringReader(rows), count, out var chunks));
        Assert.Empty(chunks);
    }

    [Fact]
    public void ExportAreaGrowsTheChangesByTheOnDiskAndEditedPrefabLists()
    {
        var world = new World { Name = World, Size = 128, Height = new Grid<ushort>(128, 128) };
        world.Prefabs.Add(new() { Name = "poi", Position = new(31, 20, 4) });
        var library = PrefabLibrary.Of([new("poi", "", new(20, 8, 10), 0, 0, 0, [], null)]);
        var player = new GameLinkPlayer(0, 0, 0);

        var firstExport = GameLinkRebuild.ExportArea(_dir, world, library, player, [(0, 0), (40, 0)]);
        Assert.True(firstExport.Chunks.SetEquals([(0, 0)]));

        WorldXml.WritePrefabs(Path.Combine(_dir, WorldFiles.Prefabs), [new() { Name = "poi", Position = new(12, 20, 4) }]);
        var reexport = GameLinkRebuild.ExportArea(_dir, world, library, player, [(0, 0)]);
        Assert.True(reexport.Chunks.SetEquals([(0, 0), (1, 0), (2, 0), (3, 0)]));
        Assert.Equal((4, 1, 0), (reexport.Summary.ChunkCount, reexport.Summary.AreaCount, reexport.Summary.FarthestMetres));

        var kept = GameLinkRebuild.ExportArea(_dir, world, library, player, [(-4, 0)],
            [new() { Name = "poi", Position = new(-64, 20, 4) }]);
        Assert.True(kept.Chunks.SetEquals([(-4, 0), (-3, 0)]));
    }

    [Theory]
    [InlineData(0, -7, 49)]
    [InlineData(1, 2, 40)]
    [InlineData(2, -7, 49)]
    [InlineData(3, 2, 40)]
    public void PrefabFootprintsUseTheCornerAndRotatedSize(int rotation, int maxX, int maxZ)
    {
        var prefab = new PrefabInstance { Name = "poi", Position = new(-20, 6, 27), Rotation = rotation };
        var info = new PrefabInfo("poi", "", new(13, 4, 22), 0, 0, 0, [], null);
        var footprint = GameLinkRebuild.PrefabFootprint(prefab, info);

        Assert.Equal((-20, 27, maxX, maxZ), (footprint.MinX, footprint.MinZ, footprint.MaxX, footprint.MaxZ));
    }

    [Fact]
    public void MissingPrefabUsesOneBlockAtItsCorner()
    {
        var prefab = new PrefabInstance { Name = "unknown", Position = new(-1, 6, 31), Rotation = 3 };
        var footprint = GameLinkRebuild.PrefabFootprint(prefab, PrefabLibrary.Empty.Find(prefab.Name));

        Assert.Equal((-1, 31, 0, 32), (footprint.MinX, footprint.MinZ, footprint.MaxX, footprint.MaxZ));
    }

    [Theory]
    [InlineData(119, null)]
    [InlineData(120, "expired")]
    public void TheRequestKeepsTheExactSavePositionAndChunksAndIsUsedOnce(int age, string? error)
    {
        string world = new string('\u754C', 140) + " Test World";
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        // A whole 10 km map, with one chunk missing in each row.
        var chunks = Enumerable.Range(-320, 640).SelectMany(z => Enumerable.Range(-320, 640)
            .Where(x => x != z).Select(x => (x, z))).ToHashSet();
        string id = new GameLinkRebuildRequest(world, Save, -8.875f, 16.25f, chunks).Write(_dir, now);
        string path = GameLinkRebuildRequest.RequestPath(_dir, id);
        Assert.True(new FileInfo(path).Length < 32 << 10);
        Assert.Equal(error, GameLinkRebuildRequest.Take(_dir, id, now.AddSeconds(age), out var request));
        if (error is null)
        {
            Assert.NotNull(request);
            Assert.Equal((world, Save, -8.875f, 16.25f), (request.World, request.Save, request.X, request.Z));
            Assert.True(chunks.SetEquals(request.Chunks));
        }
        else
            Assert.Null(request);
        Assert.False(File.Exists(path));
        Assert.Equal("bad_request", GameLinkRebuildRequest.Take(_dir, id, now, out _));
    }

    [Fact]
    public void ARequestNeedsChunksWithinTheLimits()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        Assert.Throws<ArgumentException>(() =>
            new GameLinkRebuildRequest(World, Save, 0, 0, []).Write(_dir, now));
        Assert.Throws<ArgumentException>(() =>
            new GameLinkRebuildRequest(World, Save, 0, 0, [(0, 4097)]).Write(_dir, now));
    }

    [Theory]
    [InlineData("NaN 1", "1", "1 0+1")]
    [InlineData("1 Infinity", "1", "1 0+1")]
    [InlineData("1 1 128", "1", "1 0+1")] // The radius form from before #311.
    [InlineData("1 1", "0", "")]
    [InlineData("1 1", "2", "1 0+1")]
    [InlineData("1 1", "1", "1 0+1 extra")]
    [InlineData("1 1", "1", "")]
    public void InvalidRequestFileIsRejectedAndConsumed(string position, string count, string rows)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        string id = GameLinkProtocol.CreateOperationId();
        string path = GameLinkRebuildRequest.RequestPath(_dir, id);
        File.WriteAllLines(path, ["1800000120", World, Save, position, count, .. rows.Length == 0 ? Array.Empty<string>() : [rows]]);
        Assert.Equal("bad_request", GameLinkRebuildRequest.Take(_dir, id, now, out var request));
        Assert.Null(request);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ARequestWithTooManyChunksIsRefusedAndAnExpiredOneIsNotRead()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        string id = GameLinkProtocol.CreateOperationId();
        string path = GameLinkRebuildRequest.RequestPath(_dir, id);
        var (count, rows) = TooManyChunks();
        File.WriteAllText(path, string.Join("\n", "1800000120", World, Save, "1 1", count.ToString(), rows));
        Assert.Equal("bad_request", GameLinkRebuildRequest.Take(_dir, id, now, out var request));
        Assert.Null(request);

        // The chunk list of an expired request is not read.
        File.WriteAllLines(path, ["1799999990", World, Save, "1 1", "1", "not a row"]);
        Assert.Equal("expired", GameLinkRebuildRequest.Take(_dir, id, now, out request));
        Assert.Null(request);
    }

    [Fact]
    public void TheChunkLimitCoversTheLargestMap()
    {
        int half = ProjectStore.MaxWorldSize / 2;
        // Edges off the chunk boundaries add a chunk on each axis.
        Assert.True(GameLinkRebuildArea.ChunkCount(new Footprint(-half + 8, -half + 8, half + 8, half + 8)) <=
            GameLinkRebuildArea.MaxChunkCount);
        Assert.True(half / GameLinkRebuildArea.ChunkSize < GameLinkRebuildArea.MaxChunkCoordinate);
    }

    /// <summary>Rows that add up to more chunks than <see cref="GameLinkRebuildArea.MaxChunkCount"/>, with their count.</summary>
    internal static (int Count, string Rows) TooManyChunks()
    {
        const int width = 2 * GameLinkRebuildArea.MaxChunkCoordinate + 1;
        int rows = GameLinkRebuildArea.MaxChunkCount / width + 1;
        return (rows * width, string.Join("\n", Enumerable.Range(0, rows).Select(z => $"{z} {-GameLinkRebuildArea.MaxChunkCoordinate}+{width}")));
    }

    [Fact]
    public void RebuildRequiresAGameFolderAndReadyHostInTheExportedWorld()
    {
        string config = Path.Combine(_dir, "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "");
        var install = GameInstall.Open(_dir);
        string folder = Path.Combine(install.UserData.GeneratedWorldsDir, World);
        Assert.StartsWith("Set the game folder", GameLinkRebuild.UnavailableReason(folder, null, Ready));
        Assert.StartsWith("Export to a world folder", GameLinkRebuild.UnavailableReason(Path.Combine(_dir, World), install, Ready));
        Assert.StartsWith("Start the game with", GameLinkRebuild.UnavailableReason(folder, install, null));
        Assert.StartsWith("Start the game with",
            GameLinkRebuild.UnavailableReason(folder, install, null, statusError: GameLinkError.Unavailable));
        Assert.Contains("Install GnosticGameLink-1.6.0.zip",
            GameLinkRebuild.UnavailableReason(folder, install, null, statusError: GameLinkError.UnsupportedProtocol));
        Assert.Contains("restart the game",
            GameLinkRebuild.UnavailableReason(folder, install, null, statusError: GameLinkError.InvalidToken));
        Assert.StartsWith("Enter a save", Reason(Ready with { State = GameLinkState.Menu, Player = null }));
        Assert.StartsWith("Enter a save", Reason(Ready with { Save = "" }));
        Assert.StartsWith("The current save uses a different world", Reason(Ready with { World = "Other World" }));
        Assert.StartsWith("Host the save", Reason(Ready with { Hosting = false }));
        Assert.StartsWith("Host the save", Reason(Ready with { State = GameLinkState.Remote, Hosting = false }));
        Assert.StartsWith("All other players", Reason(Ready with { OtherPlayers = true }));
        Assert.StartsWith("Wait for the current Game Link", Reason(Ready with { Operation = new(Id, "open", "opening", "") }));
        Assert.Null(Reason(Ready));
        Assert.StartsWith("There are no map changes",
            GameLinkRebuild.UnavailableReason(folder, install, Ready, folder, exportHasChanges: false));
        Assert.Null(GameLinkRebuild.UnavailableReason(folder, install, Ready, folder, exportHasChanges: true));
        Assert.Null(GameLinkRebuild.UnavailableReason(folder, install, Ready, folder, exportHasChanges: null));
        Assert.Null(GameLinkRebuild.UnavailableReason(folder, install, Ready,
            Path.Combine(install.WorldsDir, World), exportHasChanges: false));
        // Earlier exports to the folder left chunks to rebuild (#311).
        Assert.Null(GameLinkRebuild.UnavailableReason(folder, install, Ready, folder, exportHasChanges: false,
            hasPending: f => WorldFiles.SameFolder(f, folder)));
        Assert.StartsWith("There are no map changes", GameLinkRebuild.UnavailableReason(folder, install, Ready, folder,
            exportHasChanges: false, hasPending: _ => false));

        string? Reason(GameLinkStatus status) => GameLinkRebuild.UnavailableReason(folder, install, status);
    }

    [Theory]
    [InlineData(null, true, AfterExportAction.Playtest)]
    [InlineData(null, false, AfterExportAction.None)]
    [InlineData(null, null, AfterExportAction.None)]
    [InlineData(AfterExportAction.None, true, AfterExportAction.None)]
    [InlineData(AfterExportAction.Rebuild, false, AfterExportAction.Rebuild)]
    [InlineData(AfterExportAction.NewPlaytest, false, AfterExportAction.NewPlaytest)]
    [InlineData((AfterExportAction)4, true, AfterExportAction.Playtest)]
    public void MigratesTheOldExportPreference(AfterExportAction? choice, bool? legacy, AfterExportAction expected) =>
        Assert.Equal(expected, GameLinkRebuild.ExportPreference(choice, legacy));

    [Fact]
    public void TheExportPreferenceKeepsItsStoredNumbers() =>
        Assert.Equal([0, 1, 2, 3], Enum.GetValues<AfterExportAction>().Select(action => (int)action));

    [Fact]
    public void WaitsForTheExactRebuildToFinishInTheSameSave()
    {
        var leaving = Ready with { Operation = new(Id, "leave", "leaving", "") };
        Assert.Equal(GameLinkWaitState.Waiting, Wait(leaving).State);
        var rebuilding = Ready with { Operation = new(Id, "rebuild", "rebuilding", "") };
        Assert.Equal(GameLinkWaitState.Waiting, Wait(rebuilding).State);
        var complete = Ready with { Operation = new(Id, "rebuild", "done", "") { Chunks = 289 } };
        Assert.Equal(GameLinkWaitState.Waiting, Wait(complete with { Save = "Other Save" }).State);
        Assert.Equal(GameLinkWaitState.Waiting, Wait(complete with { State = GameLinkState.Loading }).State);
        Assert.Equal(GameLinkWaitState.Rebuilt, Wait(complete).State);
        Assert.Equal(289, Wait(complete).Chunks);
        Assert.Equal(new(GameLinkWaitState.Failed, "reset_failed"),
            Wait(Ready with { Operation = new(Id, "rebuild", "failed", "reset_failed") }));
        Assert.Equal(new(GameLinkWaitState.Blocked, "older_version"),
            Wait(Ready with { Operation = new(Id, "rebuild", "blocked", "older_version") }));
        Assert.Equal(GameLinkWaitState.TimedOut, GameLinkRebuild.Wait(null, World, Save, Id, true).State);

        static GameLinkWaitResult Wait(GameLinkStatus status) => GameLinkRebuild.Wait(status, World, Save, Id, false);
    }

    [Fact]
    public void RebuildGivesEachStepFiveMinutes()
    {
        var timeout = new GameLinkMenuTimeout();
        timeout.Enter(GameLinkMenuTimeout.Step.Backup, 0f);
        Assert.False(timeout.Expired(299f));
        Assert.True(timeout.Expired(300f));

        timeout.Enter(GameLinkMenuTimeout.Step.OpenPage, 299f);
        timeout.Enter(GameLinkMenuTimeout.Step.SelectTarget, 300f);
        timeout.Enter(GameLinkMenuTimeout.Step.PressStart, 301f);
        timeout.Enter(GameLinkMenuTimeout.Step.WaitForSave, 302f);
        Assert.False(timeout.Expired(598f));
        Assert.True(timeout.Expired(599f));

        timeout.Enter(GameLinkMenuTimeout.Step.WaitForReturn, 598f);
        Assert.False(timeout.Expired(897f));
        Assert.True(timeout.Expired(898f));
    }

    [Fact]
    public void EditorWaitCoversTheWholeRebuild() =>
        Assert.True(GameLinkRebuild.WaitTimeout > TimeSpan.FromMinutes(15));

    [Fact]
    public void LeaveAndOpenEachKeepOneFiveMinuteLimit()
    {
        var timeout = new GameLinkMenuTimeout();
        timeout.Enter(GameLinkMenuTimeout.Step.Disconnect, 20f);
        timeout.Enter(GameLinkMenuTimeout.Step.WaitForMenu, 21f);
        Assert.False(timeout.Expired(319f));
        Assert.True(timeout.Expired(320f));

        timeout.Enter(GameLinkMenuTimeout.Step.OpenPage, 321f);
        timeout.Enter(GameLinkMenuTimeout.Step.SelectTarget, 322f);
        timeout.Enter(GameLinkMenuTimeout.Step.PressStart, 323f);
        timeout.Enter(GameLinkMenuTimeout.Step.WaitForSave, 324f);
        Assert.False(timeout.Expired(620f));
        Assert.True(timeout.Expired(621f));
    }

    [Fact]
    public void ReportsTheBackupAndAFailedBackup()
    {
        const string backup = @"C:\Backups\Test World\Test Save 2026-11-29 142530";
        var complete = Ready with { Operation = new(Id, "rebuild", "done", "") { Chunks = 289, Backup = backup } };
        Assert.Equal(new(GameLinkWaitState.Rebuilt) { Chunks = 289, Backup = backup }, Wait(complete));
        Assert.Equal(new(GameLinkWaitState.Failed, "reset_failed") { Backup = backup },
            Wait(Ready with { Operation = new(Id, "rebuild", "failed", "reset_failed") { Backup = backup } }));
        var menu = Ready with { State = GameLinkState.Menu, Player = null, Save = "" };
        Assert.Equal(new(GameLinkWaitState.Failed, "backup_failed"),
            Wait(menu with { Operation = new(Id, "rebuild", "failed", "backup_failed") }));

        static GameLinkWaitResult Wait(GameLinkStatus status) => GameLinkRebuild.Wait(status, World, Save, Id, false);
    }

    [Fact]
    public void WarnsAboutThePlaytestSaveWithRebuildAsTheDefault()
    {
        var status = Ready with { Save = "test world playtest" };

        var warning = GameLinkRebuild.Warning(status, new(289, 1, 0, 16384), 3, @"C:\User Data\");

        Assert.False(warning.CancelIsDefault);
        Assert.Empty(warning.Cautions);
        Assert.Equal("Rebuild 289 chunks?", warning.Heading);
        Assert.Equal("test world playtest", warning.SaveName);
        Assert.Equal("1 area around the player", warning.Where);
        Assert.Equal("Player buildings, loot, bedrolls and land claims will be lost.", warning.Lost);
        Assert.Equal("Vehicles and dropped backpacks may also be removed.", warning.MayBeRemoved);
        Assert.Equal("POIs reset, including their sleeping enemies.", warning.PoiReset);
        Assert.Equal("Trees and rocks regenerate as they would in a new save.", warning.TreesAndRocksReset);
        Assert.Equal("All other chunks stay unchanged.", warning.Unchanged);
        Assert.Equal("Game Link backs up the save before rebuilding.", warning.Backup);
        Assert.Equal([
            "The game saves 'test world playtest', goes to the main menu, and loads the same save again.",
            "The rebuilt chunks are the chunks that your map changes touch since the last rebuild, and all of each " +
            "point of interest on them. The game makes them again from the exported world files.",
            @"Backups are in C:\User Data\GnosticGameLink\Backups\Test World.",
        ], warning.Details);
    }

    [Theory]
    [InlineData("1.6.0", 1, 1, "It keeps only the last backup of each save.")]
    [InlineData("1.6.0", 10, 10, "It keeps the last 10 backups of each save.")]
    [InlineData("1.6.0", 0, 3, "It keeps the last 3 backups of each save.")]
    [InlineData("1.6.0", 99, 10, "It keeps the last 10 backups of each save.")]
    [InlineData("1.5.0", 1, 3, "It keeps the last 3 backups of each save.")]
    [InlineData("1.5.0", 10, 3, "It keeps the last 3 backups of each save.")]
    public void SaysTheNumberOfBackupsThatTheRunningModKeeps(string mod, int setting, int kept, string text)
    {
        var warning = GameLinkRebuild.Warning(Ready with { ModVersion = mod }, new(1, 1, 0, 16384), setting, @"C:\Link");

        Assert.Equal("Game Link backs up the save before rebuilding.", warning.Backup);
        Assert.Equal(text, warning.BackupRetentionPrefix + warning.BackupRetentionEmphasis + warning.BackupRetentionSuffix);
        Assert.Equal(kept == 1 ? "last backup" : $"last {kept} backups", warning.BackupRetentionEmphasis);
        Assert.Equal(kept, warning.BackupsKept);
    }

    [Fact]
    public void WarnsMoreAboutAnotherSaveWithCancelAsTheDefault()
    {
        var warning = GameLinkRebuild.Warning(Ready, new(1000, 3, 1250, 16384), 3, @"C:\Link");

        Assert.True(warning.CancelIsDefault);
        Assert.Equal("'Test Save' is not the playtest save. ITS BASES AND LOOT WILL BE LOST!",
            Assert.Single(warning.Cautions));
        Assert.Equal($"Rebuild {1000:N0} chunks?", warning.Heading);
        Assert.Equal("Test Save", warning.SaveName);
        Assert.Equal($"3 areas, the farthest {1250:N0} m from the player", warning.Where);
    }

    [Theory]
    [InlineData(8192, false)]
    [InlineData(8193, true)]
    public void SaysWhenItRebuildsMostOfTheMap(int count, bool most)
    {
        var status = Ready with { Save = "test world playtest" };

        var warning = GameLinkRebuild.Warning(status, new(count, 1, 40, 16384), 3, @"C:\Link");

        Assert.Equal(most, warning.CancelIsDefault);
        if (most)
            Assert.Equal($"This rebuilds most of the map: {count:N0} of its {16384:N0} chunks.", Assert.Single(warning.Cautions));
        else
            Assert.Empty(warning.Cautions);
        Assert.Equal("1 area, 40 m from the player", warning.Where);
    }

    [Fact]
    public void ShowsBothCautionsInOrderAndCopiesTheWholeWarning()
    {
        var warning = GameLinkRebuild.Warning(Ready, new(9000, 2, 678, 16384), 3, @"C:\Link");

        Assert.True(warning.CancelIsDefault);
        Assert.Equal([
            $"This rebuilds most of the map: {9000:N0} of its {16384:N0} chunks.",
            "'Test Save' is not the playtest save. ITS BASES AND LOOT WILL BE LOST!",
        ], warning.Cautions);
        Assert.Equal([
            $"Rebuild {9000:N0} chunks?\nTest Save\n2 areas, the farthest 678 m from the player",
            $"This rebuilds most of the map: {9000:N0} of its {16384:N0} chunks.",
            "'Test Save' is not the playtest save. ITS BASES AND LOOT WILL BE LOST!",
            "In the rebuilt chunks\n" +
                "Player buildings, loot, bedrolls and land claims will be lost.\n" +
                "Vehicles and dropped backpacks may also be removed.\n" +
                "POIs reset, including their sleeping enemies.\n" +
                "Trees and rocks regenerate as they would in a new save.\n" +
                "All other chunks stay unchanged.",
            "Automatic backup\nGame Link backs up the save before rebuilding.\nIt keeps the last 3 backups of each save.",
            "Details\nThe game saves 'Test Save', goes to the main menu, and loads the same save again.\n" +
                "The rebuilt chunks are the chunks that your map changes touch since the last rebuild, and all of each " +
                "point of interest on them. The game makes them again from the exported world files.\n" +
                @"Backups are in C:\Link\GnosticGameLink\Backups\Test World.",
        ], warning.ToText().Split("\n\n"));
    }

    [Fact]
    public void SaysOneChunkInTheSingular()
    {
        var status = Ready with { Save = "test world playtest" };

        var warning = GameLinkRebuild.Warning(status, new(1, 1, 0, 16384), 3, @"C:\Link");

        Assert.Equal("Rebuild 1 chunk?", warning.Heading);
    }
}
