using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PresetTests
{
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="4,6"/><property name="count" value="1, 3, 5"/></property>
            <property class="roadside"><property name="tiles" value="1,1"/><property name="count" value="2, 4, 6"/></property>
            <property class="lakes"><property name="count" value="1, 2, 3"/></property>
            <property class="rivers"><property name="count" value="1, 2, 3"/></property>
            <property class="canyons"><property name="count" value="2, 4, 6"/></property>
            <property class="craters"><property name="count" value="1, 2, 3"/></property>
          </world>
          <township name="town"/>
          <township name="roadside"/>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
        </rwgmixer>
        """), 4096);

    private static GeneratorSettings Using(string name)
    {
        var s = GeneratorSettings.ForNewWorld(5, [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], 35);
        s.Apply(BuiltInPresets.All.Single(p => p.Name == name), Mixer);
        return s;
    }

    private static TownRow Row(GeneratorSettings s, string township) => s.Towns.Rows.Single(r => r.Township == township);
    private static int Count(GeneratorSettings s, FeatureKind kind) => s.Features.Rows.Single(r => r.Kind == kind).Count;

    [Theory]
    [InlineData(true, false, 96, 96)]
    [InlineData(true, false, 300, 256)]
    [InlineData(true, false, -8, 0)]
    [InlineData(false, false, 96, 0)]
    [InlineData(false, true, 96, 0)]
    [InlineData(true, true, 96, 0)]
    public void New_world_stores_the_blend_width_only_for_generated_layouts(bool generated, bool byHeight, int width, int expected)
    {
        var layout = generated ? new BiomeLayoutSettings() : null;

        var settings = GeneratorSettings.ForNewWorld(5, [], 35, biomes: layout, biomesByHeight: byHeight, biomeBlendWidth: width);

        Assert.Equal(expected, settings.BiomeBlendWidth);
    }

    [Theory]
    [InlineData(true, false, 96, 96)]
    [InlineData(true, false, 0, 0)]
    [InlineData(false, false, 0, 160)]
    [InlineData(false, true, 0, 160)]
    public void Starting_preset_keeps_the_width_used_to_paint_a_generated_layout(bool generated, bool byHeight, int width, int expected)
    {
        var layout = generated ? new BiomeLayoutSettings() : null;
        var settings = GeneratorSettings.ForNewWorld(5, [], 35, biomes: layout, biomesByHeight: byHeight, biomeBlendWidth: width);
        var preset = Using("Big cities").ToPreset("Custom");
        preset.BiomeBlendWidth = 160;

        settings.ApplyNewWorldPreset(preset, Mixer);

        Assert.Equal(expected, settings.BiomeBlendWidth);
        Assert.Equal(preset.Towns.Rows.Count, settings.Towns.Rows.Count);

        settings.Apply(preset, Mixer);
        Assert.Equal(160, settings.BiomeBlendWidth);
    }

    [Theory]
    [InlineData(LandShapeKind.Edges)]
    [InlineData(LandShapeKind.Drawn)]
    public void World_started_without_the_dialog_uses_the_presets_blend_width(LandShapeKind kind)
    {
        var preset = Using("Big cities").ToPreset("Custom");
        preset.BiomeBlendWidth = 96;
        var options = NewWorldGenerator.PresetOptions(BiomeTable.Vanilla, kind, 2048, preset, seed: 5);
        var layout = BiomeLayoutSettings.From(options.BiomePlan!, options.Seed, options.Shape);
        var settings = GeneratorSettings.ForNewWorld(options.Seed, options.Edges!, options.BaseHeight, options.Shape,
            layout, biomeBlendWidth: options.BiomeBlendWidth);

        settings.ApplyNewWorldPreset(preset, Mixer);

        Assert.Equal(96, settings.BiomeBlendWidth);
        var world = NewWorldGenerator.Create(options, StampLibrary.Empty, null);
        var sharp = NewWorldGenerator.Create(options with { BiomeBlendWidth = 0 }, StampLibrary.Empty, null);
        Assert.False(world.Biomes!.Indices.Data.AsSpan().SequenceEqual(sharp.Biomes!.Indices.Data));
    }

    [Theory]
    [InlineData("Hardcore", "Hardcore (saved)")]
    [InlineData("hardcore", "hardcore (saved)")]
    [InlineData(" Hardcore ", "Hardcore (saved)")]
    public void Saved_preset_clashes_are_renamed_with_their_settings_intact(string oldName, string newName)
    {
        var preset = Using("Big cities").ToPreset(oldName);
        List<GeneratorPreset> saved = [preset];
        var expected = JsonSerializer.SerializeToNode(preset)!;
        expected["Name"] = newName;

        Assert.True(BuiltInPresets.RenameClashes(saved, out var renamed));

        Assert.Equal(newName, renamed[oldName]);
        Assert.True(JsonNode.DeepEquals(expected, JsonSerializer.SerializeToNode(Assert.Single(saved))));
    }

    [Fact]
    public void Saved_presets_with_no_clashes_are_left_alone()
    {
        List<GeneratorPreset> saved = [new() { Name = "My preset" }];

        Assert.False(BuiltInPresets.RenameClashes(saved, out var renamed));

        Assert.Empty(renamed);
        Assert.Equal("My preset", Assert.Single(saved).Name);
    }

    [Fact]
    public void Saved_presets_skip_taken_names_and_keep_their_order()
    {
        List<GeneratorPreset> saved =
        [
            new() { Name = "Hardcore" }, new() { Name = "HARDCORE (saved) " }, new() { Name = "hardcore" },
        ];

        Assert.True(BuiltInPresets.RenameClashes(saved, out var renamed));

        Assert.Equal(new[] { "Hardcore (saved 2)", "HARDCORE (saved) ", "hardcore (saved 3)" }, saved.Select(p => p.Name));
        Assert.Equal("Hardcore (saved 2)", renamed["hardcore"]);
    }

    [Fact]
    public void Saved_preset_has_no_tooltip()
    {
        var saved = Using("Big cities").ToPreset("Mine");

        Assert.Equal("", saved.Summary);
        Assert.Null(saved.ToolTip);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" \t")]
    public void Blank_preset_summary_has_no_tooltip(string? summary)
    {
        var preset = new GeneratorPreset { Summary = summary! };

        Assert.Null(preset.ToolTip);
    }

    [Fact]
    public void Built_in_preset_tooltips_show_the_summary()
    {
        Assert.All(BuiltInPresets.All.Append(GeneratorPreset.GameDefaults), preset =>
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.ToolTip));
            Assert.Equal(preset.Summary, preset.ToolTip);
        });
    }

    [Fact]
    public void Preset_json_omits_the_tooltip()
    {
        var json = JsonSerializer.SerializeToElement(GeneratorPreset.GameDefaults);

        Assert.False(json.TryGetProperty(nameof(GeneratorPreset.ToolTip), out _));
    }

    [Fact]
    public void Built_in_presets_scale_the_games_numbers()
    {
        var game = Using("Game defaults");
        Assert.Equal((3, 6), (Row(game, "town").Count, Row(game, "town").MaxTiles));
        Assert.Equal(4, Row(game, "roadside").Count);
        Assert.Equal(2, Count(game, FeatureKind.Lake));

        var big = Using("Big cities");
        Assert.Equal((2, 15), (Row(big, "town").Count, Row(big, "town").MaxTiles));
        Assert.Equal((4, 1), (Row(big, "roadside").Count, Row(big, "roadside").MaxTiles));

        var many = Using("Many cities");
        Assert.Equal((8, 6), (Row(many, "town").Count, Row(many, "town").MaxTiles));
        Assert.Equal(4, Row(many, "roadside").Count);

        var small = Using("Many small towns");
        Assert.Equal((4, 4, 4), (Row(small, "town").Count, Row(small, "town").MinTiles, Row(small, "town").MaxTiles));
        Assert.Equal((6, 1), (Row(small, "roadside").Count, Row(small, "roadside").MaxTiles));

        var roadTrip = Using("Road trip");
        Assert.Equal((3, 6), (Row(roadTrip, "town").Count, Row(roadTrip, "town").MaxTiles));
        Assert.Equal(8, Row(roadTrip, "roadside").Count);
        Assert.True(roadTrip.Highways.SecondRoad);
        Assert.Equal(0.3f, roadTrip.Highways.Wiggle);
        Assert.True(roadTrip.Highways.Bridges);
        Assert.True(roadTrip.Highways.BridgeShortcuts);

        var frontier = Using("Frontier");
        Assert.Equal(6, Row(frontier, "roadside").Count);
        Assert.Equal((2, 1.5f, 0.5f), (frontier.Wilderness.Amount, frontier.Wilderness.CountScale, frontier.Wilderness.TierBias));

        var easy = Using("Easy start");
        Assert.Equal(TraderMode.OnePerTown, easy.Towns.Traders);
        Assert.Equal(-0.6f, easy.Wilderness.TierBias);
        Assert.Equal(5, easy.Spawns.Biomes.Count);
        Assert.Equal((20, 1200), (easy.Spawns.Min, easy.Spawns.TraderDistance));

        var hardcore = Using("Hardcore");
        Assert.Equal((2, 6), (Row(hardcore, "town").Count, Row(hardcore, "town").MaxTiles));
        Assert.Equal(4, Row(hardcore, "roadside").Count);
        Assert.Equal((2, 1.5f, 0.8f), (hardcore.Wilderness.Amount, hardcore.Wilderness.CountScale, hardcore.Wilderness.TierBias));
        Assert.Equal(4, Count(hardcore, FeatureKind.Crater));

        var rugged = Using("Rugged");
        Assert.Equal(new TerrainWeights(1, 3, 6), rugged.Terrain.Weights);
        Assert.True(rugged.Features.MountainLakes);
        Assert.Equal(12, Count(rugged, FeatureKind.Canyon));

        var flatlands = Using("Flatlands");
        Assert.Equal(2, Count(flatlands, FeatureKind.Canyon));
        Assert.Equal(new TerrainWeights(7, 3, 0), flatlands.Terrain.Weights);

        var waterways = Using("Waterways");
        Assert.Equal(4, Count(waterways, FeatureKind.Lake));
        Assert.Equal(4, Count(waterways, FeatureKind.River));
        Assert.True(waterways.Features.LongRivers);
        Assert.Equal(12, waterways.Features.RiverSegments);
        Assert.Equal(100, waterways.Highways.CausewayMax);
        Assert.True(waterways.Highways.Bridges);
    }

    [Fact]
    public void Built_in_presets_appear_in_display_order()
    {
        string[] names = ["Game defaults", "Big cities", "Many cities", "Many small towns", "Road trip",
            "Frontier", "Easy start", "Hardcore", "Rugged", "Flatlands", "Waterways"];

        Assert.Equal(names, BuiltInPresets.All.Select(p => p.Name));
    }

    [Theory]
    [InlineData("Border towns")]
    [InlineData("Wasteland heavy")]
    public void Removed_preset_names_fall_back_to_game_defaults(string name)
    {
        Assert.False(BuiltInPresets.IsBuiltIn(name));
        Assert.Equal("Game defaults", NewWorldPreferences.FindPreset(name, BuiltInPresets.All).Name);
    }

    [Fact]
    public void Using_a_preset_twice_does_not_compound_and_keeps_the_seeds()
    {
        var s = Using("Big cities");
        int seed = s.Towns.Seed;
        var big = BuiltInPresets.All.Single(p => p.Name == "Big cities");
        s.Apply(big, Mixer);
        Assert.Equal((2, 15), (Row(s, "town").Count, Row(s, "town").MaxTiles));
        Assert.Equal(seed, s.Towns.Seed);
        // A preset saved from it is plain settings; the built-in parts aren't stored.
        var saved = JsonSerializer.Deserialize<GeneratorPreset>(JsonSerializer.Serialize(s.ToPreset("Mine")))!;
        Assert.False(saved.BuiltIn);
        Assert.Null(saved.Adjust);
        Assert.Equal(15, saved.Towns.Rows.Single(r => r.Township == "town").MaxTiles);
        Assert.True(BuiltInPresets.IsBuiltIn(" rugged "));
        Assert.False(BuiltInPresets.IsBuiltIn("Mine"));
    }

    [Fact]
    public void Presets_keep_the_worlds_erosion_settings()
    {
        var source = Using("Big cities");
        var erosion = new TerrainErosionOptions(Enabled: true, Strength: 0.75f, Seed: 123);
        source.Terrain.Erosion = erosion;
        var preset = JsonSerializer.Deserialize<GeneratorPreset>(JsonSerializer.Serialize(source.ToPreset("Eroded")))!;
        var target = new GeneratorSettings();
        target.Apply(preset);
        Assert.False(target.Terrain.Erosion.Enabled);

        target.Terrain.Erosion = erosion with { Seed = 456 };
        foreach (var other in BuiltInPresets.All.Append(preset))
        {
            target.Apply(other);
            Assert.Equal(erosion with { Seed = 456 }, target.Terrain.Erosion);
        }
    }

    [Fact]
    public void The_world_seed_derives_a_repeatable_erosion_seed()
    {
        var settings = new GeneratorSettings { Terrain = { Erosion = new(true, 0.75f, 123) } };
        settings.SetWorldSeed(456);
        int erosionSeed = settings.Terrain.Erosion.Seed;
        Assert.NotEqual(123, erosionSeed);
        Assert.NotEqual(settings.Terrain.Seed, erosionSeed);
        Assert.Equal(new TerrainErosionOptions(true, 0.75f, erosionSeed), settings.Terrain.Erosion);
        settings.SetWorldSeed(457);
        Assert.NotEqual(erosionSeed, settings.Terrain.Erosion.Seed);
        settings.SetWorldSeed(456);
        Assert.Equal(erosionSeed, settings.Terrain.Erosion.Seed);
    }
}
