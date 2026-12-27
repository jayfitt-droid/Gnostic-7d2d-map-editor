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

    [Theory]
    [InlineData(true, true, 12, "Mountain lakes · Long rivers, up to 12 stamps")]
    [InlineData(false, true, 8, "Mountain lakes off · Long rivers, up to 8 stamps")]
    [InlineData(true, false, 12, "Mountain lakes · Long rivers off")]
    [InlineData(false, false, 8, "Mountain lakes off · Long rivers off")]
    public void Lakes_and_rivers_summary_shows_stamp_limit_only_for_long_rivers(
        bool mountainLakes, bool longRivers, int stamps, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.LakesAndRivers(mountainLakes, longRivers, stamps));

    [Theory]
    [InlineData(15, 120, false, "Wiggle 15% · Causeway 120 m · One road per pair")]
    [InlineData(0, 1000, true, "Wiggle 0% · Causeway 1000 m · Second road allowed")]
    public void Route_summary_shows_the_requested_values(int wiggle, int causeway, bool secondRoad, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.RouteSettings(wiggle, causeway, secondRoad));

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, " 1 feature stamp was in the way and was removed.")]
    [InlineData(3, " 3 feature stamps were in the way and were removed.")]
    public void Features_in_a_towns_way_make_a_sentence(int stamps, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.FeaturesInTheWay(stamps));

    [Fact]
    public void Shared_game_counts_ignore_missing_counts_and_differences_in_default_count()
    {
        Assert.Equal("Game counts for this world size: few 3, many 10.",
            GenerateSettingsText.SharedFeatureGameCounts([(3, 5, 10), default, (3, 6, 10), (3, 7, 10)]));
        Assert.Equal("Game counts for this world size: few 0, many 2.",
            GenerateSettingsText.SharedFeatureGameCounts([default, (0, 1, 2)]));
    }

    [Fact]
    public void Shared_game_counts_require_at_least_one_pair_and_no_differences()
    {
        Assert.Null(GenerateSettingsText.SharedFeatureGameCounts([]));
        Assert.Null(GenerateSettingsText.SharedFeatureGameCounts([default, default]));
        Assert.Null(GenerateSettingsText.SharedFeatureGameCounts([(3, 6, 10), (4, 6, 10)]));
        Assert.Null(GenerateSettingsText.SharedFeatureGameCounts([(3, 6, 10), (3, 6, 11)]));
    }

    [Theory]
    [InlineData(0, 0, "0 POIs requested")]
    [InlineData(1, 0, "1 POI requested")]
    [InlineData(150, 200, "350 POIs requested")]
    public void Wilderness_total_shows_requested_pois(int forest, int snow, string expected) =>
        Assert.Equal(expected, GenerateSettingsText.WildernessRequest([("forest", forest), ("snow", snow)]).Total);

    [Fact]
    public void Wilderness_bars_use_one_scale_and_keep_biome_order_and_counts()
    {
        var (_, rows) = GenerateSettingsText.WildernessRequest(
            [("forest", 150), ("burntforest", 0), ("desert", 200), ("snow", 50), ("wasteland", -1)]);

        Assert.Equal([
            new("forest", 150, 0.75), new("burntforest", 0, 0), new("desert", 200, 1),
            new("snow", 50, 0.25), new("wasteland", 0, 0),
        ], rows);
        Assert.All(rows, row => Assert.InRange(row.Fraction, 0, 1));
    }

    [Fact]
    public void Wilderness_bars_are_empty_when_all_counts_are_zero()
    {
        var (_, rows) = GenerateSettingsText.WildernessRequest([("forest", 0), ("snow", 0)]);
        Assert.All(rows, row => Assert.Equal(0, row.Fraction));
    }

    [Theory]
    [InlineData(null, "1 road ends in the open")]
    [InlineData(HighwayKind.Country, "A planned country road ends in the open")]
    [InlineData(HighwayKind.Ring, "A planned ring road ends in the open")]
    [InlineData(HighwayKind.JoinUp, "A planned join-up road ends in the open")]
    public void Warning_for_one_open_road_shows_its_kind_and_how_to_fix_it(HighwayKind? kind, string title)
    {
        Assert.Equal((title,
            "Build will leave a dead end. The open end is marked on the map. "
            + "Connect the road on the map, or select it and press Del to remove it from the plan. "
            + "To connect a town, drag from the town to a planned road."),
            GenerateSettingsText.RoadPlanWarning(0, 1, 1, kind));
    }

    [Theory]
    [InlineData(1, "1 town has no road", "Build will leave the town without a highway.")]
    [InlineData(3, "3 towns have no road", "Build will leave these towns without highways.")]
    public void Warning_for_unconnected_towns_explains_what_build_does(int towns, string title, string consequence)
    {
        Assert.Equal((title, consequence + " To connect a town, drag from the town to a planned road."),
            GenerateSettingsText.RoadPlanWarning(towns, 0, 0, null));
    }

    [Fact]
    public void Warning_for_both_problems_reports_both_consequences()
    {
        var (title, detail) = GenerateSettingsText.RoadPlanWarning(2, 3, 4, null);
        Assert.Equal("3 roads end in the open · 2 towns have no road", title);
        Assert.Contains("Build will leave dead ends. The open ends are marked on the map.", detail);
        Assert.Contains("select it and press Del", detail);
        Assert.Contains("Build will leave these towns without highways.", detail);
        Assert.Contains("drag from the town to a planned road", detail);
    }

    [Fact]
    public void Warning_distinguishes_the_number_of_roads_from_the_number_of_open_ends()
    {
        var (title, detail) = GenerateSettingsText.RoadPlanWarning(0, 1, 2, null);
        Assert.Equal("1 road ends in the open", title);
        Assert.Contains("Build will leave dead ends. The open ends are marked on the map.", detail);
    }

    [Fact]
    public void Warning_is_empty_when_there_are_no_problems() =>
        Assert.Equal((null, null), GenerateSettingsText.RoadPlanWarning(0, 0, 0, null));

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
