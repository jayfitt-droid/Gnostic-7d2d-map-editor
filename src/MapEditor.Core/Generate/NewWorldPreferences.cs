using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The last accepted New World settings. The name and seed belong to each world.</summary>
public sealed record NewWorldPreferences
{
    private static readonly LandShape DefaultShape = new();

    public static IReadOnlyList<int> Sizes { get; } = Array.AsReadOnly(
        new[] { 2048, 3072, 4096, 6144, 8192, 10240, 12288, 14336, 16384 });

    public int Size { get; init; } = 6144;
    public LandShapeKind Shape { get; init; } = LandShapeKind.Edges;
    public int LandPercent { get; init; } = DefaultShape.LandPercent;
    public int Roughness { get; init; } = DefaultShape.Roughness;
    public int Islands { get; init; } = DefaultShape.Islands;
    public MapEdge PeninsulaEdge { get; init; } = DefaultShape.PeninsulaEdge;
    public bool GeneratesBiomes { get; init; } = true;
    public bool BiomesByHeight { get; init; }
    public string? BiomeName { get; init; }
    public BiomeLayoutKind Layout { get; init; } = BiomeLayoutKind.CenterForest;
    public int BiomeBlendWidth { get; init; }
    public Dictionary<string, int> BiomeShares { get; init; } = [];
    public string PresetName { get; init; } = BuiltInPresets.All[0].Name;
    public float BaseHeight { get; init; } = 35;
    public int SeaLevel { get; init; } = StampOp.DefaultWaterLevel;
    public bool KeepGroundHeight { get; init; }
    public EdgeStyle[] Edges { get; init; } = [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land];

    public static GeneratorPreset FindPreset(string? name, IEnumerable<GeneratorPreset> presets) =>
        presets.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? BuiltInPresets.All[0];

    public NewWorldPreferences FollowPresetRename(IReadOnlyDictionary<string, string> renamed) =>
        renamed.TryGetValue(PresetName, out var name) ? this with { PresetName = name } : this;

    public NewWorldPreferences Normalize(BiomeTable biomes, IEnumerable<GeneratorPreset> presets)
    {
        var defaults = new NewWorldPreferences();
        var shape = Enum.IsDefined(Shape) ? Shape : defaults.Shape;
        var shares = BiomeLayout.DefaultShares(biomes);
        var weights = new Dictionary<string, int>();
        foreach (var biome in shares)
            weights[biome.Name] = BiomeShares?.TryGetValue(biome.Name, out int weight) == true && weight is >= 0 and <= 50
                ? weight : biome.Weight;
        if (weights.Values.All(w => w == 0))
            foreach (var biome in shares) weights[biome.Name] = biome.Weight;

        var oneBiome = shares.FirstOrDefault(b => string.Equals(b.Name, BiomeName, StringComparison.OrdinalIgnoreCase))
            ?? shares.FirstOrDefault(b => b.Name.Contains("forest") && !b.Name.Contains("burnt"))
            ?? shares.FirstOrDefault();

        return this with
        {
            Size = Sizes.Contains(Size) ? Size : defaults.Size,
            Shape = shape,
            LandPercent = LandPercent is >= LandShape.MinLandPercent and <= LandShape.MaxLandPercent ? LandPercent : defaults.LandPercent,
            Roughness = Roughness is >= 0 and <= 100 ? Roughness : defaults.Roughness,
            Islands = Islands is >= LandShape.MinIslands and <= LandShape.MaxIslands ? Islands : defaults.Islands,
            PeninsulaEdge = Enum.IsDefined(PeninsulaEdge) ? PeninsulaEdge : defaults.PeninsulaEdge,
            BiomeName = oneBiome?.Name,
            Layout = Enum.IsDefined(Layout) && (Layout != BiomeLayoutKind.PerIsland || shape == LandShapeKind.Archipelago)
                ? Layout : defaults.Layout,
            BiomeBlendWidth = BiomeBlendWidth is >= 0 and <= 256 ? BiomeBlendWidth : defaults.BiomeBlendWidth,
            BiomeShares = weights,
            PresetName = FindPreset(PresetName, presets).Name,
            BaseHeight = BaseHeight is >= 2 and <= 250 ? BaseHeight : defaults.BaseHeight,
            SeaLevel = SeaLevel is >= GeneratorSettings.MinSeaLevel and <= GeneratorSettings.MaxSeaLevel ? SeaLevel : defaults.SeaLevel,
            Edges = Edges is { Length: 4 }
                ? Edges.Select(edge => Enum.IsDefined(edge) ? edge : EdgeStyle.Land).ToArray()
                : defaults.Edges,
        };
    }
}
