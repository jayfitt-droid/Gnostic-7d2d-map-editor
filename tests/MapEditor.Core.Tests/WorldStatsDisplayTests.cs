using System.Globalization;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class WorldStatsDisplayTests
{
    private static WorldStatistics Example() => new(
        "example", 8192, 2, 180.8f, 34, 66,
        new Dictionary<string, double> { ["Desert"] = 25, ["Snow"] = 75 },
        0, 21.626, 12, 12,
        new Dictionary<int, int> { [0] = 2, [4] = 4 }, 6,
        new Dictionary<string, int> { ["Desert"] = 3, ["Unknown"] = 9 },
        0, 0, 0, 0, null, [], []);

    [Fact]
    public void Biome_rows_keep_Pois_in_biomes_without_land()
    {
        Assert.Equal<WorldStatsDisplay.BiomeRow>(
            [new("Snow", 75, 0), new("Desert", 25, 3), new("Unknown", 0, 9)],
            WorldStatsDisplay.BiomeRows(Example()));
    }

    [Fact]
    public void Tier_bars_include_zero_counts_and_scale_against_unknown()
    {
        var bars = WorldStatsDisplay.TierBars(Example());

        Assert.Equal<int?>([0, 1, 2, 3, 4, 5, null], bars.Select(bar => bar.Tier));
        Assert.Equal(2d / 6, bars[0].HeightFraction);
        Assert.Equal(new WorldStatsDisplay.TierBar(1, 0, 0), bars[1]);
        Assert.Equal(4d / 6, bars[4].HeightFraction);
        Assert.Equal(new WorldStatsDisplay.TierBar(null, 6, 1), bars[^1]);
    }

    [Fact]
    public void Nonzero_tiers_remain_visible_next_to_much_larger_tiers()
    {
        var stats = Example() with { PoisByTier = new Dictionary<int, int> { [0] = 1, [4] = 1000 } };
        var bars = WorldStatsDisplay.TierBars(stats);

        Assert.InRange(bars[0].HeightFraction * WorldStatsDisplay.TierBarMaxHeight, 2, 3);
        Assert.Equal(0, bars[1].HeightFraction);
        Assert.Equal(1, bars[4].HeightFraction);
    }

    [Fact]
    public void No_Pois_give_no_tier_bars()
    {
        Assert.Empty(WorldStatsDisplay.TierBars(Example() with { Pois = 0, PoisByTier = new Dictionary<int, int>(), PoisWithUnknownTier = 0 }));
    }

    [Fact]
    public void Game_folder_status_inflects_each_count()
    {
        var elapsed = TimeSpan.Zero;

        Assert.StartsWith("1 prefab \u00B7 0 stamps \u00B7 1 biome \u00B7 ", WorldStatsDisplay.GameFolderStatus(1, 0, 1, elapsed));
        Assert.StartsWith("0 prefabs \u00B7 1 stamp \u00B7 0 biomes \u00B7 ", WorldStatsDisplay.GameFolderStatus(0, 1, 0, elapsed));
    }

    [Fact]
    public void Game_folder_status_uses_middle_dots_and_local_number_format()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Assert.Equal("1,866 prefabs \u00B7 20 stamps \u00B7 6 biomes \u00B7 0.3 s",
                WorldStatsDisplay.GameFolderStatus(1866, 20, 6, TimeSpan.FromSeconds(0.32)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
