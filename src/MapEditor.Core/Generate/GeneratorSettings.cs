using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>The generator's stages, in the order they run.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<GeneratorStage>))]
public enum GeneratorStage
{
    Terrain,
    TownSites,
    Features,
    Highways,
    Wilderness,
    Spawns,
}

// Stored as numbers in projects. Add new choices at the end.
public enum TerrainBiomeMode
{
    CurrentLayout,
    OneBiome,
    AllBiomes,
    PerIsland,
    ByHeight,
}

/// <summary>
/// Everything the Generate panel needs to make a world again: the world seed, each stage's seed and settings, the
/// tiles painted by hand, and which stages have run. Stored in the project; presets keep only the settings.
/// </summary>
public sealed class GeneratorSettings : IJsonOnDeserializing
{
    /// <summary>Gives each stage its first seed.</summary>
    public int WorldSeed { get; set; } = 1;

    public const byte MinSeaLevel = 10;
    public const byte MaxSeaLevel = 150;

    private byte _seaLevel = StampOp.DefaultWaterLevel;
    public byte SeaLevel
    {
        get => _seaLevel;
        set => _seaLevel = Math.Clamp(value, MinSeaLevel, MaxSeaLevel);
    }

    public bool KeepGroundHeight { get; set; }

    [JsonIgnore] public int GroundOffset => GetGroundOffset(SeaLevel, KeepGroundHeight);

    public static int GetGroundOffset(byte seaLevel, bool keepGroundHeight) =>
        keepGroundHeight ? 0 : seaLevel - StampOp.DefaultWaterLevel;

    public TerrainOptions Terrain { get; set; } = new();

    /// <summary>The land shape used to build the current world or last generate terrain on the whole map.</summary>
    public LandShape? GeneratedLand { get; set; }

    /// <summary>
    /// The biome layout New World generated, so the terrain stage can plan it again for a new land shape. Null for a
    /// world painted with one biome, an opened world, or a project from before land shapes.
    /// </summary>
    public BiomeLayoutSettings? Biomes { get; set; }

    public BiomeBandOptions BiomeBands { get; set; } = new();

    /// <summary>Width of the biome mix on each side of a border, in metres.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BiomeBlendWidth { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RepaintUnderTowns { get; set; }

    private TerrainBiomeMode _biomeMode;

    public TerrainBiomeMode BiomeMode
    {
        get => _biomeMode;
        set
        {
            _biomeMode = value;
            BiomeBands ??= new();
            BiomeBands.ByHeight = value == TerrainBiomeMode.ByHeight;
        }
    }

    private bool MapHasSeveralIslands => (GeneratedLand ?? Terrain.Shape).Kind == LandShapeKind.Archipelago;

    [JsonIgnore]
    public bool CanSelectPerIslandBiomes => Terrain.Shape.Kind == LandShapeKind.Archipelago || MapHasSeveralIslands;

    [JsonIgnore]
    public string? PerIslandBiomeHint
    {
        get
        {
            bool settingHasSeveralIslands = Terrain.Shape.Kind == LandShapeKind.Archipelago;
            bool mapHasSeveralIslands = MapHasSeveralIslands;
            if (BiomeMode != TerrainBiomeMode.PerIsland || settingHasSeveralIslands == mapHasSeveralIslands) return null;

            return mapHasSeveralIslands
                ? "Repaint biomes paints one biome per island on the current land. Generate on the whole map makes the new land shape with forest in the middle."
                : "Repaint biomes paints forest in the middle on the current land. Generate on the whole map makes several islands with one biome per island.";
        }
    }

    public uint OneBiomeColor { get; set; } = BiomeLayout.ForestColor;

    public BiomeLayoutSettings EnsureBiomeLayout(GameData.BiomeTable biomes) => Biomes ??= new()
    {
        Shares = BiomeLayout.DefaultShares(biomes),
        Seed = WorldSeed,
    };

    /// <summary>
    /// Terrain types an older version painted onto 256 m tiles (x + z * tiles, z from the south); null when none are.
    /// Tile-type painting was removed (#115) and the terrain stage no longer reads them. Kept so older projects load.
    /// </summary>
    public TerrainType[]? PaintedTerrain { get; set; }

    /// <summary>The types the last terrain run gave each tile; town sites keep off its mountains.</summary>
    public TerrainType[]? TerrainPlan { get; set; }

    /// <summary>The biome changes from the last terrain runs, kept so they can be reverted on a rerun.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BiomeMaskRecord? BiomeMask { get; set; }

    public TownSiteOptions Towns { get; set; } = new();

    /// <summary>The planned and built towns.</summary>
    public List<TownSite> Sites { get; set; } = [];

    /// <summary>
    /// The outskirts of organic towns drawn with the Town tool, so that roads leave from their edges. Filled in place, as
    /// <see cref="PlacedFeatures"/>. A town of the stage keeps its own (<see cref="TownSite.Outskirts"/>).
    /// </summary>
    public List<TownOutskirts> DrawnOutskirts { get; set; } = [];

    /// <summary>Where the planned POI groups go. Built groups are in the world's prefab list and no longer here.</summary>
    public List<GroupSite> GroupSites { get; set; } = [];

    public FeatureOptions Features { get; set; } = new();

    /// <summary>
    /// The lakes, rivers, canyons and craters pressed into the world. Edits keep this same list (undo puts its items
    /// back), so it is filled in place, never replaced.
    /// </summary>
    public List<Feature> PlacedFeatures { get; set; } = [];

    public HighwayOptions Highways { get; set; } = new();

    // A saved generator can omit the whole Highways object.
    void IJsonOnDeserializing.OnDeserializing() => Highways.Bridges = false;

    /// <summary>The unbuilt plan for stage 4, if one has been made.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RoadPlan? RoadPlan { get; set; }

    /// <summary>The roads the highways stage drew, with the ground each replaced. Filled in place, as <see cref="PlacedFeatures"/>.</summary>
    public List<HighwayRoad> PlacedRoads { get; set; } = [];

    public WildernessOptions Wilderness { get; set; } = new();

    /// <summary>The wilderness POIs and gravel roads stage 5 placed. Filled in place, as <see cref="PlacedFeatures"/>.</summary>
    public List<WildernessPoi> PlacedWilderness { get; set; } = [];

    public SpawnOptions Spawns { get; set; } = new();

    /// <summary>The spawns stage 6 placed. Filled in place, as <see cref="PlacedFeatures"/>.</summary>
    public List<PlacedSpawn> PlacedSpawns { get; set; } = [];

    private IReadOnlyList<KeepArea> _keepAreas = ReadOnlyCollection<KeepArea>.Empty;

    /// <summary>
    /// The areas that no stage changes (#1006). An edit replaces the whole list, as it does <see cref="RoadPlan"/>. They belong to
    /// the world, so presets leave them out.
    /// </summary>
    public IReadOnlyList<KeepArea> KeepAreas
    {
        get => _keepAreas;
        set => _keepAreas = value as ReadOnlyCollection<KeepArea> ?? Array.AsReadOnly(value?.ToArray() ?? []);
    }

    /// <summary>Stages that have run on this world.</summary>
    public HashSet<GeneratorStage> Done { get; set; } = [];

    /// <summary>Stages that finished without placing anything or earning a Done mark.</summary>
    public HashSet<GeneratorStage> RanEmpty { get; set; } = [];

    /// <summary>A stage's first seed for a world seed: the same world seed always gives the same stage seeds.</summary>
    public static int StageSeed(int worldSeed, GeneratorStage stage) => Mix(worldSeed, (ulong)stage + 1);

    /// <summary>The land shape's first seed for a world seed, apart from every stage's.</summary>
    public static int LandSeed(int worldSeed) => Mix(worldSeed, 100);

    private static int Mix(int worldSeed, ulong salt)
    {
        // SplitMix64 on the pair, so neighbouring world seeds give unrelated stage seeds.
        ulong z = (ulong)(uint)worldSeed * 0x9E3779B97F4A7C15UL + salt;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        z ^= z >> 31;
        return (int)(z % 1_000_000) + 1;
    }

    /// <summary>Sets the world seed and every stage's seed from it.</summary>
    public void SetWorldSeed(int seed)
    {
        WorldSeed = seed;
        Terrain.Seed = StageSeed(seed, GeneratorStage.Terrain);
        Terrain.Erosion = Terrain.Erosion with { Seed = Mix(seed, 0xE4215EEDUL) };
        Terrain.Shape.Seed = LandSeed(seed);
        Towns.Seed = StageSeed(seed, GeneratorStage.TownSites);
        Features.Seed = StageSeed(seed, GeneratorStage.Features);
        Highways.Seed = StageSeed(seed, GeneratorStage.Highways);
        Wilderness.Seed = StageSeed(seed, GeneratorStage.Wilderness);
        Spawns.Seed = StageSeed(seed, GeneratorStage.Spawns);
    }

    /// <summary>
    /// The settings a new world starts with: RWG's defaults, the New World dialog's seed, edges and land shape, and the
    /// biome layout it generated.
    /// </summary>
    public static GeneratorSettings ForNewWorld(int worldSeed, EdgeStyle[] edges, float baseHeight, LandShape? shape = null,
        BiomeLayoutSettings? biomes = null, bool biomesByHeight = false, uint? oneBiomeColor = null,
        byte seaLevel = StampOp.DefaultWaterLevel, bool keepGroundHeight = false, int biomeBlendWidth = 0)
    {
        var settings = new GeneratorSettings { SeaLevel = seaLevel, KeepGroundHeight = keepGroundHeight };
        settings.SetWorldSeed(worldSeed);
        settings.Terrain.Edges = [.. edges];
        settings.Terrain.BaseHeight = baseHeight;
        if (shape is not null) settings.Terrain.Shape = shape.Clone();
        settings.Biomes = biomes?.Clone();
        settings.OneBiomeColor = oneBiomeColor ?? BiomeLayout.ForestColor;
        // New World has painted the biomes already, so the Terrain card keeps them. By height paints its bands after
        // the terrain, so it stays the choice.
        settings.BiomeMode = biomesByHeight ? TerrainBiomeMode.ByHeight : TerrainBiomeMode.CurrentLayout;
        if (biomes is not null && !biomesByHeight) settings.BiomeBlendWidth = Math.Clamp(biomeBlendWidth, 0, 256);
        // One biome per island needs Several islands: off them, the layout is the game's first.
        if (settings.Biomes is { Layout: BiomeLayoutKind.PerIsland } perIsland && settings.Terrain.Shape.Kind != LandShapeKind.Archipelago)
            perIsland.Layout = BiomeLayoutKind.CenterForest;
        if (settings.Biomes is not null) settings.Biomes.PlannedFor = settings.Terrain.Shape.Clone();
        settings.GeneratedLand = settings.Terrain.Shape.Clone();
        return settings;
    }

    /// <summary>
    /// After the user changes the land: with Current layout and a saved layout that no longer fits the land, selects
    /// that layout (One biome per island only on Several islands, else All biomes), so the next Generate plans it for
    /// the new land. True if the choice changed.
    /// </summary>
    public bool FitBiomesToChangedLand()
    {
        if (BiomeMode != TerrainBiomeMode.CurrentLayout || Biomes is not { } saved || !BiomesOutOfDate) return false;
        BiomeMode = saved.Layout == BiomeLayoutKind.PerIsland && Terrain.Shape.Kind == LandShapeKind.Archipelago
            ? TerrainBiomeMode.PerIsland : TerrainBiomeMode.AllBiomes;
        if (BiomeMode == TerrainBiomeMode.AllBiomes && saved.Layout == BiomeLayoutKind.PerIsland) saved.Layout = BiomeLayoutKind.CenterForest;
        return true;
    }

    /// <summary>Whether the land shape changed since the biomes were planned, so planning them again would fit it.</summary>
    public bool BiomesOutOfDate => Biomes is { } b && !Terrain.Shape.SameLand(b.PlannedFor);

    /// <summary>A copy of just the settings, for a preset: no seeds, edges, painted tiles or progress, which belong to the world.</summary>
    public GeneratorPreset ToPreset(string name) => new()
    {
        Name = name,
        Terrain = Terrain.Clone(),
        BiomeBands = new() { Bands = [.. BiomeBands.Bands], OnlyBandsThatAreOn = BiomeBands.OnlyBandsThatAreOn },
        BiomeBlendWidth = BiomeBlendWidth,
        Towns = WithGroups(Towns, []),
        Features = Features.Clone(),
        Highways = Highways.Clone(),
        Wilderness = Wilderness.Clone(),
        Spawns = Spawns.Clone(),
    };

    /// <summary>
    /// Takes a preset's settings, keeping this world's seeds, edges, base height, painted tiles and progress. With
    /// <paramref name="mixer"/> (this world's size), empty town and feature rows take the game's numbers, and a
    /// built-in preset then scales them.
    /// </summary>
    public void Apply(GeneratorPreset preset, GameData.RwgMixer? mixer = null)
    {
        ApplySettings(preset);
        if (mixer is null) return;
        if (Towns.Rows.Count == 0) Towns.Rows = TownSiteStage.DefaultRows(mixer);
        Features.Rows = FeatureStage.RowsFor(Features, mixer);
        preset.Adjust?.Invoke(this, mixer);
    }

    /// <summary>Applies the starting preset while keeping the blend width used to paint the new world's layout.</summary>
    public void ApplyNewWorldPreset(GeneratorPreset preset, GameData.RwgMixer? mixer = null)
    {
        int width = BiomeBlendWidth;
        Apply(preset, mixer);
        if (Biomes is not null && BiomeMode == TerrainBiomeMode.CurrentLayout) BiomeBlendWidth = width;
    }

    private void ApplySettings(GeneratorPreset preset)
    {
        var own = Terrain;
        Terrain = preset.Terrain.Clone();
        Terrain.Seed = own.Seed;
        Terrain.Edges = own.Edges;
        Terrain.BaseHeight = own.BaseHeight;
        Terrain.Shape = own.Shape;
        Terrain.Erosion = own.Erosion;
        BiomeBands = (preset.BiomeBands ?? new()).Clone();
        BiomeBands.ByHeight = BiomeMode == TerrainBiomeMode.ByHeight;
        BiomeBlendWidth = preset.BiomeBlendWidth;
        // A preset from before town sites, or the game's defaults, leaves the rows to come from rwgmixer.
        // The POI groups depend on this PC's mods, so they stay with the world.
        int townSeed = Towns.Seed;
        Towns = WithGroups(preset.Towns, Towns.Groups);
        Towns.Seed = townSeed;
        int featureSeed = Features.Seed;
        Features = preset.Features.Clone();
        Features.Seed = featureSeed;
        int highwaySeed = Highways.Seed;
        Highways = preset.Highways.Clone();
        Highways.Seed = highwaySeed;
        int wildSeed = Wilderness.Seed;
        Wilderness = (preset.Wilderness ?? new()).Clone();
        Wilderness.Seed = wildSeed;
        int spawnSeed = Spawns.Seed;
        Spawns = (preset.Spawns ?? new()).Clone();
        Spawns.Seed = spawnSeed;
    }

    private static TownSiteOptions WithGroups(TownSiteOptions options, List<PoiGroupRequest> groups)
    {
        var copy = options.Clone();
        copy.Groups = [.. groups];
        return copy;
    }

    public GeneratorSettings Clone() => new()
    {
        WorldSeed = WorldSeed,
        SeaLevel = SeaLevel,
        KeepGroundHeight = KeepGroundHeight,
        Terrain = Terrain.Clone(),
        GeneratedLand = GeneratedLand?.Clone(),
        Biomes = Biomes?.Clone(),
        BiomeBands = BiomeBands.Clone(),
        BiomeBlendWidth = BiomeBlendWidth,
        RepaintUnderTowns = RepaintUnderTowns,
        BiomeMode = BiomeMode,
        OneBiomeColor = OneBiomeColor,
        PaintedTerrain = PaintedTerrain is null ? null : [.. PaintedTerrain],
        TerrainPlan = TerrainPlan is null ? null : [.. TerrainPlan],
        BiomeMask = BiomeMask?.Clone(),
        Towns = Towns.Clone(),
        Sites = [.. Sites.Select(t => t.Clone())],
        DrawnOutskirts = [.. DrawnOutskirts.Select(o => o.Clone())],
        GroupSites = [.. GroupSites],
        Features = Features.Clone(),
        PlacedFeatures = [.. PlacedFeatures.Select(f => f.Clone())],
        Highways = Highways.Clone(),
        PlacedRoads = [.. PlacedRoads.Select(r => r.Clone())],
        RoadPlan = RoadPlan,
        Wilderness = Wilderness.Clone(),
        PlacedWilderness = [.. PlacedWilderness.Select(p => p.Clone())],
        Spawns = Spawns.Clone(),
        PlacedSpawns = [.. PlacedSpawns.Select(p => p.Clone())],
        KeepAreas = KeepAreas,
        Done = [.. Done],
        RanEmpty = [.. RanEmpty],
    };
}

/// <summary>A generated biome layout's settings, kept so it can be planned again to fit a new land shape.</summary>
public sealed class BiomeLayoutSettings
{
    public BiomeLayoutKind Layout { get; set; }

    public List<BiomeShare> Shares { get; set; } = [];

    /// <summary>The New World seed the layout was made with.</summary>
    public int Seed { get; set; }

    /// <summary>The land shape the biomes were last planned for.</summary>
    public LandShape PlannedFor { get; set; } = new();

    public static BiomeLayoutSettings From(BiomePlan plan, int seed, LandShape? shape) => new()
    {
        Layout = plan.Layout,
        Shares = [.. plan.Shares],
        Seed = seed,
        PlannedFor = shape?.Clone() ?? new LandShape(),
    };

    public BiomePlan ToPlan() => new(Layout, Shares);

    public BiomeLayoutSettings Clone() => new() { Layout = Layout, Shares = [.. Shares], Seed = Seed, PlannedFor = PlannedFor.Clone() };
}

/// <summary>Named generator settings, kept in the app's settings.</summary>
public sealed class GeneratorPreset : IJsonOnDeserializing
{
    public string Name { get; set; } = "";
    public TerrainOptions Terrain { get; set; } = new();

    /// <summary>Null in a preset saved before biome height bands were added.</summary>
    public BiomeBandOptions? BiomeBands { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BiomeBlendWidth { get; set; }

    /// <summary>Town rows and the edge margin; empty rows mean rwgmixer's defaults for the world's size.</summary>
    public TownSiteOptions Towns { get; set; } = new();

    /// <summary>Feature rows and options; empty rows mean rwgmixer's defaults for the world's size.</summary>
    public FeatureOptions Features { get; set; } = new();

    public HighwayOptions Highways { get; set; } = new();

    // A saved preset can omit the whole Highways object.
    void IJsonOnDeserializing.OnDeserializing() => Highways.Bridges = false;

    /// <summary>Null in a preset saved before stage 5.</summary>
    public WildernessOptions? Wilderness { get; set; } = new();

    /// <summary>Null in a preset saved before stage 6.</summary>
    public SpawnOptions? Spawns { get; set; } = new();

    /// <summary>One line on what the preset changes, shown under the preset list; empty for saved presets.</summary>
    [JsonIgnore] public string Summary { get; init; } = "";

    /// <summary>The preset summary to show in a tooltip, or null if blank.</summary>
    [JsonIgnore] public string? ToolTip => string.IsNullOrWhiteSpace(Summary) ? null : Summary;

    /// <summary>Comes with the editor: it can't be deleted or saved over.</summary>
    [JsonIgnore] public bool BuiltIn { get; init; }

    /// <summary>
    /// A built-in preset's changes, made after the game's town and feature numbers for the world's size are filled in,
    /// so counts scale with the world.
    /// </summary>
    [JsonIgnore] public Action<GeneratorSettings, GameData.RwgMixer>? Adjust { get; init; }

    /// <summary>RWG's own settings.</summary>
    public static GeneratorPreset GameDefaults => new() { Name = "Game defaults", Summary = "The game's own settings.", BuiltIn = true };
}
