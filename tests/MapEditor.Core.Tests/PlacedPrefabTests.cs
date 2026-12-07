using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class PlacedPrefabTests
{
    [Theory]
    [InlineData(2, 2, 2)]
    [InlineData(2, 1, 1)]
    [InlineData(1, 2, 1)]
    [InlineData(0, 1, 0)]
    public void Each_record_takes_the_first_unused_match(int matches, int records, int removed)
    {
        var unrelated = new PrefabInstance { Name = "other", Position = new(1, 2, 3), Rotation = 1 };
        var higher = new PrefabInstance { Name = "bridge", Position = new(1, 3, 3), Rotation = 1 };
        var rotated = new PrefabInstance { Name = "bridge", Position = new(1, 2, 3), Rotation = 2 };
        var identical = Enumerable.Range(0, matches).Select(_ =>
            new PrefabInstance { Name = "bridge", Position = new(1, 2, 3), Rotation = 1 }).ToArray();
        List<PrefabInstance> prefabs = [unrelated, .. identical, higher, rotated];
        var wanted = Enumerable.Range(0, records).Select(_ =>
            new PlacedPrefab { Name = "BRIDGE", X = 1, Y = 2, Z = 3, Rotation = -3 }).ToArray();

        PlacedPrefab.RemoveMatches(prefabs, wanted);

        PrefabInstance[] expected = [unrelated, .. identical.Skip(removed), higher, rotated];
        Assert.Equal(expected, prefabs);
    }
}
