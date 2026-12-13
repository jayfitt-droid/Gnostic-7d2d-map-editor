using System.Globalization;
using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class GenerateSettingsTextTests
{
    [Theory]
    [InlineData(35, false, 0.6, "35 m · Erosion off")]
    [InlineData(41, true, 0.6, "41 m · Erosion 60%")]
    public void Sea_level_summary_shows_erosion_strength_only_when_on(int level, bool on, double strength, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.SeaLevelAndErosion(level, on, strength));

    [Theory]
    [InlineData(0, "Defaults")]
    [InlineData(1, "1 custom biome")]
    [InlineData(2, "2 custom biomes")]
    public void Biome_summary_counts_enabled_overrides(int count, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.BiomeOverrides(count));

    [Fact]
    public void Town_estimate_sums_unrounded_tiles_and_shows_requested_count_and_area()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(("80 towns requested", "≈ 582 tiles · 13.1 km²"), GenerateSettingsText.TownEstimate([
                new() { Count = 77, MinTiles = 6, MaxTiles = 9 },
                new() { Count = 3, MinTiles = 1, MaxTiles = 2 },
                new() { Count = 0, MinTiles = 400, MaxTiles = 400 },
            ]));
            Assert.Equal(("1 town requested", "≈ 11 tiles · 0.2 km²"),
                GenerateSettingsText.TownEstimate([new() { Count = 1, MinTiles = 10, MaxTiles = 12 }]));
            Assert.Equal(("No towns requested.", ""), GenerateSettingsText.TownEstimate([new()]));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    [Fact]
    public void Town_estimate_rounds_tiles_for_display_and_uses_raw_tiles_for_area()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(("2 towns requested", "≈ 11 tiles · 0.2 km²"), GenerateSettingsText.TownEstimate([
                new() { Count = 1, MinTiles = 4, MaxTiles = 5 },
                new() { Count = 1, MinTiles = 6, MaxTiles = 7 },
            ]));
            Assert.Equal(("1 town requested", "≈ 7 tiles · 0.1 km²"),
                GenerateSettingsText.TownEstimate([new() { Count = 1, MinTiles = 6, MaxTiles = 7 }]));
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }
}
