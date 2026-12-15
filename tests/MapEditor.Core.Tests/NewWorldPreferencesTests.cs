using System.Text.Json;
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

    [Theory]
    [InlineData(9, 30)]
    [InlineData(151, 30)]
    [InlineData(10, 10)]
    [InlineData(150, 150)]
    public void Normalizes_the_remembered_sea_level(int saved, int expected)
    {
        var preferences = new NewWorldPreferences { SeaLevel = saved, KeepGroundHeight = true };

        var result = preferences.Normalize(BiomeTable.Vanilla, BuiltInPresets.All);

        Assert.Equal(expected, result.SeaLevel);
        Assert.True(result.KeepGroundHeight);
    }

    [Theory]
    [InlineData("{}", 0)]
    [InlineData("{\"BiomeBlendWidth\":-1}", 0)]
    [InlineData("{\"BiomeBlendWidth\":257}", 0)]
    [InlineData("{\"BiomeBlendWidth\":0}", 0)]
    [InlineData("{\"BiomeBlendWidth\":128}", 128)]
    [InlineData("{\"BiomeBlendWidth\":256}", 256)]
    public void Loads_a_remembered_blend_width_or_uses_sharp_borders(string json, int expected)
    {
        var saved = JsonSerializer.Deserialize<NewWorldPreferences>(json)!;

        Assert.Equal(expected, saved.Normalize(BiomeTable.Vanilla, BuiltInPresets.All).BiomeBlendWidth);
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
