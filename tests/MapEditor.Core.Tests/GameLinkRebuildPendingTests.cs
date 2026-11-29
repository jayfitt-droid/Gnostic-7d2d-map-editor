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

    [Fact]
    public void AddReadAndClearRoundTrip()
    {
        Assert.True(Store.Read(Export).IsEmpty);

        Store.Add(Export, [(-3, 2), (-2, 2), (5, -7)]);
        Store.Add(Export, [(-2, 2), (40, 40)]);
        var pending = Store.Read(Export);
        Assert.False(pending.WholeMap);
        Assert.True(pending.Chunks.ToHashSet().SetEquals([(-3, 2), (-2, 2), (5, -7), (40, 40)]));

        Store.Clear(Export);
        Assert.True(Store.Read(Export).IsEmpty);
        Store.Clear(Export);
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
        string file = Assert.Single(Directory.GetFiles(StoreFolder));
        File.WriteAllText(file, File.ReadAllText(file).Replace("1+2", "1+3"));

        var pending = Store.Read(Export);
        Assert.True(pending.WholeMap);
        Assert.False(pending.IsEmpty);
        Assert.Equal(16, pending.In(new Footprint(-32, -32, 32, 32)).Count());

        // Later exports can't make the list whole again: only a rebuild that finishes clears it.
        Store.Add(Export, [(0, 0)]);
        Assert.True(Store.Read(Export).WholeMap);
        Store.Clear(Export);
        Assert.True(Store.Read(Export).IsEmpty);
    }
}
