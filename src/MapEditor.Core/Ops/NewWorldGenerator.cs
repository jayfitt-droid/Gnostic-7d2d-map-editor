using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public enum EdgeStyle
{
    /// <summary>Leave the edge as is.</summary>
    None,
    /// <summary>Raised rough land along the edge (the game's land_border stamps).</summary>
    Land,
    /// <summary>Ocean along the edge (the game's water_border stamps, filled with water).</summary>
    Water,
}

/// <param name="Size">World edge in metres; a multiple of 512.</param>
/// <param name="BaseHeight">Starting ground height in metres at the default sea level (RWG uses 35).</param>
/// <param name="NoiseAmplitude">Peak height variation from noise, in metres (0 for flat).</param>
/// <param name="NoiseScale">Size of noise features in metres.</param>
/// <param name="Biome">biomes.png colour for the whole map, when there is no <paramref name="BiomePlan"/>.</param>
/// <param name="Edges">North, east, south, west.</param>
/// <param name="BiomePlan">A generated layout of several biomes (RWG's method), from the same seed.</param>
/// <param name="Shape">The land's outline, which replaces border stamps when it has a coastline.</param>
/// <param name="BiomesByHeight">Start with forest for height bands painted by Terrain.</param>
/// <param name="BiomeBlendWidth">How far biome patches can mix on each side of a generated border, in metres.</param>
public sealed record NewWorldOptions(
    string Name,
    int Size,
    float BaseHeight = 40,
    float NoiseAmplitude = 12,
    float NoiseScale = 600,
    int Seed = 1,
    uint Biome = 0x004000,
    EdgeStyle[]? Edges = null,
    BiomePlan? BiomePlan = null,
    LandShape? Shape = null,
    bool BiomesByHeight = false,
    byte SeaLevel = StampOp.DefaultWaterLevel,
    bool KeepGroundHeight = false,
    int BiomeBlendWidth = 0);

/// <summary>Creates a blank world ready for editing.</summary>
public static class NewWorldGenerator
{
    public const int MinSize = 1024;
    public const int MaxSize = 16384;

    /// <summary>The starting options for world creation from a preset without the New World dialog.</summary>
    public static NewWorldOptions PresetOptions(BiomeTable biomes, LandShapeKind kind, int size, GeneratorPreset preset,
        int? seed = null)
    {
        int worldSeed = seed ?? Random.Shared.Next(1, 100000);
        var shares = BiomeLayout.DefaultShares(biomes);
        var biome = shares.FirstOrDefault(b => b.Name.Contains("forest") && !b.Name.Contains("burnt")) ?? shares.FirstOrDefault();
        return new("My World", size, BaseHeight: 35, NoiseAmplitude: 0, Seed: worldSeed,
            Biome: biome?.Color ?? BiomeLayout.ForestColor,
            Edges: [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land],
            BiomePlan: new BiomePlan(BiomeLayoutKind.CenterForest, shares),
            Shape: new LandShape
            {
                Kind = kind,
                Seed = GeneratorSettings.LandSeed(worldSeed),
                Drawing = kind == LandShapeKind.Drawn ? new LandDrawing() : null,
            },
            BiomeBlendWidth: preset.BiomeBlendWidth);
    }

    public static World Create(NewWorldOptions o, StampLibrary stamps, byte[]? levelTemplate)
    {
        if (o.Size % 512 != 0 || o.Size < MinSize || o.Size > MaxSize)
            throw new ArgumentOutOfRangeException(nameof(o), $"World size must be a multiple of 512 between {MinSize} and {MaxSize}.");

        int size = o.Size;
        var world = new World { Name = o.Name, Size = size, Height = new Grid<ushort>(size, size) };

        int groundOffset = GeneratorSettings.GetGroundOffset(o.SeaLevel, o.KeepGroundHeight);
        var noise = o.NoiseAmplitude > 0 ? new Noise(o.Seed) : null;
        Parallel.For(0, size, z =>
        {
            var row = world.Height.Row(z);
            for (int x = 0; x < size; x++)
            {
                // A lower sea lowers the ground with it, but never under RWG's 2 m floor.
                float h = groundOffset < 0 ? Math.Max(2, o.BaseHeight + groundOffset) : o.BaseHeight + groundOffset;
                if (noise is not null) h += o.NoiseAmplitude * noise.Fbm(x / o.NoiseScale, z / o.NoiseScale);
                row[x] = TerrainBrush.ToRaw(h);
            }
        });

        var land = o.Shape is { } shape ? LandShapes.Build(size, shape) : null;
        if (!o.BiomesByHeight && o.BiomePlan is { } plan)
        {
            var layer = GenerateBiomes(size, plan, stamps, o.Seed, land);
            var grid = layer.Indices;
            int cell = Math.Max(1, size / grid.Width);
            int width = Math.Clamp(o.BiomeBlendWidth, 0, 256);
            if (width >= cell)
                BiomeBlend.Apply(grid, (float)width / cell, 1, o.Seed, new EditSession("Blend biome borders"), cellSize: cell);
            world.Biomes = layer;
        }
        else
        {
            world.Biomes = new IndexedLayer(new Grid<byte>(size / 8, size / 8), [o.BiomesByHeight ? BiomeLayout.ForestColor : o.Biome]);
        }
        world.Roads = new Grid<byte>(size, size);
        world.Water = new Grid<byte>(size, size);
        world.Radiation = new Grid<byte>(size / 32, size / 32);

        var all = new GridRect(0, 0, size, size);
        var edges = o.Edges ?? [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land];
        if (land is not null)
        {
            // The shape decides the edges: the sea is pressed in and filled instead of border stamps.
            LandShapes.Press(world.Height, land, all, groundOffset: groundOffset);
            LandShapes.FillSea(world.Height, world.Water, land, all, seaLevel: o.SeaLevel);
        }
        else
        {
            AddBorders(world, edges, stamps, new Random(o.Seed), seaLevel: o.SeaLevel, groundOffset: groundOffset);
        }

        if (groundOffset != o.SeaLevel - StampOp.DefaultWaterLevel && (land is not null || edges.Contains(EdgeStyle.Water)))
            LandShapes.SpreadSea(world.Height, world.Water, all, o.SeaLevel);

        world.MapInfo = new XDocument(new XElement("MapInfo",
            Property("Scale", "1"),
            Property("HeightMapSize", IO.WorldXml.FormatHeightMapSize(size)),
            Property("Modes", "Survival,SurvivalSP,SurvivalMP,Creative"),
            Property("FixedWaterLevel", "false"),
            Property("RandomGeneratedWorld", "true")));
        // No GameVersion: the game only warns about version mismatches when the property is present.

        if (levelTemplate is not null)
            world.ExtraFiles[IO.WorldFiles.Level] = IO.LevelFile.WithNewGuid(levelTemplate);
        return world;
    }

    /// <summary>Plans and paints a biome layout; the same seed gives the same map.</summary>
    /// <param name="land">The world's land shape, which the layout is fitted to; null for land everywhere.</param>
    public static IndexedLayer GenerateBiomes(int size, BiomePlan plan, StampLibrary stamps, int seed, LandField? land = null)
    {
        // One biome per island (#46) needs islands; on land without a shape it falls back to forest in the middle.
        if (plan.Layout == BiomeLayoutKind.PerIsland)
        {
            if (land is not null) return BiomeLayout.PaintPerIsland(size, plan.Shares, land);
            plan = plan with { Layout = BiomeLayoutKind.CenterForest };
        }
        // Separate streams from the terrain noise and borders, as RWG uses its own for the biome paint.
        var tiles = BiomeLayout.PlanTiles(size, plan.Shares, plan.Layout, new Random(seed + 1), land?.LandTiles(BiomeLayout.TileSize));
        var paint = new Random(seed + 3);
        var fillers = stamps.WithPrefix("filler_biome");
        var filler = fillers.Count == 0 ? null : stamps.Get(fillers[paint.Next(fillers.Count)]);
        return BiomeLayout.Paint(size, plan.Shares, tiles, filler, paint);
    }

    /// <summary>
    /// Stamps the game's border stamps along each edge every 160 m, as RWG's GenerateBaseStamps does:
    /// land borders sit just inside the edge, water borders 40 m outside it with their water mask filled.
    /// </summary>
    public static void AddBorders(World world, EdgeStyle[] edges, StampLibrary stamps, Random rand, EditSession? session = null,
        byte seaLevel = StampOp.DefaultWaterLevel, int groundOffset = 0)
    {
        var land = stamps.WithPrefix("land_border");
        var water = stamps.WithPrefix("water_border");
        int size = world.Size;
        session ??= new EditSession("Borders");

        for (int along = 0; along < size + 160; along += 160)
        {
            for (int edge = 0; edge < 4; edge++)
            {
                var style = edges[edge];
                var names = style == EdgeStyle.Water ? water : style == EdgeStyle.Land ? land : [];
                if (names.Count == 0) continue;
                var stamp = stamps.Get(names[rand.Next(names.Count)]);

                float inset = style == EdgeStyle.Water ? -40 : rand.Next(0, 75);
                float jitter = style == EdgeStyle.Water ? 0 : rand.Next(0, 75);
                (float x, float z) = edge switch
                {
                    0 => (along + jitter, size - inset), // north
                    1 => (size - inset, along + jitter), // east
                    2 => (along + jitter, inset),        // south
                    _ => (inset, along + jitter),        // west
                };
                float scale = 0.6f + (float)rand.NextDouble() * 0.25f;
                StampOp.Apply(world, stamp, new StampPlacement(x, z, stamp.Size * scale, rand.Next(360),
                    HeightOffset: groundOffset, ApplyWater: style == EdgeStyle.Water, WaterLevel: seaLevel), session);
            }
        }
    }

    private static XElement Property(string name, string value) =>
        new("property", new XAttribute("name", name), new XAttribute("value", value));
}
