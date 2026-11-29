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

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static World MakeWorld()
    {
        var world = new World { Name = "Test World", Size = Size, Height = new Grid<ushort>(Size, Size) };
        Array.Fill(world.Height.Data, World.MetresToHeight(40));
        world.Roads = new Grid<byte>(Size, Size);
        world.Water = new Grid<byte>(Size, Size);
        world.Radiation = new Grid<byte>(32, 32);
        world.Biomes = new IndexedLayer(new Grid<byte>(32, 32), [0x004000, 0xC0C0C0]);
        world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        return world;
    }

    private static PrefabInstance Poi(int x, int z, int rotation = 0) =>
        new() { Name = "poi", Position = new(x, 37, z), Rotation = rotation };

    private void Export(World world) =>
        WorldWriter.Write(world, Folder, new WorldWriteOptions { Overwrite = true, Prefabs = Library });

    private HashSet<(int X, int Z)> Changes(World world, bool hasSaves = false) =>
        GameLinkMapChanges.Find(Folder, world, Library, hasSaves);

    private static (int X, int Z)[] AllChunks() =>
        [.. Enumerable.Range(-4, 8).SelectMany(z => Enumerable.Range(-4, 8).Select(x => (x, z)))];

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
    public void AFolderWithNoEarlierExportChangesNothingUnlessTheGameHasSavesOfIt()
    {
        var world = MakeWorld();

        Assert.Empty(Changes(world));
        Assert.True(Changes(world, hasSaves: true).SetEquals(AllChunks()));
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
}
