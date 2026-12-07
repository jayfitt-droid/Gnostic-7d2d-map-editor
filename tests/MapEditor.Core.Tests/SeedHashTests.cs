using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class SeedHashTests
{
    [Theory]
    [InlineData(1, 2, 3, 1046159132)]
    [InlineData(-1, -2, -3, 963854561)]
    public void Three_inputs_match_the_original_hash(int seed, int a, int b, int expected) =>
        Assert.Equal(expected, SeedHash.Mix(seed, a, b));

    [Theory]
    [InlineData(1, 2, 3, 4, 1097953323)]
    [InlineData(int.MinValue, int.MaxValue, -3, -4, 1812581906)]
    public void Four_inputs_match_the_original_hash(int seed, int a, int b, int c, int expected) =>
        Assert.Equal(expected, SeedHash.Mix(seed, a, b, c));
}
