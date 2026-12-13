using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- terrain weights -----------------------------------------------------

    public int Plains
    {
        get => _settings.Terrain.Weights.Plains;
        set => SetWeights(_settings.Terrain.Weights with { Plains = Math.Clamp(value, 0, 99) });
    }

    public int Hills
    {
        get => _settings.Terrain.Weights.Hills;
        set => SetWeights(_settings.Terrain.Weights with { Hills = Math.Clamp(value, 0, 99) });
    }

    public int Mountains
    {
        get => _settings.Terrain.Weights.Mountains;
        set => SetWeights(_settings.Terrain.Weights with { Mountains = Math.Clamp(value, 0, 99) });
    }

    private void SetWeights(TerrainWeights weights)
    {
        _settings.Terrain.Weights = weights;
        OnPropertyChanged(nameof(Plains));
        OnPropertyChanged(nameof(Hills));
        OnPropertyChanged(nameof(Mountains));
        // Biomes without their own weights follow these.
        foreach (var row in BiomeRows) row.Refresh();
        NoteEdit();
    }

    /// <summary>One row per RWG biome, each with its own weights when ticked.</summary>
    public IReadOnlyList<BiomeWeightRow> BiomeRows { get; }

    public string SeaLevelAndErosionSummary => GenerateSettingsText.SeaLevelAndErosion(SeaLevel, ErosionEnabled, ErosionStrength);

    public string BiomeOverridesSummary => GenerateSettingsText.BiomeOverrides(BiomeRows.Count(row => row.Own));

    // ---- edges ---------------------------------------------------------------

    public IReadOnlyList<EdgeStyle> EdgeStyles { get; } = Enum.GetValues<EdgeStyle>();

    public EdgeStyle EdgeNorth { get => Edge(0); set => SetEdge(0, value); }
    public EdgeStyle EdgeEast { get => Edge(1); set => SetEdge(1, value); }
    public EdgeStyle EdgeSouth { get => Edge(2); set => SetEdge(2, value); }
    public EdgeStyle EdgeWest { get => Edge(3); set => SetEdge(3, value); }

    private EdgeStyle Edge(int i) => _settings.Terrain.Edges.Length > i ? _settings.Terrain.Edges[i] : EdgeStyle.Land;

    private void SetEdge(int i, EdgeStyle value)
    {
        if (_settings.Terrain.Edges.Length < 4) _settings.Terrain.Edges = [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land];
        _settings.Terrain.Edges[i] = value;
        Changed(i switch { 0 => nameof(EdgeNorth), 1 => nameof(EdgeEast), 2 => nameof(EdgeSouth), _ => nameof(EdgeWest) });
    }

    // ---- land shape ----------------------------------------------------------

    public IReadOnlyList<LandShapeChoice> ShapeKinds => LandShapeChoice.All;

    public IReadOnlyList<MapEdge> MapEdges { get; } = Enum.GetValues<MapEdge>();

    private LandShape Shape => _settings.Terrain.Shape;

    public LandShapeKind ShapeKind
    {
        get => Shape.Kind;
        set
        {
            if (value == Shape.Kind) return;
            Shape.Kind = value;
            Changed();
            OnPropertyChanged(nameof(HasCoastSettings));
            OnPropertyChanged(nameof(IsDrawn));
            OnPropertyChanged(nameof(CanGenerateLandShape));
            OnPropertyChanged(nameof(CanGenerate));
            OnPropertyChanged(nameof(IsEdges));
            OnPropertyChanged(nameof(IsArchipelago));
            OnPropertyChanged(nameof(IsPeninsula));
            ShapeChanged(edited: true);
        }
    }

    public bool HasCoastSettings => Shape.IsShaped && !IsDrawn;
    public bool IsDrawn => Shape.Kind == LandShapeKind.Drawn;
    public bool IsEdges => !Shape.IsShaped;
    public bool IsArchipelago => Shape.Kind == LandShapeKind.Archipelago;
    public bool IsPeninsula => Shape.Kind == LandShapeKind.Peninsula;

    public int CoastSeed
    {
        get => Shape.Seed;
        set => SetShape(() => Shape.Seed = value);
    }

    public int LandPercent
    {
        get => Shape.LandPercent;
        set => SetShape(() => Shape.LandPercent = Math.Clamp(value, LandShape.MinLandPercent, LandShape.MaxLandPercent));
    }

    public int Roughness
    {
        get => Shape.Roughness;
        set => SetShape(() => Shape.Roughness = Math.Clamp(value, 0, 100));
    }

    public int Islands
    {
        get => Shape.Islands;
        set => SetShape(() => Shape.Islands = Math.Clamp(value, LandShape.MinIslands, LandShape.MaxIslands));
    }

    public MapEdge PeninsulaEdge
    {
        get => Shape.PeninsulaEdge;
        set => SetShape(() => Shape.PeninsulaEdge = value);
    }

    private void SetShape(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var before = Shape.Clone();
        change();
        Changed(name);
        // A value typed again (042 for 42) is no change of land.
        ShapeChanged(edited: !Shape.SameLand(before));
    }

    public int BiomeSeed
    {
        get => _settings.Biomes?.Seed ?? _settings.WorldSeed;
        set
        {
            if (_settings.Biomes is not { } biomes || biomes.Seed == value) return;
            biomes.Seed = value;
            Changed();
        }
    }

    public IReadOnlyList<BiomeLayoutChoice> BiomeLayouts => BiomeLayoutChoice.Rwg;

    public BiomeLayoutChoice BiomeLayout
    {
        get => BiomeLayouts.FirstOrDefault(layout => layout.Kind == _settings.Biomes?.Layout) ?? BiomeLayouts[0];
        set
        {
            if (value is null || _settings.Biomes is not { } biomes || biomes.Layout == value.Kind) return;
            biomes.Layout = value.Kind;
            Changed();
        }
    }

    // ---- area ----------------------------------------------------------------

    /// <summary>Generate the whole map (true) or only <see cref="Area"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(IsArea))]
    private bool _wholeMap = true;

    public bool IsArea
    {
        get => !WholeMap;
        set => WholeMap = !value;
    }

    /// <summary>The tiles to generate when not the whole map, in 256 m tiles (z from the south).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(AreaText))]
    private GridRect? _area;

    public string AreaText => Area is { } a
        ? $"{(a.X1 - a.X0) * TerrainStage.TileSize} × {(a.Z1 - a.Z0) * TerrainStage.TileSize} m ({(a.X1 - a.X0) * (a.Z1 - a.Z0)} tiles)"
        : "No area yet: press Select area, then drag on the map.";

    // ---- tile types -----------------------------------------------------------

    /// <summary>The types the last terrain run gave each tile.</summary>
    public TerrainType[]? LastPlan { get; set; }

    /// <summary>The biome cells the last run's mountains painted, put back by the next run.</summary>
    public BiomeMaskRecord? LastMask { get; set; }
}
