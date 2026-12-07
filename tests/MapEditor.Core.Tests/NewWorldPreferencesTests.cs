using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class NewWorldPreferencesTests
{
    [Theory]
    [InlineData("HARDCORE", "Hardcore (saved)")]
    [InlineData("My preset", "My preset")]
    public void Remembered_name_follows_a_saved_preset_rename(string oldName, string newName)
    {
        List<GeneratorPreset> saved = [new() { Name = "Hardcore" }];
        var preferences = new NewWorldPreferences { PresetName = oldName, Size = 8192 };
        BuiltInPresets.RenameClashes(saved, out var renamed);

        var result = preferences.FollowPresetRename(renamed);

        Assert.Equal(preferences with { PresetName = newName }, result);
    }

    [Fact]
    public void Remembered_name_stays_on_the_preset_that_already_has_the_saved_suffix()
    {
        List<GeneratorPreset> saved = [new() { Name = "Hardcore" }, new() { Name = "Hardcore (saved)" }];
        var preferences = new NewWorldPreferences { PresetName = "Hardcore (saved)" };

        var result = BuiltInPresets.MigrateSavedPresetNames(saved, preferences);

        Assert.Equal("Hardcore (saved 2)", saved[0].Name);
        Assert.Equal("Hardcore (saved)", result!.PresetName);
    }

    [Fact]
    public void Changing_to_drawn_keeps_the_other_saved_choices()
    {
        var preferences = new NewWorldPreferences
        {
            Size = 2048,
            Shape = LandShapeKind.Archipelago,
            LandPercent = 36,
            Roughness = 80,
            Islands = 9,
            PeninsulaEdge = MapEdge.West,
            GeneratesBiomes = false,
            BiomeName = "snow",
            Layout = BiomeLayoutKind.PerIsland,
            BiomeShares = new() { ["snow"] = 50 },
            PresetName = "My preset",
            BaseHeight = 42.5f,
            Edges = [EdgeStyle.None, EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Land],
        };

        var result = preferences.WithShape(LandShapeKind.Drawn);

        Assert.Equal(preferences with { Shape = LandShapeKind.Drawn }, result);
    }

    [Fact]
    public void Normalizing_a_drawn_shape_replaces_per_island_layout_and_keeps_size()
    {
        var preferences = new NewWorldPreferences
        {
            Size = 2048,
            Shape = LandShapeKind.Archipelago,
            Layout = BiomeLayoutKind.PerIsland,
        };

        var result = preferences.WithShape(LandShapeKind.Drawn).Normalize(BiomeTable.Vanilla, BuiltInPresets.All);

        Assert.Equal(LandShapeKind.Drawn, result.Shape);
        Assert.Equal(BiomeLayoutKind.CenterForest, result.Layout);
        Assert.Equal(2048, result.Size);
    }

    [Fact]
    public void Uses_defaults_for_unavailable_or_invalid_choices()
    {
        var settings = new NewWorldPreferences
        {
            Size = 1234,
            Shape = (LandShapeKind)99,
            LandPercent = 99,
            Roughness = -10,
            Islands = 1,
            PeninsulaEdge = (MapEdge)99,
            BiomeName = "underwater",
            Layout = BiomeLayoutKind.PerIsland,
            BiomeShares = new() { ["pine_forest"] = 51, ["snow"] = 5, ["removed_biome"] = 20 },
            PresetName = "Deleted preset",
            BaseHeight = float.NaN,
            Edges = [EdgeStyle.None, (EdgeStyle)99, EdgeStyle.Water, EdgeStyle.Land],
        };

        var result = settings.Normalize(BiomeTable.Vanilla, BuiltInPresets.All);

        Assert.Equal(6144, result.Size);
        Assert.Equal(LandShapeKind.Edges, result.Shape);
        Assert.Equal(45, result.LandPercent);
        Assert.Equal(50, result.Roughness);
        Assert.Equal(6, result.Islands);
        Assert.Equal(MapEdge.South, result.PeninsulaEdge);
        Assert.Equal("pine_forest", result.BiomeName);
        Assert.Equal(BiomeLayoutKind.CenterForest, result.Layout);
        Assert.Equal(13, result.BiomeShares["pine_forest"]);
        Assert.Equal(5, result.BiomeShares["snow"]);
        Assert.DoesNotContain("removed_biome", result.BiomeShares.Keys);
        Assert.Equal("Game defaults", result.PresetName);
        Assert.Equal(35f, result.BaseHeight);
        Assert.Equal(new[] { EdgeStyle.None, EdgeStyle.Land, EdgeStyle.Water, EdgeStyle.Land }, result.Edges);
    }

    [Fact]
    public void Keeps_valid_choices_and_finds_user_presets_without_matching_case()
    {
        var custom = new GeneratorPreset { Name = "My preset" };
        GeneratorPreset[] presets = [.. BuiltInPresets.All, custom];
        var settings = new NewWorldPreferences
        {
            Size = 8192,
            Shape = LandShapeKind.Archipelago,
            LandPercent = 36,
            Roughness = 80,
            Islands = 9,
            PeninsulaEdge = MapEdge.West,
            GeneratesBiomes = false,
            BiomeName = "snow",
            Layout = BiomeLayoutKind.PerIsland,
            BiomeShares = new() { ["pine_forest"] = 0, ["snow"] = 50 },
            PresetName = "MY PRESET",
            BaseHeight = 42.5f,
            Edges = [EdgeStyle.None, EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Land],
        };

        var result = settings.Normalize(BiomeTable.Vanilla, presets);

        Assert.Same(custom, NewWorldPreferences.FindPreset(settings.PresetName, presets));
        Assert.Equal(settings with { PresetName = custom.Name, BiomeShares = result.BiomeShares, Edges = result.Edges }, result);
        Assert.Equal(settings.Edges, result.Edges);
        Assert.Equal(0, result.BiomeShares["pine_forest"]);
        Assert.Equal(50, result.BiomeShares["snow"]);
    }

    [Fact]
    public void Restores_default_shares_when_all_biomes_have_zero_weight()
    {
        var settings = new NewWorldPreferences
        {
            BiomeShares = BiomeLayout.DefaultShares(BiomeTable.Vanilla).ToDictionary(b => b.Name, _ => 0),
            Edges = [EdgeStyle.Water],
        };

        var result = settings.Normalize(BiomeTable.Vanilla, BuiltInPresets.All);

        foreach (var biome in BiomeLayout.DefaultShares(BiomeTable.Vanilla))
            Assert.Equal(biome.Weight, result.BiomeShares[biome.Name]);
        Assert.Equal(4, result.Edges.Length);
        Assert.All(result.Edges, edge => Assert.Equal(EdgeStyle.Land, edge));
    }
}
