using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomeDisplayTests
{
    private static BiomeDefinition Vanilla(string name) => BiomeTable.Vanilla.Biomes.Single(b => b.Name == name);

    [Theory]
    [InlineData("pine_forest", 0x4F7A3A)]
    [InlineData("burnt_forest", 0x5E5048)]
    [InlineData("desert", 0xD6C08A)]
    [InlineData("snow", 0xE6ECF0)]
    [InlineData("wasteland", 0x8C806A)]
    public void Vanilla_biomes_show_the_colour_of_the_map(string name, uint expected)
    {
        Assert.Equal(expected, Vanilla(name).DisplayColor);
    }

    [Fact]
    public void A_mod_biome_shows_its_own_colour()
    {
        Assert.Equal(0x12AB34u, new BiomeDefinition("lava_field", 0x12AB34).DisplayColor);
    }

    [Fact]
    public void The_tooltip_gives_the_friendly_name_and_the_code_from_the_table()
    {
        Assert.Equal("Burnt forest\nbiomes.xml colour: #BA00FF", Vanilla("burnt_forest").Tooltip);
        Assert.Equal("biomes.xml colour: #004000", Vanilla("pine_forest").ColorCodeLine);
        // A mod can give a vanilla biome another code.
        var changed = new BiomeDefinition("burnt_forest", 0x00ABCD);
        Assert.Equal("biomes.xml colour: #00ABCD", changed.ColorCodeLine);
        Assert.Equal(Vanilla("burnt_forest").DisplayColor, changed.DisplayColor);
    }

    [Fact]
    public void Finds_a_biome_by_the_rwg_tag()
    {
        foreach (string tag in Generate.TownSiteStage.BiomeTags)
            Assert.Equal(tag, TownGenerator.BiomeTag(BiomeTable.Vanilla.FindByTag(tag)!.Name));
        Assert.Equal(0xBA00FFu, BiomeTable.Vanilla.FindByTag("burntforest")!.Color);
        Assert.Null(new BiomeTable([Vanilla("snow")]).FindByTag("burntforest"));
    }

    [Fact]
    public void The_placed_tooltip_keeps_the_hint_of_the_list()
    {
        var prefab = new PrefabInstance { Name = "poi" };

        Assert.Equal($"Desert\nbiomes.xml colour: #FFE477\n{PlacedPrefabRow.ClickHint}",
            new PlacedPrefabRow(prefab, null, Vanilla("desert")).BiomeTooltip);
        Assert.Null(new PlacedPrefabRow(prefab, null, null).BiomeTooltip);
    }

    [Fact]
    public void Painting_and_shares_keep_the_code_colour()
    {
        var burnt = Vanilla("burnt_forest");
        var world = TestWorlds.Blank(1024);
        world.Biomes = TestWorlds.SplitBiomes(128, 64, [0x004000, 0xFFE477]);

        LayerPaint.PaintBiome(world, 100, 100, new BrushTip(50), burnt.Color, new EditSession("b"));

        Assert.Contains(0xBA00FFu, world.Biomes!.Palette);
        Assert.DoesNotContain(burnt.DisplayColor, world.Biomes.Palette);
        Assert.Equal([0x004000u, 0xBA00FFu, 0xFFE477u, 0xFFFFFFu, 0xFFA800u],
            BiomeLayout.DefaultShares(BiomeTable.Vanilla).Select(share => share.Color));
    }
}
