using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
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
        Seeds = new(() => _settings, changesShape =>
        {
            if (changesShape) ShapeChanged(edited: true);
            NoteEdit();
        });
        BiomeRows = [.. Enum.GetValues<RwgBiome>().Select(b => new BiomeWeightRow(this, b))];
        foreach (var row in BiomeRows)
            row.PropertyChanged += (_, e) =>
            {
                if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(BiomeWeightRow.Own))
                    OnPropertyChanged(nameof(BiomeOverridesSummary));
            };
    }

    private GeneratorSettings _settings = new();
    private GeneratePanelState _state = new();

    public GeneratorSettings Settings => _settings;
    public GeneratorSeedFields Seeds { get; }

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

    /// <summary>Sets a value of <see cref="GeneratePanelState"/> and raises its change, and the changes of <paramref name="alsoChanged"/>.</summary>
    private bool SetState<T>(T oldValue, T newValue, Action<GeneratePanelState, T> set, string[]? alsoChanged = null,
        [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (!SetProperty(oldValue, newValue, _state, set, name)) return false;
        foreach (string other in alsoChanged ?? []) OnPropertyChanged(other);
        return true;
    }

    /// <summary>
    /// Raises by name the state values that code listens to by name, after the whole state was replaced. The bindings
    /// follow the change with the empty name.
    /// </summary>
    private void NotifyStateReplaced()
    {
        OnPropertyChanged(nameof(OpenStage));
        OnPropertyChanged(nameof(HasPlan));
        OnPropertyChanged(nameof(PlannedRoads));
    }

    /// <summary>Shows another world's settings (or a fresh world's), with the rest of the panel as at the start.</summary>
    public void Load(GeneratorSettings settings, int worldSize)
    {
        _settings = settings;
        _state = new() { LastPlan = settings.TerrainPlan };
        if (UsesBiomeShares) settings.EnsureBiomeLayout(_biomeTable);
        WorldSize = worldSize;
        // Tile types painted by hand are gone (#115): the Terrain tools change the ground instead.
        settings.PaintedTerrain = null;
        RefreshTownRows();
        ShapeChanged();
        Refresh();
        NotifyStateReplaced();
    }

    /// <summary>No world is open: drops what the panel kept for the closed one.</summary>
    internal void Clear()
    {
        HasWorld = false;
        _state = new();
        OnPropertyChanged(string.Empty);
        NotifyStateReplaced();
    }

    /// <summary>Raises a change for every field, after the settings changed underneath.</summary>
    public void Refresh()
    {
        BiomeBandRows = [.. _settings.BiomeBands.Bands.Select((_, index) => new BiomeHeightRow(this, index))];
        LoadBiomeShares();
        UpdateWildernessRequest();
        Seeds.Refresh();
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
            OnPropertyChanged(nameof(SeaLevelAndErosionSummary));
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
            OnPropertyChanged(nameof(SeaLevelAndErosionSummary));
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
            OnPropertyChanged(nameof(SeaLevelAndErosionSummary));
        }
    }

    public int WorldSize { get; private set; }

    /// <summary>256 m tiles along each edge.</summary>
    public int Tiles => WorldSize / TerrainStage.TileSize;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanGenerate), nameof(CanGenerateAll), nameof(CanEditTownPlan),
        nameof(CanEditRoadPlan), nameof(CanRemoveRoads), nameof(CanRemoveWilderness), nameof(CanRemoveSpawns))]
    private bool _hasWorld;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanGenerate), nameof(CanGenerateAll), nameof(CanEditTownPlan),
        nameof(CanEditRoadPlan), nameof(CanRemoveRoads), nameof(CanRemoveWilderness), nameof(CanRemoveSpawns))]
    private bool _isRunning;

    [ObservableProperty] private double _progress;

    /// <summary>The running work can be cancelled and reports progress: the panel shows Cancel and the progress bar.</summary>
    [ObservableProperty] private bool _isCancellable;

    /// <summary>The editor runs any operation, also one outside this panel, such as a save or a heightmap import.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEdit), nameof(CanGenerate), nameof(CanGenerateAll), nameof(CanEditTownPlan),
        nameof(CanEditRoadPlan), nameof(CanRemoveRoads), nameof(CanRemoveWilderness), nameof(CanRemoveSpawns))]
    private bool _editorBusy;

    [ObservableProperty] private bool _isBatchRunning;

    private bool HasRemainingStages => GeneratorPlan.Remaining(_settings, Mixer ?? RwgMixer.Empty).Count > 0;

    public bool CanGenerateAll => CanEdit && HasRemainingStages;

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
    public string TerrainStatus
    {
        get => _state.TerrainStatus;
        set
        {
            if (!SetState(_state.TerrainStatus, value, (state, v) => state.TerrainStatus = v)) return;
            TerrainStatusShort = null;
            OnPropertyChanged(nameof(TerrainStatusLine));
            RefreshDone();
        }
    }

    /// <summary>
    /// The panel's settings and actions are available. Each control that can't be used while the editor is busy binds
    /// to this property or to one that includes it.
    /// </summary>
    public bool CanEdit => HasWorld && !IsRunning && !EditorBusy;
    public bool CanGenerate => CanEdit && (WholeMap || Area is not null) && CanGenerateLandShape;
    public bool CanGenerateLandShape => !IsDrawn || Shape.Drawing is not null;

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
            Seeds.Refresh();
            NoteEdit();
        }
    }

    public bool BiomesByHeight => BiomeMode == TerrainBiomeMode.ByHeight;
    public bool UsesPerBiomeWeights => !BiomesByHeight;
    public bool UsesOneBiome => BiomeMode == TerrainBiomeMode.OneBiome;
    public bool UsesBiomePattern => BiomeMode == TerrainBiomeMode.AllBiomes;
    public bool UsesBiomeShares => UsesBiomePattern || BiomeMode == TerrainBiomeMode.PerIsland;
    public bool CanBlendBiomeBorders => UsesBiomeShares || BiomesByHeight || BiomeMode == TerrainBiomeMode.CurrentLayout;
    public bool CanRepaintBiomes => BiomeMode != TerrainBiomeMode.CurrentLayout;

    public int BiomeBlendWidth
    {
        get => Math.Clamp(_settings.BiomeBlendWidth, 0, 256);
        set
        {
            if (value == BiomeBlendWidth) return;
            _settings.BiomeBlendWidth = value;
            Changed();
        }
    }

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
        RefreshWildernessRequest();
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
        OnPropertyChanged(nameof(CanBlendBiomeBorders));
        OnPropertyChanged(nameof(CanRepaintBiomes));
        OnPropertyChanged(nameof(BiomeLayout));
    }

    public bool RepaintUnderTowns
    {
        get => _settings.RepaintUnderTowns;
        set
        {
            if (value == RepaintUnderTowns) return;
            _settings.RepaintUnderTowns = value;
            Changed();
        }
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

    /// <param name="edited">
    /// The user changed the land. With Current layout, the biomes then no longer fit it, so the choice goes to the
    /// saved layout and the next Generate plans it for the new land (as the old Plan the biomes again box did).
    /// </param>
    public void ShapeChanged(bool edited = false)
    {
        bool layoutChanged = edited && _settings.FitBiomesToChangedLand();
        bool hadLayout = _settings.Biomes is not null;
        if (BiomeMode == TerrainBiomeMode.PerIsland && !_settings.CanSelectPerIslandBiomes)
        {
            _settings.BiomeMode = TerrainBiomeMode.AllBiomes;
            _settings.EnsureBiomeLayout(_biomeTable).Layout = BiomeLayoutKind.CenterForest;
            layoutChanged = true;
        }
        RefreshLandShape(layoutChanged);
        if (!hadLayout && _settings.Biomes is not null && !edited) Seeds.Refresh();
    }

    internal void RefreshLandShape(bool layoutChanged = false)
    {
        if (layoutChanged) LoadBiomeShares();
        OnPropertyChanged(nameof(BiomeModeChoices));
        RefreshBiomeMode();
    }

    // ---- wilderness POIs and gravel roads ------------------------------------

    public IReadOnlyList<string> WildernessAmounts { get; } = ["Few", "Default", "Many"];

    /// <summary>rwgmixer's count to start from: 0 Few, 1 Default, 2 Many.</summary>
    public int WildernessAmount
    {
        get => Math.Clamp(_settings.Wilderness.Amount, 0, 2);
        set
        {
            _settings.Wilderness.Amount = Math.Clamp(value, 0, 2);
            Changed();
            RefreshWildernessRequest();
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
            RefreshWildernessRequest();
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
        0 => "Game mix",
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
            // The game's rules tie traders to biomes, and so the groups with a trader.
            RefreshGroupRows();
            RefreshGenerateAll();
            RefreshWildernessRequest();
        }
    }

    private RwgMixer? _mixer;

    public sealed record WildernessChartRow(string Name, int Count, uint Color, double Fraction, string Tooltip)
    {
        public string AutomationName => $"{Name}: {Count:N0} requested";
    }

    public sealed record WildernessChart(string Total, IReadOnlyList<WildernessChartRow> Rows);

    public WildernessChart? WildernessRequest { get; private set; }

    private void RefreshWildernessRequest()
    {
        UpdateWildernessRequest();
        OnPropertyChanged(nameof(WildernessRequest));
    }

    private void UpdateWildernessRequest()
    {
        WildernessRequest = null;
        if (Mixer is not { } mixer || mixer == RwgMixer.Empty) return;
        var (total, rows) = GenerateSettingsText.WildernessRequest(WildernessStage.Biomes
            .Select(biome => (biome, WildernessStage.CountFor(mixer, _settings.Wilderness, biome))));
        WildernessRequest = new(total, rows.Select(row =>
        {
            string name = GameNames.Current.Biome(row.Biome);
            var biome = _biomeTable.FindByTag(row.Biome);
            // Without the biome in biomes.xml there is no code to show, but the bar still needs a colour.
            uint color = (biome ?? BiomeTable.Vanilla.FindByTag(row.Biome)!).DisplayColor;
            return new WildernessChartRow(name, row.Count, color, row.Fraction, biome?.Tooltip ?? name);
        }).ToArray());
    }

    /// <summary>What the wilderness stage did last.</summary>
    public string WildernessStatus
    {
        get => _state.WildernessStatus;
        set
        {
            if (!SetState(_state.WildernessStatus, value, (state, v) => state.WildernessStatus = v)) return;
            WildernessStatusShort = null;
            OnPropertyChanged(nameof(WildernessStatusLine));
            RefreshDone();
        }
    }

    public bool HasWilderness => _settings.PlacedWilderness.Count > 0;
    public bool CanRemoveWilderness => CanEdit && HasWilderness;

    public void RefreshWilderness()
    {
        OnPropertyChanged(nameof(HasWilderness));
        OnPropertyChanged(nameof(CanRemoveWilderness));
        OnPropertyChanged(nameof(SpawnsWithoutRoads));
        RefreshSpawnRoadNote();
        RefreshWildernessRequest();
    }

    // ---- spawns ----------------------------------------------------------------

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
    public string SpawnStatus
    {
        get => _state.SpawnStatus;
        set
        {
            if (!SetState(_state.SpawnStatus, value, (state, v) => state.SpawnStatus = v)) return;
            SpawnStatusShort = null;
            OnPropertyChanged(nameof(SpawnStatusLine));
            RefreshDone();
        }
    }

    public bool HasSpawns => _settings.PlacedSpawns.Count > 0;
    public bool CanRemoveSpawns => CanEdit && HasSpawns;

    /// <summary>There are no Stage 5 gravel roads that the spawn stage can use.</summary>
    public bool SpawnsWithoutRoads => !_settings.PlacedWilderness.Any(SpawnStage.HasSpawnRoad);
    public string SpawnsWithoutRoadsTitle => SpawnStage.NoRoadsNote(_settings).Title;
    public string SpawnsWithoutRoadsDetail => SpawnStage.NoRoadsNote(_settings).Detail;

    private void RefreshSpawnRoadNote()
    {
        OnPropertyChanged(nameof(SpawnsWithoutRoadsTitle));
        OnPropertyChanged(nameof(SpawnsWithoutRoadsDetail));
    }

    public void RefreshSpawns()
    {
        OnPropertyChanged(nameof(HasSpawns));
        OnPropertyChanged(nameof(CanRemoveSpawns));
    }

    // ---- stage cards ----------------------------------------------------------

    /// <summary>The first sentence of a status, for the selected stage header when no short line was given.</summary>
    private static string FirstSentence(string text)
    {
        int i = text.IndexOf(". ", StringComparison.Ordinal);
        return i < 0 ? text : text[..(i + 1)];
    }

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? TerrainStatusShort
    {
        get => _state.TerrainStatusShort;
        set => SetState(_state.TerrainStatusShort, value, (state, v) => state.TerrainStatusShort = v, [nameof(TerrainStatusLine)]);
    }

    public string TerrainStatusLine => TerrainStatusShort ?? FirstSentence(TerrainStatus);

    public bool TerrainDone => _settings.Done.Contains(GeneratorStage.Terrain);
    public bool TerrainNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Terrain) == StageMark.NothingPlaced;

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? TownStatusShort
    {
        get => _state.TownStatusShort;
        set => SetState(_state.TownStatusShort, value, (state, v) => state.TownStatusShort = v, [nameof(TownStatusLine)]);
    }

    public string TownStatusLine => TownStatusShort ?? FirstSentence(TownStatus);

    public bool TownDone => _settings.Done.Contains(GeneratorStage.TownSites);
    public bool TownNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.TownSites) == StageMark.NothingPlaced;

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? FeatureStatusShort
    {
        get => _state.FeatureStatusShort;
        set => SetState(_state.FeatureStatusShort, value, (state, v) => state.FeatureStatusShort = v, [nameof(FeatureStatusLine)]);
    }

    public string FeatureStatusLine => FeatureStatusShort ?? FirstSentence(FeatureStatus);

    public bool FeatureDone => _settings.Done.Contains(GeneratorStage.Features);
    public bool FeatureNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Features) == StageMark.NothingPlaced;

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? HighwayStatusShort
    {
        get => _state.HighwayStatusShort;
        set => SetState(_state.HighwayStatusShort, value, (state, v) => state.HighwayStatusShort = v, [nameof(HighwayStatusLine)]);
    }

    public string HighwayStatusLine => PlannedRoads is not null ? RoadPlanSummary : HighwayStatusShort ?? FirstSentence(HighwayStatus);

    public bool HighwayDone => _settings.Done.Contains(GeneratorStage.Highways);
    public bool HighwayNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Highways) == StageMark.NothingPlaced;

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? WildernessStatusShort
    {
        get => _state.WildernessStatusShort;
        set => SetState(_state.WildernessStatusShort, value, (state, v) => state.WildernessStatusShort = v, [nameof(WildernessStatusLine)]);
    }

    public string WildernessStatusLine => WildernessStatusShort ?? FirstSentence(WildernessStatus);

    public bool WildernessDone => _settings.Done.Contains(GeneratorStage.Wilderness);
    public bool WildernessNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Wilderness) == StageMark.NothingPlaced;

    /// <summary>The short line on the selected stage header; null shows the status's first sentence. Cleared when the status changes.</summary>
    public string? SpawnStatusShort
    {
        get => _state.SpawnStatusShort;
        set => SetState(_state.SpawnStatusShort, value, (state, v) => state.SpawnStatusShort = v, [nameof(SpawnStatusLine)]);
    }

    public string SpawnStatusLine => SpawnStatusShort ?? FirstSentence(SpawnStatus);

    public bool SpawnDone => _settings.Done.Contains(GeneratorStage.Spawns);
    public bool SpawnNothingPlaced => GeneratorPlan.Mark(_settings, GeneratorStage.Spawns) == StageMark.NothingPlaced;

    public string StageProgress =>
        $"{GeneratorRunner.Order.Count(stage => GeneratorPlan.IsComplete(_settings, stage))} of {GeneratorRunner.Order.Count} stages complete";

    /// <summary>Refreshes the completion marks on the stage selector after a stage ran or was taken out.</summary>
    public void RefreshDone()
    {
        OnPropertyChanged(nameof(StageProgress));
        OnPropertyChanged(nameof(TerrainDone));
        OnPropertyChanged(nameof(TerrainSelector));
        OnPropertyChanged(nameof(TerrainNothingPlaced));
        OnPropertyChanged(nameof(TownDone));
        OnPropertyChanged(nameof(TownSelector));
        OnPropertyChanged(nameof(TownNothingPlaced));
        OnPropertyChanged(nameof(FeatureDone));
        OnPropertyChanged(nameof(FeatureSelector));
        OnPropertyChanged(nameof(FeatureNothingPlaced));
        OnPropertyChanged(nameof(HighwayDone));
        OnPropertyChanged(nameof(HighwaySelector));
        OnPropertyChanged(nameof(HighwayNothingPlaced));
        OnPropertyChanged(nameof(WildernessDone));
        RefreshSpawnRoadNote();
        OnPropertyChanged(nameof(WildernessSelector));
        OnPropertyChanged(nameof(WildernessNothingPlaced));
        OnPropertyChanged(nameof(SpawnDone));
        OnPropertyChanged(nameof(SpawnSelector));
        OnPropertyChanged(nameof(SpawnNothingPlaced));
        RefreshGenerateAll();
    }

    // ---- presets -------------------------------------------------------------

    public ObservableCollection<GeneratorPreset> Presets { get; } = [];

    /// <summary>The hint in an empty preset box.</summary>
    private const string ChoosePreset = "Choose a preset";

    /// <summary>The preset in the World preset box; null when the editor doesn't know which one the world uses.</summary>
    public GeneratorPreset? SelectedPreset
    {
        get => _state.SelectedPreset;
        set => SetState(_state.SelectedPreset, value, (state, v) => state.SelectedPreset = v, [nameof(HasSelectedPreset), nameof(PresetHint)]);
    }

    public bool HasSelectedPreset => SelectedPreset is not null;
    public string PresetHint => HasSelectedPreset ? "" : ChoosePreset;

    public string PresetName
    {
        get => _state.PresetName;
        set => SetState(_state.PresetName, value, (state, v) => state.PresetName = v);
    }

    /// <summary>The row that asks for a new world preset's name is open.</summary>
    public bool IsNamingPreset
    {
        get => _state.IsNamingPreset;
        set => SetState(_state.IsNamingPreset, value, (state, v) => state.IsNamingPreset = v);
    }

    public ObservableCollection<TownPreset> TownPresets { get; } = [];

    /// <summary>The preset in the Town preset box; null when the town table doesn't come from one the user picked.</summary>
    public TownPreset? SelectedTownPreset
    {
        get => _state.SelectedTownPreset;
        set => SetState(_state.SelectedTownPreset, value, (state, v) => state.SelectedTownPreset = v, [nameof(HasSelectedTownPreset), nameof(TownPresetHint)]);
    }

    public bool HasSelectedTownPreset => SelectedTownPreset is not null;
    public string TownPresetHint => HasSelectedTownPreset ? "" : ChoosePreset;

    public string TownPresetName
    {
        get => _state.TownPresetName;
        set => SetState(_state.TownPresetName, value, (state, v) => state.TownPresetName = v);
    }

    /// <summary>The row that asks for a new town preset's name is open.</summary>
    public bool IsNamingTownPreset
    {
        get => _state.IsNamingTownPreset;
        set => SetState(_state.IsNamingTownPreset, value, (state, v) => state.IsNamingTownPreset = v);
    }
}
