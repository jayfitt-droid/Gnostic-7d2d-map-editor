using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class GeneratorSeedTests
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [Fact]
    public void World_seed_refreshes_every_stage_seed_with_one_notification()
    {
        var settings = new GeneratorSettings();
        settings.SetWorldSeed(123);
        var edits = new List<bool>();
        var notifications = new List<string?>();
        var fields = new GeneratorSeedFields(() => settings, edits.Add);
        fields.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        var expected = new GeneratorSettings();
        expected.SetWorldSeed(456);

        fields.World = 456;

        Assert.Equal(new[] { string.Empty }, notifications);
        Assert.Equal(new[] { true }, edits);
        Assert.Equal(new[] { expected.WorldSeed, expected.Terrain.Seed, expected.Terrain.Shape.Seed, expected.Terrain.Erosion.Seed,
            expected.Towns.Seed, expected.Features.Seed, expected.Highways.Seed, expected.Wilderness.Seed,
            expected.Spawns.Seed, expected.WorldSeed }, new[] { fields.World, fields.Terrain, fields.Coast, fields.Erosion,
            fields.Town, fields.Feature, fields.Highway, fields.Wilderness, fields.Spawn, fields.Biome });

        notifications.Clear();
        edits.Clear();
        fields.World = fields.World;
        fields.Terrain = fields.Terrain;
        fields.Coast = fields.Coast;
        fields.Erosion = fields.Erosion;
        fields.Town = fields.Town;
        fields.Feature = fields.Feature;
        fields.Highway = fields.Highway;
        fields.Wilderness = fields.Wilderness;
        fields.Spawn = fields.Spawn;
        fields.Biome = 987;
        Assert.Equal(456, fields.Biome);
        Assert.Empty(edits);
        Assert.Empty(notifications);
    }

    [Fact]
    public void Seed_fields_refresh_from_the_current_settings_without_marking_an_edit()
    {
        var settings = new GeneratorSettings { WorldSeed = 10 };
        var edits = new List<bool>();
        var notifications = new List<string?>();
        var fields = new GeneratorSeedFields(() => settings, edits.Add);
        fields.PropertyChanged += (_, e) => notifications.Add(e.PropertyName);
        settings = new GeneratorSettings { WorldSeed = 20, Biomes = new() { Seed = 30 } };

        fields.Refresh();

        Assert.Equal(20, fields.World);
        Assert.Equal(30, fields.Biome);
        Assert.Empty(edits);
        Assert.Equal(new[] { string.Empty }, notifications);
        notifications.Clear();
        fields.Biome = 40;
        Assert.Equal(40, settings.Biomes.Seed);
        Assert.Equal(new[] { false }, edits);
        Assert.Equal(new[] { string.Empty }, notifications);
    }

    [Theory]
    [InlineData("Terrain")]
    [InlineData("Coast")]
    [InlineData("Features")]
    [InlineData("Wilderness")]
    [InlineData("Spawns")]
    public async Task Failed_and_cancelled_rerolls_restore_the_seed_and_save_point(string field)
    {
        var settings = new GeneratorSettings();
        var before = GeneratorSeeds.Of(settings);
        var seeds = ChangeSeed(before, field);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var world = TestWorlds.Flat(64);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);

        GeneratorSeeds? used = null;
        Assert.False(await runner.RunInBackgroundAsync(world, "Re-roll", _ =>
        {
            used = GeneratorSeeds.Of(settings);
            throw new InvalidOperationException("Failed to run the stage.");
        }, session => GeneratorEditState.Reroll(session, settings, seeds), Cancel));
        Assert.Equal(seeds, used);
        Assert.Equal(before, GeneratorSeeds.Of(settings));

        // Cancel after the worker finishes, before it can commit the edit.
        used = null;
        Assert.False(await runner.RunInBackgroundAsync(world, "Re-roll", _ =>
        {
            used = GeneratorSeeds.Of(settings);
            cancel.Cancel();
        }, session => GeneratorEditState.Reroll(session, settings, seeds), cancel.Token));
        Assert.Equal(seeds, used);
        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.False(undo.CanUndo);
        Assert.True(undo.AtSavePoint);
    }

    [Fact]
    public async Task Failed_preparation_rolls_back_a_coast_reroll()
    {
        var settings = CoastSettings();
        var before = GeneratorSeeds.Of(settings);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        Assert.False(await runner.RunInBackgroundAsync(TestWorlds.Flat(64), "Re-roll coast", _ => { }, session =>
        {
            GeneratorEditState.Reroll(session, settings, ChangeSeed(before, "Coast"));
            throw new InvalidOperationException("Failed to prepare the stage.");
        }, Cancel));

        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.Equal(TerrainBiomeMode.CurrentLayout, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.PerIsland, settings.Biomes!.Layout);
        Assert.False(undo.CanUndo);
    }

    [Theory]
    [InlineData("World")]
    [InlineData("Terrain")]
    [InlineData("Coast")]
    [InlineData("Erosion")]
    [InlineData("Towns")]
    [InlineData("Features")]
    [InlineData("Highways")]
    [InlineData("Wilderness")]
    [InlineData("Spawns")]
    [InlineData("Biomes")]
    public async Task A_seed_change_alone_creates_an_undo_step(string field)
    {
        var settings = new GeneratorSettings { Biomes = new() };
        var before = GeneratorSeeds.Of(settings);
        var seeds = ChangeSeed(before, field);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var world = TestWorlds.Flat(64);

        Assert.True(await runner.RunInBackgroundAsync(world, "Re-roll", _ => { },
            session => GeneratorEditState.Reroll(session, settings, seeds), Cancel));
        Assert.Equal(seeds, GeneratorSeeds.Of(settings));
        Assert.False(undo.AtSavePoint);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.True(undo.AtSavePoint);
        Assert.NotNull(undo.Redo());
        Assert.Equal(seeds, GeneratorSeeds.Of(settings));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Coast_reroll_fits_biomes_and_restores_the_choice_on_rollback_undo_and_redo(bool cancelRun)
    {
        var settings = CoastSettings();
        var layout = settings.Biomes!;
        var before = GeneratorSeeds.Of(settings);
        var seeds = ChangeSeed(before, "Coast");
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var world = TestWorlds.Flat(64);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        TerrainBiomeMode? modeUsed = null;
        BiomeLayoutKind? patternUsed = null;

        Assert.False(await runner.RunInBackgroundAsync(world, "Re-roll coast", _ =>
        {
            modeUsed = settings.BiomeMode;
            patternUsed = layout.Layout;
            if (cancelRun) cancel.Cancel();
            else throw new InvalidOperationException("Failed to generate the coast.");
        }, session => GeneratorEditState.Reroll(session, settings, seeds), cancel.Token));
        Assert.Equal(TerrainBiomeMode.AllBiomes, modeUsed);
        Assert.Equal(BiomeLayoutKind.CenterForest, patternUsed);
        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.Equal(TerrainBiomeMode.CurrentLayout, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.PerIsland, layout.Layout);

        Assert.True(await runner.RunInBackgroundAsync(world, "Re-roll coast", _ => { },
            session => GeneratorEditState.Reroll(session, settings, seeds), Cancel));
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.CenterForest, layout.Layout);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.Equal(TerrainBiomeMode.CurrentLayout, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.PerIsland, layout.Layout);
        Assert.NotNull(undo.Redo());
        Assert.Equal(seeds, GeneratorSeeds.Of(settings));
        Assert.Same(layout, settings.Biomes);
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.CenterForest, layout.Layout);
    }

    [Theory]
    [InlineData(TerrainBiomeMode.OneBiome, BiomeLayoutKind.CenterForest)]
    [InlineData(TerrainBiomeMode.AllBiomes, BiomeLayoutKind.Line)]
    public void Coast_undo_and_redo_keep_a_later_biome_choice(TerrainBiomeMode mode, BiomeLayoutKind pattern)
    {
        var settings = CoastSettings();
        var before = GeneratorSeeds.Of(settings);
        var seeds = ChangeSeed(before, "Coast");
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Assert.True(runner.Run(TestWorlds.Flat(64), "Re-roll coast", session =>
            GeneratorEditState.Reroll(session, settings, seeds)));
        settings.BiomeMode = mode;
        settings.Biomes!.Layout = pattern;

        Assert.NotNull(undo.Undo());
        Assert.Equal(before, GeneratorSeeds.Of(settings));
        Assert.Equal(mode, settings.BiomeMode);
        Assert.Equal(pattern, settings.Biomes.Layout);
        Assert.NotNull(undo.Redo());
        Assert.Equal(seeds, GeneratorSeeds.Of(settings));
        Assert.Equal(mode, settings.BiomeMode);
        Assert.Equal(pattern, settings.Biomes.Layout);
    }

    [Fact]
    public void Coast_undo_and_redo_keep_a_layout_made_after_the_reroll()
    {
        var settings = CoastSettings();
        settings.Biomes = null;
        var before = GeneratorSeeds.Of(settings);
        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(TestWorlds.Flat(64), "Re-roll coast", session =>
            GeneratorEditState.Reroll(session, settings, ChangeSeed(before, "Coast"))));
        settings.BiomeMode = TerrainBiomeMode.AllBiomes;
        var layout = settings.Biomes = new() { Seed = 77 };

        Assert.NotNull(undo.Undo());
        Assert.Equal(before.Coast, settings.Terrain.Shape.Seed);
        Assert.Same(layout, settings.Biomes);
        Assert.Equal(77, layout.Seed);
        Assert.NotNull(undo.Redo());
        Assert.Equal(before.Coast + 1, settings.Terrain.Shape.Seed);
        Assert.Same(layout, settings.Biomes);
        Assert.Equal(77, layout.Seed);
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
    }

    [Fact]
    public async Task Coast_reroll_can_restore_a_choice_adjusted_after_generation()
    {
        var settings = CoastSettings();
        settings.BiomeMode = TerrainBiomeMode.PerIsland;
        settings.GeneratedLand = new LandShape { Kind = LandShapeKind.Archipelago };
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var seeds = ChangeSeed(GeneratorSeeds.Of(settings), "Coast");
        Action? recordChoice = null;

        Assert.True(await runner.RunInBackgroundAsync(TestWorlds.Flat(64), "Re-roll coast",
            _ => settings.GeneratedLand = settings.Terrain.Shape.Clone(),
            session => recordChoice = GeneratorEditState.Reroll(session, settings, seeds), Cancel, _ =>
            {
                // The new island drops the PerIsland choice that was available on the old land.
                Assert.False(settings.CanSelectPerIslandBiomes);
                settings.BiomeMode = TerrainBiomeMode.AllBiomes;
                settings.Biomes!.Layout = BiomeLayoutKind.CenterForest;
                recordChoice!();
            }));

        Assert.NotNull(undo.Undo());
        Assert.True(settings.CanSelectPerIslandBiomes);
        Assert.Equal(TerrainBiomeMode.PerIsland, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.PerIsland, settings.Biomes!.Layout);
        Assert.NotNull(undo.Redo());
        Assert.False(settings.CanSelectPerIslandBiomes);
        Assert.Equal(TerrainBiomeMode.AllBiomes, settings.BiomeMode);
        Assert.Equal(BiomeLayoutKind.CenterForest, settings.Biomes.Layout);
    }

    [Theory]
    [InlineData("Features")]
    [InlineData("Wilderness")]
    [InlineData("Spawns")]
    public void Undo_of_a_reroll_that_places_nothing_restores_the_seed(string field)
    {
        var settings = new GeneratorSettings();
        settings.Spawns.Min = 0;
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var world = TestWorlds.FlatWithForestAndDesert(512);
        var stages = new GeneratorStages(world, settings,
            new GeneratorData(StampLibrary.Empty, RwgMixer.Empty, PrefabLibrary.Empty, BiomeTable.Vanilla));
        var before = GeneratorSeeds.Of(settings);
        var seeds = ChangeSeed(before, field);

        Assert.True(runner.Run(world, "Generate", RunStage));
        Assert.True(runner.Run(world, "Re-roll", session =>
        {
            GeneratorEditState.Reroll(session, settings, seeds);
            RunStage(session);
        }));
        Assert.Equal(seeds, GeneratorSeeds.Of(settings));
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, GeneratorSeeds.Of(settings));

        void RunStage(EditSession session)
        {
            if (field == "Features") Assert.Empty(stages.Features(session, cancel: Cancel).Result.Added);
            else if (field == "Wilderness") Assert.Empty(stages.Wilderness(session, cancel: Cancel).Result.Added);
            else Assert.Equal(0, stages.Spawns(session, cancel: Cancel).Result.Added);
        }
    }

    private static GeneratorSettings CoastSettings()
    {
        var settings = new GeneratorSettings { Biomes = new() { Layout = BiomeLayoutKind.PerIsland } };
        settings.Terrain.Shape.Kind = LandShapeKind.Island;
        settings.Biomes.PlannedFor = settings.Terrain.Shape.Clone();
        return settings;
    }

    private static GeneratorSeeds ChangeSeed(GeneratorSeeds seeds, string field) => field switch
    {
        "World" => seeds with { World = seeds.World + 1 },
        "Terrain" => seeds with { Terrain = seeds.Terrain + 1 },
        "Coast" => seeds with { Coast = seeds.Coast + 1 },
        "Erosion" => seeds with { Erosion = seeds.Erosion + 1 },
        "Towns" => seeds with { Towns = seeds.Towns + 1 },
        "Features" => seeds with { Features = seeds.Features + 1 },
        "Highways" => seeds with { Highways = seeds.Highways + 1 },
        "Wilderness" => seeds with { Wilderness = seeds.Wilderness + 1 },
        "Spawns" => seeds with { Spawns = seeds.Spawns + 1 },
        "Biomes" => seeds with { Biomes = seeds.Biomes + 1 },
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };
}
