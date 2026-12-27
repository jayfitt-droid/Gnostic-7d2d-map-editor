using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class PresetRulesTests
{
    [Fact]
    public void A_newly_shown_world_shows_only_a_preset_that_the_editor_knows_it_uses()
    {
        var mine = new GeneratorPreset { Name = "Mine" };
        Assert.Same(mine, PresetRules.ShownFor(madeWith: mine, hasSavedSettings: true));
        Assert.Same(BuiltInPresets.All[0], PresetRules.ShownFor(madeWith: null, hasSavedSettings: false));
        Assert.Null(PresetRules.ShownFor(madeWith: null, hasSavedSettings: true));
    }

    [Fact]
    public void Only_selected_saved_presets_can_be_replaced_or_deleted()
    {
        Assert.False(PresetRules.CanChange((GeneratorPreset?)null));
        Assert.False(PresetRules.CanChange(BuiltInPresets.All[0]));
        Assert.True(PresetRules.CanChange(new GeneratorPreset()));
        Assert.False(PresetRules.CanChange((TownPreset?)null));
        Assert.True(PresetRules.CanChange(new TownPreset()));
    }

    [Theory]
    [InlineData("  ", PresetNameRefusal.Empty)]
    [InlineData("  gAME DEFAULTS  ", PresetNameRefusal.BuiltIn)]
    [InlineData("  sAVED  ", PresetNameRefusal.AlreadySaved)]
    [InlineData("New", PresetNameRefusal.None)]
    public void World_save_as_refuses_blank_built_in_and_duplicate_names(string name, PresetNameRefusal expected) =>
        Assert.Equal(expected, PresetRules.WorldNameRefusal(name, [new() { Name = "Saved" }]));

    [Theory]
    [InlineData("  ", PresetNameRefusal.Empty)]
    [InlineData("  sAVED  ", PresetNameRefusal.AlreadySaved)]
    [InlineData("Game defaults", PresetNameRefusal.None)]
    public void Town_save_as_has_an_independent_name_list(string name, PresetNameRefusal expected) =>
        Assert.Equal(expected, PresetRules.TownNameRefusal(name, [new() { Name = "Saved" }]));
}
