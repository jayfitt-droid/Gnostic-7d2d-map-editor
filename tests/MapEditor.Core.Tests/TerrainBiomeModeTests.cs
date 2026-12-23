using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TerrainBiomeModeTests : IDisposable
{
    private const uint HandPainted = 0x123456;
    private const uint SingleBiome = BiomeLayout.SnowColor;
    private const int Seed = 501;
    private static readonly GeneratorData Data = new(StampLibrary.Empty, RwgMixer.Empty, PrefabLibrary.Empty, BiomeTable.Vanilla);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private readonly string _directory = Directory.CreateTempSubdirectory("mapeditor-terrain-biomes-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData(LandShapeKind.Island, LandShapeKind.Archipelago, true)]
    [InlineData(LandShapeKind.Archipelago, LandShapeKind.Island, true)]
    [InlineData(LandShapeKind.Archipelago, LandShapeKind.Archipelago, true)]
    [InlineData(LandShapeKind.Island, LandShapeKind.Peninsula, false)]
    [InlineData(LandShapeKind.Archipelago, null, true)]
    [InlineData(LandShapeKind.Island, null, false)]
    public void Per_island_is_available_for_several_islands_on_either_land_shape(
        LandShapeKind setting, LandShapeKind? generated, bool expected)
    {
        var settings = new GeneratorSettings();
        settings.Terrain.Shape.Kind = setting;
        settings.GeneratedLand = generated is { } kind ? new() { Kind = kind } : null;

        Assert.Equal(expected, settings.CanSelectPerIslandBiomes);
    }

    [Theory]
    [InlineData(LandShapeKind.Island, LandShapeKind.Archipelago,
        "Repaint biomes paints one biome per island on the current land. Generate on the whole map makes the new land shape with forest in the middle.")]
    [InlineData(LandShapeKind.Archipelago, LandShapeKind.Island,
        "Repaint biomes paints forest in the middle on the current land. Generate on the whole map makes several islands with one biome per island.")]
    public void Per_island_hint_explains_what_each_button_does(
        LandShapeKind setting, LandShapeKind generated, string expected)
    {
        var settings = new GeneratorSettings { BiomeMode = TerrainBiomeMode.PerIsland, GeneratedLand = new() { Kind = generated } };
        settings.Terrain.Shape.Kind = setting;

        Assert.Equal(expected, settings.PerIslandBiomeHint);
    }

    [Theory]
    [InlineData(LandShapeKind.Archipelago, LandShapeKind.Archipelago, TerrainBiomeMode.PerIsland)]
    [InlineData(LandShapeKind.Island, LandShapeKind.Peninsula, TerrainBiomeMode.PerIsland)]
    [InlineData(LandShapeKind.Archipelago, null, TerrainBiomeMode.PerIsland)]
    [InlineData(LandShapeKind.Island, LandShapeKind.Archipelago, TerrainBiomeMode.AllBiomes)]
    [InlineData(LandShapeKind.Archipelago, LandShapeKind.Island, TerrainBiomeMode.AllBiomes)]
    public void Per_island_hint_only_appears_when_the_selected_choice_works_on_one_shape(
        LandShapeKind setting, LandShapeKind? generated, TerrainBiomeMode mode)
    {
        var settings = new GeneratorSettings { BiomeMode = mode };
        settings.Terrain.Shape.Kind = setting;
        settings.GeneratedLand = generated is { } kind ? new() { Kind = kind } : null;

        Assert.Null(settings.PerIslandBiomeHint);
    }

    [Theory]
    [InlineData(false, null, false, TerrainBiomeMode.CurrentLayout)]
    [InlineData(false, BiomeLayoutKind.Line, false, TerrainBiomeMode.CurrentLayout)]
    [InlineData(false, BiomeLayoutKind.PerIsland, false, TerrainBiomeMode.CurrentLayout)]
    [InlineData(false, BiomeLayoutKind.Line, true, TerrainBiomeMode.AllBiomes)]
    [InlineData(false, BiomeLayoutKind.PerIsland, true, TerrainBiomeMode.PerIsland)]
    [InlineData(true, null, false, TerrainBiomeMode.ByHeight)]
    [InlineData(true, BiomeLayoutKind.Line, true, TerrainBiomeMode.ByHeight)]
    public void Format_nine_uses_the_choice_the_old_controls_would_have_shown(
        bool byHeight, BiomeLayoutKind? layout, bool changedLand, TerrainBiomeMode expected)
    {
        var shape = new LandShape { Kind = LandShapeKind.Archipelago, Seed = 10 };
        var settings = Settings(layout, shape);
        if (changedLand) settings.Terrain.Shape.Seed++;
        settings.BiomeBands.ByHeight = byHeight;
        var world = NewWorld();
        var loadedWorld = ProjectStore.Load(SaveFormatNine(world, settings), out var project);
        var loaded = project.Generator!;
        Assert.Equal(expected, loaded.BiomeMode);
        Assert.Equal(byHeight, loaded.BiomeBands.ByHeight);
        Assert.Equal(layout, loaded.Biomes?.Layout);
        Assert.Equal(Colours(world), Colours(loadedWorld));
    }

    [Fact]
    public void Cli_generate_uses_center_forest_when_a_format_nine_per_island_project_changed_land_shape()
    {
        var settings = Settings(BiomeLayoutKind.PerIsland, new LandShape { Kind = LandShapeKind.Archipelago, Seed = 10 });
        settings.Terrain.Shape = new LandShape { Kind = LandShapeKind.Island };
        var world = ProjectStore.Load(SaveFormatNine(NewWorld(), settings), out var project);
        var loaded = project.Generator!;

        GeneratorRunner.RunAgain(world, loaded, Data, project.Bridges, [GeneratorStage.Terrain], cancel: Cancel);

        Assert.Equal(TerrainBiomeMode.AllBiomes, loaded.BiomeMode);
        Assert.Equal(BiomeLayoutKind.CenterForest, loaded.Biomes!.Layout);
        AssertBiomePlan(world, loaded, BiomeLayoutKind.CenterForest);
    }

    [Theory]
    [InlineData(TerrainBiomeMode.CurrentLayout)]
    [InlineData(TerrainBiomeMode.OneBiome)]
    [InlineData(TerrainBiomeMode.AllBiomes)]
    [InlineData(TerrainBiomeMode.PerIsland)]
    [InlineData(TerrainBiomeMode.ByHeight)]
    public void The_worlds_choice_survives_cloning_saving_and_applying_a_preset(TerrainBiomeMode mode)
    {
        var settings = Settings(BiomeLayoutKind.Circle2, new LandShape { Kind = LandShapeKind.Archipelago });
        settings.BiomeMode = mode;
        var snapshot = settings.Clone();
        ProjectStore.Load(Save(NewWorld(), snapshot), out var project);
        var loaded = project.Generator!;

        var preset = Settings(BiomeLayoutKind.Line).ToPreset("Preset");
        loaded.Apply(preset);

        Assert.Equal(mode, loaded.BiomeMode);
        Assert.Equal(SingleBiome, loaded.OneBiomeColor);
        Assert.Equal(mode == TerrainBiomeMode.ByHeight, loaded.BiomeBands.ByHeight);
        Assert.Equal(BiomeLayoutKind.Circle2, loaded.Biomes!.Layout);
        Assert.Equal(Seed, loaded.Biomes.Seed);
        Assert.Equal(settings.Biomes!.Shares, loaded.Biomes.Shares);
    }

    [Fact]
    public void Blend_width_survives_cloning_projects_and_presets()
    {
        var settings = Settings(BiomeLayoutKind.Line);
        settings.BiomeBlendWidth = 128;
        ProjectStore.Load(Save(NewWorld(), settings.Clone()), out var project);
        Assert.Equal(128, project.Generator!.BiomeBlendWidth);
        var preset = JsonSerializer.Deserialize<GeneratorPreset>(JsonSerializer.Serialize(settings.ToPreset("Blend")))!;
        var loaded = new GeneratorSettings();
        loaded.Apply(preset);
        Assert.Equal(128, loaded.BiomeBlendWidth);
    }

    [Fact]
    public void Generate_uses_the_original_layout_at_zero_and_mixes_its_borders_at_128()
    {
        var sharp = NewWorld();
        var mixed = sharp.Clone();
        var settings = Settings(BiomeLayoutKind.Circle2);
        var expected = NewWorldGenerator.GenerateBiomes(sharp.Size, settings.Biomes!.ToPlan(), Data.Stamps, Seed, null);
        var undo = new UndoStack();

        Generate(sharp, settings);
        Assert.Equal(Colours(expected), Colours(sharp));
        settings.BiomeBlendWidth = 128;
        Generate(mixed, settings, undo);
        Assert.False(Colours(sharp).AsSpan().SequenceEqual(Colours(mixed)));
        Assert.True(sharp.Height.Data.AsSpan().SequenceEqual(mixed.Height.Data));
        Assert.NotNull(undo.Undo());
        Assert.All(Colours(mixed), colour => Assert.Equal(HandPainted, colour));
    }

    [Fact]
    public void Generate_keeps_the_current_biome_layout()
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Line);
        settings.BiomeMode = TerrainBiomeMode.CurrentLayout;

        Generate(world, settings);

        Assert.All(Colours(world), colour => Assert.Equal(HandPainted, colour));
    }

    [Theory]
    [InlineData(TerrainBiomeMode.AllBiomes, BiomeLayoutKind.CenterForest)]
    [InlineData(TerrainBiomeMode.PerIsland, BiomeLayoutKind.PerIsland)]
    public void A_world_without_a_saved_plan_uses_default_shares_and_the_world_seed(TerrainBiomeMode mode, BiomeLayoutKind pattern)
    {
        var world = NewWorld();
        var shape = new LandShape { Kind = LandShapeKind.Archipelago, Seed = 12 };
        var settings = Settings(null, shape);
        settings.BiomeMode = mode;

        Generate(world, settings);

        var defaults = BiomeLayout.DefaultShares(Data.Biomes);
        Assert.Equal(defaults, settings.Biomes!.Shares);
        Assert.Equal(Seed, settings.Biomes.Seed);
        Assert.False(settings.BiomesOutOfDate);
        var expected = NewWorldGenerator.GenerateBiomes(world.Size, new(pattern, defaults), Data.Stamps,
            Seed, LandShapes.Build(world.Size, shape));
        Assert.Equal(Colours(expected), Colours(world));
    }

    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome, null)]
    [InlineData(TerrainBiomeMode.AllBiomes, BiomeLayoutKind.Circle2)]
    [InlineData(TerrainBiomeMode.PerIsland, BiomeLayoutKind.PerIsland)]
    [InlineData(TerrainBiomeMode.ByHeight, null)]
    public void Generate_paints_the_selected_choice_and_undo_restores_the_previous_biomes(
        TerrainBiomeMode expectedMode, BiomeLayoutKind? layout)
    {
        var shape = new LandShape { Kind = layout == BiomeLayoutKind.PerIsland ? LandShapeKind.Archipelago : LandShapeKind.Edges, Seed = 12 };
        var settings = Settings(layout, shape, byHeight: expectedMode == TerrainBiomeMode.ByHeight);
        Assert.Equal(expectedMode, settings.BiomeMode);
        var world = NewWorld();
        var undo = new UndoStack();

        Generate(world, settings, undo);

        uint[] expected = expectedMode switch
        {
            TerrainBiomeMode.OneBiome => Enumerable.Repeat(SingleBiome, Colours(world).Length).ToArray(),
            TerrainBiomeMode.ByHeight => Enumerable.Repeat(BiomeLayout.DesertColor, Colours(world).Length).ToArray(),
            _ => Colours(NewWorldGenerator.GenerateBiomes(world.Size, settings.Biomes!.ToPlan(), Data.Stamps,
                Seed, LandShapes.Build(world.Size, shape))),
        };
        Assert.Equal(expected, Colours(world));
        Assert.NotNull(undo.Undo());
        Assert.Equal([HandPainted], world.Biomes!.Palette);
        Assert.All(Colours(world), colour => Assert.Equal(HandPainted, colour));
        Assert.NotNull(undo.Redo());
        Assert.Equal(expected, Colours(world));
    }

    [Theory]
    [InlineData(BiomeLayoutKind.Circle2, BiomeLayoutKind.Circle2)]
    [InlineData(BiomeLayoutKind.PerIsland, BiomeLayoutKind.CenterForest)]
    public void Build_world_fits_the_saved_layout_to_changed_drawn_land_in_current_layout_mode(
        BiomeLayoutKind saved, BiomeLayoutKind expected)
    {
        var shape = new LandShape
        {
            Kind = LandShapeKind.Drawn,
            Drawing = new LandDrawing { Boxes = [new(64, 128, 880, 896)] },
        };
        var settings = Settings(saved, new LandShape { Kind = LandShapeKind.Archipelago });
        settings.BiomeMode = TerrainBiomeMode.CurrentLayout;
        settings.Terrain.Shape = shape;
        var world = NewWorld();

        Generate(world, settings, buildingWorld: true);

        AssertBiomePlan(world, settings, expected);
        Assert.False(settings.BiomesOutOfDate);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_saved_per_island_mode_uses_center_forest_off_several_islands(bool repaint)
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.PerIsland, new LandShape { Kind = LandShapeKind.Island });

        if (repaint) Repaint(world, settings, new UndoStack());
        else Generate(world, settings);

        AssertBiomePlan(world, settings, BiomeLayoutKind.CenterForest);
    }

    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome)]
    [InlineData(TerrainBiomeMode.AllBiomes)]
    [InlineData(TerrainBiomeMode.PerIsland)]
    public void An_area_run_does_not_replace_the_biome_layout(TerrainBiomeMode mode)
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Line, new LandShape { Kind = LandShapeKind.Archipelago });
        settings.BiomeMode = mode;

        Generate(world, settings, area: new(1, 1, 2, 2));

        Assert.All(Colours(world), colour => Assert.Equal(HandPainted, colour));
    }

    [Theory]
    [InlineData(BiomeLayoutKind.Circle2)]
    [InlineData(BiomeLayoutKind.PerIsland)]
    public void Repainting_uses_the_generated_land_after_the_land_shape_changes(BiomeLayoutKind layout)
    {
        var world = NewWorld(2048);
        var settings = Settings(layout, new LandShape { Kind = LandShapeKind.Island, Seed = 10, LandPercent = 65 });
        var undo = new UndoStack();
        Generate(world, settings, undo);
        Repaint(world, settings, undo);
        // A Re-roll paints with a new seed: the expected map is that seed painted on the generated land.
        settings.Biomes!.Seed = Seed + 1;
        Repaint(world, settings, undo);
        var expected = Colours(world);
        Assert.NotNull(undo.Undo());
        Assert.NotEqual(expected, Colours(world));

        settings.Terrain.Shape.Kind = LandShapeKind.Archipelago;
        settings.Terrain.Shape.Seed = 25;
        settings.Terrain.Shape.LandPercent = 35;
        settings.Biomes!.Seed = Seed + 1;
        Repaint(world, settings, undo);

        Assert.Equal(expected, Colours(world));
        Assert.True(settings.BiomesOutOfDate);
        Assert.Equal(LandShapeKind.Island, settings.Biomes!.PlannedFor.Kind);

        Generate(world, settings, undo);
        Assert.False(settings.BiomesOutOfDate);
    }

    [Fact]
    public void Repainting_paints_one_biome_per_island_when_only_the_generated_land_has_several_islands()
    {
        var world = NewWorld(2048);
        var islands = new LandShape { Kind = LandShapeKind.Archipelago, Seed = 10, LandPercent = 35, Islands = 6 };
        var settings = Settings(BiomeLayoutKind.PerIsland, islands);
        settings.Terrain.Shape = new() { Kind = LandShapeKind.Island };
        var expected = NewWorldGenerator.GenerateBiomes(world.Size, new(BiomeLayoutKind.PerIsland, settings.Biomes!.Shares),
            Data.Stamps, Seed, LandShapes.Build(world.Size, islands));

        Repaint(world, settings, new UndoStack());

        Assert.True(Colours(expected).Distinct().Count() > 1);
        Assert.Equal(Colours(expected), Colours(world));
    }

    [Fact]
    public void Generated_land_records_whole_map_runs_and_follows_undo_and_redo()
    {
        var world = NewWorld();
        var settings = new GeneratorSettings();
        var original = new LandShape { Kind = LandShapeKind.Island, Seed = 10 };
        settings.Terrain.Shape = original.Clone();
        var undo = new UndoStack();

        Generate(world, settings, undo);
        Assert.True(original.SameLand(settings.GeneratedLand));
        Assert.NotSame(settings.Terrain.Shape, settings.GeneratedLand);

        settings.Terrain.Shape.Kind = LandShapeKind.Archipelago;
        Generate(world, settings, undo, area: new(1, 1, 2, 2));
        Assert.True(original.SameLand(settings.GeneratedLand));

        Generate(world, settings, undo);
        Assert.True(settings.Terrain.Shape.SameLand(settings.GeneratedLand));

        Assert.NotNull(undo.Undo());
        Assert.True(original.SameLand(settings.GeneratedLand));
        Assert.NotNull(undo.Redo());
        Assert.True(settings.Terrain.Shape.SameLand(settings.GeneratedLand));
    }

    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome)]
    [InlineData(TerrainBiomeMode.AllBiomes)]
    [InlineData(TerrainBiomeMode.PerIsland)]
    public void Repainting_keeps_the_biome_under_built_towns(TerrainBiomeMode mode)
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Line, new LandShape { Kind = LandShapeKind.Archipelago });
        settings.BiomeMode = mode;
        settings.Sites = [new() { Built = true, Cells = [[1, 1]] }, new() { Cells = [[3, 3]] }];
        ushort[] heights = [.. world.Height.Data];
        var undo = new UndoStack();

        var result = Repaint(world, settings, undo);

        Assert.Equal(1, result.TownsKept);
        Assert.True(result.CellsChanged > 0);
        Assert.Equal(HandPainted, BiomeAt(world, 225, 225));
        Assert.NotEqual(HandPainted, BiomeAt(world, 525, 525));
        Assert.Equal(heights, world.Height.Data);
        Assert.NotNull(undo.Undo());
        Assert.All(Colours(world), colour => Assert.Equal(HandPainted, colour));
    }

    [Fact]
    public void Repaint_under_towns_counts_built_and_hand_placed_towns_once_and_undo_restores_the_biomes()
    {
        var world = NewWorld();
        var settings = Settings(null);
        settings.RepaintUnderTowns = true;
        var site = new TownSite { Built = true, Cells = [[1, 1]] };
        settings.Sites = [site];
        foreach (var (name, x) in new[] { ("rwg_tile_residential_straight_01", 150),
            ("rwg_tile_residential_straight_01", 600), ("trader_joel", 630), ("house", 660) })
            world.Prefabs.Add(new() { Name = name, Position = new(world.GridToWorld(x), 31, world.GridToWorld(150)) });
        var prefabs = world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)).ToArray();
        var undo = new UndoStack();

        var result = Repaint(world, settings, undo);

        Assert.Equal(0, result.TownsKept);
        Assert.Equal(2, result.TownsChanged);
        Assert.Equal("2 towns now stand on a different biome.", result.TownSummary);
        Assert.All(Colours(world), color => Assert.Equal(SingleBiome, color));
        Assert.Equal(prefabs, world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        Assert.Same(site, Assert.Single(settings.Sites));
        Assert.True(site.Built);
        Assert.Equal((1, 1), Assert.Single(site.AllCells));
        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.All(Colours(world), color => Assert.Equal(HandPainted, color));
    }

    [Fact]
    public void Repaint_under_a_town_already_on_the_target_colour_does_not_count_it()
    {
        var world = NewWorld();
        var layer = world.Biomes!;
        layer.Palette.Add(SingleBiome);
        layer.Palette.Add(SingleBiome);
        Array.Fill(layer.Indices.Data, (byte)2);
        var settings = Settings(null);
        settings.RepaintUnderTowns = true;
        settings.Sites = [new() { Built = true, Cells = [[1, 1]] }];

        var result = Repaint(world, settings, new UndoStack());

        Assert.True(result.CellsChanged > 0);
        Assert.Equal(0, result.TownsChanged);
        Assert.Null(result.TownSummary);
        Assert.Equal($"Changed {result.CellsChanged:N0} biome cells.", result.Summary);
    }

    [Theory]
    [InlineData(BiomeLayoutKind.Line, LandShapeKind.Edges)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Archipelago)]
    public void Repaint_under_towns_matches_the_blended_layout_without_a_town(BiomeLayoutKind layout, LandShapeKind shape)
    {
        var world = NewWorld();
        var expected = world.Clone();
        var settings = Settings(layout, new LandShape { Kind = shape });
        settings.BiomeBlendWidth = 128;
        Repaint(expected, settings.Clone(), new UndoStack());
        settings.RepaintUnderTowns = true;
        settings.Sites = [new() { Built = true, Cells = [[1, 1]] }];

        var result = Repaint(world, settings, new UndoStack());

        Assert.Equal(Colours(expected), Colours(world));
        Assert.NotEqual(HandPainted, BiomeAt(world, 225, 225));
        Assert.Equal(1, result.TownsChanged);
        Assert.Equal($"Changed {result.CellsChanged:N0} biome cells. 1 town now stands on a different biome.", result.Summary);
    }

    [Fact]
    public void Repaint_under_towns_is_saved_with_the_world_and_left_alone_by_presets()
    {
        var settings = Settings(null);
        string oldPath = Save(NewWorld(), settings);
        using (var zip = ZipFile.OpenRead(oldPath))
        using (var manifest = zip.GetEntry("project.json")!.Open())
            Assert.Null(JsonNode.Parse(manifest)!["Settings"]!["Generator"]!["RepaintUnderTowns"]);
        ProjectStore.Load(oldPath, out var oldProject);
        Assert.False(oldProject.Generator!.RepaintUnderTowns);

        var preset = settings.ToPreset("Biome test");
        settings.RepaintUnderTowns = true;
        var clone = settings.Clone();
        Assert.True(clone.RepaintUnderTowns);
        ProjectStore.Load(Save(NewWorld(), clone), out var project);
        Assert.True(project.Generator!.RepaintUnderTowns);
        project.Generator.Apply(preset);
        Assert.True(project.Generator.RepaintUnderTowns);
        Assert.DoesNotContain("RepaintUnderTowns", JsonSerializer.Serialize(settings.ToPreset("Biome test")));
    }

    [Fact]
    public void Repainting_with_blend_keeps_every_cell_under_the_built_town()
    {
        var sharp = NewWorld();
        var mixed = sharp.Clone();
        var settings = Settings(BiomeLayoutKind.Line);
        settings.Sites = [new() { Built = true, Cells = [[1, 1]] }];
        Repaint(sharp, settings, new UndoStack());
        settings.BiomeBlendWidth = 128;
        var result = Repaint(mixed, settings, new UndoStack());

        Assert.Equal(1, result.TownsKept);
        Assert.False(Colours(sharp).AsSpan().SequenceEqual(Colours(mixed)));
        for (int z = 18; z < 38; z++)
            for (int x = 18; x < 38; x++)
                Assert.Equal(HandPainted, BiomeAt(mixed, x * 8 + 4, z * 8 + 4));
        Assert.Equal(Colours(mixed).Count(colour => colour != HandPainted), result.CellsChanged);
    }

    [Fact]
    public async Task Cancelling_during_blending_rolls_back_the_repaint()
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Line);
        settings.BiomeBlendWidth = 128;
        var before = Colours(world);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var progress = new SyncProgress(value => { if (value is > 0.85 and < 1) cancel.Cancel(); });
        var stages = new GeneratorStages(world, settings, Data);

        Assert.False(await edits.RunInBackgroundAsync(world, "Repaint biomes",
            session => stages.RepaintBiomes(session, progress: progress, cancel: cancel.Token), cancel: cancel.Token));
        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal(before, Colours(world));
        Assert.Null(undo.Undo());
    }

    [Fact]
    public async Task Coast_reroll_plans_biomes_for_the_new_coast_and_undo_restores_the_map()
    {
        var world = NewWorld();
        var shape = new LandShape { Kind = LandShapeKind.Island, Seed = 10 };
        var settings = NewWorldSettings(BiomeLayoutKind.Circle2, shape);
        var oldHeights = world.Height.Data.ToArray();
        var oldColours = Colours(world);
        var seeds = GeneratorSeeds.Of(settings) with { Coast = 20 };
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var stages = new GeneratorStages(world, settings, Data);

        Assert.True(await runner.RunInBackgroundAsync(world, "Re-roll coast",
            session => stages.Terrain(session, cancel: Cancel),
            session => GeneratorEditState.Reroll(session, settings, seeds), Cancel));

        Assert.Equal(20, settings.GeneratedLand!.Seed);
        Assert.Equal(20, settings.Biomes!.PlannedFor.Seed);
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
        AssertBiomePlan(world, settings, BiomeLayoutKind.Circle2);
        var newHeights = world.Height.Data.ToArray();
        var newColours = Colours(world);
        Assert.NotNull(undo.Undo());
        Assert.Equal(10, settings.Terrain.Shape.Seed);
        Assert.Equal(10, settings.Biomes.PlannedFor.Seed);
        Assert.Equal(TerrainBiomeMode.CurrentLayout, settings.BiomeMode);
        Assert.Equal(oldHeights, world.Height.Data);
        Assert.Equal(oldColours, Colours(world));
        Assert.NotNull(undo.Redo());
        Assert.Equal(20, settings.Terrain.Shape.Seed);
        Assert.Equal(20, settings.Biomes.PlannedFor.Seed);
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
        Assert.Equal(newHeights, world.Height.Data);
        Assert.Equal(newColours, Colours(world));
    }

    [Fact]
    public async Task Reroll_uses_the_new_seed_without_changing_heights_and_undo_restores_the_seed()
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Circle2);
        var undo = new UndoStack();
        Repaint(world, settings, undo);
        var original = Colours(world);
        ushort[] heights = [.. world.Height.Data];

        var stages = new GeneratorStages(world, settings, Data);
        var edits = new EditRunner(undo);
        edits.Failed += (_, failure) => throw failure.Error;
        Assert.True(await edits.RunInBackgroundAsync(world, "Re-roll biomes",
            session => stages.RepaintBiomes(session, cancel: Cancel),
            session =>
            {
                GeneratorEditState.Touch(session, settings);
                settings.Biomes!.Seed = 843;
            }, Cancel));

        var rerolled = Colours(world);
        Assert.Equal(843, settings.Biomes!.Seed);
        Assert.False(original.AsSpan().SequenceEqual(rerolled));
        Assert.Equal(heights, world.Height.Data);
        Assert.NotNull(undo.Undo());
        Assert.Equal(Seed, settings.Biomes!.Seed);
        Assert.Equal(original, Colours(world));
        Assert.NotNull(undo.Redo());
        Assert.Equal(843, settings.Biomes!.Seed);
        Assert.Equal(rerolled, Colours(world));
    }

    [Theory]
    [InlineData(null, LandShapeKind.Edges, false, TerrainBiomeMode.CurrentLayout, null)]
    [InlineData(BiomeLayoutKind.Circle2, LandShapeKind.Edges, false, TerrainBiomeMode.CurrentLayout, BiomeLayoutKind.Circle2)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Archipelago, false, TerrainBiomeMode.CurrentLayout, BiomeLayoutKind.PerIsland)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Island, false, TerrainBiomeMode.CurrentLayout, BiomeLayoutKind.CenterForest)]
    [InlineData(null, LandShapeKind.Edges, true, TerrainBiomeMode.ByHeight, null)]
    public void A_new_world_starts_on_current_layout_unless_it_is_by_height(BiomeLayoutKind? layout, LandShapeKind shape,
        bool byHeight, TerrainBiomeMode expected, BiomeLayoutKind? expectedLayout)
    {
        var settings = NewWorldSettings(layout, new LandShape { Kind = shape, Seed = 3 }, byHeight);

        Assert.Equal(expected, settings.BiomeMode);
        Assert.Equal(expectedLayout, settings.Biomes?.Layout);
        Assert.True(settings.Terrain.Shape.SameLand(settings.GeneratedLand));
        Assert.NotSame(settings.Terrain.Shape, settings.GeneratedLand);
        Assert.False(settings.FitBiomesToChangedLand());
    }

    [Theory]
    [InlineData(BiomeLayoutKind.Circle2, LandShapeKind.Archipelago, TerrainBiomeMode.AllBiomes, BiomeLayoutKind.Circle2)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Archipelago, TerrainBiomeMode.PerIsland, BiomeLayoutKind.PerIsland)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Peninsula, TerrainBiomeMode.AllBiomes, BiomeLayoutKind.CenterForest)]
    public void Changing_the_land_in_current_layout_selects_the_saved_layout(BiomeLayoutKind layout, LandShapeKind newShape,
        TerrainBiomeMode expected, BiomeLayoutKind expectedLayout)
    {
        var settings = NewWorldSettings(layout, new LandShape { Kind = LandShapeKind.Archipelago, Seed = 3 });
        settings.Terrain.Shape.Kind = newShape;
        settings.Terrain.Shape.Seed++;

        Assert.True(settings.FitBiomesToChangedLand());
        Assert.Equal(expected, settings.BiomeMode);
        Assert.Equal(expectedLayout, settings.Biomes!.Layout);
    }

    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome)]
    [InlineData(TerrainBiomeMode.ByHeight)]
    public void Changing_the_land_keeps_any_other_choice(TerrainBiomeMode mode)
    {
        var settings = NewWorldSettings(BiomeLayoutKind.Line, new LandShape { Kind = LandShapeKind.Island, Seed = 3 });
        settings.BiomeMode = mode;
        settings.Terrain.Shape.Seed++;

        Assert.False(settings.FitBiomesToChangedLand());
        Assert.Equal(mode, settings.BiomeMode);
    }

    [Fact]
    public void Undoing_a_stage_keeps_a_layout_made_after_it()
    {
        var world = NewWorld();
        var settings = NewWorldSettings(null);
        var undo = new UndoStack();
        Generate(world, settings, undo);

        settings.BiomeMode = TerrainBiomeMode.AllBiomes;
        var layout = settings.EnsureBiomeLayout(Data.Biomes);
        Assert.NotNull(undo.Undo());

        Assert.Same(layout, settings.Biomes);
        Assert.NotNull(undo.Redo());
        Assert.Same(layout, settings.Biomes);
    }

    [Fact]
    public void Undoing_a_stage_keeps_the_seed_of_a_layout_made_after_it()
    {
        var world = NewWorld();
        var settings = NewWorldSettings(null);
        var undo = new UndoStack();
        Generate(world, settings, undo);

        settings.BiomeMode = TerrainBiomeMode.AllBiomes;
        var seed = settings.EnsureBiomeLayout(Data.Biomes).Seed;
        Assert.NotEqual(0, seed);
        Assert.NotNull(undo.Undo());

        Assert.Equal(seed, settings.Biomes!.Seed);
        Assert.NotNull(undo.Redo());
        Assert.Equal(seed, settings.Biomes!.Seed);
    }

    [Fact]
    public void Undoing_a_stage_keeps_the_biome_choice_pattern_and_shares_changed_after_it()
    {
        var world = NewWorld();
        var settings = Settings(BiomeLayoutKind.Circle2);
        var undo = new UndoStack();
        Generate(world, settings, undo);
        var layout = settings.Biomes!;

        settings.BiomeMode = TerrainBiomeMode.OneBiome;
        layout.Layout = BiomeLayoutKind.Line;
        layout.Shares = [.. layout.Shares.Select(share => share with { Weight = share.Weight + 1 })];
        var shares = layout.Shares.ToList();
        Assert.NotNull(undo.Undo());

        Assert.Equal(TerrainBiomeMode.OneBiome, settings.BiomeMode);
        Assert.Same(layout, settings.Biomes);
        Assert.Equal(BiomeLayoutKind.Line, settings.Biomes!.Layout);
        Assert.Equal(shares, settings.Biomes.Shares);
    }

    /// <summary>A new world's settings with the Biomes choice that matches <paramref name="layout"/> selected.</summary>
    private static GeneratorSettings Settings(BiomeLayoutKind? layout, LandShape? shape = null, bool byHeight = false)
    {
        var settings = NewWorldSettings(layout, shape, byHeight);
        if (byHeight) return settings;
        settings.BiomeMode = layout switch
        {
            BiomeLayoutKind.PerIsland => TerrainBiomeMode.PerIsland,
            null => TerrainBiomeMode.OneBiome,
            _ => TerrainBiomeMode.AllBiomes,
        };
        if (layout is { } kind) settings.Biomes!.Layout = kind;
        return settings;
    }

    private static GeneratorSettings NewWorldSettings(BiomeLayoutKind? layout, LandShape? shape = null, bool byHeight = false) =>
        GeneratorSettings.ForNewWorld(Seed, [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None], 31, shape,
            layout is { } kind ? BiomeLayoutSettings.From(new(kind, BiomeLayout.DefaultShares(Data.Biomes)), Seed, shape) : null,
            byHeight, SingleBiome);

    private static World NewWorld(int size = 1024) => NewWorldGenerator.Create(new("Terrain biomes", size, NoiseAmplitude: 0, Biome: HandPainted),
        Data.Stamps, null);

    private string Save(World world, GeneratorSettings settings)
    {
        string path = Path.Combine(_directory, "world.7dmap");
        ProjectStore.Save(world, path, new() { Generator = settings });
        return path;
    }

    private string SaveFormatNine(World world, GeneratorSettings settings)
    {
        string path = Save(world, settings);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = zip.GetEntry("project.json")!;
        JsonNode manifest;
        using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
        manifest["Format"] = 9;
        var saved = manifest["Settings"]!["Generator"]!.AsObject();
        saved.Remove("BiomeMode");
        saved.Remove("OneBiomeColor");
        entry.Delete();
        using var output = zip.CreateEntry("project.json").Open();
        JsonSerializer.Serialize(output, manifest);
        return path;
    }

    private static void AssertBiomePlan(World world, GeneratorSettings settings, BiomeLayoutKind layout)
    {
        var expected = NewWorldGenerator.GenerateBiomes(world.Size, new(layout, settings.Biomes!.Shares), Data.Stamps,
            Seed, LandShapes.Build(world.Size, settings.Terrain.Shape));
        var colours = Colours(world);
        Assert.True(colours.Distinct().Count() > 1);
        Assert.Equal(Colours(expected), colours);
    }

    private static void Generate(World world, GeneratorSettings settings, UndoStack? undo = null, bool buildingWorld = false,
        GridRect? area = null)
    {
        var stages = new GeneratorStages(world, settings, Data);
        var edits = new EditRunner(undo ?? new UndoStack());
        edits.Failed += (_, failure) => throw failure.Error;
        Assert.True(edits.Run(world, "Generate terrain", session =>
            stages.Terrain(session, area: area, buildingWorld: buildingWorld, cancel: Cancel)));
    }

    private static BiomeHeightResult Repaint(World world, GeneratorSettings settings, UndoStack undo)
    {
        var stages = new GeneratorStages(world, settings, Data);
        var edits = new EditRunner(undo);
        edits.Failed += (_, failure) => throw failure.Error;
        BiomeHeightResult? result = null;
        Assert.True(edits.Run(world, "Repaint biomes", session => result = stages.RepaintBiomes(session, cancel: Cancel)));
        return Assert.IsType<BiomeHeightResult>(result);
    }

    private static uint BiomeAt(World world, int x, int z) => world.Biomes!.Palette[world.Biomes.Indices[x / 8, z / 8]];
    private static uint[] Colours(World world) => Colours(world.Biomes!);
    private static uint[] Colours(IndexedLayer layer) => layer.Indices.Data.Select(index => layer.Palette[index]).ToArray();

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
