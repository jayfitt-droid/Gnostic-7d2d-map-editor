using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;

namespace MapEditor.App;

/// <summary>
/// The Generate panel. Its fields read and write <see cref="Settings"/>, the open world's generator settings, which
/// the project stores.
/// </summary>
public sealed partial class GenerateViewModel : ObservableObject
{
    public GenerateViewModel()
    {
        BiomeRows = [.. Enum.GetValues<RwgBiome>().Select(b => new BiomeWeightRow(this, b))];
    }

    private GeneratorSettings _settings = new();

    public GeneratorSettings Settings => _settings;

    /// <summary>
    /// The user changed a setting the project saves (a seed, a weight, or a row), so the window can mark the
    /// project unsaved. Not raised by <see cref="Load"/> or <see cref="Refresh"/>.
    /// </summary>
    public event EventHandler? SettingsChanged;

    internal void NoteEdit()
    {
        RefreshGenerateAll();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raises the change for a saved setting's property and <see cref="SettingsChanged"/>.</summary>
    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        NoteEdit();
    }

    /// <summary>Shows another world's settings (or a fresh world's). Forgets the last run's tile plan and biome mask.</summary>
    public void Load(GeneratorSettings settings, int worldSize)
    {
        _settings = settings;
        if (UsesBiomeShares) settings.EnsureBiomeLayout(_biomeTable);
        WorldSize = worldSize;
        // Tile types painted by hand are gone (#115): the Terrain tools change the ground instead.
        settings.PaintedTerrain = null;
        LastPlan = settings.TerrainPlan;
        LastMask = null;
        Area = null;
        WholeMap = true;
        Planned = [];
        SelectedFeature = null;
        RefreshTownRows();
        ShapeChanged();
        Refresh();
    }

    /// <summary>Raises a change for every field, after the settings changed underneath.</summary>
    public void Refresh()
    {
        BiomeBandRows = [.. _settings.BiomeBands.Bands.Select((_, index) => new BiomeHeightRow(this, index))];
        LoadBiomeShares();
        OnPropertyChanged(string.Empty);
        foreach (var row in BiomeRows) row.Refresh();
        foreach (var row in TownRows) row.Refresh();
        foreach (var row in FeatureRows) row.Refresh();
    }

    public int SeaLevel
    {
        get => _settings.SeaLevel;
        set
        {
            byte level = (byte)Math.Clamp(value, GeneratorSettings.MinSeaLevel, GeneratorSettings.MaxSeaLevel);
            if (level == _settings.SeaLevel)
            {
                if (level != value) OnPropertyChanged();
                return;
            }
            _settings.SeaLevel = level;
            Changed();
        }
    }

    public bool KeepGroundHeight
    {
        get => _settings.KeepGroundHeight;
        set
        {
            if (value == _settings.KeepGroundHeight) return;
            _settings.KeepGroundHeight = value;
            Changed();
        }
    }

    public bool ErosionEnabled
    {
        get => _settings.Terrain.Erosion.Enabled;
        set
        {
            if (value == ErosionEnabled) return;
            _settings.Terrain.Erosion = _settings.Terrain.Erosion with { Enabled = value };
            Changed();
        }
    }

    public double ErosionStrength
    {
        get => Math.Max(ErosionSettings.MinimumPassStrength, _settings.Terrain.Erosion.Strength);
        set
        {
            float strength = (float)Math.Max(ErosionSettings.MinimumPassStrength, value);
            if (strength == _settings.Terrain.Erosion.Strength) return;
            _settings.Terrain.Erosion = _settings.Terrain.Erosion with { Strength = strength };
            Changed();
        }
    }

    public int ErosionSeed
    {
        get => _settings.Terrain.Erosion.Seed;
        set
        {
            if (value == ErosionSeed) return;
            _settings.Terrain.Erosion = _settings.Terrain.Erosion with { Seed = value };
            Changed();
        }
    }

    public int WorldSize { get; private set; }

    /// <summary>256 m tiles along each edge.</summary>
    public int Tiles => WorldSize / TerrainStage.TileSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(CanEdit), nameof(CanGenerateAll), nameof(CanEditRoadPlan))]
    private bool _hasWorld;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanGenerate), nameof(CanEdit), nameof(CanEditRoadPlan))]
    private bool _isRunning;

    [ObservableProperty] private double _progress;

    /// <summary>The running work can be cancelled and reports progress: the panel shows Cancel and the progress bar.</summary>
    [ObservableProperty] private bool _isCancellable;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanGenerateAll), nameof(CanEditRoadPlan))] private bool _editorBusy;
    [ObservableProperty] private bool _isBatchRunning;

    private bool HasRemainingStages => GeneratorPlan.Remaining(_settings, Mixer ?? RwgMixer.Empty).Count > 0;

    public bool CanGenerateAll => HasWorld && !EditorBusy && HasRemainingStages;

    public string GenerateAllLabel => _settings.Done.Count > 0 || _settings.RanEmpty.Count > 0
        ? "Generate remaining" : "Generate all";

    public string GenerateAllToolTip => HasRemainingStages
        ? "Run each stage that still needs to run."
        : "Every stage is done. Re-roll a stage to run it again.";

    private void RefreshGenerateAll()
    {
        OnPropertyChanged(nameof(CanGenerateAll));
        OnPropertyChanged(nameof(GenerateAllLabel));
        OnPropertyChanged(nameof(GenerateAllToolTip));
    }

    /// <summary>What the terrain stage did last, or that it hasn't run.</summary>
    [ObservableProperty] private string _terrainStatus = "Not run yet.";

    public bool CanEdit => HasWorld && !IsRunning;
    public bool CanGenerate => CanEdit && (WholeMap || Area is not null) && CanGenerateLandShape;
    public bool CanGenerateLandShape => !IsDrawn || Shape.Drawing is not null;

    // ---- seeds ---------------------------------------------------------------

    public int WorldSeed
    {
        get => _settings.WorldSeed;
        set
        {
            if (value == _settings.WorldSeed) return;
            _settings.SetWorldSeed(value);
            Changed();
            OnPropertyChanged(nameof(TerrainSeed));
            OnPropertyChanged(nameof(ErosionSeed));
            OnPropertyChanged(nameof(CoastSeed));
            ShapeChanged(edited: true);
        }
    }

    public int TerrainSeed
    {
        get => _settings.Terrain.Seed;
        set
        {
            _settings.Terrain.Seed = value;
            Changed();
        }
    }

    public IReadOnlyList<BiomeHeightRow> BiomeBandRows { get; private set; } = [];

    private static readonly TerrainBiomeChoice[] IslandChoices =
    [
        new(TerrainBiomeMode.CurrentLayout, "Current layout"),
        new(TerrainBiomeMode.OneBiome, "One biome"),
        new(TerrainBiomeMode.AllBiomes, "All biomes"),
        new(TerrainBiomeMode.PerIsland, "One biome per island"),
        new(TerrainBiomeMode.ByHeight, "By height"),
    ];

    private static readonly IReadOnlyList<TerrainBiomeChoice> LandChoices =
        IslandChoices.Where(choice => choice.Mode != TerrainBiomeMode.PerIsland).ToArray();

    public IReadOnlyList<TerrainBiomeChoice> BiomeModeChoices => _settings.CanSelectPerIslandBiomes ? IslandChoices : LandChoices;
    public string? PerIslandBiomeHint => _settings.PerIslandBiomeHint;

    public TerrainBiomeMode BiomeMode
    {
        get => _settings.BiomeMode;
        set
        {
            if (value == BiomeMode || (value == TerrainBiomeMode.PerIsland && !_settings.CanSelectPerIslandBiomes)) return;
            _settings.BiomeMode = value;
            if (UsesBiomeShares) _settings.EnsureBiomeLayout(_biomeTable);
            LoadBiomeShares();
            RefreshBiomeMode();
            NoteEdit();
        }
    }

    public bool BiomesByHeight => BiomeMode == TerrainBiomeMode.ByHeight;
    public bool UsesPerBiomeWeights => !BiomesByHeight;
    public bool UsesOneBiome => BiomeMode == TerrainBiomeMode.OneBiome;
    public bool UsesBiomePattern => BiomeMode == TerrainBiomeMode.AllBiomes;
    public bool UsesBiomeShares => UsesBiomePattern || BiomeMode == TerrainBiomeMode.PerIsland;
    public bool CanRepaintBiomes => BiomeMode != TerrainBiomeMode.CurrentLayout;

    public IReadOnlyList<BiomeDefinition> LandBiomes { get; private set; } = [];

    private BiomeTable _biomeTable = BiomeTable.Vanilla;
    private BiomeShareEditor? _biomeShares;

    internal void SetBiomeTable(BiomeTable table)
    {
        _biomeTable = table;
        LandBiomes = NewWorldDialog.AvailableBiomes(table).ToArray();
        OnPropertyChanged(nameof(LandBiomes));
        OnPropertyChanged(nameof(OneBiomeColor));
        LoadBiomeShares();
    }

    public uint OneBiomeColor
    {
        get => _settings.OneBiomeColor;
        set
        {
            if (value == OneBiomeColor) return;
            _settings.OneBiomeColor = value;
            Changed();
        }
    }

    public IReadOnlyList<BiomeShareRow> BiomeShareRows => _biomeShares?.Rows ?? [];

    private void LoadBiomeShares()
    {
        _biomeShares = null;
        if (_settings.Biomes is { } layout)
        {
            var missing = LandBiomes.Where(biome => layout.Shares.All(share => share.Color != biome.Color))
                .Select(biome => new BiomeShare(biome.Name, biome.Color, 0));
            var editor = new BiomeShareEditor(layout.Shares.Concat(missing));
            editor.Changed += () =>
            {
                layout.Shares = editor.GetShares();
                NoteEdit();
            };
            _biomeShares = editor;
        }
        OnPropertyChanged(nameof(BiomeShareRows));
    }

    internal void ResetBiomeDefaults()
    {
        if (UsesBiomePattern) BiomeLayout = BiomeLayouts[0];
        _biomeShares?.ResetDefaults();
    }

    private void RefreshBiomeMode()
    {
        OnPropertyChanged(nameof(BiomeMode));
        OnPropertyChanged(nameof(PerIslandBiomeHint));
        OnPropertyChanged(nameof(BiomesByHeight));
        OnPropertyChanged(nameof(UsesPerBiomeWeights));
        OnPropertyChanged(nameof(UsesOneBiome));
        OnPropertyChanged(nameof(UsesBiomePattern));
        OnPropertyChanged(nameof(UsesBiomeShares));
        OnPropertyChanged(nameof(CanRepaintBiomes));
        OnPropertyChanged(nameof(BiomeSeed));
        OnPropertyChanged(nameof(BiomeLayout));
    }

    public bool OnlyEnabledBiomeBands
    {
        get => _settings.BiomeBands.OnlyBandsThatAreOn;
        set
        {
            if (value == OnlyEnabledBiomeBands) return;
            _settings.BiomeBands.OnlyBandsThatAreOn = value;
            Changed();
        }
    }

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

    /// <param name="edited">
    /// The user changed the land. With Current layout, the biomes then no longer fit it, so the choice goes to the
    /// saved layout and the next Generate plans it for the new land (as the old Plan the biomes again box did).
    /// </param>
    public void ShapeChanged(bool edited = false)
    {
        if (edited && _settings.FitBiomesToChangedLand()) LoadBiomeShares();
        if (BiomeMode == TerrainBiomeMode.PerIsland && !_settings.CanSelectPerIslandBiomes)
        {
            _settings.BiomeMode = TerrainBiomeMode.AllBiomes;
            _settings.EnsureBiomeLayout(_biomeTable).Layout = BiomeLayoutKind.CenterForest;
            LoadBiomeShares();
        }
        OnPropertyChanged(nameof(BiomeModeChoices));
        RefreshBiomeMode();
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

    // ---- town sites ----------------------------------------------------------

    public int TownSeed
    {
        get => _settings.Towns.Seed;
        set
        {
            _settings.Towns.Seed = value;
            Changed();
        }
    }

    /// <summary>The share of the map's width kept clear of towns at each edge, as a percentage.</summary>
    public int EdgeMarginPercent
    {
        get => (int)MathF.Round(_settings.Towns.EdgeMargin * 100);
        set
        {
            _settings.Towns.EdgeMargin = Math.Clamp(value, 0, 40) / 100f;
            Changed();
        }
    }

    /// <summary>Every town gets a trader, rather than RWG's 2 to 4 of each biome's own trader.</summary>
    public bool OneTraderPerTown
    {
        get => _settings.Towns.Traders == TraderMode.OnePerTown;
        set
        {
            _settings.Towns.Traders = value ? TraderMode.OnePerTown : TraderMode.RwgCaps;
            Changed();
        }
    }

    /// <summary>Towns may take cells with more than one biome, so they can straddle a border.</summary>
    public bool TownsCrossBorders
    {
        get => _settings.Towns.CrossBorders;
        set
        {
            _settings.Towns.CrossBorders = value;
            Changed();
        }
    }

    /// <summary>One row per township in the settings, for the panel's table.</summary>
    public ObservableCollection<TownRowViewModel> TownRows { get; } = [];

    /// <summary>Rebuilds the table after the rows were replaced (new world, preset, defaults).</summary>
    public void RefreshTownRows()
    {
        TownRows.Clear();
        foreach (var row in _settings.Towns.Rows)
        {
            var vm = new TownRowViewModel(row);
            vm.PropertyChanged += (_, _) => OnPropertyChanged(nameof(TownTotalText));
            vm.Edited += (_, _) => NoteEdit();
            TownRows.Add(vm);
        }
        OnPropertyChanged(nameof(TownTotalText));
        RefreshGenerateAll();
    }

    /// <summary>Updates the town sites controls after applying a town preset.</summary>
    public void RefreshTownSettings()
    {
        RefreshTownRows();
        OnPropertyChanged(nameof(EdgeMarginPercent));
        OnPropertyChanged(nameof(OneTraderPerTown));
        OnPropertyChanged(nameof(TownsCrossBorders));
    }

    /// <summary>What the table adds up to: how many towns, and about how many street tiles.</summary>
    public string TownTotalText
    {
        get
        {
            int towns = TownRows.Sum(r => r.Count);
            int tiles = TownRows.Sum(r => r.Count * (r.MinTiles + r.MaxTiles) / 2);
            return towns == 0 ? "No towns asked for." : $"Asks for {towns} town{(towns == 1 ? "" : "s")}, about {tiles:N0} street tiles ({tiles * 0.0225:0.#} km² of town).";
        }
    }

    /// <summary>The towns planned and not yet built, as the map shows them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan), nameof(PlanText))]
    private IReadOnlyList<PlannedTown> _planned = [];

    public bool HasPlan => Planned.Count > 0;

    public string PlanText => Planned.Count == 0
        ? "No towns planned."
        : $"{Planned.Count} town{(Planned.Count == 1 ? "" : "s")} planned: {Planned.Sum(t => t.Plan.Tiles.Count)} street tiles, "
          + $"{Planned.Sum(t => t.Plan.PoiCount)} POIs, {Planned.Sum(t => t.Plan.TraderCount)} traders.";

    /// <summary>What the town sites stage did last.</summary>
    [ObservableProperty] private string _townStatus = "Not run yet.";

    // ---- features ------------------------------------------------------------

    public int FeatureSeed
    {
        get => _settings.Features.Seed;
        set
        {
            _settings.Features.Seed = value;
            Changed();
        }
    }

    public bool MountainLakes
    {
        get => _settings.Features.MountainLakes;
        set
        {
            _settings.Features.MountainLakes = value;
            Changed();
        }
    }

    public bool LongRivers
    {
        get => _settings.Features.LongRivers;
        set
        {
            _settings.Features.LongRivers = value;
            Changed();
        }
    }

    /// <summary>The most river stamps in one long river.</summary>
    public int RiverSegments
    {
        get => _settings.Features.RiverSegments;
        set
        {
            _settings.Features.RiverSegments = Math.Clamp(value, 1, 40);
            Changed();
        }
    }

    /// <summary>One row per feature kind, for the panel's table.</summary>
    public ObservableCollection<FeatureRowViewModel> FeatureRows { get; } = [];

    /// <summary>
    /// Rebuilds the feature table, filling any kind the settings lack from rwgmixer (once rwgmixer is read, the rows
    /// are kept in the settings so edits stick).
    /// </summary>
    public void RefreshFeatureRows(RwgMixer mixer)
    {
        if (mixer.Townships.Count > 0 || _settings.Features.Rows.Count > 0)
            _settings.Features.Rows = FeatureStage.RowsFor(_settings.Features, mixer);
        FeatureRows.Clear();
        foreach (var row in FeatureStage.RowsFor(_settings.Features, mixer))
        {
            var vm = new FeatureRowViewModel(row, mixer.FeatureRule(FeatureStage.Plural(row.Kind)).Counts);
            vm.Edited += (_, _) => NoteEdit();
            FeatureRows.Add(vm);
        }
        RefreshGenerateAll();
    }

    public IReadOnlyList<FeatureKind> FeatureKinds { get; } = FeatureStage.Order;

    /// <summary>What a click on empty ground places with the Place features tool.</summary>
    [ObservableProperty] private FeatureKind _placeKind = FeatureKind.Lake;

    /// <summary>What the features stage did last.</summary>
    [ObservableProperty] private string _featureStatus = "Not run yet.";

    /// <summary>The feature picked on the map.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFeature), nameof(SelectedFeatureText))]
    private Feature? _selectedFeature;

    public bool HasSelectedFeature => SelectedFeature is not null;

    public string SelectedFeatureText => SelectedFeature is { } f
        ? $"{FeatureRowViewModel.NameOf(f.Kind)}{(f.Chain != 0 ? $" (long river, {_settings.PlacedFeatures.Count(e => e.Chain == f.Chain)} stamps)" : "")}, "
          + $"{f.Size:0} m{(f.WaterLevel > 0 ? $", water at {f.WaterLevel} m" : ", dry")}"
        : "";

    public int FeatureCount => _settings.PlacedFeatures.Count(f => f.Drawn);

    public void RefreshFeatures()
    {
        if (SelectedFeature is { } f && !_settings.PlacedFeatures.Contains(f)) SelectedFeature = null;
        OnPropertyChanged(nameof(FeatureCount));
        OnPropertyChanged(nameof(SelectedFeatureText));
    }

    // ---- highways ------------------------------------------------------------

    public int HighwaySeed
    {
        get => _settings.Highways.Seed;
        set
        {
            _settings.Highways.Seed = value;
            Changed();
        }
    }

    /// <summary>How much the seed bends routes, as a percentage of the route cost (0 for RWG's exact routes).</summary>
    public int WigglePercent
    {
        get => (int)MathF.Round(_settings.Highways.Wiggle * 100);
        set
        {
            _settings.Highways.Wiggle = Math.Clamp(value, 0, 200) / 100f;
            Changed();
        }
    }

    public int CausewayMax
    {
        get => _settings.Highways.CausewayMax;
        set
        {
            _settings.Highways.CausewayMax = Math.Clamp(value, 0, 1000);
            Changed();
        }
    }

    public bool JoinUp
    {
        get => _settings.Highways.JoinUp;
        set
        {
            _settings.Highways.JoinUp = value;
            Changed();
        }
    }

    public bool SecondRoad
    {
        get => _settings.Highways.SecondRoad;
        set
        {
            _settings.Highways.SecondRoad = value;
            Changed();
        }
    }

    public bool Bridges
    {
        get => _settings.Highways.Bridges;
        set
        {
            _settings.Highways.Bridges = value;
            Changed();
        }
    }

    public bool DeckWrecks
    {
        get => _settings.Highways.DeckWrecks;
        set
        {
            _settings.Highways.DeckWrecks = value;
            Changed();
        }
    }

    public bool BridgeShortcuts
    {
        get => _settings.Highways.BridgeShortcuts;
        set
        {
            _settings.Highways.BridgeShortcuts = value;
            Changed();
        }
    }

    public int BridgeMax
    {
        get => _settings.Highways.BridgeMax;
        set
        {
            _settings.Highways.BridgeMax = Math.Clamp(value, 20, 4000);
            Changed();
        }
    }

    /// <summary>What the highways stage did last.</summary>
    [ObservableProperty] private string _highwayStatus = "Not run yet.";

    public bool HasHighways => _settings.PlacedRoads.Count > 0;

    public RoadPlan? PlannedRoads { get; private set; }
    public bool CanEditRoadPlan => CanEdit && !EditorBusy && PlannedRoads is not null;

    private string? _openRoadWarning;

    public string? RoadPlanWarning
    {
        get
        {
            string? townWarning = PlannedRoads?.Unconnected.Length switch
            {
                1 => "One town has no road in the plan.",
                > 1 => $"{PlannedRoads.Unconnected.Length} towns have no road in the plan.",
                _ => null,
            };
            if (townWarning is null) return _openRoadWarning;
            return _openRoadWarning is null ? townWarning : $"{townWarning} {_openRoadWarning}";
        }
    }

    internal void UpdateOpenRoadWarning(IReadOnlyList<(int RoadIndex, RoadPlanPoint End)> openEnds)
    {
        var roads = openEnds.Select(end => end.RoadIndex).Distinct().ToArray();
        string? warning = null;
        if (roads.Length == 1)
        {
            string kind = PlannedRoads!.Roads[roads[0]].Kind switch
            {
                HighwayKind.Country => "country road",
                HighwayKind.Ring => "ring road",
                HighwayKind.JoinUp => "join-up road",
                _ => "highway",
            };
            warning = $"A planned {kind} ends in the open.";
        }
        else if (roads.Length > 1)
            warning = $"{roads.Length} planned roads end in the open.";
        if (warning is not null)
        {
            warning += openEnds.Count == 1 ? " Its end is marked on the map." : " The open ends are marked on the map.";
            warning += " To remove a road, select it and press Del. To connect a town, drag from the town to a planned road.";
        }
        SetProperty(ref _openRoadWarning, warning, nameof(RoadPlanWarning));
    }

    public string RoadPlanSummary
    {
        get
        {
            int count = PlannedRoads?.Roads.Count(r => !r.Removed) ?? 0;
            return $"Planned {count} road{(count == 1 ? "" : "s")}, not built yet";
        }
    }

    public void RefreshHighways()
    {
        OnPropertyChanged(nameof(HasHighways));
        OnPropertyChanged(nameof(HighwaySeed));
        if (ReferenceEquals(PlannedRoads, _settings.RoadPlan)) return;
        bool hadPlan = PlannedRoads is not null;
        PlannedRoads = _settings.RoadPlan;
        if (PlannedRoads is { } plan)
            HighwayStatus = RoadPlanSummary + "." + (plan.Notes.IsEmpty ? "" : " " + string.Join(" ", plan.Notes));
        else if (hadPlan)
            HighwayStatus = HasHighways ? $"{_settings.PlacedRoads.Count} roads laid." : "No road plan. Plan roads joins built towns.";
        OnPropertyChanged(nameof(PlannedRoads));
        OnPropertyChanged(nameof(CanEditRoadPlan));
        OnPropertyChanged(nameof(RoadPlanWarning));
        OnPropertyChanged(nameof(HighwayStatusLine));
    }

    // ---- wilderness POIs and gravel roads ------------------------------------

    public int WildernessSeed
    {
        get => _settings.Wilderness.Seed;
        set
        {
            _settings.Wilderness.Seed = value;
            Changed();
        }
    }

    public IReadOnlyList<string> WildernessAmounts { get; } = ["Few", "Default", "Many"];

    /// <summary>rwgmixer's count to start from: 0 Few, 1 Default, 2 Many.</summary>
    public int WildernessAmount
    {
        get => Math.Clamp(_settings.Wilderness.Amount, 0, 2);
        set
        {
            _settings.Wilderness.Amount = Math.Clamp(value, 0, 2);
            Changed();
            OnPropertyChanged(nameof(WildernessCountsText));
        }
    }

    /// <summary>rwgmixer's count, scaled, in percent.</summary>
    public int WildernessPercent
    {
        get => (int)MathF.Round(_settings.Wilderness.CountScale * 100);
        set
        {
            _settings.Wilderness.CountScale = Math.Clamp(value, 0, 500) / 100f;
            Changed();
            OnPropertyChanged(nameof(WildernessCountsText));
        }
    }

    /// <summary>The tier slider, -100 (easier) to 100 (harder).</summary>
    public double WildernessTier
    {
        get => Math.Round(_settings.Wilderness.TierBias * 100);
        set
        {
            _settings.Wilderness.TierBias = (float)Math.Clamp(Math.Round(value), -100, 100) / 100f;
            Changed();
            OnPropertyChanged(nameof(WildernessTierText));
        }
    }

    public string WildernessTierText => _settings.Wilderness.TierBias switch
    {
        0 => "The game's mix",
        < 0 => $"Easier ({-_settings.Wilderness.TierBias * 100:0}%)",
        _ => $"Harder ({_settings.Wilderness.TierBias * 100:0}%)",
    };

    public int WildernessGap
    {
        get => _settings.Wilderness.Gap;
        set
        {
            _settings.Wilderness.Gap = Math.Clamp(value, 0, 500);
            Changed();
        }
    }

    public bool WildernessRoads
    {
        get => _settings.Wilderness.Roads;
        set
        {
            _settings.Wilderness.Roads = value;
            Changed();
        }
    }

    public int WildernessMaxRoad
    {
        get => _settings.Wilderness.MaxRoad;
        set
        {
            _settings.Wilderness.MaxRoad = Math.Clamp(value, 50, 20000);
            Changed();
        }
    }

    public RwgMixer? Mixer
    {
        get => _mixer;
        set
        {
            _mixer = value;
            RefreshGenerateAll();
        }
    }

    private RwgMixer? _mixer;

    /// <summary>How many POIs each biome gets with these settings.</summary>
    public string WildernessCountsText
    {
        get
        {
            if (Mixer is not { } mixer) return "";
            var counts = WildernessStage.Biomes.Select(b => (b, n: WildernessStage.CountFor(mixer, _settings.Wilderness, b))).ToList();
            return string.Join(", ", counts.Select(c => $"{BiomeLabel(c.b)} {c.n}")) + $": {counts.Sum(c => c.n)} in all.";
        }
    }

    private static string BiomeLabel(string biome) => GameNames.Current.Biome(biome);

    /// <summary>What the wilderness stage did last.</summary>
    [ObservableProperty] private string _wildernessStatus = "Not run yet.";

    public bool HasWilderness => _settings.PlacedWilderness.Count > 0;

    public void RefreshWilderness()
    {
        OnPropertyChanged(nameof(HasWilderness));
        OnPropertyChanged(nameof(SpawnsWithoutRoads));
        OnPropertyChanged(nameof(WildernessCountsText));
    }

    // ---- spawns ----------------------------------------------------------------

    public int SpawnSeed
    {
        get => _settings.Spawns.Seed;
        set
        {
            _settings.Spawns.Seed = value;
            Changed();
        }
    }

    private bool HasSpawnBiome(string tag) => _settings.Spawns.Biomes.Contains(tag, StringComparer.OrdinalIgnoreCase);

    private void SetSpawnBiome(string tag, bool on, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        _settings.Spawns.Biomes.RemoveAll(b => string.Equals(b, tag, StringComparison.OrdinalIgnoreCase));
        if (on) _settings.Spawns.Biomes.Add(tag);
        Changed(name);
    }

    public bool SpawnForest { get => HasSpawnBiome("forest"); set => SetSpawnBiome("forest", value); }
    public bool SpawnBurntForest { get => HasSpawnBiome("burntforest"); set => SetSpawnBiome("burntforest", value); }
    public bool SpawnDesert { get => HasSpawnBiome("desert"); set => SetSpawnBiome("desert", value); }
    public bool SpawnSnow { get => HasSpawnBiome("snow"); set => SetSpawnBiome("snow", value); }
    public bool SpawnWasteland { get => HasSpawnBiome("wasteland"); set => SetSpawnBiome("wasteland", value); }

    /// <summary>The fewest spawns the world ends up with.</summary>
    public int SpawnMin
    {
        get => _settings.Spawns.Min;
        set
        {
            _settings.Spawns.Min = Math.Clamp(value, 0, 1000);
            Changed();
        }
    }

    /// <summary>The most spawns the world may have; 0 for no limit.</summary>
    public int SpawnMax
    {
        get => _settings.Spawns.Max;
        set
        {
            _settings.Spawns.Max = Math.Clamp(value, 0, 1000);
            Changed();
        }
    }

    public int SpawnTraderDistance
    {
        get => _settings.Spawns.TraderDistance;
        set
        {
            _settings.Spawns.TraderDistance = Math.Clamp(value, 0, 20000);
            Changed();
        }
    }

    /// <summary>Spawns by the trader the opening quest sends new players to, not by any trader of their biome.</summary>
    public bool SpawnNearStarterTrader
    {
        get => _settings.Spawns.NearStarterTrader;
        set
        {
            if (_settings.Spawns.NearStarterTrader == value) return;
            _settings.Spawns.NearStarterTrader = value;
            Changed();
        }
    }

    /// <summary>What the spawns stage did last.</summary>
    [ObservableProperty] private string _spawnStatus = "Not run yet.";

    public bool HasSpawns => _settings.PlacedSpawns.Count > 0;

    /// <summary>Stage 5 has placed nothing, so a spawns run has no gravel roads and only tops up to the minimum.</summary>
    public bool SpawnsWithoutRoads => !HasWilderness;

    public void RefreshSpawns() => OnPropertyChanged(nameof(HasSpawns));

    // ---- stage cards ----------------------------------------------------------

    /// <summary>The stage card that is open (1 to 6); 0 when all are folded. Opening one folds the others.</summary>
    [ObservableProperty] private int _openStage = 1;

    /// <summary>The first sentence of a status, for the card's header when no short line was given.</summary>
    private static string FirstSentence(string text)
    {
        int i = text.IndexOf(". ", StringComparison.Ordinal);
        return i < 0 ? text : text[..(i + 1)];
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TerrainStatusLine))]
    private string? _terrainStatusShort;

    public string TerrainStatusLine => TerrainStatusShort ?? FirstSentence(TerrainStatus);

    public bool TerrainDone => _settings.Done.Contains(GeneratorStage.Terrain);
    public bool TerrainNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.Terrain) == StageMark.NotRun;
    public bool TerrainNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Terrain) == StageMark.NothingPlaced;

    partial void OnTerrainStatusChanged(string value)
    {
        TerrainStatusShort = null;
        OnPropertyChanged(nameof(TerrainStatusLine));
        RefreshDone();
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TownStatusLine))]
    private string? _townStatusShort;

    public string TownStatusLine => TownStatusShort ?? FirstSentence(TownStatus);

    public bool TownDone => _settings.Done.Contains(GeneratorStage.TownSites);
    public bool TownNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.TownSites) == StageMark.NotRun;
    public bool TownNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.TownSites) == StageMark.NothingPlaced;

    partial void OnTownStatusChanged(string value)
    {
        TownStatusShort = null;
        OnPropertyChanged(nameof(TownStatusLine));
        RefreshDone();
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FeatureStatusLine))]
    private string? _featureStatusShort;

    public string FeatureStatusLine => FeatureStatusShort ?? FirstSentence(FeatureStatus);

    public bool FeatureDone => _settings.Done.Contains(GeneratorStage.Features);
    public bool FeatureNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.Features) == StageMark.NotRun;
    public bool FeatureNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Features) == StageMark.NothingPlaced;

    partial void OnFeatureStatusChanged(string value)
    {
        FeatureStatusShort = null;
        OnPropertyChanged(nameof(FeatureStatusLine));
        RefreshDone();
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HighwayStatusLine))]
    private string? _highwayStatusShort;

    public string HighwayStatusLine => PlannedRoads is not null ? RoadPlanSummary : HighwayStatusShort ?? FirstSentence(HighwayStatus);

    public bool HighwayDone => _settings.Done.Contains(GeneratorStage.Highways);
    public bool HighwayNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.Highways) == StageMark.NotRun;
    public bool HighwayNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Highways) == StageMark.NothingPlaced;

    partial void OnHighwayStatusChanged(string value)
    {
        HighwayStatusShort = null;
        OnPropertyChanged(nameof(HighwayStatusLine));
        RefreshDone();
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WildernessStatusLine))]
    private string? _wildernessStatusShort;

    public string WildernessStatusLine => WildernessStatusShort ?? FirstSentence(WildernessStatus);

    public bool WildernessDone => _settings.Done.Contains(GeneratorStage.Wilderness);
    public bool WildernessNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.Wilderness) == StageMark.NotRun;
    public bool WildernessNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Wilderness) == StageMark.NothingPlaced;

    partial void OnWildernessStatusChanged(string value)
    {
        WildernessStatusShort = null;
        OnPropertyChanged(nameof(WildernessStatusLine));
        RefreshDone();
    }

    /// <summary>The short line on the card's header; null shows the status's first sentence. Cleared when the status changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpawnStatusLine))]
    private string? _spawnStatusShort;

    public string SpawnStatusLine => SpawnStatusShort ?? FirstSentence(SpawnStatus);

    public bool SpawnDone => _settings.Done.Contains(GeneratorStage.Spawns);
    public bool SpawnNotRun => GeneratorPlan.Mark(_settings, GeneratorStage.Spawns) == StageMark.NotRun;
    public bool SpawnNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Spawns) == StageMark.NothingPlaced;

    partial void OnSpawnStatusChanged(string value)
    {
        SpawnStatusShort = null;
        OnPropertyChanged(nameof(SpawnStatusLine));
        RefreshDone();
    }

    /// <summary>Refreshes the completion marks on the card headers after a stage ran or was taken out.</summary>
    public void RefreshDone()
    {
        OnPropertyChanged(nameof(TerrainDone));
        OnPropertyChanged(nameof(TerrainNotRun));
        OnPropertyChanged(nameof(TerrainNothingPlaced));
        OnPropertyChanged(nameof(TownDone));
        OnPropertyChanged(nameof(TownNotRun));
        OnPropertyChanged(nameof(TownNothingPlaced));
        OnPropertyChanged(nameof(FeatureDone));
        OnPropertyChanged(nameof(FeatureNotRun));
        OnPropertyChanged(nameof(FeatureNothingPlaced));
        OnPropertyChanged(nameof(HighwayDone));
        OnPropertyChanged(nameof(HighwayNotRun));
        OnPropertyChanged(nameof(HighwayNothingPlaced));
        OnPropertyChanged(nameof(WildernessDone));
        OnPropertyChanged(nameof(WildernessNotRun));
        OnPropertyChanged(nameof(WildernessNothingPlaced));
        OnPropertyChanged(nameof(SpawnDone));
        OnPropertyChanged(nameof(SpawnNotRun));
        OnPropertyChanged(nameof(SpawnNothingPlaced));
        RefreshGenerateAll();
    }

    // ---- presets -------------------------------------------------------------

    public ObservableCollection<GeneratorPreset> Presets { get; } = [];

    [ObservableProperty] private string _presetName = "";

    public ObservableCollection<TownPreset> TownPresets { get; } = [];

    [ObservableProperty] private string _townPresetName = "";
}

public sealed class BiomeHeightRow(GenerateViewModel owner, int index) : ObservableObject
{
    private BiomeHeightBand Band
    {
        get => owner.Settings.BiomeBands.Bands[index];
        set { owner.Settings.BiomeBands.Bands[index] = value; owner.NoteEdit(); }
    }

    public string Name => Band.Name;
    public string HeightLabel => $"{Name} start height above sea level (m)";

    public bool Enabled
    {
        get => Band.Enabled;
        set { if (value == Enabled) return; Band = Band with { Enabled = value }; OnPropertyChanged(); }
    }

    public int Start
    {
        get => Band.Start;
        set
        {
            int start = Math.Max(0, value);
            if (start != Start) Band = Band with { Start = start };
            OnPropertyChanged();
        }
    }
}

/// <summary>A biome's row in the Generate panel: its own plains, hills and mountains weights, when ticked.</summary>
public sealed class BiomeWeightRow(GenerateViewModel owner, RwgBiome biome) : ObservableObject
{
    public RwgBiome Biome { get; } = biome;

    /// <summary>The game's name for the biome, e.g. "Pine Forest".</summary>
    public string Name => GameNames.Current.Biome(Biome switch
    {
        RwgBiome.Forest => "pine_forest",
        RwgBiome.BurntForest => "burnt_forest",
        RwgBiome.Desert => "desert",
        RwgBiome.Snow => "snow",
        _ => "wasteland",
    });

    private TerrainOptions Terrain => owner.Settings.Terrain;

    public bool Own
    {
        get => Terrain.BiomeWeights.ContainsKey(Biome);
        set
        {
            if (value == Own) return;
            if (value) Terrain.BiomeWeights[Biome] = Terrain.WeightsFor(Biome);
            else Terrain.BiomeWeights.Remove(Biome);
            Refresh();
            owner.NoteEdit();
        }
    }

    public int Plains
    {
        get => Terrain.WeightsFor(Biome).Plains;
        set => Set(Terrain.WeightsFor(Biome) with { Plains = Math.Clamp(value, 0, 99) });
    }

    public int Hills
    {
        get => Terrain.WeightsFor(Biome).Hills;
        set => Set(Terrain.WeightsFor(Biome) with { Hills = Math.Clamp(value, 0, 99) });
    }

    public int Mountains
    {
        get => Terrain.WeightsFor(Biome).Mountains;
        set => Set(Terrain.WeightsFor(Biome) with { Mountains = Math.Clamp(value, 0, 99) });
    }

    private void Set(TerrainWeights weights)
    {
        Terrain.BiomeWeights[Biome] = weights;
        Refresh();
        owner.NoteEdit();
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>A township's row in the Generate panel's town table.</summary>
public sealed class TownRowViewModel(TownRow row) : ObservableObject
{
    public TownRow Row { get; } = row;

    public string Name => Row.Township;

    /// <summary>The township's friendly name, e.g. "Old West". The game has none, so the editor keeps its own list (<see cref="GameNames.TownshipNames"/>).</summary>
    public string DisplayName => GameNames.Township(Row.Township);

    /// <summary>What the game's own town types are, in plain words (from rwgmixer's biomes and flags); empty for others.</summary>
    public string Description => Row.Township switch
    {
        "oldwest" => "Desert ghost town. No trader, no roads out",
        "forest_countrytown" => "Small village in the forest",
        "bforest_countrytown" => "Small village in the burnt forest",
        "bforest_town" => "Town in the burnt forest",
        "countrytown" => "Small village in desert or snow",
        "town" => "Town in desert or snow",
        "city" => "City in desert or snow",
        "wasteland_city" => "City in the wasteland",
        "citybig" => "The biggest city, in the wasteland",
        "roadside" => "Single roadside stop. No trader",
        _ => "",
    };

    public int Count
    {
        get => Row.Count;
        set { Row.Count = Math.Clamp(value, 0, 999); Changed(); }
    }

    public int MinTiles
    {
        get => Row.MinTiles;
        set { Row.MinTiles = Math.Clamp(value, 1, 400); Changed(); OnPropertyChanged(nameof(SizeText)); }
    }

    public int MaxTiles
    {
        get => Row.MaxTiles;
        set { Row.MaxTiles = Math.Clamp(value, 1, 400); Changed(); OnPropertyChanged(nameof(SizeText)); }
    }

    /// <summary>The size range in metres, roughly: a town of n tiles is about the square root of n tiles across.</summary>
    public string SizeText
    {
        get
        {
            static int Across(int tiles) => (int)(Math.Round(Math.Sqrt(tiles) * TownSiteStage.Cell / 50) * 50);
            return Across(Row.MinTiles) == Across(Row.MaxTiles) ? $"{Across(Row.MinTiles)} m" : $"{Across(Row.MinTiles)}–{Across(Row.MaxTiles)} m";
        }
    }

    /// <summary>The fewest street tiles to any other town.</summary>
    public int Distance
    {
        get => Row.Distance;
        set { Row.Distance = Math.Clamp(value, 1, 50); Changed(); }
    }

    /// <summary>The biomes it may start in, comma separated; empty for rwgmixer's list.</summary>
    public string Biomes
    {
        get => Row.Biomes is null ? "" : string.Join(", ", Row.Biomes);
        set
        {
            var list = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(b => b.ToLowerInvariant()).Where(b => TownSiteStage.BiomeTags.Contains(b)).Distinct().ToList();
            Row.Biomes = list.Count == 0 ? null : list;
            Changed();
        }
    }

    /// <summary>The user changed this row (not raised by <see cref="Refresh"/>).</summary>
    public event EventHandler? Edited;

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}


/// <summary>A feature kind's row in the Generate panel: how many, and its size range (rwgmixer's scale).</summary>
public sealed class FeatureRowViewModel(FeatureRow row, (int Few, int Default, int Many) game) : ObservableObject
{
    public FeatureRow Row { get; } = row;

    public static string NameOf(FeatureKind kind) => kind switch
    {
        FeatureKind.River => "River",
        FeatureKind.Canyon => "Canyon",
        FeatureKind.Crater => "Crater",
        _ => "Lake",
    };

    public string Name => NameOf(Row.Kind) + "s";

    /// <summary>The game's Few and Many, beside the count.</summary>
    public string GameNote => game == default ? "" : $"few {game.Few}, many {game.Many}";

    public int Count
    {
        get => Row.Count;
        set { Row.Count = Math.Clamp(value, 0, 999); Changed(); }
    }

    public float ScaleMin
    {
        get => Row.ScaleMin;
        set { Row.ScaleMin = Math.Clamp(value, 0.1f, 10); Changed(); }
    }

    public float ScaleMax
    {
        get => Row.ScaleMax;
        set { Row.ScaleMax = Math.Clamp(value, 0.1f, 10); Changed(); }
    }

    /// <summary>The user changed this row (not raised by <see cref="Refresh"/>).</summary>
    public event EventHandler? Edited;

    private void Changed([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        OnPropertyChanged(name);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}
