using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TerrainStageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-terrain-").FullName;
    private readonly StampLibrary _stamps;

    public TerrainStageTests()
    {
        // Game-like stamps: a constant 255 m height with the shape in a round alpha falloff.
        foreach (var name in new[] { "plains_01", "hills_01", "mountains_01", "desert_mountains_01", "land_border_01" })
            WriteRoundStamp(Path.Combine(_dir, name + ".raw"), 256);
        _stamps = StampLibrary.Load(_dir);
    }

    [Fact]
    public void Terrain_erosion_is_opt_in_and_default_output_matches_the_original()
    {
        var settings = new TerrainOptions { Weights = new(0, 0, 1), Seed = 17 };
        Assert.False(settings.Erosion.Enabled);
        var world = TwoBiomes(512, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var runner = new EditRunner(new UndoStack());
        var cancel = TestContext.Current.CancellationToken;
        Assert.True(runner.Run(world, "Terrain", session =>
            TerrainStage.Run(world, settings, _stamps, Mixer, null, null, session, cancel: cancel)));

        string digest = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(world.Height.Data.AsSpan())));
        // Height bytes from the same fixture before erosion was added.
        Assert.Equal("E5C3757172FA3175205800562BB2A7C8D30E00F09DDFC28DD6FBBBAEBF431CB5", digest);
        var before = world.Height.Clone();
        var withErosion = settings.Clone();
        withErosion.Erosion = new(Enabled: true, Strength: 1, Seed: 42);
        Assert.True(runner.Run(world, "Terrain", session =>
            TerrainStage.Run(world, withErosion, _stamps, Mixer, null, null, session, cancel: cancel)));
        Assert.False(world.Height.Data.AsSpan().SequenceEqual(before.Data));
    }

    [Fact]
    public void Terrain_stage_erosion_uses_the_stored_footprint_of_an_unknown_prefab()
    {
        var clean = TwoBiomes(512, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var withPrefab = clean.Clone();
        var withoutFacts = clean.Clone();
        var facts = new StoredPrefabInfo("missing_poi", new(144, 20, 192), 0, 0, [], 0, false, false, false);
        foreach (var world in new[] { withPrefab, withoutFacts })
            world.Prefabs.Add(new()
            {
                Name = facts.Name, Position = new(world.GridToWorld(64), 40, world.GridToWorld(64)), Rotation = 1,
            });
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla, [facts]);
        var settings = new GeneratorSettings { Terrain = { Weights = new(0, 0, 1), Seed = 17 } };
        var runner = new EditRunner(new UndoStack());
        Generate(clean, data);
        settings.Terrain.Erosion = new(Enabled: true, Strength: 1);
        Generate(withPrefab, data);
        Generate(withoutFacts, data with { StoredPrefabs = null });

        for (int z = 64; z < 208; z++)
            Assert.True(clean.Height.Row(z)[64..256].SequenceEqual(withPrefab.Height.Row(z)[64..256]));
        Assert.Contains(Enumerable.Range(72, 130),
            z => !clean.Height.Row(z)[72..240].SequenceEqual(withoutFacts.Height.Row(z)[72..240]));

        void Generate(World world, GeneratorData gameData) =>
            Assert.True(runner.Run(world, "Terrain", session =>
                new GeneratorStages(world, settings.Clone(), gameData, addOnly: true)
                    .Terrain(session, cancel: TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void Terrain_erosion_also_wears_the_ground_between_the_parts_of_a_lifted_group()
    {
        var shop = new PrefabInfo("shop", "", new(40, 10, 60), 0, 0, 0, [], null);
        var library = PrefabLibrary.Of([shop]);
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new(shop.Name, new(0, 40, 0), 0), new(shop.Name, new(88, 40, 0), 0)]), library);
        var grouped = TwoBiomes(512, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(grouped, "Place", s => new PoiGroupPlacer(grouped, library).Place(group, 200, 200, 0, s)));
        // The same parts as normal prefabs, on the same ground: they protect only their own footprints.
        var loose = grouped.Clone();
        foreach (var prefab in loose.Prefabs) prefab.Group = null;
        var uneroded = loose.Clone();
        Generate(grouped, 1);
        Generate(loose, 1);
        Generate(uneroded, 0);

        var selected = new PrefabGroup(grouped, library, [grouped.Prefabs[0]], []);
        Assert.True(runner.Run(grouped, "Delete", s => Assert.Null(selected.Delete(s))));
        Assert.Empty(grouped.Prefabs);
        Assert.Equal(loose.Height.Data, grouped.Height.Data);
        Assert.NotEqual(uneroded.Height[200, 200], loose.Height[200, 200]);

        void Generate(World world, float strength)
        {
            var options = new TerrainOptions { Weights = new(0, 0, 1), Seed = 17, Erosion = new(strength > 0, strength) };
            Assert.True(runner.Run(world, "Terrain", session => TerrainStage.Run(world, options, _stamps, Mixer, null, null, session,
                prefabs: library, cancel: TestContext.Current.CancellationToken)));
        }
    }

    [Fact]
    public void An_enabled_terrain_pass_uses_a_positive_minimum_strength()
    {
        var world = TwoBiomes(512, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var minimum = world.Clone();
        var disabled = world.Clone();
        var options = new TerrainOptions { Weights = new(0, 0, 1), Seed = 17 };
        Run(disabled, options);
        options.Erosion = new(Enabled: true, Strength: 0);
        Run(world, options);
        options.Erosion = options.Erosion with { Strength = (float)ErosionSettings.MinimumPassStrength };
        Run(minimum, options);
        Assert.False(disabled.Height.Data.AsSpan().SequenceEqual(world.Height.Data));
        Assert.True(minimum.Height.Data.AsSpan().SequenceEqual(world.Height.Data));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_edges_flood_connected_low_ground_only_when_ground_is_kept(bool generateTerrain)
    {
        WriteRoundStamp(Path.Combine(_dir, "water_border_01.raw"), 256, rawHeight: 0, strength: 1);
        var stamps = StampLibrary.Load(_dir);
        var options = new NewWorldOptions("Water edges", 1024, BaseHeight: 35, NoiseAmplitude: 0, SeaLevel: 60,
            Edges: [EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Water]);

        foreach (bool keep in new[] { false, true })
        {
            var world = NewWorldGenerator.Create(options with { KeepGroundHeight = keep },
                generateTerrain ? StampLibrary.Empty : stamps, null);
            if (generateTerrain)
            {
                var settings = new GeneratorSettings
                {
                    SeaLevel = options.SeaLevel, KeepGroundHeight = keep,
                    Terrain = { Edges = options.Edges!, BaseHeight = options.BaseHeight, Weights = new(0, 0, 0) },
                };
                var data = new GeneratorData(stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
                Assert.True(new EditRunner(new UndoStack()).Run(world, "Terrain",
                    session => new GeneratorStages(world, settings, data).Terrain(session)));
            }

            Assert.Contains(options.SeaLevel, world.Water!.Data);
            if (keep)
                Assert.True(world.Water.Data.AsSpan().IndexOfAnyExcept(options.SeaLevel) < 0);
            else
                Assert.Equal(0, world.Water[512, 512]);
        }
    }

    [Fact]
    public void Area_terrain_flood_stays_inside_the_run_region_and_undo_restores_the_water()
    {
        var world = TwoBiomes(1024, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var water = world.Water!;
        water[16, 16] = 60;
        water[75, 75] = 55;
        var original = (byte[])water.Data.Clone();
        var area = new GridRect(0, 0, 1, 1);
        var region = TerrainStage.RunRegion(area, world.Size);
        var settings = new TerrainOptions { Edges = [EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Water, EdgeStyle.Water] };
        var undo = new UndoStack();
        Assert.True(new EditRunner(undo).Run(world, "Terrain", session =>
            TerrainStage.Run(world, settings, StampLibrary.Empty, Mixer, area, null, session,
                cancel: TestContext.Current.CancellationToken, seaLevel: 60)));

        Assert.Equal(60, water[region.X1 - 1, region.Z1 - 1]);
        Assert.Equal(0, water[region.X1, region.Z1 - 1]);
        Assert.Equal(55, water[75, 75]);
        Assert.NotNull(undo.Undo());
        Assert.True(water.Data.AsSpan().SequenceEqual(original));
    }

    [Fact]
    public void A_low_sea_leaves_the_terrain_floor_at_two_metres()
    {
        var world = TwoBiomes(1024, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var options = new TerrainOptions { BaseHeight = 2 };
        TerrainStage.Run(world, options, StampLibrary.Empty, Mixer, null, null, new EditSession("Terrain", world),
            cancel: TestContext.Current.CancellationToken, seaLevel: 10, groundOffset: -20);

        Assert.Equal(TerrainBrush.ToRaw(2), world.Height[0, 0]);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static void WriteRoundStamp(string path, int size, ushort rawHeight = ushort.MaxValue, float strength = 0.2f)
    {
        var bytes = new byte[size * size * 6];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt(MathF.Pow(x - size / 2f, 2) + MathF.Pow(y - size / 2f, 2)) / (size / 2f);
                float alpha = Math.Clamp(1 - d, 0, 1) * strength;
                int o = (x + y * size) * 6;
                BitConverter.TryWriteBytes(bytes.AsSpan(o), rawHeight);
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(alpha * 65535));
            }
        File.WriteAllBytes(path, bytes);
    }

    /// <summary>A world with one biome on the west half and another on the east half.</summary>
    private static World TwoBiomes(int size, uint west, uint east)
    {
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size) };
        Array.Fill(world.Height.Data, TerrainBrush.ToRaw(40));
        var indices = new Grid<byte>(size / 8, size / 8);
        for (int z = 0; z < indices.Height; z++)
            for (int x = indices.Width / 2; x < indices.Width; x++)
                indices[x, z] = 1;
        world.Biomes = new IndexedLayer(indices, [west, east]);
        world.Water = new Grid<byte>(size, size);
        return world;
    }

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer><world name="any"><property name="world_size" value="0,99999"/>
          <property class="plains"><property name="scale" value="1, 1"/><property name="clusters" value="2, .5, .5"/></property>
          <property class="hills"><property name="clusters" value="2, .3, 1"/></property>
          <property class="mountains"><property name="scale" value="1.2, 1.4"/><property name="clusters" value="3, .5, .76"/>
            <property name="use_biome_mask" value="true"/></property>
          <property class="desert_mountains"><property name="clusters" value="1, .4, .6"/><property name="biome_mask_min" value=".05"/></property>
        </world></rwgmixer>
        """), 4096);

    private TerrainResult Run(World world, TerrainOptions options, GridRect? area = null,
        BiomeMaskRecord? previous = null, EditSession? session = null) =>
        TerrainStage.Run(world, options, _stamps, Mixer, area, previous, session ?? new EditSession("Terrain", world));

    [Fact]
    public void Adjusted_sea_level_offsets_terrain_stamps_and_the_minimum_height()
    {
        var world = TwoBiomes(1024, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var raised = world.Clone();
        var settings = new GeneratorSettings { Terrain = { Edges = [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None] } };
        var edits = new EditRunner(new UndoStack());
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);

        void Generate(World target) => Assert.True(edits.Run(target, "Terrain",
            session => new GeneratorStages(target, settings, data).Terrain(session)));

        Generate(world);
        settings.SeaLevel = 60;
        Generate(raised);
        Assert.Contains(world.Height.Data, h => h > TerrainBrush.ToRaw(35));
        Assert.True(world.Height.Data.Zip(raised.Height.Data).All(cell =>
            Math.Abs(cell.Second - Math.Min(TerrainBrush.ToRaw(255), cell.First + TerrainBrush.ToRaw(30))) <= 1));

        settings.Terrain.BaseHeight = 0;
        settings.Terrain.Weights = new(0, 0, 0);
        var floor = TwoBiomes(1024, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var noStamps = data with { Stamps = StampLibrary.Empty };
        Assert.True(edits.Run(floor, "Terrain", session => new GeneratorStages(floor, settings, noStamps).Terrain(session)));
        Assert.Equal(TerrainBrush.ToRaw(32), floor.Height[0, 0]);
    }

    [Fact]
    public void A_biomes_own_terrain_class_falls_back_to_the_terrains_per_setting()
    {
        var desert = Mixer.TerrainRule("desert", "mountains");
        Assert.Equal((1.2f, 1.4f), desert.Scale);             // from mountains
        Assert.Equal(1, desert.ClusterCount);                  // from desert_mountains
        Assert.Equal(0.6f, desert.ClusterStrength, 3);
        Assert.True(desert.UseBiomeMask);                      // from mountains
        Assert.Equal(0.05f, desert.BiomeMaskMin, 3);           // from desert_mountains
        Assert.Equal(3, Mixer.TerrainRule("snow", "mountains").ClusterCount);
        Assert.Equal(85 / 256f, Mixer.TerrainRule("forest", "canyons").ClusterRadius, 3); // GetTerrainProperties' default
    }

    [Fact]
    public void Weights_set_how_many_tiles_get_each_type_and_wasteland_gets_no_mountains()
    {
        var world = TwoBiomes(4096, BiomeLayout.ForestColor, BiomeLayout.WastelandColor);
        var options = new TerrainOptions { Weights = new TerrainWeights(1, 0, 1), Seed = 7 };
        var plan = Run(world, options).Plan;

        int tiles = 16;
        int Count(int x0, int x1, TerrainType t) =>
            Enumerable.Range(0, tiles).Sum(z => Enumerable.Range(x0, x1 - x0).Count(x => plan[x + z * tiles] == t));
        Assert.Equal(64, Count(0, 8, TerrainType.Mountains));
        Assert.Equal(64, Count(0, 8, TerrainType.Plains));
        Assert.Equal(0, Count(8, 16, TerrainType.Mountains));
        Assert.Equal(128, Count(8, 16, TerrainType.Plains));

        // A biome's own weights win, so wasteland can have mountains when asked.
        options.BiomeWeights[RwgBiome.Wasteland] = new TerrainWeights(0, 0, 1);
        plan = Run(world, options).Plan;
        Assert.Equal(128, Count(8, 16, TerrainType.Mountains));
    }

    [Fact]
    public void Hills_come_in_aligned_blocks()
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.ForestColor);
        var plan = Run(world, new TerrainOptions { Weights = new TerrainWeights(1, 1, 0), Seed = 3 }).Plan;

        const int tiles = 8;
        Assert.Contains(TerrainType.Hills, plan);
        Assert.Contains(TerrainType.Plains, plan);
        // Each aligned 2×2 block is all hills or holds none.
        for (int bz = 0; bz < tiles; bz += 2)
            for (int bx = 0; bx < tiles; bx += 2)
            {
                int hills = 0;
                for (int dz = 0; dz < 2; dz++)
                    for (int dx = 0; dx < 2; dx++)
                        if (plan[bx + dx + (bz + dz) * tiles] == TerrainType.Hills) hills++;
                Assert.True(hills is 0 or 4, $"the block at tile ({bx}, {bz}) has {hills} hill tiles");
            }
    }

    [Fact]
    public void The_same_seed_gives_the_same_terrain_and_another_seed_differs()
    {
        var a = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var b = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var c = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        Run(a, new TerrainOptions { Seed = 11 });
        Run(b, new TerrainOptions { Seed = 11 });
        Run(c, new TerrainOptions { Seed = 12 });

        Assert.Equal(a.Height.Data, b.Height.Data);
        Assert.Equal(a.Biomes!.Indices.Data, b.Biomes!.Indices.Data);
        Assert.NotEqual(a.Height.Data, c.Height.Data);
        Assert.True(a.Height.Data.Max() > TerrainBrush.ToRaw(36), "stamps should raise the ground");
    }

    [Fact]
    public void An_area_changes_only_its_tiles_and_the_blend_around_them()
    {
        var world = TwoBiomes(4096, BiomeLayout.ForestColor, BiomeLayout.ForestColor);
        var before = (ushort[])world.Height.Data.Clone();
        var area = new GridRect(4, 4, 8, 8); // 1024..2048 m
        var session = new EditSession("Terrain", world);
        var result = Run(world, new TerrainOptions { Seed = 5 }, area: area, session: session);

        Assert.All(result.Plan.Select((t, i) => (t, i)).Where(p => !area.Contains(p.i % 16, p.i / 16)), p => Assert.Equal(TerrainType.None, p.t));
        Assert.Equal(before[100 + 100 * 4096], world.Height[100, 100]);
        Assert.Equal(before[1024 - TerrainStage.Feather - 1 + 1500 * 4096], world.Height[1024 - TerrainStage.Feather - 1, 1500]);
        Assert.NotEqual(before[1500 + 1500 * 4096], world.Height[1500, 1500]);
    }

    /// <summary>Pins the seeded heights, biome paint, water, tile plan and biome mask used on a rerun.</summary>
    [Fact]
    public void A_seeded_terrain_run_gives_the_same_world_and_records()
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var options = new TerrainOptions
        {
            Seed = 2, Weights = new TerrainWeights(1, 0, 3), Shape = new LandShape { Kind = LandShapeKind.Island },
        };
        TerrainResult? result = null;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Generate terrain", session =>
            result = Run(world, options, session: session)));

        Assert.NotNull(result);
        Assert.True(result.Stamps > 0);
        Assert.True(result.Mask.Count > 0);
        Assert.Contains(StampOp.DefaultWaterLevel, world.Water!.Data);
        SeededFingerprint.Check(GeneratorStage.Terrain,
            ("heights", SeededFingerprint.Raster(world.Height), "6DED1AFC0B68B14D98D9F4FDE4C93D4D69F9F26F7FDBC65FBFDFEB2B22C2904A"),
            ("biomes", SeededFingerprint.Biomes(world.Biomes!), "BAA3C5B8F4C508D9F4F9EAA100DD37D81A3A22CAD99D54D7873D4290FF799B36"),
            ("water", SeededFingerprint.Raster(world.Water!), "077562A33926D63267740F86EF725D766D5331A0E5497D6903C3AD953932030D"),
            ("terrain plan", SeededFingerprint.Record(result.Plan), "4595A6ABC18EC91E0CCBF4298172EC475FAA2E52B686521371A4C46507B18C56"),
            ("biome mask record", SeededFingerprint.Mask(result.Mask, world.Biomes!.Indices), "053EF587BF34D42CCE2BC70814EB530202451126A87AB1F3ADAB92AA79266E3D"));
    }

    [Fact]
    public void Rolling_back_a_whole_map_land_shape_restores_dry_water_cells()
    {
        var world = TwoBiomes(1024, BiomeLayout.ForestColor, BiomeLayout.ForestColor);
        var water = world.Water!;
        var before = (byte[])water.Data.Clone();
        using var snapshot = WorldSnapshot.Take(world);
        var frozen = snapshot.Find(water)!;
        var session = new EditSession("Terrain", world);
        var options = new TerrainOptions { Shape = new LandShape { Kind = LandShapeKind.Island } };

        Run(world, options, session: session);

        Assert.Contains(StampOp.DefaultWaterLevel, water.Data);
        var saved = new byte[before.Length];
        frozen.ReadBands((z0, cells) => cells.CopyTo(saved.AsSpan(z0 * water.Width)), final: true);
        session.Rollback();

        Assert.Equal(before, water.Data);
        Assert.Equal(before, saved);
    }

    [Fact]
    public void A_rerun_puts_back_the_last_runs_mountain_biome_but_keeps_later_paint()
    {
        var world = TwoBiomes(4096, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var original = (byte[])world.Biomes!.Indices.Data.Clone();
        var mountains = new TerrainOptions { Weights = new TerrainWeights(0, 0, 1), Seed = 2 };
        var first = Run(world, mountains);
        Assert.True(first.Mask.Count > 0, "mountains should spread their biome across the split");

        // Paint one masked cell by hand; a flat re-run puts back the rest and keeps that one.
        var grid = world.Biomes.Indices;
        int painted = Enumerable.Range(0, grid.Data.Length).First(i => grid.Data[i] != original[i]);
        grid.Data[painted] = 2;
        world.Biomes.Palette.Add(BiomeLayout.DesertColor);
        Run(world, new TerrainOptions { Weights = new TerrainWeights(1, 0, 0), Seed = 2 }, previous: first.Mask);

        for (int i = 0; i < grid.Data.Length; i++)
            Assert.Equal(i == painted ? (byte)2 : original[i], grid.Data[i]);
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 128)]
    public void A_layout_run_refreshes_the_mountain_mask_without_replacing_the_layout(bool areaOnly, int blendWidth)
    {
        var world = TwoBiomes(4096, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var grid = world.Biomes!.Indices;
        byte[] original = [.. grid.Data];
        var mountains = new TerrainOptions { Weights = new(0, 0, 1), Seed = 2 };
        var first = Run(world, mountains);
        byte[] masked = [.. grid.Data];
        GridRect? area = areaOnly ? new(4, 4, 12, 12) : null;
        var biomeArea = area?.Scale(TerrainStage.TileSize / 8);
        bool InArea(int i) => biomeArea is not { } a || a.Contains(i % grid.Width, i / grid.Width);
        Assert.Contains(first.Mask.Cells, InArea);
        if (areaOnly) Assert.Contains(first.Mask.Cells, i => !InArea(i));

        var settings = new GeneratorSettings
        {
            BiomeMode = areaOnly ? TerrainBiomeMode.AllBiomes : TerrainBiomeMode.CurrentLayout,
            BiomeBlendWidth = blendWidth,
            Terrain = new() { Weights = new(1, 0, 0), Seed = 2 },
        };
        var stages = new GeneratorStages(world, settings, new(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla));
        var edits = new EditRunner(new UndoStack());
        edits.Failed += (_, failure) => throw failure.Error;

        BiomeMaskRecord Generate(BiomeMaskRecord previous)
        {
            TerrainResult? result = null;
            Assert.True(edits.Run(world, "Generate terrain", session =>
                result = stages.Terrain(session, area: area, previousMask: previous,
                    cancel: TestContext.Current.CancellationToken).Result.Terrain));
            return result!.Mask;
        }

        var flat = Generate(first.Mask);
        Assert.DoesNotContain(flat.Cells, InArea);
        for (int i = 0; i < grid.Data.Length; i++)
            Assert.Equal(InArea(i) ? original[i] : masked[i], grid.Data[i]);

        settings.Terrain = mountains;
        var sharp = blendWidth > 0 ? world.Clone() : null;
        if (sharp is not null) Run(sharp, mountains, area, flat);
        var repainted = Generate(flat);
        Assert.Contains(repainted.Cells, InArea);
        if (sharp is not null)
        {
            Assert.False(sharp.Biomes!.Indices.Data.AsSpan().SequenceEqual(grid.Data));
            for (int i = 0; i < grid.Data.Length; i++)
                if (!InArea(i)) Assert.Equal(sharp.Biomes.Indices.Data[i], grid.Data[i]);
        }
        var after = new Grid<byte>(grid.Width, grid.Height);
        grid.Data.CopyTo(after.Data, 0);
        repainted.Revert(after, biomeArea);
        for (int i = 0; i < after.Data.Length; i++)
            Assert.Equal(InArea(i) ? original[i] : masked[i], after.Data[i]);
    }

    [Fact]
    public void Area_mountain_blend_keeps_existing_blended_borders_and_a_flat_rerun_restores_the_layout()
    {
        var world = TwoBiomes(4096, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var grid = world.Biomes!.Indices;
        world.Biomes.Palette.Add(BiomeLayout.DesertColor);
        for (int z = 0; z < grid.Height; z++) grid.Row(z)[344..].Fill(2);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Blend biomes", session => BiomeBlend.Apply(grid, 16, 1, 1, session)));
        byte[] original = [.. grid.Data];

        var area = new GridRect(4, 4, 14, 12);
        var settings = new GeneratorSettings
        {
            BiomeMode = TerrainBiomeMode.AllBiomes, BiomeBlendWidth = 128,
            Terrain = new() { Weights = new(1, 0, 0), BiomeWeights = { [RwgBiome.Forest] = new(0, 0, 1) }, Seed = 2 },
        };
        var sharp = world.Clone();
        var rawMask = Run(sharp, settings.Terrain, area).Mask.Cells.ToHashSet();
        Assert.NotEmpty(rawMask);
        var stages = new GeneratorStages(world, settings, new(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla));
        BiomeMaskRecord mask = Generate();

        // The far border crosses the selection, beyond the reach of any forest stamp.
        Assert.All(rawMask, i => Assert.True(i % grid.Width < 328));
        for (int z = 0; z < grid.Height; z++)
            Assert.True(grid.Row(z)[328..].SequenceEqual(original.AsSpan(z * grid.Width + 328, grid.Width - 328)));
        Assert.Contains(mask.Cells, i => !rawMask.Contains(i) && grid.Data[i] != original[i]);

        settings.Terrain.BiomeWeights.Clear();
        Generate(mask);
        Assert.Equal(original, grid.Data);

        BiomeMaskRecord Generate(BiomeMaskRecord? previous = null)
        {
            BiomeMaskRecord? next = null;
            Assert.True(edits.Run(world, "Generate terrain", session =>
                next = stages.Terrain(session, area: area, previousMask: previous).Result.Terrain.Mask));
            return next!;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Current_layout_blends_new_mountain_paint_and_a_flat_rerun_restores_the_layout(bool selectedArea)
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var grid = world.Biomes!.Indices;
        world.Biomes.Palette.Add(BiomeLayout.DesertColor);
        const int farBorder = 184;
        for (int z = 0; z < grid.Height; z++) grid.Row(z)[farBorder..].Fill(2);
        const int width = 96, cell = 8, seed = 1;
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Blend biomes", session => BiomeBlend.Apply(grid, width / cell, 1, seed, session)));
        byte[] original = [.. grid.Data];

        var settings = GeneratorSettings.ForNewWorld(seed, [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None], 40,
            biomes: new BiomeLayoutSettings { Seed = seed }, biomeBlendWidth: width);
        settings.Terrain.Weights = new(1, 0, 0);
        settings.Terrain.BiomeWeights[RwgBiome.Forest] = new(0, 0, 1);
        settings.Terrain.Seed = 2;
        var sharp = world.Clone();
        var rawMask = Run(sharp, settings.Terrain).Mask.Cells.ToHashSet();
        Assert.NotEmpty(rawMask);
        var stages = new GeneratorStages(world, settings, new(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla));
        var mask = Generate();

        int untouched = farBorder - width / cell;
        Assert.All(rawMask, i => Assert.True(i % grid.Width + width / cell < untouched));
        for (int z = 0; z < grid.Height; z++)
            Assert.True(grid.Row(z)[untouched..].SequenceEqual(original.AsSpan(z * grid.Width + untouched, grid.Width - untouched)));
        Assert.Contains(mask.Cells, i => !rawMask.Contains(i) && grid.Data[i] != original[i]);

        settings.Terrain.BiomeWeights.Clear();
        Generate(mask);
        Assert.Equal(original, grid.Data);

        BiomeMaskRecord Generate(BiomeMaskRecord? previous = null)
        {
            BiomeMaskRecord? next = null;
            Assert.True(edits.Run(world, "Generate terrain", session =>
                next = stages.Terrain(session, area: selectedArea ? new GridRect(0, 0, 2048 / TerrainStage.TileSize, 2048 / TerrainStage.TileSize) : null,
                    previousMask: previous, cancel: TestContext.Current.CancellationToken).Result.Terrain.Mask));
            return next!;
        }
    }

    [Fact]
    public async Task Plains_rerun_after_reopening_restores_biomes_and_undo_restores_the_saved_mask()
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        byte[] original = [.. world.Biomes!.Indices.Data];
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
        var settings = new GeneratorSettings { BiomeBlendWidth = 96 };
        settings.Terrain.Weights = new(1, 0, 0);
        settings.Terrain.BiomeWeights[RwgBiome.Forest] = new(0, 0, 1);
        settings.Terrain.Seed = 2;
        var cancel = TestContext.Current.CancellationToken;
        GeneratorRunner.Run(world, settings, data, [GeneratorStage.Terrain], cancel: cancel);
        byte[] painted = [.. world.Biomes.Indices.Data];
        Assert.False(original.AsSpan().SequenceEqual(painted));

        var path = Path.Combine(_dir, "mountains.7dmap");
        var snapshot = new ProjectStore.ProjectSettings { Generator = settings }.Clone();
        ProjectStore.Save(world, path, snapshot);
        world = ProjectStore.Load(path, out var loaded);
        settings = Assert.IsType<GeneratorSettings>(loaded.Generator);
        settings.Terrain.BiomeWeights.Clear();
        var mask = settings.BiomeMask;
        var stages = new GeneratorStages(world, settings, data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);

        // Cancel after the stage has computed its new mask, before EditRunner commits.
        using var cancelledRun = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        Assert.False(await edits.RunInBackgroundAsync(world, "Cancelled terrain", session =>
        {
            stages.Terrain(session, cancel: cancelledRun.Token);
            cancelledRun.Cancel();
        }, cancel: cancelledRun.Token));
        Assert.Equal(painted, world.Biomes!.Indices.Data);
        Assert.Same(mask, settings.BiomeMask);

        Assert.True(await edits.RunInBackgroundAsync(world, "Plains", session =>
            stages.Terrain(session, cancel: cancel), cancel: cancel));
        Assert.Equal(original, world.Biomes.Indices.Data);
        Assert.NotNull(mask);
        Assert.Null(settings.BiomeMask);
        Assert.NotNull(undo.Undo());
        Assert.Equal(painted, world.Biomes.Indices.Data);
        Assert.Same(mask, settings.BiomeMask);

        ProjectStore.Save(world, path, loaded);
        world = ProjectStore.Load(path, out loaded);
        GeneratorRunner.RunAgain(world, loaded.Generator!, data, loaded.Bridges, [GeneratorStage.Terrain], cancel: cancel);
        Assert.Equal(original, world.Biomes!.Indices.Data);
        Assert.NotNull(undo.Redo());
        Assert.Null(settings.BiomeMask);
    }

    [Fact]
    public void A_flat_area_rerun_removes_mountain_blend_patches_from_a_whole_map_run()
    {
        var sharp = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        var mixed = sharp.Clone();
        var flat = sharp.Clone();
        var settings = new GeneratorSettings
        {
            BiomeMode = TerrainBiomeMode.AllBiomes,
            Biomes = new()
            {
                Layout = BiomeLayoutKind.Line, Seed = 13,
                Shares = [new("Forest", BiomeLayout.ForestColor, 10), new("Snow", BiomeLayout.SnowColor, 10)],
            },
            Terrain = new() { Weights = new(0, 0, 1), Seed = 2 },
        };
        var rawMask = Generate(sharp).Cells.ToHashSet();
        settings.BiomeBlendWidth = 128;
        var mask = Generate(mixed);
        settings.Terrain.Weights = new(1, 0, 0);
        Generate(flat);

        var area = new GridRect(1, 1, 7, 7);
        var cells = area.Scale(TerrainStage.TileSize / 8);
        var grid = mixed.Biomes!.Indices;
        var sharpGrid = sharp.Biomes!.Indices;
        var flatGrid = flat.Biomes!.Indices;
        var patches = Enumerable.Range(0, grid.Data.Length).Where(i =>
            cells.Contains(i % grid.Width, i / grid.Width) && !rawMask.Contains(i)
            && grid.Data[i] != sharpGrid.Data[i] && grid.Data[i] != flatGrid.Data[i]).ToArray();
        Assert.NotEmpty(patches);

        Generate(mixed, area, mask);
        Assert.All(patches, i => Assert.Equal(sharpGrid.Data[i], grid.Data[i]));

        BiomeMaskRecord Generate(World world, GridRect? selected = null, BiomeMaskRecord? previous = null)
        {
            var stages = new GeneratorStages(world, settings, new(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla));
            var edits = new EditRunner(new UndoStack());
            BiomeMaskRecord? next = null;
            Assert.True(edits.Run(world, "Generate terrain", session =>
                next = stages.Terrain(session, area: selected, previousMask: previous).Result.Terrain.Mask));
            return next!;
        }
    }

    [Fact]
    public void A_cancelled_run_leaves_the_world_as_it_was()
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        var height = (ushort[])world.Height.Data.Clone();
        var biomes = (byte[])world.Biomes!.Indices.Data.Clone();
        var runner = new EditRunner(new UndoStack());
        Exception? error = null;
        runner.Failed += (_, e) => error = e.Error;
        using var cancel = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p > 0.3) cancel.Cancel(); });

        bool ok = runner.Run(world, "Generate terrain", s =>
            TerrainStage.Run(world, new TerrainOptions { Seed = 9 }, _stamps, Mixer, null, null, s, progress, cancel.Token));

        Assert.False(ok);
        Assert.IsAssignableFrom<OperationCanceledException>(error);
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(biomes, world.Biomes.Indices.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_cancelled_at_full_progress_leaves_the_world_as_it_was(bool areaOnly)
    {
        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.DesertColor);
        world.Water![1024, 1024] = 42;
        var height = (ushort[])world.Height.Data.Clone();
        var water = (byte[])world.Water.Data.Clone();
        var biomes = (byte[])world.Biomes!.Indices.Data.Clone();
        var runner = new EditRunner(new UndoStack());
        Exception? error = null;
        runner.Failed += (_, e) => error = e.Error;
        using var cancel = new CancellationTokenSource();
        var progress = new SyncProgress(p => { if (p >= 1) cancel.Cancel(); });
        GridRect? area = areaOnly ? new GridRect(2, 2, 6, 6) : null;
        var options = new TerrainOptions { Seed = 9, Shape = new LandShape { Kind = LandShapeKind.Island } };

        bool ok = runner.Run(world, "Generate terrain", s =>
            TerrainStage.Run(world, options, _stamps, Mixer, area, null, s, progress, cancel.Token));

        Assert.True(cancel.IsCancellationRequested);
        Assert.False(ok);
        Assert.IsType<OperationCanceledException>(error);
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(water, world.Water.Data);
        Assert.Equal(biomes, world.Biomes.Indices.Data);
    }

    [Fact]
    public void Stage_seeds_follow_the_world_seed_and_settings_survive_a_project()
    {
        Assert.Equal(GeneratorSettings.StageSeed(42, GeneratorStage.Terrain), GeneratorSettings.StageSeed(42, GeneratorStage.Terrain));
        Assert.NotEqual(GeneratorSettings.StageSeed(42, GeneratorStage.Terrain), GeneratorSettings.StageSeed(43, GeneratorStage.Terrain));

        var settings = GeneratorSettings.ForNewWorld(42, [EdgeStyle.Water, EdgeStyle.Land, EdgeStyle.None, EdgeStyle.Land], 35);
        settings.Terrain.BiomeWeights[RwgBiome.Snow] = new TerrainWeights(1, 2, 3);
        settings.PaintedTerrain = new TerrainType[64];
        settings.PaintedTerrain[9] = TerrainType.Hills;
        settings.Done.Add(GeneratorStage.Terrain);

        var world = TwoBiomes(2048, BiomeLayout.ForestColor, BiomeLayout.SnowColor);
        world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];
        string path = Path.Combine(_dir, "g.7dmap");
        ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = settings });
        ProjectStore.Load(path, out var loaded);

        var g = loaded.Generator!;
        Assert.Equal(42, g.WorldSeed);
        Assert.Equal(settings.Terrain.Seed, g.Terrain.Seed);
        Assert.Equal(EdgeStyle.Water, g.Terrain.Edges[0]);
        Assert.Equal(new TerrainWeights(1, 2, 3), g.Terrain.BiomeWeights[RwgBiome.Snow]);
        Assert.Equal(TerrainType.Hills, g.PaintedTerrain![9]);
        Assert.Contains(GeneratorStage.Terrain, g.Done);

        // A preset carries the weights but not the world's seed or edges.
        var preset = settings.ToPreset("Mine");
        var other = GeneratorSettings.ForNewWorld(1, [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], 35);
        other.Apply(preset);
        Assert.Equal(new TerrainWeights(1, 2, 3), other.Terrain.BiomeWeights[RwgBiome.Snow]);
        Assert.Equal(GeneratorSettings.StageSeed(1, GeneratorStage.Terrain), other.Terrain.Seed);
        Assert.Equal(EdgeStyle.Land, other.Terrain.Edges[0]);
    }

    /// <summary>Reports on the calling thread (Progress&lt;T&gt; posts to the thread pool).</summary>
    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
