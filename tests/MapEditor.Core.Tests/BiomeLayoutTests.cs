using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomeLayoutTests
{
    private static readonly List<BiomeShare> Vanilla = BiomeLayout.DefaultShares(BiomeTable.Vanilla);

    private static Dictionary<int, double> TileShares(int[,] tiles)
    {
        int total = tiles.Length;
        return tiles.Cast<int>().GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count() / (double)total);
    }

    [Fact]
    public void Defaults_are_rwgs_weights_for_the_five_land_biomes()
    {
        Assert.Equal(5, Vanilla.Count);
        Assert.DoesNotContain(Vanilla, s => s.Name == "underwater");
        Assert.Equal([13, 18, 22, 23, 24], Vanilla.Select(s => s.Weight));
    }

    [Theory]
    [InlineData(BiomeLayoutKind.CenterForest)]
    [InlineData(BiomeLayoutKind.CenterWasteland)]
    [InlineData(BiomeLayoutKind.Circle)]
    [InlineData(BiomeLayoutKind.Circle2)]
    [InlineData(BiomeLayoutKind.Line)]
    public void Every_layout_gives_each_biome_about_its_share(BiomeLayoutKind layout)
    {
        int total = Vanilla.Sum(s => s.Weight);
        for (int seed = 1; seed <= 5; seed++)
        {
            var tiles = BiomeLayout.PlanTiles(8192, Vanilla, layout, new Random(seed));
            Assert.Equal(32, tiles.GetLength(0));
            var shares = TileShares(tiles);
            Assert.DoesNotContain(-1, shares.Keys);
            for (int i = 0; i < Vanilla.Count; i++)
            {
                double want = Vanilla[i].Weight / (double)total;
                Assert.True(shares.TryGetValue(i, out double got), $"{layout} seed {seed}: no {Vanilla[i].Name}");
                // As in RWG, the middle biome keeps off the map edge while it grows, so it can end up short.
                bool centre = layout == BiomeLayoutKind.CenterWasteland && Vanilla[i].Name == "wasteland"
                              || layout == BiomeLayoutKind.CenterForest && Vanilla[i].Name == "pine_forest";
                Assert.InRange(got, centre ? want / 2 : want - 0.08, want + 0.08);
            }
        }
    }

    [Fact]
    public void A_centre_layout_puts_that_biome_in_the_middle()
    {
        var forest = BiomeLayout.PlanTiles(8192, Vanilla, BiomeLayoutKind.CenterForest, new Random(7));
        Assert.Equal("pine_forest", Vanilla[forest[16, 16]].Name);
        var wasteland = BiomeLayout.PlanTiles(8192, Vanilla, BiomeLayoutKind.CenterWasteland, new Random(7));
        Assert.Equal("wasteland", Vanilla[wasteland[16, 16]].Name);
    }

    [Fact]
    public void A_biome_with_no_share_is_left_out_and_one_biome_fills_the_map()
    {
        var noSnow = Vanilla.Select(s => s.Name == "snow" ? s with { Weight = 0 } : s).ToList();
        int snow = noSnow.FindIndex(s => s.Name == "snow");
        var tiles = BiomeLayout.PlanTiles(4096, noSnow, BiomeLayoutKind.Circle, new Random(3));
        Assert.DoesNotContain(snow, tiles.Cast<int>());

        var desertOnly = Vanilla.Select(s => s with { Weight = s.Name == "desert" ? 5 : 0 }).ToList();
        int desert = desertOnly.FindIndex(s => s.Name == "desert");
        var all = BiomeLayout.PlanTiles(4096, desertOnly, BiomeLayoutKind.CenterForest, new Random(3));
        Assert.All(all.Cast<int>(), t => Assert.Equal(desert, t));

        Assert.Throws<ArgumentException>(() =>
            BiomeLayout.PlanTiles(4096, Vanilla.Select(s => s with { Weight = 0 }).ToList(), BiomeLayoutKind.Circle, new Random(3)));
    }

    [Fact]
    public void Leftover_tiles_fill_with_forest_or_else_the_biggest_share()
    {
        Assert.Equal(0, BiomeLayout.Fallback(Vanilla));
        var noForest = Vanilla.Select(s => s.Name == "pine_forest" ? s with { Weight = 0 } : s).ToList();
        Assert.Equal("wasteland", noForest[BiomeLayout.Fallback(noForest)].Name);
    }

    [Fact]
    public void The_same_seed_gives_the_same_biome_map()
    {
        var plan = new BiomePlan(BiomeLayoutKind.Circle, Vanilla);
        var a = NewWorldGenerator.GenerateBiomes(4096, plan, StampLibrary.Empty, 42);
        var b = NewWorldGenerator.GenerateBiomes(4096, plan, StampLibrary.Empty, 42);
        var c = NewWorldGenerator.GenerateBiomes(4096, plan, StampLibrary.Empty, 43);
        Assert.Equal(a.Indices.Data, b.Indices.Data);
        Assert.Equal(a.Palette, b.Palette);
        Assert.NotEqual(a.Indices.Data, c.Indices.Data);
    }

    [Theory]
    [InlineData(BiomeLayoutKind.CenterForest, LandShapeKind.Edges, TerrainBiomeMode.AllBiomes)]
    [InlineData(BiomeLayoutKind.PerIsland, LandShapeKind.Archipelago, TerrainBiomeMode.PerIsland)]
    public void New_world_blends_generated_borders_the_same_way_as_repaint(
        BiomeLayoutKind layout, LandShapeKind shapeKind, TerrainBiomeMode mode)
    {
        const int width = 96;
        const int seed = 42;
        var shape = new LandShape { Kind = shapeKind, Seed = GeneratorSettings.LandSeed(seed) };
        var plan = new BiomePlan(layout, Vanilla);
        var stamps = StampLibrary.Empty;
        var options = new NewWorldOptions("Biomes", 4096, NoiseAmplitude: 0, Seed: seed, BiomePlan: plan, Shape: shape, BiomeBlendWidth: width);
        var sharp = NewWorldGenerator.Create(options with { BiomeBlendWidth = 0 }, stamps, null);
        var original = NewWorldGenerator.GenerateBiomes(options.Size, plan, stamps, seed, LandShapes.Build(options.Size, shape));
        var blended = NewWorldGenerator.Create(options, stamps, null).Biomes!;
        var sharpLayer = sharp.Biomes!;

        Assert.Equal(original.Palette, sharpLayer.Palette);
        Assert.Equal(original.Indices.Data, sharpLayer.Indices.Data);
        Assert.Equal(sharpLayer.Indices.Data,
            NewWorldGenerator.Create(options with { BiomeBlendWidth = 7 }, stamps, null).Biomes!.Indices.Data);
        Assert.True(BorderEdges(blended.Indices) > BorderEdges(sharpLayer.Indices));

        var settings = GeneratorSettings.ForNewWorld(seed, [], options.BaseHeight, shape, BiomeLayoutSettings.From(plan, seed, shape),
            biomeBlendWidth: width);
        settings.BiomeMode = mode;
        var data = new GeneratorData(stamps, RwgMixer.Empty, PrefabLibrary.Empty, BiomeTable.Vanilla);
        var stages = new GeneratorStages(sharp, settings, data);
        var edits = new EditRunner(new UndoStack());
        edits.Failed += (_, failure) => throw failure.Error;
        Assert.True(edits.Run(sharp, "Repaint biomes", session =>
            stages.RepaintBiomes(session, cancel: TestContext.Current.CancellationToken)));
        Assert.Equal(blended.Palette, sharpLayer.Palette);
        Assert.Equal(blended.Indices.Data, sharpLayer.Indices.Data);
    }

    private static int BorderEdges(Grid<byte> grid)
    {
        int edges = 0;
        for (int z = 0; z < grid.Height; z++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                byte biome = grid[x, z];
                if (x > 0 && grid[x - 1, z] != biome) edges++;
                if (z > 0 && grid[x, z - 1] != biome) edges++;
            }
        }
        return edges;
    }

    [Fact]
    public void Building_drawn_land_blends_its_repainted_layout()
    {
        var empty = new LandShape { Kind = LandShapeKind.Drawn, Drawing = new LandDrawing() };
        var plan = new BiomePlan(BiomeLayoutKind.Line, Vanilla);
        var options = new NewWorldOptions("Drawn biomes", 2048, NoiseAmplitude: 0, BiomePlan: plan, Shape: empty);
        var stamps = StampLibrary.Empty;
        var world = NewWorldGenerator.Create(options, stamps, null);
        var settings = GeneratorSettings.ForNewWorld(options.Seed, [], options.BaseHeight, empty,
            BiomeLayoutSettings.From(plan, options.Seed, empty), biomeBlendWidth: 96);
        var terrain = settings.Terrain.Clone();
        terrain.Shape.Drawing!.Strokes.Add(new(false, [new(256, 256), new(1792, 256), new(1792, 1792), new(256, 1792)]));
        var data = new GeneratorData(stamps, RwgMixer.Empty, PrefabLibrary.Empty, BiomeTable.Vanilla);
        var stages = new GeneratorStages(world, settings, data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        edits.Failed += (_, failure) => throw failure.Error;
        var before = (byte[])world.Biomes!.Indices.Data.Clone();

        Assert.True(edits.Run(world, "Build World", session =>
            Assert.True(stages.Terrain(session, terrain, buildingWorld: true, cancel: TestContext.Current.CancellationToken).Result.Terrain.BiomesPlanned)));

        var sharp = NewWorldGenerator.GenerateBiomes(options.Size, plan, stamps, options.Seed, LandShapes.Build(options.Size, terrain.Shape));
        Assert.True(BorderEdges(world.Biomes.Indices) > BorderEdges(sharp.Indices));
        Assert.NotNull(undo.Undo());
        Assert.Equal(before, world.Biomes.Indices.Data);
    }

    [Fact]
    public void Painting_without_the_filler_stamp_fills_whole_tiles()
    {
        var tiles = BiomeLayout.PlanTiles(2048, Vanilla, BiomeLayoutKind.Circle, new Random(1));
        var layer = BiomeLayout.Paint(2048, Vanilla, tiles, null, new Random(1));
        Assert.Equal(256, layer.Indices.Width);
        Assert.Equal(tiles.Cast<int>().Distinct().Count(), layer.Palette.Count);
        for (int tz = 0; tz < 8; tz++)
            for (int tx = 0; tx < 8; tx++)
                Assert.Equal(Vanilla[tiles[tx, tz]].Color, layer.Palette[layer.Indices[tx * 32 + 5, tz * 32 + 27]]);
    }

    [Fact]
    public void The_filler_stamp_shapes_each_tile_and_leaves_its_middle_in_the_tiles_biome()
    {
        // A round blob: alpha 1 inside a circle, 0 outside.
        const int size = 64;
        var alpha = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                alpha[x + y * size] = (x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f) < 30 * 30 ? 1 : 0;
        var blob = new StampImage { Name = "filler_biome_test", Size = size, Alpha = alpha };

        var tiles = BiomeLayout.PlanTiles(4096, Vanilla, BiomeLayoutKind.CenterForest, new Random(5));
        var layer = BiomeLayout.Paint(4096, Vanilla, tiles, blob, new Random(5));
        for (int tz = 0; tz < 16; tz++)
            for (int tx = 0; tx < 16; tx++)
            {
                // The last tile drawn on a cell wins, so only the very middle is sure to be the tile's own biome.
                uint middle = layer.Palette[layer.Indices[tx * 32 + 16, tz * 32 + 16]];
                Assert.Equal(Vanilla[tiles[tx, tz]].Color, middle);
            }
    }

    [Fact]
    public void A_new_world_with_a_plan_has_every_biome_and_round_trips()
    {
        string dir = Directory.CreateTempSubdirectory("mapeditor-biomes-").FullName;
        try
        {
            var world = NewWorldGenerator.Create(
                new NewWorldOptions("Biomes", 4096, NoiseAmplitude: 0, Edges: [EdgeStyle.None, EdgeStyle.None, EdgeStyle.None, EdgeStyle.None],
                    BiomePlan: new BiomePlan(BiomeLayoutKind.CenterForest, Vanilla)),
                StampLibrary.Empty, levelTemplate: [.. "ttw\0"u8, 32, .. "00000000000000000000000000000000"u8]);
            Assert.Equal(Vanilla.Select(s => s.Color).Order(), world.Biomes!.Palette.Order());

            WorldWriter.Write(world, dir);
            var loaded = WorldReader.Read(dir);
            Assert.Empty(WorldComparer.Compare(world, loaded));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void The_games_filler_stamp_loads_when_an_install_is_available()
    {
        var install = GameInstall.FindCandidates().FirstOrDefault();
        Assert.SkipWhen(install is null, "No 7 Days to Die install was found.");
        var stamps = StampLibrary.Load(GameInstall.Open(install));
        var fillers = stamps.WithPrefix("filler_biome");
        Assert.NotEmpty(fillers);
        Assert.DoesNotContain(stamps.Names, n => n.StartsWith("filler_biome"));

        var layer = NewWorldGenerator.GenerateBiomes(8192, new BiomePlan(BiomeLayoutKind.CenterForest, Vanilla), stamps, 11);
        var counts = layer.Indices.Data.GroupBy(b => layer.Palette[b]).ToDictionary(g => g.Key, g => g.Count() / (double)layer.Indices.Data.Length);
        int total = Vanilla.Sum(s => s.Weight);
        foreach (var share in Vanilla)
            Assert.InRange(counts.GetValueOrDefault(share.Color), share.Weight / (double)total - 0.1, share.Weight / (double)total + 0.1);
    }
}
