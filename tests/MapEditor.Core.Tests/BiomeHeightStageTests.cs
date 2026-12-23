using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomeHeightStageTests
{
    private static readonly GeneratorData Data = new(StampLibrary.Empty, RwgMixer.Empty, PrefabLibrary.Empty, BiomeTable.Vanilla);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private const uint Existing = 0x123456;

    [Fact]
    public void Defaults_paint_by_height_and_keep_the_biome_below_sea_level()
    {
        float[] heights = [29, 31, 50, 82, 140];
        uint[] colors = [Existing, BiomeLayout.DesertColor, BiomeLayout.ForestColor, BiomeLayout.BurntColor, BiomeLayout.SnowColor];
        var world = WorldWithGround(x => heights[Math.Min(x / 200, 4)]);

        var result = Paint(world, new());

        for (int i = 0; i < colors.Length; i++) Assert.Equal(colors[i], BiomeAt(world, 100 + 200 * i, 512));
        Assert.DoesNotContain(BiomeLayout.WastelandColor, world.Biomes!.Palette);
        Assert.Equal(128 * 103, result.CellsChanged);
    }

    [Fact]
    public void Biome_bands_start_at_the_projects_sea_level()
    {
        var world = WorldWithGround(x => x < 512 ? 59 : 61);

        Paint(world, new() { SeaLevel = 60 });

        Assert.Equal(Existing, BiomeAt(world, 256, 512));
        Assert.Equal(BiomeLayout.DesertColor, BiomeAt(world, 768, 512));
    }

    [Fact]
    public void Seeded_noise_breaks_up_a_flat_contour()
    {
        int start = new BiomeBandOptions().Bands[2].Start;
        var world = WorldWithGround(_ => StampOp.DefaultWaterLevel + start);
        var sameSeed = world.Clone();
        var otherSeed = world.Clone();

        Paint(world, new());
        Paint(sameSeed, new());
        Paint(otherSeed, new() { Terrain = { Seed = 501 } });

        Assert.Contains(BiomeLayout.ForestColor, world.Biomes!.Palette);
        Assert.Contains(BiomeLayout.BurntColor, world.Biomes.Palette);
        Assert.Equal(world.Biomes.Indices.Data, sameSeed.Biomes!.Indices.Data);
        Assert.False(world.Biomes.Indices.Data.SequenceEqual(otherSeed.Biomes!.Indices.Data));
    }

    [Fact]
    public void Filler_stamp_changes_the_edges_when_available()
    {
        var world = WorldWithGround(_ => 72);
        var withStamp = world.Clone();
        var temp = Directory.CreateTempSubdirectory("mapeditor-biome-height-");
        try
        {
            // A 2 by 2 stamp, with opaque alpha on the east half.
            byte[] stamp = new byte[2 * 2 * 6];
            BitConverter.TryWriteBytes(stamp.AsSpan(8), ushort.MaxValue);
            BitConverter.TryWriteBytes(stamp.AsSpan(20), ushort.MaxValue);
            File.WriteAllBytes(Path.Combine(temp.FullName, "filler_biome_01.raw"), stamp);
            Paint(world, new());
            Paint(withStamp, new(), data: Data with { Stamps = StampLibrary.Load(temp.FullName) });

            Assert.Contains(Enumerable.Range(0, world.Biomes!.Indices.Data.Length), i =>
                world.Biomes.Palette[world.Biomes.Indices.Data[i]] != withStamp.Biomes!.Palette[withStamp.Biomes.Indices.Data[i]]);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void Snow_only_keeps_the_existing_biomes_in_the_other_bands()
    {
        var world = WorldWithGround(x => x < 512 ? 95 : 170);
        var settings = new GeneratorSettings { BiomeBands = { OnlyBandsThatAreOn = true } };
        settings.BiomeBands.Bands = settings.BiomeBands.Bands.Select(band => band.Color == BiomeLayout.SnowColor
            ? band with { Start = 120 } : band with { Enabled = false }).ToList();

        Paint(world, settings);
        Assert.Equal(Existing, BiomeAt(world, 256, 512));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 768, 512));

        settings.BiomeBands.OnlyBandsThatAreOn = false;
        Paint(world, settings);
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 256, 512));
    }

    [Fact]
    public void A_disabled_middle_band_can_keep_its_biome_or_take_the_band_below()
    {
        var world = WorldWithGround(_ => 48);
        var settings = new GeneratorSettings { BiomeBands = { OnlyBandsThatAreOn = true } };
        settings.BiomeBands.Bands[1] = settings.BiomeBands.Bands[1] with { Enabled = false };

        Paint(world, settings);
        Assert.Equal(Existing, BiomeAt(world, 256, 512));

        settings.BiomeBands.OnlyBandsThatAreOn = false;
        Paint(world, settings);
        Assert.Equal(BiomeLayout.DesertColor, BiomeAt(world, 256, 512));
    }

    [Fact]
    public void A_band_that_is_off_does_not_hide_a_band_that_is_on_at_the_same_height()
    {
        var world = WorldWithGround(_ => 90);
        var settings = new GeneratorSettings { BiomeBands = { OnlyBandsThatAreOn = true } };
        settings.BiomeBands.Bands = settings.BiomeBands.Bands.Select(band => band.Color switch
        {
            BiomeLayout.BurntColor => band with { Start = 40 },
            BiomeLayout.WastelandColor => band with { Start = 40, Enabled = false },
            BiomeLayout.SnowColor => band with { Start = 120 },
            _ => band,
        }).ToList();

        Paint(world, settings);

        Assert.Equal(BiomeLayout.BurntColor, BiomeAt(world, 256, 512));
    }

    [Fact]
    public void Built_town_cells_keep_their_biome_and_report_the_unique_area()
    {
        var world = WorldWithGround(_ => 140);
        var settings = new GeneratorSettings { Sites = [new() { Built = true, Cells = [[1, 1]] }, new() { Cells = [[3, 3]] }] };

        var result = Paint(world, settings);

        Assert.Equal(Existing, BiomeAt(world, 210, 210));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 510, 510));
        Assert.Equal(1, result.TownsKept);
        Assert.Equal(25_600, result.TownArea);
    }

    [Fact]
    public void Street_tile_town_footprints_include_a_margin_and_do_not_double_count_built_sites()
    {
        var world = WorldWithGround(_ => 140);
        var settings = new GeneratorSettings { Sites = [new() { Built = true, Cells = [[1, 1]] }] };
        foreach (int x in new[] { 150, 600, 750 })
            world.Prefabs.Add(new() { Name = "rwg_tile_residential_straight_01", Position = new(world.GridToWorld(x), 140, world.GridToWorld(150)) });

        var result = Paint(world, settings);

        Assert.Equal(2, result.TownsKept);
        Assert.Equal(Existing, BiomeAt(world, 590, 225));
        Assert.Equal(Existing, BiomeAt(world, 895, 225));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 555, 225));
        Assert.Equal(3, world.Prefabs.Count);
    }

    [Fact]
    public void Repaint_keeps_built_towns_and_done_marks_and_undo_restores_the_biomes()
    {
        var world = WorldWithGround(x => x < 512 ? 31 : 140);
        var settings = new GeneratorSettings
        {
            BiomeMode = TerrainBiomeMode.ByHeight,
            Done = [GeneratorStage.TownSites, GeneratorStage.Highways],
            RanEmpty = [GeneratorStage.Highways],
            Sites = [new() { Built = true, Cells = [[1, 1]] }],
        };
        var layer = world.Biomes!;
        byte[] original = [.. layer.Indices.Data];
        ushort[] ground = [.. world.Height.Data];
        var undo = new UndoStack();

        var result = Paint(world, settings, undo);

        Assert.Equal($"Kept the biome under 1 town ({0.026:0.###} km²).", result.TownSummary);
        Assert.Equal(Existing, BiomeAt(world, 210, 210));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 768, 512));
        Assert.Equal(ground, world.Height.Data);
        Assert.True(Assert.Single(settings.Sites).Built);
        Assert.Equal([GeneratorStage.TownSites, GeneratorStage.Highways], settings.Done.Order());
        Assert.Equal(GeneratorStage.Highways, Assert.Single(settings.RanEmpty));

        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Equal([Existing], layer.Palette);
        Assert.Equal(original, layer.Indices.Data);
        Assert.NotNull(undo.Redo());
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 768, 512));
    }

    [Fact]
    public void Repaint_under_towns_matches_height_bands_without_towns_and_keeps_skipped_cells()
    {
        var world = WorldWithGround(x => x < 200 ? 25 : x < 600 ? 140 : 81);
        var expected = world.Clone();
        var settings = new GeneratorSettings { BiomeBlendWidth = 128 };
        settings.BiomeBands.OnlyBandsThatAreOn = true;
        settings.BiomeBands.Bands =
        [
            new("Skip", BiomeLayout.ForestColor, 0, Enabled: false),
            new("Snow", BiomeLayout.SnowColor, 75),
        ];
        Paint(expected, settings);
        settings.RepaintUnderTowns = true;
        settings.Sites = [new() { Built = true, Cells = [[1, 1], [2, 1], [3, 1], [4, 1]] }];

        var result = Paint(world, settings);

        Assert.Equal(expected.Biomes!.Palette, world.Biomes!.Palette);
        Assert.Equal(expected.Biomes.Indices.Data, world.Biomes.Indices.Data);
        Assert.Equal(Existing, BiomeAt(world, 180, 220));
        Assert.Equal(Existing, BiomeAt(world, 670, 220));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 250, 220));
        Assert.Equal(1, result.TownsChanged);
    }

    [Fact]
    public void Repaint_keeps_the_old_dominant_colour_in_a_tie()
    {
        var world = WorldWithGround(x => x < 224 ? 25 : 140);
        var settings = new GeneratorSettings
        {
            RepaintUnderTowns = true,
            Sites = [new() { Built = true, Cells = [[1, 1]] }],
        };

        var result = Paint(world, settings);

        Assert.Equal(Existing, BiomeAt(world, 220, 220));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 228, 220));
        Assert.Equal(0, result.TownsChanged);
        Assert.Null(result.TownSummary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancelling_partway_restores_the_biome_layer_and_leaves_no_undo_step(bool repaintUnderTowns)
    {
        var world = WorldWithGround(_ => 140);
        var settings = new GeneratorSettings
        {
            BiomeMode = TerrainBiomeMode.ByHeight, RepaintUnderTowns = repaintUnderTowns,
            Sites = [new() { Built = true, Cells = [[1, 1]] }],
        };
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var stages = new GeneratorStages(world, settings, Data);
        var progress = new SyncProgress(done => { if (done >= 0.5) cancel.Cancel(); });

        Assert.False(edits.Run(world, "Repaint biomes", session => stages.RepaintBiomes(session, progress: progress, cancel: cancel.Token)));

        Assert.Equal([Existing], world.Biomes!.Palette);
        Assert.All(world.Biomes.Indices.Data, index => Assert.Equal(0, index));
        Assert.False(undo.CanUndo);
        Assert.Empty(settings.Done);
    }

    [Fact]
    public void Terrain_paints_the_new_heights_and_one_undo_restores_ground_and_biomes()
    {
        var world = WorldWithGround(_ => 140);
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 31 }, BiomeMode = TerrainBiomeMode.ByHeight };
        ushort[] before = [.. world.Height.Data];
        var undo = new UndoStack();

        var result = GenerateTerrain(world, settings, Data, undo);

        Assert.Equal(128 * 128, result.BiomeBands?.CellsChanged);
        Assert.Equal(BiomeLayout.DesertColor, BiomeAt(world, 512, 512));
        Assert.Equal(GeneratorStage.Terrain, Assert.Single(settings.Done));
        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Equal(before, world.Height.Data);
        Assert.Equal([Existing], world.Biomes!.Palette);
        Assert.All(world.Biomes.Indices.Data, index => Assert.Equal(0, index));
        Assert.Empty(settings.Done);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_same_terrain_seed_keeps_its_heights_after_repainting_bands(bool plannedLayout)
    {
        var temp = Directory.CreateTempSubdirectory("mapeditor-biome-height-");
        try
        {
            // Give each mountain stamp a solid raised centre so different tile plans change the heights.
            byte[] stamp = new byte[16 * 16 * 6];
            for (int i = 0; i < stamp.Length; i += 6)
            {
                BitConverter.TryWriteBytes(stamp.AsSpan(i), ushort.MaxValue);
                BitConverter.TryWriteBytes(stamp.AsSpan(i + 2), ushort.MaxValue);
            }
            File.WriteAllBytes(Path.Combine(temp.FullName, "mountains_01.raw"), stamp);
            var data = Data with { Stamps = StampLibrary.Load(temp.FullName) };
            var world = WorldWithGround(_ => 35);
            var settings = new GeneratorSettings
            {
                Terrain = { Seed = 501, Weights = new(0, 0, 1) },
                BiomeMode = TerrainBiomeMode.ByHeight,
            };
            settings.Terrain.BiomeWeights[RwgBiome.Forest] = new(1, 0, 0);
            if (plannedLayout)
                settings.Biomes = BiomeLayoutSettings.From(new(BiomeLayoutKind.Line,
                    [new("wasteland", BiomeLayout.WastelandColor, 1)]), 50, null);
            var undo = new UndoStack();
            var first = GenerateTerrain(world, settings, data, undo);
            ushort[] heights = [.. world.Height.Data];
            Assert.All(first.Terrain.Plan, tile => Assert.Equal(TerrainType.Mountains, tile));
            Assert.True(heights.Max() > World.MetresToHeight(35));

            settings.BiomeBands.Bands = [new("Wasteland", BiomeLayout.WastelandColor, 0)];
            Paint(world, settings, undo, data);
            Assert.Equal(BiomeLayout.WastelandColor, BiomeAt(world, 512, 512));

            var second = GenerateTerrain(world, settings, data, undo, previousMask: first.Terrain.Mask);
            Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data), "Repainting changed the next run's heights.");
            Assert.Equal(first.Terrain.Plan, second.Terrain.Plan);
            Assert.Equal(0, second.Terrain.Mask.Count);
        }
        finally { temp.Delete(recursive: true); }
    }

    [Fact]
    public void Area_terrain_paints_only_in_the_area_and_its_blend_band()
    {
        var world = WorldWithGround(_ => 50);
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 50 }, BiomeMode = TerrainBiomeMode.ByHeight };
        var area = new GridRect(1, 1, 2, 2);

        var result = GenerateTerrain(world, settings, Data, new UndoStack(), area);

        Assert.Equal(64 * 64, result.BiomeBands?.CellsChanged);
        Assert.Equal(BiomeLayout.ForestColor, BiomeAt(world, 256, 256));
        Assert.Equal(BiomeLayout.ForestColor, BiomeAt(world, 128, 256));
        Assert.Equal(BiomeLayout.ForestColor, BiomeAt(world, 639, 639));
        Assert.Equal(Existing, BiomeAt(world, 127, 256));
        Assert.Equal(Existing, BiomeAt(world, 640, 639));
    }

    [Fact]
    public void Selected_area_terrain_by_height_keeps_a_nearby_towns_biome_with_repaint_under_towns_on()
    {
        var world = WorldWithGround(_ => 50);
        var area = new GridRect(2, 1, 3, 2);
        int edge = TerrainStage.RunRegion(area, world.Size).X0;
        world.Prefabs.Add(new()
        {
            Name = "rwg_tile_residential_straight_01",
            Position = new(world.GridToWorld(edge - TownSiteStage.Cell - 8), 50, world.GridToWorld(300)),
        });
        var expected = world.Clone();
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 50 }, BiomeMode = TerrainBiomeMode.ByHeight };
        var baseline = GenerateTerrain(expected, settings.Clone(), Data, new UndoStack(), area);
        settings.RepaintUnderTowns = true;

        var result = GenerateTerrain(world, settings, Data, new UndoStack(), area);

        Assert.Equal(1, baseline.BiomeBands?.TownsKept);
        Assert.Equal(baseline.BiomeBands, result.BiomeBands);
        Assert.Equal(Existing, BiomeAt(world, edge + 4, 360));
        Assert.Equal(BiomeLayout.ForestColor, BiomeAt(world, edge + 20, 360));
        Assert.Equal(expected.Biomes!.Indices.Data, world.Biomes!.Indices.Data);
        Assert.Single(world.Prefabs);
    }

    [Fact]
    public void Height_area_blend_does_not_take_patches_from_outside_the_repainted_region()
    {
        var world = WorldWithGround(_ => 50);
        var settings = new GeneratorSettings
        {
            Terrain = { BaseHeight = 50 }, BiomeMode = TerrainBiomeMode.ByHeight, BiomeBlendWidth = 128,
        };
        var area = new GridRect(1, 1, 2, 2);

        GenerateTerrain(world, settings, Data, new UndoStack(), area);

        // The cells outside keep the old biome. They must not mix into the newly painted bands at the region's edge.
        var painted = TerrainStage.RunRegion(area, world.Size);
        for (int z = 4; z < world.Size; z += 8)
            for (int x = 4; x < world.Size; x += 8)
                Assert.Equal(painted.Contains(x, z) ? BiomeLayout.ForestColor : Existing, BiomeAt(world, x, z));
    }

    [Fact]
    public void Height_borders_mix_throughout_the_repainted_terrain_feather()
    {
        var sharp = WorldWithGround(_ => 34);
        var mixed = sharp.Clone();
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 112 }, BiomeMode = TerrainBiomeMode.ByHeight };
        var area = new GridRect(1, 1, 2, 2);
        GenerateTerrain(sharp, settings, Data, new UndoStack(), area);
        settings.BiomeBlendWidth = 128;
        GenerateTerrain(mixed, settings, Data, new UndoStack(), area);

        var painted = TerrainStage.RunRegion(area, sharp.Size);
        var selected = area.Scale(TerrainStage.TileSize);
        int featherChanges = 0;
        for (int z = 4; z < sharp.Size; z += 8)
            for (int x = 4; x < sharp.Size; x += 8)
                if (BiomeAt(sharp, x, z) != BiomeAt(mixed, x, z))
                {
                    Assert.True(painted.Contains(x, z));
                    if (!selected.Contains(x, z) && BiomeAt(mixed, x, z) != Existing) featherChanges++;
                }
        Assert.True(featherChanges > 0);
    }

    [Fact]
    public void A_submerged_biome_cannot_spread_onto_a_height_painted_shore()
    {
        var world = WorldWithGround(x => x < 512 ? 29 : 31);
        var settings = new GeneratorSettings { BiomeBlendWidth = 128 };

        Paint(world, settings);

        for (int z = 4; z < world.Size; z += 8)
            for (int x = 4; x < world.Size; x += 8)
                Assert.Equal(x < 512 ? Existing : BiomeLayout.DesertColor, BiomeAt(world, x, z));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Height_blend_uses_the_terrain_seed_even_with_a_saved_layout(bool generateTerrain)
    {
        var first = WorldWithGround(x => x < 512 ? 43 : 85);
        var second = first.Clone();
        var settings = new GeneratorSettings
        {
            BiomeMode = TerrainBiomeMode.ByHeight, Terrain = { BaseHeight = 34, Seed = 23 },
            Biomes = new() { Seed = 47 }, BiomeBlendWidth = 128,
        };
        Apply(first);
        settings.Biomes.Seed++;
        Apply(second);

        Assert.Equal(first.Biomes!.Indices.Data, second.Biomes!.Indices.Data);

        void Apply(World world)
        {
            if (generateTerrain) GenerateTerrain(world, settings, Data, new UndoStack(), new(1, 1, 3, 3));
            else Paint(world, settings);
        }
    }

    [Fact]
    public void Height_mode_puts_back_old_mountain_paint_only_in_the_area_it_regenerates()
    {
        var world = WorldWithGround(_ => 50);
        var biomes = world.Biomes!;
        biomes.Palette.Add(BiomeLayout.SnowColor);
        biomes.Indices[16, 16] = 1;
        biomes.Indices[80, 80] = 1;
        var old = new BiomeMaskRecord();
        old.Note(16 + 16 * biomes.Indices.Width, 0, 1);
        old.Note(80 + 80 * biomes.Indices.Width, 0, 1);
        var settings = new GeneratorSettings { Terrain = { BaseHeight = 50 }, BiomeMode = TerrainBiomeMode.ByHeight };
        settings.BiomeBands.Bands = [new("Snow", BiomeLayout.SnowColor, 70, Enabled: false)];

        var result = GenerateTerrain(world, settings, Data, new UndoStack(), new(1, 1, 2, 2), old);

        Assert.Equal(Existing, BiomeAt(world, 128, 128));
        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 640, 640));
        Assert.Equal(128 * 80 + 80, Assert.Single(result.Terrain.Mask.Cells));
        Assert.Equal(2, old.Count);
    }

    [Fact]
    public void Repaint_discards_a_mountain_paint_record_even_when_its_colour_matches_the_band()
    {
        var world = WorldWithGround(_ => 140);
        var biomes = world.Biomes!;
        biomes.Palette.Add(BiomeLayout.SnowColor);
        biomes.Indices[0, 0] = 1;
        var mask = new BiomeMaskRecord();
        mask.Note(0, 0, 1);

        Paint(world, new(), mask: mask);

        Assert.Equal(BiomeLayout.SnowColor, BiomeAt(world, 0, 0));
        Assert.Equal(0, mask.Count);
    }

    [Fact]
    public void Old_project_and_preset_load_with_default_height_bands()
    {
        string samples = Path.Combine(AppContext.BaseDirectory, "SaveSamples");
        ProjectStore.Load(Path.Combine(samples, "v2.6.0.7dmap"), out var project);
        var preset = JsonSerializer.Deserialize<GeneratorPreset>(File.ReadAllText(Path.Combine(samples, "v2.6.0-preset.json")))!;
        var settings = Assert.IsType<GeneratorSettings>(project.Generator);

        AssertDefaults(settings.BiomeBands);
        settings.BiomeBands.Bands.Clear();
        settings.Apply(preset);
        AssertDefaults(settings.BiomeBands);

        static void AssertDefaults(BiomeBandOptions bands)
        {
            Assert.False(bands.ByHeight);
            Assert.False(bands.OnlyBandsThatAreOn);
            Assert.Equal([0, 6, 42, 56, 70], bands.Bands.Select(band => band.Start));
            Assert.Equal(BiomeLayout.WastelandColor, Assert.Single(bands.Bands, band => !band.Enabled).Color);
        }
    }

    [Fact]
    public void Preset_copies_the_band_settings_and_preserves_the_worlds_mode()
    {
        var source = new GeneratorSettings { BiomeMode = TerrainBiomeMode.ByHeight, BiomeBands = { OnlyBandsThatAreOn = true } };
        source.BiomeBands.Bands[0] = source.BiomeBands.Bands[0] with { Start = 2 };
        var preset = source.ToPreset("Height bands");
        Assert.DoesNotContain("ByHeight", JsonSerializer.Serialize(preset));
        var destination = new GeneratorSettings();
        destination.BiomeMode = TerrainBiomeMode.ByHeight;

        destination.Apply(preset);

        Assert.True(destination.BiomeBands.ByHeight);
        var layoutWorld = new GeneratorSettings();
        layoutWorld.Apply(preset);
        Assert.False(layoutWorld.BiomeBands.ByHeight);
        Assert.True(destination.BiomeBands.OnlyBandsThatAreOn);
        Assert.Equal(2, destination.BiomeBands.Bands[0].Start);
        Assert.NotSame(source.Clone().BiomeBands.Bands, source.BiomeBands.Bands);
    }

    [Fact]
    public void New_world_height_mode_starts_with_forest_and_opt_in_survives_the_project_save()
    {
        var oldPreferences = JsonSerializer.Deserialize<NewWorldPreferences>("{\"GeneratesBiomes\":true}")!;
        Assert.False(oldPreferences.BiomesByHeight);
        var preferences = oldPreferences with { BiomesByHeight = true, GeneratesBiomes = false, Shape = LandShapeKind.Peninsula };
        preferences = JsonSerializer.Deserialize<NewWorldPreferences>(JsonSerializer.Serialize(preferences))!
            .Normalize(BiomeTable.Vanilla, BuiltInPresets.All);
        Assert.True(preferences.BiomesByHeight);

        var shape = new LandShape { Kind = preferences.Shape };
        var options = new NewWorldOptions("Height bands", 1024, NoiseAmplitude: 0, Biome: Existing, Shape: shape, BiomesByHeight: true);
        var world = NewWorldGenerator.Create(options, StampLibrary.Empty, null);
        var settings = GeneratorSettings.ForNewWorld(options.Seed, preferences.Edges, options.BaseHeight, shape, biomesByHeight: options.BiomesByHeight);
        Assert.Equal([BiomeLayout.ForestColor], world.Biomes!.Palette);
        var temp = Directory.CreateTempSubdirectory("mapeditor-biome-height-");
        try
        {
            string path = Path.Combine(temp.FullName, "world.7dmap");
            ProjectStore.Save(world, path, new() { Generator = settings });
            ProjectStore.Load(path, out var saved);
            Assert.True(saved.Generator!.BiomeBands.ByHeight);
            Assert.Equal(settings.BiomeBands.Bands, saved.Generator.BiomeBands.Bands);
        }
        finally { temp.Delete(recursive: true); }
    }

    private static TerrainRunResult GenerateTerrain(World world, GeneratorSettings settings, GeneratorData data, UndoStack undo,
        GridRect? area = null, BiomeMaskRecord? previousMask = null)
    {
        var stages = new GeneratorStages(world, settings, data);
        TerrainRunResult? result = null;
        var edits = new EditRunner(undo);
        edits.Failed += (_, failure) => throw failure.Error;
        Assert.True(edits.Run(world, "Generate terrain", session =>
            result = stages.Terrain(session, area: area, previousMask: previousMask, cancel: Cancel).Result));
        return Assert.IsType<TerrainRunResult>(result);
    }

    private static BiomeHeightResult Paint(World world, GeneratorSettings settings, UndoStack? undo = null,
        GeneratorData? data = null, BiomeMaskRecord? mask = null)
    {
        settings.BiomeMode = TerrainBiomeMode.ByHeight;
        var stages = new GeneratorStages(world, settings, data ?? Data);
        BiomeHeightResult? result = null;
        var edits = new EditRunner(undo ?? new UndoStack());
        edits.Failed += (_, failure) => throw failure.Error;
        Assert.True(edits.Run(world, "Repaint biomes", session => result = stages.RepaintBiomes(session, mask, cancel: Cancel)));
        return Assert.IsType<BiomeHeightResult>(result);
    }

    private static uint BiomeAt(World world, int x, int z) => world.Biomes!.Palette[world.Biomes.Indices[x / 8, z / 8]];

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private static World WorldWithGround(Func<int, float> height)
    {
        var world = NewWorldGenerator.Create(new("Height bands", 1024, NoiseAmplitude: 0, Biome: Existing), StampLibrary.Empty, null);
        var row = Enumerable.Range(0, world.Size).Select(x => World.MetresToHeight(height(x))).ToArray();
        for (int z = 0; z < world.Size; z++) row.CopyTo(world.Height.Row(z));
        return world;
    }
}
