using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Tests;

public sealed class PrefabBiomeTests
{
    private const int Size = 1024;
    private const uint Forest = 0x004000, Desert = 0xFFE477, Burnt = 0xBA00FF, Unknown = 0x123456;

    /// <summary>West half forest, east half desert; biome cells are 8 m.</summary>
    private static World Land(params uint[] palette)
    {
        var world = TestWorlds.Blank(Size);
        int biomeSize = Size / 8;
        world.Biomes = TestWorlds.SplitBiomes(biomeSize, biomeSize / 2, palette.Length > 0 ? [.. palette] : [Forest, Desert]);
        return world;
    }

    private static PrefabInfo Info(int sx, int sz) => new("poi", "POIs", new Int3(sx, 10, sz), 0, 0, 1, [], null);

    private static PrefabInstance At(int wx, int wz, int rotation = 0) =>
        new() { Name = "poi", Position = new Int3(wx, 0, wz), Rotation = rotation };

    [Theory]
    [InlineData(-3458, -1177, "3458 W", "1177 S")]
    [InlineData(17, 25, "17 E", "25 N")]
    [InlineData(0, 0, "0 E", "0 N")]
    [InlineData(int.MinValue, int.MinValue, "2147483648 W", "2147483648 S")]
    public void Placed_row_splits_location_into_game_coordinates(int x, int z, string eastWest, string northSouth)
    {
        var row = new PlacedPrefabRow(At(x, z), null, null);

        Assert.Equal(eastWest, row.EastWest);
        Assert.Equal(northSouth, row.NorthSouth);
        Assert.Equal($"{row.EastWest}, {row.NorthSouth}", row.Location);
    }

    [Fact]
    public void Placed_group_heading_distinguishes_tier_zero_from_both_fallbacks()
    {
        var info = Info(20, 20) with { DifficultyTier = 0 };
        var row = new PlacedPrefabRow(At(0, 0), info, null);

        Assert.Equal("Tier 0", row.TierHeading);
        Assert.Equal("No tier", (row with { Info = info with { HasDifficultyTier = false } }).TierHeading);
        Assert.Equal("Not in the game folder", (row with { Info = null }).TierHeading);
    }

    [Fact]
    public void Placed_row_has_distinct_location_biome_and_tier_with_fallbacks()
    {
        var world = Land();
        var prefab = At(-40, -27, rotation: 1);
        var info = Info(20, 100);
        var row = new PlacedPrefabRow(prefab, info, WorldQuery.BiomeAtPrefab(world, BiomeTable.Vanilla, prefab, info));

        Assert.Equal("40 W, 27 S", row.Location);
        Assert.Equal("Desert", row.BiomeName);
        Assert.Equal(MapEditor.Core.Rendering.MapRenderer.BiomeDisplayColor(BiomeTable.Vanilla.FindByColor(Desert)!), row.BiomeColor);
        Assert.Equal(1, row.Tier);
        Assert.Equal("40 W, 27 S  \u00b7  tier 1", row.Detail);
        Assert.Null((row with { Info = info with { HasDifficultyTier = false } }).Tier);

        var unknownWorld = Land(Unknown, Unknown);
        var missing = new PlacedPrefabRow(prefab, null, WorldQuery.BiomeAtPrefab(unknownWorld, BiomeTable.Vanilla, prefab, null));
        Assert.Null(missing.BiomeName);
        Assert.Null(missing.BiomeColor);
        Assert.Null(missing.Tier);
        Assert.EndsWith("not in the game folder", missing.Detail);
    }

    [Fact]
    public void Uses_the_rwg_tag_names()
    {
        var world = Land();
        Assert.Equal("forest", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-300, 0), Info(20, 20)));
        Assert.Equal("desert", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(300, 0), Info(20, 20)));
        var burnt = Land(Burnt, Burnt);
        Assert.Equal("burntforest", WorldQuery.BiomeOf(burnt, BiomeTable.Vanilla, At(0, 0), Info(20, 20)));
    }

    [Fact]
    public void Reads_the_biome_at_the_centre_not_the_corner()
    {
        var world = Land();
        // The corner is 40 m into the forest; the centre of a 100 m prefab is 10 m into the desert.
        Assert.Equal("desert", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-40, 0), Info(100, 20)));
        Assert.Equal("forest", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-40, 0), Info(20, 20)));
    }

    [Fact]
    public void Turns_the_footprint_with_the_rotation()
    {
        var world = Land();
        // 20 m east-west and 100 m north-south; a quarter turn makes it 100 m east-west, so the centre crosses over.
        Assert.Equal("forest", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-40, 0), Info(20, 100)));
        Assert.Equal("desert", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-40, 0, rotation: 1), Info(20, 100)));
    }

    [Fact]
    public void Null_without_a_biome_map_or_for_an_unknown_colour()
    {
        var bare = new World { Name = "T", Size = Size, Height = new Grid<ushort>(Size, Size) };
        Assert.Null(WorldQuery.BiomeOf(bare, BiomeTable.Vanilla, At(0, 0), Info(20, 20)));
        Assert.Null(WorldQuery.BiomeOf(Land(Unknown, Unknown), BiomeTable.Vanilla, At(0, 0), Info(20, 20)));
    }

    [Fact]
    public void A_prefab_missing_from_the_library_uses_its_corner()
    {
        var world = Land();
        Assert.Equal("forest", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(-1, 0), null));
        Assert.Equal("desert", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(0, 0), null));
    }

    [Fact]
    public void A_prefab_on_the_world_edge_is_clamped_inside()
    {
        var world = Land();
        Assert.Equal("desert", WorldQuery.BiomeOf(world, BiomeTable.Vanilla, At(Size / 2 - 1, Size / 2 - 1), Info(50, 50)));
    }
}
