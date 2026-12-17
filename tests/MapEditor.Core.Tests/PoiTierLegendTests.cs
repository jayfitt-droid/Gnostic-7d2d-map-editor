using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PoiTierLegendTests
{
    [Fact]
    public void Explicit_tiers_have_six_distinct_colours()
    {
        var infos = Enumerable.Range(0, 6).Select(tier => Info($"house_{tier}", tier)).ToArray();
        var world = WorldWithPrefabs(infos.Select(info => info.Name).ToArray());

        var pois = PoiTierLegend.BuiltPois(world, PrefabLibrary.Of(infos));

        Assert.Equal(world.Prefabs, pois.Select(poi => poi.Prefab));
        Assert.Equal(Enumerable.Range(0, 6).Select(tier => (int?)tier), pois.Select(poi => poi.Tier));
        Assert.Equal(6, pois.Select(poi => poi.Colour).Distinct().Count());
        Assert.DoesNotContain(pois, poi => poi.Colour == (160, 160, 160));
    }

    [Fact]
    public void Missing_metadata_missing_tiers_and_out_of_range_tiers_are_grey()
    {
        var world = WorldWithPrefabs("unknown", "untiered", "out_of_range");
        var library = PrefabLibrary.Of([Info("untiered", 0) with { HasDifficultyTier = false }, Info("out_of_range", 6)]);

        var pois = PoiTierLegend.BuiltPois(world, library);

        Assert.Equal(3, pois.Count);
        Assert.All(pois, poi =>
        {
            Assert.Null(poi.Tier);
            Assert.Equal(((byte)160, (byte)160, (byte)160), poi.Colour);
        });
    }

    [Fact]
    public void Street_tiles_parts_internal_prefabs_and_traders_are_excluded()
    {
        var world = WorldWithPrefabs("rwg_tile_known", "RWG_TILE_UNKNOWN", "part", "internal", "depot", "TRADER_UNKNOWN", "house");
        var library = PrefabLibrary.Of([
            Info("rwg_tile_known", 2), Info("part", 2) with { Tags = ["part"] },
            Info("internal", 2) with { Tags = ["navonly"] }, Info("depot", 2) with { TraderArea = true }, Info("house", 2),
        ]);

        var poi = Assert.Single(PoiTierLegend.BuiltPois(world, library));

        Assert.Same(world.Prefabs[^1], poi.Prefab);
    }

    [Fact]
    public void Rows_count_present_tiers_in_tier_order_with_no_tier_last()
    {
        var world = WorldWithPrefabs("hard", "unknown", "easy", "hard", "untiered", "hard");
        world.Prefabs[^1].Position = new Int3(200, 20, 200);
        var library = PrefabLibrary.Of([Info("hard", 5), Info("easy", 0), Info("untiered", 0) with { HasDifficultyTier = false }]);
        var pois = PoiTierLegend.BuiltPois(world, library);

        var rows = PoiTierLegend.BuiltRows(pois);

        Assert.Equal([("Tier 0", 1), ("Tier 5", 3), ("No tier", 2)], rows.Select(row => (row.Label, row.Count)));
        Assert.Equal([pois[2].Colour, pois[0].Colour, pois[1].Colour], rows.Select(row => row.Colour));
    }

    private static PrefabInfo Info(string name, int tier) => new(name, "", new Int3(20, 10, 30), 0, 0, tier, [], null);

    private static World WorldWithPrefabs(params string[] names)
    {
        var world = TestWorlds.Blank(512);
        world.Prefabs.AddRange(names.Select(name => new PrefabInstance { Name = name }));
        return world;
    }
}
