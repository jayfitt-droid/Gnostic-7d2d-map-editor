using MapEditor.Core.GameLink;
using Footprint = MapEditor.Core.GameLink.GameLinkRebuildArea.Footprint;

namespace MapEditor.Core.Tests;

public sealed class GameLinkRebuildPendingTests : IDisposable
{
    private readonly string _root = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
    private string Export => Path.Combine(_root, "worlds", "Test World");
    private string StoreFolder => Path.Combine(_root, "rebuild-pending");
    private GameLinkRebuildPending Store => new(StoreFolder);

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string ListFile() => Assert.Single(Directory.GetFiles(StoreFolder));

    [Fact]
    public void AddReadAndRemoveRoundTrip()
    {
        Assert.True(Store.Read(Export).IsEmpty);
        Store.Remove(Export, [(1, 1)]);

        Store.Add(Export, [(-3, 2), (-2, 2), (5, -7)]);
        Assert.Equal((40, 40), Assert.Single(Store.Add(Export, [(-2, 2), (40, 40), (40, 40)])));
        var pending = Store.Read(Export);
        Assert.False(pending.WholeMap);
        Assert.True(pending.Chunks.ToHashSet().SetEquals([(-3, 2), (-2, 2), (5, -7), (40, 40)]));

        Store.Remove(Export, [(-3, 2), (-2, 2), (5, -7), (40, 40), (0, 0)]);
        Assert.True(Store.Read(Export).IsEmpty);
        Assert.Empty(Directory.GetFiles(StoreFolder));
    }

    [Fact]
    public void ARebuildKeepsTheChunksThatAnExportAddedDuringIt()
    {
        Store.Add(Export, [(1, 1), (2, 1)]);
        IReadOnlyCollection<(int X, int Z)> sent = [(1, 1), (2, 1), (3, 1)];
        Store.Add(Export, [(2, 1), (9, 9)]);

        Store.Remove(Export, sent);

        Assert.True(Store.Read(Export).Chunks.ToHashSet().SetEquals([(9, 9)]));
    }

    [Fact]
    public void EachExportFolderHasItsOwnList()
    {
        Store.Add(Export, [(1, 1)]);
        string other = Path.Combine(_root, "worlds", "Other World");

        Assert.True(Store.Read(other).IsEmpty);
        Assert.False(Store.Read(Export.ToUpperInvariant() + Path.DirectorySeparatorChar).IsEmpty);
    }

    [Fact]
    public void ADamagedListMeansTheWholeMap()
    {
        Store.Add(Export, [(1, 1), (2, 1)]);
        string file = ListFile();
        File.WriteAllText(file, File.ReadAllText(file).Replace("1+2", "1+3"));

        var pending = Store.Read(Export);
        Assert.True(pending.WholeMap);
        Assert.False(pending.IsEmpty);
        Assert.Equal(16, pending.In(new Footprint(-32, -32, 32, 32)).Count());

        // Later exports can't make the list whole again. The rebuild of the whole map drops it.
        Assert.Empty(Store.Add(Export, [(0, 0)]));
        Assert.True(Store.Read(Export).WholeMap);
        Store.Remove(Export, [(0, 0)]);
        Assert.True(Store.Read(Export).IsEmpty);
    }

    [Fact]
    public void AListWithMoreChunksThanTheLargestMapIsDamaged()
    {
        Store.Add(Export, [(1, 1)]);
        var (count, rows) = GameLinkRebuildTests.TooManyChunks();
        File.WriteAllText(ListFile(), $"gnostic-rebuild-pending 1\n{count}\n{rows}");

        Assert.True(Store.Read(Export).WholeMap);
    }

    [Fact]
    public void AListThatCantBeReadOrWrittenIsReported()
    {
        Store.Add(Export, [(1, 1)]);
        using (new FileStream(ListFile(), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => Store.Add(Export, [(2, 2)]));
            Assert.ThrowsAny<IOException>(() => Store.Remove(Export, [(1, 1)]));
            Assert.True(Store.Read(Export).WholeMap);
        }

        Assert.True(Store.Read(Export).Chunks.ToHashSet().SetEquals([(1, 1)]));
    }
}
