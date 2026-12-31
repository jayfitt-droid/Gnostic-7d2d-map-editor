using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Layout;
using MapEditor.Core.Localization;
using MapEditor.Core.Messages;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;
using MapEditor.Core.Rendering;

namespace MapEditor.App;

public sealed partial class MainViewModel : ObservableObject
{
    [ObservableProperty] private bool _showHillshade = true;
    [ObservableProperty] private bool _showBiomes = true;
    [ObservableProperty] private bool _showWater = true;
    [ObservableProperty] private bool _showRoads = true;
    [ObservableProperty] private bool _showRadiation = true;
    [ObservableProperty] private bool _showPrefabs = true;
    [ObservableProperty] private bool _showPrefabDetail = true;
    [ObservableProperty] private bool _showSpawns = true;
    /// <summary>The world's 150 m street-tile grid that towns snap to (#47); off until turned on.</summary>
    [ObservableProperty] private bool _showWorldGrid;
    [ObservableProperty] private bool _showDeadEnds;
    [ObservableProperty] private bool _showTownDistricts;
    [ObservableProperty] private bool _showPoiTiers;
    [ObservableProperty] private bool _showRepeatPois;
    [ObservableProperty] private bool _dimMap;
    [ObservableProperty] private bool _showPlayer;
    [ObservableProperty] private bool _followPlayer;
    [ObservableProperty] private bool _showPlayerTrail = true;
    [ObservableProperty] private bool _gameLinkInstalled;
    [ObservableProperty] private bool _gameLinkConnected;
    // A mod mismatch also counts as ready, so the action can explain it.
    [ObservableProperty] private bool _gameLinkPlayerReady;
    [ObservableProperty] private GameLinkIndicator _gameLinkIndicator = GameLinkWorld.Indicator(null, null);
    [ObservableProperty] private bool _canTeleportIssues;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Layers))]
    private int _layersVersion;

    internal const string StartStatus = "Open a world with File > Open... (Ctrl+O).";
    private string _status = StartStatus;

    /// <summary>
    /// The status bar text. Each text set here is also a normal line in the Messages panel, also when it is the same as
    /// the last one. <see cref="Report"/> gives a message another kind.
    /// </summary>
    public string Status
    {
        get => _status;
        set => Report(value, MessageKind.Normal, source: null);
    }

    /// <summary>Every status message of this session, for the Messages panel (#225).</summary>
    public MessageLog Messages { get; } = new();

    /// <summary>
    /// Shows a message that the Messages panel marks with its kind. A routine message goes only to the panel; the
    /// others also replace the status bar text. Progress messages from the same calling method share one line.
    /// </summary>
    public void Report(string text, MessageKind kind, [CallerMemberName] string? source = "",
        MessageIcon icon = MessageIcon.None, IEnumerable<string>? names = null)
    {
        if (kind == MessageKind.Normal) SetProperty(ref _status, text, nameof(Status));
        Messages.Add(text, kind, source, icon, names);
        if (kind is not (MessageKind.Normal or MessageKind.Routine)) SetProperty(ref _status, text, nameof(Status));
    }

    /// <summary>The user's preference for showing the Messages panel (View > Messages, Ctrl+M).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MessagesPanelVisible))] private bool _showMessages;

    public bool MessagesPanelVisible => MessagesPanelVisibility.IsShown(HasWorld, ShowMessages);

    /// <summary>
    /// The Messages panel's preferred height (DIPs); drag its top edge to change it. A short window shows the panel
    /// lower (<see cref="MessagesPanelHeight.Largest"/>) but keeps this height (#394).
    /// </summary>
    [ObservableProperty] private double _messagesHeight = MessagesPanelHeight.Default;

    [ObservableProperty] private string _cursorText = "";
    [ObservableProperty] private WorldStatsViewModel? _worldStats;
    [ObservableProperty] private string _worldStatsStatus = "";
    [ObservableProperty] private string _gameFolderPath = "";
    [ObservableProperty] private string _gameFolderStatus = "";
    [ObservableProperty] private bool _gameFolderLoadSucceeded;
    [ObservableProperty] private string _gameVersionLabel = "";
    [ObservableProperty] private string _gameUserDataPath = "";
    [ObservableProperty] private string _gameUserDataSource = "";
    [ObservableProperty] private string _gameFolderLoadNote = "";
    [ObservableProperty] private IReadOnlyList<string> _gameUserDataNotes = [];
    [ObservableProperty] private bool _needsGameFolder;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanBuildLand), nameof(CanCheckForUpdates), nameof(CanUseToolOptions))] private bool _isBusy;

    /// <summary>An update check or install is running. Only one runs at a time.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCheckForUpdates))] private bool _isUpdateRunning;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorldMode), nameof(CanCheckForUpdates), nameof(CanBuildLand), nameof(SidePanelVisible), nameof(SideBarOuterWidth),
        nameof(WorldMiniMapVisible), nameof(ShowPrefabCard), nameof(ToolPanelVisible),
        nameof(ShownSidePanelWidth), nameof(CompactTownTable), nameof(CompactPrefabFilters), nameof(WorldToolsVisible), nameof(SideBarVisible))]
    private bool _isLandMode;

    public bool IsWorldMode => !IsLandMode;
    public bool CanBuildLand => IsLandMode && !IsBusy;
    public bool CanCheckForUpdates => IsWorldMode && !IsBusy && !IsUpdateRunning;
    public bool CanUseToolOptions => !IsBusy;

    public BiomeTable Biomes
    {
        get => _biomes;
        set
        {
            _biomes = value;
            Generate.SetBiomeTable(value);
            // Biomes the editor can paint; "underwater" is the game's own lake-bed biome, not a land biome.
            var keep = SelectedBiome?.Name;
            BiomeChoices.Clear();
            foreach (var b in value.Biomes.Where(b => !b.Name.Equals("underwater", StringComparison.OrdinalIgnoreCase)))
                BiomeChoices.Add(b);
            SelectedBiome = BiomeChoices.FirstOrDefault(b => b.Name == keep) ?? BiomeChoices.FirstOrDefault();
            RefreshPlaced(); // the Placed rows show each prefab's biome
        }
    }

    private BiomeTable _biomes = BiomeTable.Vanilla;

    public MainViewModel() => Biomes = BiomeTable.Vanilla;
    public PrefabLibrary Prefabs
    {
        get => _prefabs;
        set
        {
            _prefabs = value;
            Generate.Prefabs = value;
            // Until MainWindow applies this folder's prefab sources, nothing from the old folder may show.
            _generatorPrefabs = value;
            OnPropertyChanged(nameof(GeneratorPrefabs));
            RefreshPlaceable();
            RefreshPlaced();
        }
    }

    /// <summary>The prefab list and the trader picker show only the prefabs from sources that are turned on (#655).</summary>
    private void RefreshPlaceable()
    {
        RefreshPrefabResults();
        var previous = SelectedTrader; // read first: replacing the list can clear the picker's selection (#910)
        Traders = _generatorPrefabs.All.Where(p => p.IsTrader && !p.IsPart && !p.IsStreetTile)
            .OrderBy(p => GameNames.Current.Poi(p.Name), StringComparer.OrdinalIgnoreCase).ToList();
        if (PrefabLibrary.ChooseSelection(Traders, previous) is { } kept) KeepSelection(() => SelectedTrader = kept);
        else PickRandomTrader();
    }

    /// <summary>
    /// True while a refreshed list gets its selection back (#910). That is no new pick, so it changes no rotation, tool,
    /// group or replacement.
    /// </summary>
    private bool _keepingSelection;

    private void KeepSelection(Action select)
    {
        _keepingSelection = true;
        try
        {
            select();
        }
        finally
        {
            _keepingSelection = false;
        }
    }

    private PrefabLibrary _prefabs = PrefabLibrary.Empty;
    private PrefabLibrary _generatorPrefabs = PrefabLibrary.Empty;
    public PrefabLibrary GeneratorPrefabs
    {
        get => _generatorPrefabs;
        set
        {
            if (SetProperty(ref _generatorPrefabs, value)) RefreshPlaceable();
        }
    }

    public StampLibrary Stamps { get; set; } = StampLibrary.Empty;

    // ---- tools -------------------------------------------------------------

    public IReadOnlyList<ToolItem> NavigateTools { get; } =
    [
        new(EditorTool.Select, "Select", "V", Icons.Cursor, "Click a POI, trader, street tile or spawn point to select it, drag it to move it. Q/E turn it, PgUp/PgDn raise or lower it, Del removes it. Right drag to pan."),
        new(EditorTool.MultiSelect, "Multi-select", "M", Icons.MultiSelect, "Drag a box around items. Shift+drag adds items and Shift+click toggles one. Drag a selected item to move the group. Q/E turn it, PgUp/PgDn change prefab height, and Del removes it."),
        new(EditorTool.CameraPath, "Camera path", "J", Icons.CameraPath, "Click to add points, drag to move them, or right-click or press Del to remove a point. Click a grey line to select that path."),
        new(EditorTool.Ruler, "Ruler", "K", Icons.Ruler, "Click to add points or drag to measure one line. Double-click or Enter finishes. Backspace removes a point. Esc clears the ruler."),
    ];

    public IReadOnlyList<ToolItem> TerrainTools { get; } =
    [
        new(EditorTool.Raise, "Raise", "R", Icons.Raise, "Drag to raise the ground. [ and ] change the size."),
        new(EditorTool.Lower, "Lower", "L", Icons.Lower, "Drag to lower the ground. [ and ] change the size."),
        new(EditorTool.Flatten, "Flatten", "F", Icons.Flatten, "Drag to level the ground; Ctrl+click samples the height."),
        new(EditorTool.Smooth, "Smooth", "S", Icons.Smooth, "Drag to soften bumps and steps."),
        new(EditorTool.Noise, "Roughen", "N", Icons.Roughen, "Drag to add natural-looking bumps."),
        new(EditorTool.Erode, "Erode", "P", Icons.Erode, "Drag to move soil downhill. Water cuts gullies. Weather softens steep slopes."),
        new(EditorTool.Stamp, "Stamp", "T", Icons.Stamp, "Click to press a game stamp (mountain, lake...) into the terrain. Q and E turn it."),
        new(EditorTool.MountainRange, "Mountain range", "X", Icons.MountainRange,
            "Drag to trace the area of the range. Set the options, then press Enter to build it or Esc to cancel."),
    ];

    private static string WaterHint(byte seaLevel) =>
        $"Click low ground to flood it up to the level. Shift+click drains. Ctrl+click samples. Sea level is {seaLevel} m.";

    public IReadOnlyList<ToolItem> PaintTools { get; } =
    [
        new(EditorTool.Biome, "Paint biome", "B", Icons.Biome, "Drag to paint the biome picked in the list. Biomes are stored in 8 m cells."),
        new(EditorTool.Radiation, "Paint radiation", "D", Icons.Radiation, "Drag to add radiation, Shift+drag to erase. Stored in 32 m cells."),
        new(EditorTool.Water, "Water fill", "W", Icons.Water, WaterHint(StampOp.DefaultWaterLevel)),
    ];

    public IReadOnlyList<ToolItem> BuildTools { get; } =
    [
        new(EditorTool.Road, "Road", "O", Icons.Road, "Click to add points; double-click or Enter finishes, Backspace undoes a point, Esc cancels. Shift+drag erases."),
        new(EditorTool.Bridge, "Bridge", "U", Icons.Bridge, "Click the start, click the end; Enter builds it with ramps, Esc cancels. Click a bridge to select it. Drag the middle to move it. Drag a ramp or deck end to resize it. Del removes it."),
        new(EditorTool.Town, "Town", "G", Icons.Town, "Drag a rectangle to plan a town on whole 150 m cells, then Build (Enter) or Cancel (Esc)."),
        new(EditorTool.Prefab, "Prefabs (POIs)", "I", Icons.Prefab, "Pick a prefab in the Prefabs list, click to place; Q/E turn it. With none picked, click to select, drag to move, Del removes."),
        new(EditorTool.Trader, "Trader", "A", Icons.Trader, "Click to place the trader picked in the panel (Random picks another); Q/E turn it."),
        new(EditorTool.Spawn, "Spawn points", "H", Icons.Spawn, "Click to add a spawn point, drag to move, Q/E turn, Del removes. RWG makes 12."),
    ];

    /// <summary>The Generate panel's own tools, picked from the panel rather than the ribbon; they have no shortcut.</summary>
    public IReadOnlyList<ToolItem> GenerateTools { get; } =
    [
        new(EditorTool.GenerateArea, "Generate area", "", Icons.Selection,
            "Drag a rectangle over the tiles to generate; the panel's Generate then remakes only those, blended into the land around them."),
        new(EditorTool.Features, "Place features", "", Icons.Water,
            "Click empty ground to press in the feature picked in the Generate panel. Click a feature to pick it."),
        new(EditorTool.RoadPlan, "Edit road plan", "", Icons.Road,
            "Click a road to select it. Del removes it and Ctrl+Z brings it back. Drag a road to change its route. Drag from a town to another town or a road to join them."),
        new(EditorTool.KeepArea, "Keep areas", "", Icons.Rectangle,
            "Drag from empty ground to draw an area that no Generate stage changes. Click an area to select it, drag it to move it. Del deletes it."),
    ];

    /// <summary>Every tool, for shortcuts.</summary>
    public IEnumerable<ToolItem> Tools => NavigateTools.Concat(TerrainTools).Concat(PaintTools).Concat(BuildTools).Concat(GenerateTools);

    /// <summary>The Generate panel: seeds, stage settings, presets and progress.</summary>
    public GenerateViewModel Generate { get; } = new();

    public bool IsGenerateAreaTool => SelectedTool == EditorTool.GenerateArea;
    public bool IsFeaturesTool => SelectedTool == EditorTool.Features;

    public bool IsKeepAreaTool => SelectedTool == EditorTool.KeepArea;

    /// <summary>Whether the Keep area tool traces an outline. Otherwise it draws a rectangle.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsKeepRectangleTool), nameof(IsKeepOutlineTool), nameof(MapCard))]
    private bool _keepAreaOutline;

    /// <summary>Whether the selected Keep area is a rectangle, or null if none is selected.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(MapCard))] private bool? _selectedKeepAreaIsBox;

    /// <summary>The Keep areas section's buttons. Clicking the one that is on goes back to Select.</summary>
    public bool IsKeepRectangleTool { get => IsKeepAreaTool && !KeepAreaOutline; set => SetKeepAreaTool(value, outline: false); }
    public bool IsKeepOutlineTool { get => IsKeepAreaTool && KeepAreaOutline; set => SetKeepAreaTool(value, outline: true); }

    private void SetKeepAreaTool(bool on, bool outline)
    {
        if (on) KeepAreaOutline = outline;
        SelectedTool = on ? EditorTool.KeepArea : EditorTool.Select;
    }

    public ToolItem CurrentTool => Tools.First(t => t.Tool == SelectedTool);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrushTool), nameof(IsStampTool), nameof(IsFlattenTool), nameof(IsNoiseTool), nameof(IsErodeTool), nameof(IsMountainRangeTool),
        nameof(HasToolPanel), nameof(HasPaintSections), nameof(ToolPanelVisible), nameof(HeaderArtwork), nameof(IsCameraPathTool),
        nameof(ShownSidePanelWidth), nameof(SideBarOuterWidth), nameof(CompactTownTable), nameof(CompactPrefabFilters),
        nameof(HasRadius), nameof(IsBiomeTool), nameof(IsRadiationTool), nameof(IsWaterTool), nameof(IsRoadTool), nameof(IsBridgeTool),
        nameof(IsPrefabTool), nameof(IsTraderTool), nameof(IsPrefabsTool), nameof(ShowPrefabAddParts), nameof(PlacingPrefab), nameof(IsSpawnTool), nameof(IsSelectTool), nameof(IsMultiSelectTool), nameof(ShowSelectionText), nameof(IsTownTool), nameof(CurrentTool),
        nameof(IsGenerateAreaTool), nameof(IsFeaturesTool), nameof(IsKeepAreaTool), nameof(IsKeepRectangleTool), nameof(IsKeepOutlineTool), nameof(StatusSelectionText),
        nameof(HasSize), nameof(SizeValue), nameof(SizeMin), nameof(SizeMax), nameof(SizeText), nameof(SizeToolTip),
        nameof(HasStrength), nameof(IsLayerBrush), nameof(HasBrushSection), nameof(HasBrushShape),
        nameof(StrengthValue), nameof(StrengthMin), nameof(StrengthText))]
    private EditorTool _selectedTool = EditorTool.Select;

    public bool IsBrushTool => SelectedTool is EditorTool.Raise or EditorTool.Lower or EditorTool.Flatten or EditorTool.Smooth or EditorTool.Noise or EditorTool.Erode;
    public bool IsStampTool => SelectedTool == EditorTool.Stamp;
    public bool IsFlattenTool => SelectedTool == EditorTool.Flatten;
    public bool IsNoiseTool => SelectedTool == EditorTool.Noise;
    public bool IsErodeTool => SelectedTool == EditorTool.Erode;
    public bool IsMountainRangeTool => SelectedTool == EditorTool.MountainRange;
    public bool IsBiomeTool => SelectedTool == EditorTool.Biome;
    public bool IsRadiationTool => SelectedTool == EditorTool.Radiation;
    public bool IsWaterTool => SelectedTool == EditorTool.Water;
    public bool IsRoadTool => SelectedTool == EditorTool.Road;
    public bool IsBridgeTool => SelectedTool == EditorTool.Bridge;

    /// <summary>The Bridge tool's card and facts for the map card (#776), set by the tool.</summary>
    [ObservableProperty] private ToolCard _bridgeCard = ToolCard.Empty;
    [ObservableProperty] private IReadOnlyList<IReadOnlyList<FactRun>> _bridgeFacts = [];

    /// <summary>The deck's road height in metres (set by the tool; editable), and whether it has a plan or a selection.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BridgeDeckValue))] private double _bridgeDeck;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BridgeDeckValue))] private bool _hasBridge;

    /// <summary>The deck height box: no number without a plan or a selected bridge.</summary>
    public double? BridgeDeckValue
    {
        get => HasBridge ? BridgeDeck : null;
        set { if (value is { } deck) BridgeDeck = deck; }
    }

    /// <summary>What the Bridge tool's buttons can act on; Rebuild all needs a bridge in the project (#776).</summary>
    [ObservableProperty] private bool _canBuildBridge;
    [ObservableProperty] private bool _canCancelBridge;
    [ObservableProperty] private bool _canDeleteBridge;
    [ObservableProperty] private bool _hasBridges;

    /// <summary>Whether the Bridge tool puts car wrecks on the decks it builds, moves or rebuilds (not saved: on when the app starts).</summary>
    [ObservableProperty] private bool _bridgeWrecks = true;
    /// <summary>The Prefabs tool or the Trader tool, which places a trader the same way.</summary>
    public bool IsPrefabTool => SelectedTool is EditorTool.Prefab or EditorTool.Trader;
    public bool IsTraderTool => SelectedTool == EditorTool.Trader;
    public bool IsPrefabsTool => SelectedTool == EditorTool.Prefab;
    public bool IsSpawnTool => SelectedTool == EditorTool.Spawn;
    public bool IsSelectTool => SelectedTool == EditorTool.Select;
    public bool IsMultiSelectTool => SelectedTool == EditorTool.MultiSelect;
    public bool IsCameraPathTool => SelectedTool == EditorTool.CameraPath;
    public bool IsRulerTool => SelectedTool == EditorTool.Ruler;

    /// <summary>The tools whose settings are in the tool panel (#773); the others have only the map card.</summary>
    public bool HasToolPanel => HasBrushSection || IsWaterTool || IsRoadTool || IsMountainRangeTool
        || IsTownTool || IsBridgeTool || IsPrefabTool || IsCameraPathTool;

    /// <summary>The tools whose sections in the tool panel are the brushes' and Road's.</summary>
    public bool HasPaintSections => HasBrushSection || IsWaterTool || IsRoadTool;

    /// <summary>The brushes that paint a map layer (#774): they have a size and a shape, but no strength or edge.</summary>
    public bool IsLayerBrush => IsBiomeTool || IsRadiationTool;

    public bool HasStrength => IsBrushTool || IsStampTool;

    /// <summary>The tools with the tool panel's Brush section.</summary>
    public bool HasBrushSection => HasStrength || IsLayerBrush;

    /// <summary>The tools with a shape in the Brush section: a stamp has its own.</summary>
    public bool HasBrushShape => IsBrushTool || IsLayerBrush;

    /// <summary>The line artwork in the tool panel's header.</summary>
    public System.Windows.Media.Geometry? HeaderArtwork => ToolHeaderArtwork.For(SelectedTool);

    /// <summary>Whether the map card can show selection text.</summary>
    public bool ShowSelectionText => IsSpawnTool || IsSelectTool && !HasPrefabSelection;

    public bool IsTownTool => SelectedTool == EditorTool.Town;

    public bool HasRadius => IsBrushTool || IsBiomeTool || IsRadiationTool || IsRoadTool;

    [ObservableProperty] private double _brushRadius = 60;
    [ObservableProperty] private double _brushStrength = 0.5;
    [ObservableProperty] private double _biomeBrushBlend;
    [ObservableProperty] private double _biomeBrushJitter;
    [ObservableProperty] private bool _erodeWater = true;
    [ObservableProperty] private bool _erodeWeather = true;

    /// <summary>What Mountain range's buttons can act on: a traced range (also while its preview is planned), or any trace.</summary>
    [ObservableProperty] private bool _canBuildMountainRange;
    [ObservableProperty] private bool _canCancelMountainRange;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMountainRangeRoadWarning))] private string _mountainRangeRoadWarning = "";
    public bool HasMountainRangeRoadWarning => MountainRangeRoadWarning.Length > 0;

    /// <summary>Whether a painted road goes right through the traced area. Only then there is a choice for it, and a basin has none.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMountainRangeRoadChoice), nameof(HasMountainRangeTunnelNote))] private bool _mountainRangeCrossesRoad;
    public bool HasMountainRangeRoadChoice => MountainRangeCrossesRoad && MountainRangeHeight > 0;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMountainRangeTunnelNote))] private string _mountainRangeTunnelNote = "";
    public bool HasMountainRangeTunnelNote => HasMountainRangeRoadChoice && MountainRangeTunnelNote.Length > 0;

    private static readonly MountainRangeSettings DefaultMountainRange = new();
    [ObservableProperty] private MountainRangeType _mountainRangeType = DefaultMountainRange.Type;
    [ObservableProperty] private MountainRangeFoothills _mountainRangeFoothills = DefaultMountainRange.Foothills;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasMountainRangeRoadChoice), nameof(HasMountainRangeTunnelNote))]
    private int _mountainRangeHeight = DefaultMountainRange.Height;
    [ObservableProperty] private int _mountainRangeSlopeWidth = DefaultMountainRange.SlopeWidth;
    [ObservableProperty] private int _mountainRangeRidgeSpacing = DefaultMountainRange.RidgeSpacing;
    [ObservableProperty] private int _mountainRangeRoughness = DefaultMountainRange.Roughness;
    [ObservableProperty] private int _mountainRangeCraggyPeaks = DefaultMountainRange.CraggyPeaks;
    [ObservableProperty] private MountainRangeRoads _mountainRangeRoads;
    [ObservableProperty] private int _mountainRangeRoadSideSlope = DefaultMountainRange.RoadSideSlope;
    [ObservableProperty] private int _mountainRangeSeed = DefaultMountainRange.Seed;
    [ObservableProperty] private double _flattenHeight = 40;
    [ObservableProperty] private bool _flattenLocked;
    /// <summary>Flatten heights picked from the map are rounded to whole metres, the height prefabs and levelled roads sit at.</summary>
    [ObservableProperty] private bool _flattenWholeMetres = true;
    [ObservableProperty] private double _noiseScale = 48;

    public IReadOnlyList<EnumChoice<BrushShape>> BrushShapes => EnumChoice<BrushShape>.All;
    public IReadOnlyList<EnumChoice<BrushFalloff>> BrushFalloffs => EnumChoice<BrushFalloff>.All;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSquareBrush))]
    private BrushShape _brushShape;

    [ObservableProperty] private BrushFalloff _brushFalloff;
    [ObservableProperty] private double _brushRotation;

    public bool IsSquareBrush => BrushShape == BrushShape.Square;

    /// <summary>The tip the terrain and layer brushes paint with.</summary>
    public BrushTip BrushTip => new((float)BrushRadius, BrushShape, BrushFalloff, (float)BrushRotation);

    public const double RoadEraserMin = 4, RoadEraserMax = 200;

    /// <summary>
    /// The width in metres of the Road tool's Shift+drag eraser (#774), apart from the brushes' size: a terrain brush is
    /// far wider than a road, so it would take the roads beside it too.
    /// </summary>
    [ObservableProperty] private double _roadEraserSize = 24;

    /// <summary>The road eraser has the brushes' shape and rotation, but its own size.</summary>
    public BrushTip RoadEraserTip => BrushTip with { Radius = (float)RoadEraserSize / 2 };

    public System.Collections.ObjectModel.ObservableCollection<string> StampNames { get; } = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStampWaterOption))] private string? _selectedStamp;

    /// <summary>Lake, river and ocean-border stamps always fill water, so Fill water shows only for the others (#24).</summary>
    public bool ShowStampWaterOption => !StampOp.IsWaterStamp(SelectedStamp);
    [ObservableProperty] private double _stampSize = 512;
    [ObservableProperty] private double _stampRotation;
    [ObservableProperty] private double _stampStrength = 1;
    [ObservableProperty] private bool _stampAdditive;
    [ObservableProperty] private bool _stampWater;

    partial void OnSelectedStampChanged(string? value)
    {
        // Lakes, rivers and ocean borders always fill water; other stamps start without it.
        if (value is not null)
            StampWater = StampOp.IsWaterStamp(value);
    }

    public System.Collections.ObjectModel.ObservableCollection<BiomeDefinition> BiomeChoices { get; } = [];
    [ObservableProperty] private BiomeDefinition? _selectedBiome;

    /// <summary>Water surface for the fill tool, in whole metres (splat4 stores a byte).</summary>
    [ObservableProperty] private double _waterLevel = StampOp.DefaultWaterLevel;

    [ObservableProperty]
    private byte _seaLevel = StampOp.DefaultWaterLevel;

    partial void OnSeaLevelChanged(byte value)
    {
        WaterLevel = value;
        PaintTools.First(t => t.Tool == EditorTool.Water).Hint = WaterHint(value);
        OnPropertyChanged(nameof(MapCard)); // Water fill's card gives the sea level
    }

    [ObservableProperty] private RoadType _roadType = RoadType.Asphalt;

    /// <summary>Full width of the road surface in metres (RWG: 18 m highways, 9 m country roads).</summary>
    [ObservableProperty] private double _roadWidth = 18;

    [ObservableProperty] private bool _roadGrade = true;

    partial void OnRoadTypeChanged(RoadType value)
    {
        if (!_applyingPreset) RoadWidth = value == RoadType.Asphalt ? 18 : 9;
    }

    /// <summary>
    /// Common road sizes: RWG's 4-lane highway (18 m) and 2-lane country road (9 m), lanes being 4.5 m, plus the
    /// asphalt widths measured on vanilla town tiles.
    /// </summary>
    public IReadOnlyList<RoadPreset> RoadPresets { get; } =
    [
        new("Highway", RoadType.Asphalt, 18),
        new("Main street", RoadType.Asphalt, 12),
        new("Town street", RoadType.Asphalt, 9),
        new("Residential", RoadType.Asphalt, 6),
        new("Country road", RoadType.Gravel, 9),
        new("Track", RoadType.Gravel, 4.5),
    ];

    private bool _applyingPreset;

    /// <summary>The preset matching the current surface and width, or null for a custom road.</summary>
    public RoadPreset? SelectedRoadPreset
    {
        get => RoadPresets.FirstOrDefault(p => p.Type == RoadType && p.Width == RoadWidth);
        set
        {
            if (value is null) return;
            _applyingPreset = true;
            try
            {
                RoadType = value.Type;
                RoadWidth = value.Width;
            }
            finally
            {
                _applyingPreset = false;
            }
        }
    }

    // ---- prefab browser ----------------------------------------------------

    public IReadOnlyList<string> PrefabCategories { get; } = ["POIs", "Street tiles", "Parts", "Groups", "Favourites", "All"];
    public IReadOnlyList<string> PrefabTiers { get; } = ["Any tier", "Tier 0", "Tier 1", "Tier 2", "Tier 3", "Tier 4", "Tier 5"];

    /// <summary>Footprint limits matching RWG's lot sizes (Marker.MarkerSizes), so a POI can be picked for a lot.</summary>
    /// <summary>Each lot size shows only the prefabs too big for the size before it (#38): 42 m lot is 26 to 42 m.</summary>
    public IReadOnlyList<string> PrefabSizes { get; } = ["Any size", "25 m lot", "42 m lot", "60 m lot", "100 m lot", "Over 100 m"];

    [ObservableProperty] private string _prefabSearch = "";
    [ObservableProperty] private string _prefabCategory = "POIs";
    [ObservableProperty] private string _prefabTier = "Any tier";
    [ObservableProperty] private string _prefabSize = "Any size";
    [ObservableProperty] private string _prefabResultsText = "";

    /// <summary>The prefab chosen in the browser; while set, clicks on the map place it.</summary>
    [ObservableProperty] private PrefabInfo? _selectedPrefabInfo;

    /// <summary>Quarter turns for the prefab being placed (0-3, as written to prefabs.xml).</summary>
    [ObservableProperty] private int _prefabRotation;

    [ObservableProperty] private bool _prefabFlatten = true;
    [ObservableProperty] private bool _prefabAddParts = true;

    /// <summary>Describes the selected spawn on the map.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionText), nameof(StatusSelectionText))]
    private (string Details, string? Status) _spawnSelection = ("", null);

    public string SelectionText => SpawnSelection.Details;

    /// <summary>The map card's facts about the tunnel selected on the map, or none.</summary>
    [ObservableProperty] private IReadOnlyList<IReadOnlyList<FactRun>> _tunnelFacts = [];

    /// <summary>Describes the prefab being placed or dragged.</summary>
    [ObservableProperty] private string _placementText = "";

    /// <summary>The prefab selected on the map, for the info card; null if it is not in the game folder.</summary>
    [ObservableProperty] private PrefabInfo? _selectedMapPrefab;
    [ObservableProperty] private string _selectedMapPrefabName = "";
    [ObservableProperty] private string? _selectedMapGroupName;

    /// <summary>The prefabs of the selected group that are not in the game folder, for the info card (#859).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMissingPieces))]
    private IReadOnlyList<MissingPoi> _missingPieces = [];

    [ObservableProperty] private string _missingPiecesWarning = "";

    /// <summary>The selected group has pieces that are not missing, so it stays when the missing ones go.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RemoveMissingTip))]
    private bool _canRemoveMissing;

    public bool ShowMissingPieces => HasPlacedGroup && MissingPieces.Count > 0;
    public string RemoveMissingTip => CanRemoveMissing ? "Delete only the missing pieces. The group and its level ground stay."
        : "Every piece of this group is missing. Press Del to delete the group.";

    /// <summary>The info card's facts about the selected prefab or group.</summary>
    [ObservableProperty] private PrefabCardFacts _selectedMapFacts = PrefabCardFacts.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPrefabCard), nameof(ShowSelectionText), nameof(StatusSelectionText), nameof(PlacingPrefab))]
    private bool _hasPrefabSelection;

    /// <summary>
    /// The info card: the prefab selected on the map, or with the Trader tool the trader it will place, so the card
    /// always shows the trader picked in the panel.
    /// </summary>
    public bool ShowPrefabCard => WorldToolsVisible && (IsTraderTool ? SelectedTrader is not null : HasPrefabSelection && (IsPrefabTool || IsSelectTool));

    /// <summary>
    /// The card's Replace… button was clicked: the next pick in the browser is the replacement for the map prefab, and the
    /// card shows it instead of the map prefab (#386). Not saved. Cleared by Replace, the card's Back link, Esc, a tool
    /// change or a new map selection. While it waits, the Prefabs tool places nothing: a map click selects.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlacingPrefab))]
    private bool _pickingReplacement;

    /// <summary>Ends the wait for a replacement without one: the pick made for it is dropped too.</summary>
    public void EndReplacement()
    {
        if (!PickingReplacement) return;
        // The pick first, so it is never armed for a moment.
        SelectedPrefabInfo = null;
        PickingReplacement = false;
    }

    /// <summary>A pick in the browser is the replacement for the prefab selected on the map, not a prefab to place.</summary>
    private bool TakesReplacement => PickingReplacement && HasPrefabSelection && !IsTraderTool;

    private bool ShowingPick => TakesReplacement && SelectedPrefabInfo is not null;

    public PrefabInfo? CardPrefab => HasPlacedGroup ? null : IsTraderTool ? SelectedTrader : ShowingPick ? SelectedPrefabInfo : SelectedMapPrefab;
    public string CardName => HasPlacedGroup ? SelectedMapGroupName! : IsTraderTool ? SelectedTrader?.Name ?? "" : ShowingPick ? SelectedPrefabInfo!.Name : SelectedMapPrefabName;
    /// <summary>The name over the card: the game's name for the prefab, with the file name under it.</summary>
    public string CardTitle => HasPlacedGroup ? CardName : CardName.Length == 0 ? "" : GameNames.Current.Poi(CardName);
    public bool ShowCardFileName => !HasPlacedGroup && CardName.Length > 0;

    /// <summary>The facts under the picture: a trader or a pick isn't on the map yet, so it has no place there.</summary>
    public PrefabCardFacts InfoFacts => IsTraderTool ? SelectedTrader is { } trader ? PrefabCardText.Unplaced(trader) : PrefabCardFacts.Empty
        : ShowingPick ? PrefabCardText.Unplaced(SelectedPrefabInfo!) : SelectedMapFacts;

    /// <summary>Above the pick's name: what it would replace; before the pick, where to pick it.</summary>
    public string CardHeading => ShowingPick ? $"Replace {SelectedMapPrefabName} with:" : TakesReplacement ? "Pick the replacement in the Prefabs tab." : "";
    public bool ShowCardHeading => TakesReplacement;

    /// <summary>The tier badge beside the name.</summary>
    public string CardTierText => CardPrefab is { } p ? p.HasDifficultyTier ? $"Tier {p.DifficultyTier}" : "No tier" : "";
    public bool ShowCardTier => CardPrefab is not null;

    /// <summary>The card's star: filled when the shown prefab is a favourite.</summary>
    public bool CardIsFavourite => CardPrefab is { } p && Favourites.Contains(p.Name);

    /// <summary>Turn, raise, lower and delete act on a prefab on the map, so the trader card and a shown pick have none.</summary>
    public bool CardHasActions => !IsTraderTool && !ShowingPick;

    /// <summary>The turn, raise and lower row: hidden while the card shows a pick (it isn't placed yet).</summary>
    public bool ShowCardButtons => !ShowingPick;

    /// <summary>Replace swaps the map prefab for the pick; the trader card has no map prefab.</summary>
    public bool HasPlacedGroup => !IsTraderTool && SelectedMapGroupName is not null;
    public bool CardHasReplace => !IsTraderTool && !HasPlacedGroup;
    /// <summary>The trader card has none of the footer's buttons.</summary>
    public bool ShowCardFooter => !IsTraderTool;
    public bool CardCanDeselect => !IsTraderTool;
    public string CardRaiseTip => HasPlacedGroup ? "Raise the group and its ground one block" : "Raise one block (the ground stays)";
    public string CardLowerTip => HasPlacedGroup ? "Lower the group and its ground one block" : "Lower one block (the ground stays)";

    partial void OnPrefabSearchChanged(string value)
    {
        _prefabSectionStates.SetSearch(value);
        if (BrowsingGroups) RefreshGroupResults();
        else RefreshPrefabResults();
    }

    partial void OnPrefabCategoryChanged(string value)
    {
        SelectedGroup = null;
        if (BrowsingGroups) SelectedPrefabInfo = null;
        OnPropertyChanged(nameof(BrowsingGroups));
        OnPropertyChanged(nameof(BrowsingPrefabs));
        OnPropertyChanged(nameof(PrefabSearchHint));
        RefreshGroupResults();
        RefreshPrefabResults();
    }
    partial void OnPrefabTierChanged(string value) => RefreshPrefabResults();
    partial void OnPrefabSizeChanged(string value) => RefreshPrefabResults();

    private void RefreshPrefabResults()
    {
        var words = _prefabSectionStates.SearchWords;
        int tier = PrefabTiers.ToList().IndexOf(PrefabTier) - 1;
        int sizeIndex = PrefabSizes.ToList().IndexOf(PrefabSize);
        int[] limits = [0, 25, 42, 60, 100];
        bool Matches(PrefabInfo p)
        {
            bool category = PrefabCategory switch
            {
                "POIs" => !p.IsStreetTile && !p.IsPart && !p.IsInternal,
                "Street tiles" => p.IsStreetTile,
                "Parts" => p.IsPart,
                "Favourites" => Favourites.Contains(p.Name),
                _ => true,
            };
            if (!category || (tier >= 0 && p.DifficultyTier != tier)) return false;
            int big = Math.Max(p.Size.X, p.Size.Z);
            if (sizeIndex is >= 1 and <= 4 && (big > limits[sizeIndex] || big <= limits[sizeIndex - 1])) return false;
            if (sizeIndex == 5 && big <= 100) return false;
            return MatchesWords(p.Name, p, words);
        }
        var previous = SelectedPrefabInfo; // read first: replacing the list can clear the list's selection (#910)
        PrefabResults = CreatePrefabResultsView(Matches);
        PrefabResultsText = _prefabs.Count == 0
            ? "No prefabs loaded. Set the game folder under Edit > Game Folder."
            : PrefabCategory == "Favourites" && Favourites.Count == 0
                ? "No favourites yet. Click the star beside a prefab to add it."
                : $"{PrefabResults.Count:N0} of {_generatorPrefabs.Count:N0} prefabs";
        var kept = PrefabLibrary.ChooseSelection(PrefabResults.Cast<PrefabInfo>(), previous);
        KeepSelection(() => SelectedPrefabInfo = kept);
    }

    /// <summary>Every search word must match the name, a tag or a zoning entry.</summary>
    private static bool MatchesWords(string name, PrefabInfo? p, IReadOnlyList<string> words) =>
        words.All(w => GameNames.Current.PoiMatches(name, w)
                       || p is not null && (p.Tags.Any(t => t.Contains(w, StringComparison.OrdinalIgnoreCase))
                                            || p.Zoning.Any(z => z.Contains(w, StringComparison.OrdinalIgnoreCase))));

    // ---- placed prefabs ------------------------------------------------------

    public IReadOnlyList<string> PlacedCategories { get; } = ["POIs", "Street tiles", "Parts", "All"];

    [ObservableProperty] private string _placedSearch = "";
    [ObservableProperty] private string _placedCategory = "POIs";
    [ObservableProperty] private string _placedResultsText = "";
    [ObservableProperty] private PlacedPrefabRow? _selectedPlaced;

    /// <summary>The open world, for the Placed list; set by the window.</summary>
    public World? PlacedWorld
    {
        get => _placedWorld;
        set
        {
            _placedWorld = value;
            RefreshPlaced();
        }
    }

    private World? _placedWorld;

    /// <summary>The project's tunnels; set by the window. The Placed list leaves their pieces out.</summary>
    public TunnelOwners Tunnels { get; set; } = TunnelOwners.None;

    private bool _placedStale = true;

    private bool PlacedTabShown => ShowSidePanel && SidePanelTab == PlacedTab;

    partial void OnPlacedSearchChanged(string value)
    {
        _placedSectionStates.SetSearch(value);
        RefreshPlaced();
    }

    partial void OnPlacedCategoryChanged(string value) => RefreshPlaced();
    partial void OnShowSidePanelChanged(bool value)
    {
        if (_placedStale) RefreshPlaced();
        else UpdatePlacedMatches();
        RefreshHistory();
    }

    partial void OnSidePanelTabChanged(int value)
    {
        if (_placedStale) RefreshPlaced();
        else UpdatePlacedMatches();
        RefreshHistory();
    }

    /// <summary>Rebuilds the Placed list after an edit, undo or a new world; waits while the tab isn't shown.</summary>
    public void RefreshPlaced()
    {
        _placedStale = true;
        if (!PlacedTabShown) return;
        _placedStale = false;
        var keep = SelectedPlaced?.Instance;
        if (_placedWorld is not { } world)
        {
            PlacedResults = CreatePlacedResultsView([]);
            PlacedResultsText = "No world open.";
            return;
        }
        var words = _placedSectionStates.SearchWords;
        var rows = new List<PlacedPrefabRow>();
        foreach (var p in world.ShownPrefabs)
        {
            if (Tunnels.Owns(p)) continue;
            var info = _prefabs.Find(p.Name);
            bool category = PlacedCategory switch
            {
                // Prefabs missing from the game folder count as POIs, so they can still be found.
                "POIs" => info is null || !info.IsStreetTile && !info.IsPart,
                "Street tiles" => info is { IsStreetTile: true },
                "Parts" => info is { IsPart: true },
                _ => true,
            };
            if (category && MatchesWords(p.Name, info, words)) rows.Add(new PlacedPrefabRow(p, info, WorldQuery.BiomeAtPrefab(world, Biomes, p, info)));
        }
        rows = PlacedPrefabRow.InListOrder(rows, _prefabs);
        PlacedResults = CreatePlacedResultsView(rows);
        PlacedResultsText = $"{rows.Count:N0} of {world.ShownPrefabs.Count - Tunnels.PieceCount:N0} placed";
        SelectedPlaced = keep is null ? null : rows.FirstOrDefault(r => ReferenceEquals(r.Instance, keep));
        UpdatePlacedMatches();
    }

    /// <summary>The prefabs to mark on the map: the Placed results while the tab shows and the search has text, else none.</summary>
    [ObservableProperty] private IReadOnlyList<PrefabInstance> _placedMatches = [];

    private void UpdatePlacedMatches()
    {
        bool on = PlacedTabShown && _placedWorld is not null && !string.IsNullOrWhiteSpace(PlacedSearch);
        if (!on)
        {
            if (PlacedMatches.Count > 0) PlacedMatches = [];
            return;
        }
        PlacedMatches = PlacedResults.Cast<PlacedPrefabRow>().Select(r => r.Instance).ToArray();
    }

    // ---- project history ----------------------------------------------------

    [ObservableProperty] private ProjectHistory? _history;
    [ObservableProperty] private string _historySearch = "";
    [ObservableProperty] private ObservableCollection<HistoryEntry> _historyResults = [];
    [ObservableProperty] private string _historyResultsText = "";
    [ObservableProperty] private int _historyRevision;

    private string[] _historyWords = [];
    private int _historyShownCount = -1;

    partial void OnHistoryChanged(ProjectHistory? value)
    {
        HistoryResults = [];
        _historyShownCount = -1;
        RefreshHistory();
    }

    partial void OnHistorySearchChanged(string value)
    {
        _historyWords = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        _historyShownCount = -1;
        RefreshHistory();
    }

    private bool MatchesHistory(HistoryEntry entry)
    {
        foreach (string word in _historyWords)
            if (!entry.Text.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>Updates the visible list after recording history. Bulk moves and filter changes rebuild it once.</summary>
    public void RefreshHistory()
    {
        if (!ShowSidePanel || SidePanelTab != HistoryTab) return;
        IReadOnlyList<HistoryEntry> entries = History?.Entries ?? [];
        int count = entries.Count;
        if (_historyShownCount == count) return;

        if (_historyShownCount >= 0 && count == _historyShownCount + 1)
        {
            if (MatchesHistory(entries[^1])) HistoryResults.Insert(0, entries[^1]);
        }
        else
        {
            var rows = new List<HistoryEntry>(count);
            for (int i = count - 1; i >= 0; i--)
                if (MatchesHistory(entries[i])) rows.Add(entries[i]);
            HistoryResults = new ObservableCollection<HistoryEntry>(rows);
        }

        _historyShownCount = count;
        HistoryResultsText = count == 0 ? "No history entries."
            : _historyWords.Length == 0 ? $"{count:N0} entries" : $"{HistoryResults.Count:N0} of {count:N0} entries";
        HistoryRevision++;
    }

    /// <summary>Starred prefab names. Replaced (not changed) on each toggle, so bindings on it update.</summary>
    [ObservableProperty] private IReadOnlySet<string> _favourites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    partial void OnFavouritesChanged(IReadOnlySet<string> value)
    {
        if (PrefabCategory == "Favourites") RefreshPrefabResults();
    }

    /// <summary>Replace… starts the wait for a pick; while it waits, Replace swaps in the pick once there is one.</summary>
    public bool CanReplace => !TakesReplacement || SelectedPrefabInfo is not null;

    public string ReplaceLabel => TakesReplacement ? "Replace" : "Replace…";

    partial void OnSelectedPrefabInfoChanged(PrefabInfo? value)
    {
        if (_keepingSelection) return;
        // Start a new pick facing north, the way RWG lines POIs up with their street.
        if (value is not null)
        {
            SelectedGroup = null;
            PrefabRotation = value.RotationToFaceNorth & 3;
        }
        PlacePick();
    }

    /// <summary>
    /// A pick in the browser is ready to place (#36): it starts the Prefabs tool, whatever tool and map selection there
    /// are, unless it is the replacement the card waits for (#386). Also called on a click on the row that is already
    /// picked, which changes no selection.
    /// </summary>
    public void PlacePick()
    {
        if (SelectedPrefabInfo is null || TakesReplacement || SelectedTool == EditorTool.Prefab) return;
        // This pick is to place, so the tool change below must not drop it.
        PickingReplacement = false;
        SelectedTool = EditorTool.Prefab;
    }

    /// <summary>A different tool ends the wait for a replacement, and drops the pick made for it.</summary>
    partial void OnSelectedToolChanged(EditorTool value)
    {
        EndReplacement();
        if (value != EditorTool.Prefab) SelectedGroup = null;
    }

    // ---- trader tool ---------------------------------------------------------

    /// <summary>The trader prefabs in the game (and mods): trader_bob, trader_hugh, trader_jen, trader_joel, trader_rekt.</summary>
    [ObservableProperty] private IReadOnlyList<PrefabInfo> _traders = [];

    /// <summary>The trader the Trader tool places.</summary>
    [ObservableProperty] private PrefabInfo? _selectedTrader;

    /// <summary>Picks a different trader at random (any trader if there is only one).</summary>
    public void PickRandomTrader()
    {
        var others = Traders.Where(t => t != SelectedTrader).ToList();
        SelectedTrader = others.Count > 0 ? others[Random.Shared.Next(others.Count)] : Traders.FirstOrDefault();
    }

    partial void OnSelectedTraderChanged(PrefabInfo? value)
    {
        if (value is not null && IsTraderTool && !_keepingSelection) PrefabRotation = value.RotationToFaceNorth & 3;
    }

    /// <summary>
    /// What the Prefabs or Trader tool places on a click: the browser's pick, or the trader. Null to select, also while the
    /// pick is the replacement the card waits for (#386).
    /// </summary>
    public PrefabInfo? PlacingPrefab => IsTraderTool ? SelectedTrader : IsPrefabsTool && !TakesReplacement ? SelectedPrefabInfo : null;

    // ---- town tool -----------------------------------------------------------

    /// <summary>rwgmixer.xml's town planning data, read for the open world's size.</summary>
    public RwgMixer Mixer
    {
        get => _mixer;
        set
        {
            _mixer = value;
            var keep = SelectedTownship?.Name;
            LoadingTownships = true;
            try
            {
                Townships.Clear();
                foreach (var t in value.BuildableTownships) Townships.Add(t);
                if (OrganicTown.Entry(value) is { } organic) Townships.Add(organic);
                SelectedTownship = Townships.FirstOrDefault(t => t.Name == keep) ?? Townships.FirstOrDefault();
            }
            finally
            {
                LoadingTownships = false;
            }
        }
    }

    /// <summary>True while <see cref="Townships"/> is being refilled, so that change is not taken for the user's pick.</summary>
    public bool LoadingTownships { get; private set; }

    /// <summary>
    /// The user chose a township in the list. Until then each new selection gets the township RWG would use there;
    /// after that the user's choice is kept.
    /// </summary>
    public bool TownshipPicked { get; set; }

    private RwgMixer _mixer = RwgMixer.Empty;

    public System.Collections.ObjectModel.ObservableCollection<TownshipType> Townships { get; } = [];
    [ObservableProperty] private TownshipType? _selectedTownship;
    [ObservableProperty] private int _townSeed = Random.Shared.Next(1, 1_000_000);
    [ObservableProperty] private bool _townReplace = true;
    [ObservableProperty] private bool _townRoads = true;
    [ObservableProperty] private LinkRoadStyle _townLinkStyle = LinkRoadStyle.JoinedRoad;
    [ObservableProperty] private bool _townParts = true;
    [ObservableProperty] private bool _townAvoidRepeats;
    [ObservableProperty] private int _townTraders = 1;
    public IReadOnlyList<int> TraderCounts { get; } = [0, 1, 2, 3, 4, 5];

    /// <summary>The Town tool's card and facts for the map card, and what goes over its Build button (#776).</summary>
    [ObservableProperty] private ToolCard _townCard = ToolCard.Empty;
    [ObservableProperty] private IReadOnlyList<IReadOnlyList<FactRun>> _townFacts = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTownWarning))] private string _townWarning = "";
    public bool HasTownWarning => TownWarning.Length > 0;
    [ObservableProperty] private bool _townWarningCritical;
    [ObservableProperty] private bool _hasTownPlan;
    [ObservableProperty] private bool _canCancelTown;

    /// <summary>The camera path's distance and time, or that it is too long, for the map card.</summary>
    [ObservableProperty] private string _cameraPathFacts = "";

    [ObservableProperty] private string _undoText = "Undo";
    [ObservableProperty] private string _redoText = "Redo";
    [ObservableProperty] private bool _canUndo;
    [ObservableProperty] private bool _canRedo;

    public MapLayers Layers =>
        (ShowHillshade ? MapLayers.Hillshade : 0) |
        (ShowBiomes ? MapLayers.Biomes : 0) |
        (ShowWater ? MapLayers.Water : 0) |
        (ShowRoads ? MapLayers.Roads : 0) |
        (ShowRadiation ? MapLayers.Radiation : 0);

    partial void OnShowHillshadeChanged(bool value) => LayersVersion++;
    partial void OnShowBiomesChanged(bool value) => LayersVersion++;
    partial void OnShowWaterChanged(bool value) => LayersVersion++;
    partial void OnShowRoadsChanged(bool value) => LayersVersion++;
    partial void OnShowRadiationChanged(bool value) => LayersVersion++;

    // ---- size and strength sliders -------------------------------------------

    /// <summary>The size slider: brush radius, stamp size or road width, by tool.</summary>
    public bool HasSize => HasRadius || IsStampTool;

    public double SizeMin => IsStampTool ? 32 : IsRoadTool ? 3 : 2;

    public double SizeMax => IsStampTool ? 4000 : IsRoadTool ? 30 : 800;

    public double SizeValue
    {
        get => IsStampTool ? StampSize : IsRoadTool ? RoadWidth : BrushRadius;
        set
        {
            if (IsStampTool) StampSize = value;
            else if (IsRoadTool) RoadWidth = Math.Round(value * 2) / 2;
            else BrushRadius = value;
        }
    }

    public string SizeText => IsStampTool ? $"{StampSize:0} m" : IsRoadTool ? $"{RoadWidth:0.#} m wide" : $"{BrushRadius * 2:0} m";

    /// <summary>[ and ] don't change a road's width: they resize its eraser.</summary>
    public string SizeToolTip => IsRoadTool ? "Size" : "Size ([ and ])";

    /// <summary>The strength slider: brush strength or stamp strength.</summary>
    public double StrengthMin => IsStampTool ? 0.05 : 0.01;

    public double StrengthValue
    {
        get => IsStampTool ? StampStrength : BrushStrength;
        set
        {
            if (IsStampTool) StampStrength = value;
            else BrushStrength = value;
        }
    }

    public string StrengthText => $"{StrengthValue * 100:0}%";

    // ---- road surfaces -------------------------------------------------------

    public IReadOnlyList<Swatch> RoadSwatches { get; } =
    [
        new(LocalizedText.Shared.Get("RoadPicker_Asphalt"), 0x3A3A40, RoadType.Asphalt),
        new(LocalizedText.Shared.Get("RoadPicker_Gravel"), 0xB49A6A, RoadType.Gravel),
    ];

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(SelectedTool) or nameof(HasWorld) or nameof(IsLandMode)
            or nameof(TownCard) or nameof(TownFacts) or nameof(BridgeCard) or nameof(BridgeFacts)
            or nameof(PlacementText) or nameof(SelectedPrefabInfo) or nameof(SelectedTrader) or nameof(Traders) or nameof(PickingReplacement)
            or nameof(SelectionText) or nameof(ShowSelectionText) or nameof(HasPrefabSelection) or nameof(CameraPathFacts) or nameof(TunnelFacts)
            or nameof(CanBuildMountainRange))
        {
            base.OnPropertyChanged(nameof(MapCard));
            base.OnPropertyChanged(nameof(CardFactLines));
            base.OnPropertyChanged(nameof(CardFacts));
        }

        switch (e.PropertyName)
        {
            case nameof(BrushRadius) or nameof(StampSize) or nameof(RoadWidth):
                base.OnPropertyChanged(nameof(SizeValue));
                base.OnPropertyChanged(nameof(SizeText));
                if (e.PropertyName == nameof(RoadWidth)) base.OnPropertyChanged(nameof(SelectedRoadPreset));
                break;
            case nameof(BrushStrength) or nameof(StampStrength):
                base.OnPropertyChanged(nameof(StrengthValue));
                base.OnPropertyChanged(nameof(StrengthText));
                break;
            case nameof(SelectedTrader) or nameof(SelectedMapPrefab) or nameof(SelectedMapPrefabName) or nameof(SelectedMapGroupName) or nameof(SelectedPrefabInfo)
                or nameof(PickingReplacement) or nameof(HasPrefabSelection) or nameof(SelectedTool) or nameof(SelectedMapFacts) or nameof(Favourites):
                foreach (string card in CardProperties) base.OnPropertyChanged(card);
                break;
            case nameof(WindowIsShort) or nameof(ToolbarStep) or nameof(IsModernTheme):
                foreach (string ribbon in RibbonProperties) base.OnPropertyChanged(ribbon);
                break;
            case nameof(RoadType):
                base.OnPropertyChanged(nameof(SelectedRoadPreset));
                break;
        }
    }

    private static readonly string[] CardProperties =
    [
        nameof(ShowPrefabCard), nameof(CardPrefab), nameof(CardName), nameof(CardTitle), nameof(ShowCardFileName), nameof(InfoFacts), nameof(CardHeading), nameof(ShowCardHeading),
        nameof(CardTierText), nameof(ShowCardTier), nameof(CardHasActions), nameof(CardHasReplace), nameof(ShowCardFooter), nameof(ShowCardButtons), nameof(CardIsFavourite),
        nameof(CanReplace), nameof(ReplaceLabel), nameof(HasPlacedGroup), nameof(ShowMissingPieces), nameof(CardCanDeselect), nameof(CardRaiseTip), nameof(CardLowerTip),
    ];

    // ---- view ----------------------------------------------------------------

    /// <summary>Set by the window: it is too short for the full ribbon.</summary>
    [ObservableProperty] private bool _windowIsShort;

    /// <summary>Set by the window: how much the toolbar shows, based on the window height and available width.</summary>
    [ObservableProperty] private ToolbarStep _toolbarStep;

    /// <summary>Whether the Modern toolbar's Layers, Generate, Validate, Export and Package buttons show their words.</summary>
    public bool ActionTextShown => IsModernTheme && ToolbarStep is ToolbarStep.AllWords or ToolbarStep.ActionWords;

    /// <summary>Whether the current Modern toolbar step shows a name under each tool.</summary>
    public bool ToolNamesShown => IsModernTheme && ToolbarStep is ToolbarStep.AllWords or ToolbarStep.ToolNames;

    /// <summary>Whether the toolbar has less space around its icons.</summary>
    public bool ToolbarIsTight => ToolbarStep == ToolbarStep.TightIcons;

    // ---- map card (#773) -----------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(MapCard))]
    private ToolCard _landCard = ToolCard.Empty;

    /// <summary>Whether the map card can show, in World and Land mode (#920).</summary>
    [ObservableProperty] private bool _showMapCard = true;

    /// <summary>Whether the map card shows only its header and facts, for every tool (#911).</summary>
    [ObservableProperty] private bool _mapCardCollapsed;

    /// <summary>The brushes that have painted a stroke: their text stays off the map card until the editor closes.</summary>
    private readonly HashSet<EditorTool> _usedBrushes = [];

    /// <summary>
    /// A stroke of this tool changed the world. Road is no brush: its Shift+drag eraser leaves its text on the card.
    /// </summary>
    public void BrushUsed(EditorTool tool)
    {
        if (tool != EditorTool.Road && _usedBrushes.Add(tool)) OnPropertyChanged(nameof(MapCard));
    }

    /// <summary>What to do now, and the keys for it, on the map card (a brush's only until its first stroke).</summary>
    public ToolCard MapCard =>
        IsLandMode ? LandCard
        : !WorldToolsVisible || _usedBrushes.Contains(SelectedTool) ? ToolCard.Empty
        : SelectedTool switch
        {
            EditorTool.Select => ToolCards.Select,
            EditorTool.MultiSelect => ToolCards.MultiSelect,
            EditorTool.CameraPath => ToolCards.CameraPath,
            EditorTool.Ruler => ToolCards.Ruler,
            EditorTool.Raise => ToolCards.RaiseGround,
            EditorTool.Lower => ToolCards.LowerGround,
            EditorTool.Flatten => ToolCards.Flatten,
            EditorTool.Smooth => ToolCards.Smooth,
            EditorTool.Noise => ToolCards.Roughen,
            EditorTool.Erode => ToolCards.Erode,
            EditorTool.Stamp => ToolCards.Stamp,
            EditorTool.MountainRange => ToolCards.MountainRange(CanBuildMountainRange),
            EditorTool.Biome => ToolCards.Biome,
            EditorTool.Radiation => ToolCards.Radiation,
            EditorTool.Water => ToolCards.Water(SeaLevel),
            EditorTool.Road => ToolCards.Road,
            EditorTool.Bridge => BridgeCard,
            EditorTool.Town => TownCard,
            EditorTool.Prefab => PrefabToolCard,
            EditorTool.Trader => ToolCards.Trader(any: Traders.Count > 0),
            EditorTool.Spawn => ToolCards.Spawn,
            EditorTool.GenerateArea => ToolCards.GenerateArea,
            EditorTool.Features => ToolCards.Features,
            EditorTool.RoadPlan => ToolCards.RoadPlan,
            EditorTool.KeepArea => ToolCards.KeepArea(KeepAreaOutline, SelectedKeepAreaIsBox),
            _ => ToolCard.Empty,
        };

    private ToolCard PrefabToolCard =>
        SelectedGroup is not null ? ToolCards.Group(blocked: GroupPlan?.Blocked is not null)
        : PickingReplacement ? ToolCards.PrefabReplace
        : SelectedPrefabInfo is not null ? ToolCards.PrefabPlace
        : HasPrefabSelection ? ToolCards.PrefabSelected
        : ToolCards.PrefabPick;

    /// <summary>The changing facts under the map card's keys, line by line.</summary>
    public IReadOnlyList<IReadOnlyList<FactRun>> CardFactLines
    {
        get
        {
            if (!WorldToolsVisible) return [];
            if (SelectedGroup is { } group && GroupPlan is { } groupPlan) return ToolCardText.GroupFacts(group.Group, groupPlan);
            if (IsBridgeTool) return BridgeFacts;
            if (IsTownTool) return TownFacts;
            if (IsSelectTool && TunnelFacts.Count > 0) return TunnelFacts;
            // With Select, it has text only while a prefab is dragged.
            string text = IsPrefabTool || IsSelectTool && PlacementText.Length > 0 ? PlacementText : IsCameraPathTool ? CameraPathFacts : ShowSelectionText ? SelectionText : "";
            return text.Length == 0 ? [] : [[new(text)]];
        }
    }

    public string CardFacts => ToolCardText.Plain(CardFactLines);

    /// <summary>One row of tools with no group names.</summary>
    public bool IsCompactRibbon => IsModernTheme || WindowIsShort;

    public double RibbonRowHeight => ToolNamesShown ? 54 : IsCompactRibbon ? 36 : 72;
    public int NavigateColumns => IsCompactRibbon ? NavigateTools.Count : 2;
    public int TerrainColumns => IsCompactRibbon ? TerrainTools.Count : 4;
    public int PaintColumns => IsCompactRibbon ? PaintTools.Count : 2;
    public int BuildColumns => IsCompactRibbon ? BuildTools.Count : 3;

    private static readonly string[] RibbonProperties =
    [
        nameof(IsCompactRibbon), nameof(RibbonRowHeight), nameof(NavigateColumns),
        nameof(TerrainColumns), nameof(PaintColumns), nameof(BuildColumns),
        nameof(ToolNamesShown), nameof(ActionTextShown), nameof(ToolbarIsTight),
    ];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WorldMiniMapVisible))] private bool _showMiniMap = true;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SideBarOuterWidth), nameof(SidePanelVisible), nameof(SideBarVisible))]
    private bool _showSidePanel;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(WorldToolsVisible),
        nameof(WorldMiniMapVisible), nameof(SidePanelVisible), nameof(SideBarVisible), nameof(ShowPrefabCard),
        nameof(ToolPanelVisible), nameof(MessagesPanelVisible))]
    private bool _hasWorld;

    public bool WorldToolsVisible => HasWorld && IsWorldMode;
    public bool ToolPanelVisible => WorldToolsVisible && HasToolPanel;
    public bool WorldMiniMapVisible => WorldToolsVisible && ShowMiniMap;
    public bool SidePanelVisible => HasWorld && (IsLandMode || ShowSidePanel);
    public bool SideBarVisible => HasWorld && (IsModernTheme || SidePanelVisible);

    /// <summary>Whether this run uses the Modern theme.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShownSidePanelWidth), nameof(SideBarOuterWidth), nameof(CompactTownTable), nameof(CompactPrefabFilters), nameof(SideBarVisible))]
    private bool _isModernTheme;

    /// <summary>Whether the side panel (the Modern theme's side bar) is on the right of the map. Each theme saves its own.</summary>
    [ObservableProperty] private bool _sideBarOnRight;

    /// <summary>Whether the tool panel is on the right of the map, in both themes (#773).</summary>
    [ObservableProperty] private bool _toolPanelOnRight;

    /// <summary>
    /// The tool panel's width (DIPs). The longest township name, "Burnt forest village", sets it: the Town tool's picker
    /// shows all of it, also beside the scroll bar (#963).
    /// </summary>
    public const double ToolPanelWidth = 224;

    /// <summary>The Modern theme's activity bar width (DIPs). It stays on screen when the side bar is closed.</summary>
    public const double ActivityBarWidth = 48;

    /// <summary>The Modern theme's activity bar plus, when open, the side bar.</summary>
    public double SideBarOuterWidth => IsLandMode ? ShownSidePanelWidth : ActivityBarWidth + (ShowSidePanel ? ShownSidePanelWidth : 0);

    /// <summary>The open view's name, as the Modern theme's side bar shows it.</summary>
    public string SideBarTitle => SidePanelTab switch
    {
        PlacedTab => "PLACED",
        IssuesTab => "ISSUES",
        WorldTab => "WORLD",
        GenerateTab => "GENERATE",
        HistoryTab => "HISTORY",
        _ => "PREFABS",
    };

    /// <summary>The preferred width (DIPs). Drag the inner edge to change it.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShownSidePanelWidth), nameof(SideBarOuterWidth), nameof(CompactTownTable), nameof(CompactPrefabFilters))]
    private double _preferredSidePanelWidth = SidePanelWidth.Default;

    /// <summary>The width inside the window frame.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShownSidePanelWidth), nameof(SideBarOuterWidth), nameof(CompactTownTable), nameof(CompactPrefabFilters), nameof(LandTitleShown))]
    private double _sidePanelLayoutWidth;

    /// <summary>A narrow window leaves the words "Land mode" out of the toolbar, so Build World fits.</summary>
    public bool LandTitleShown => SidePanelLayoutWidth >= 1120;

    internal double SidePanelAvailableWidth =>
        SidePanelLayoutWidth - (IsLandMode ? 0 : (IsModernTheme ? ActivityBarWidth : 0) + (ToolPanelVisible ? ToolPanelWidth : 0));

    public double ShownSidePanelWidth => SidePanelWidth.Shown(PreferredSidePanelWidth, SidePanelAvailableWidth);

    /// <summary>Use two rows when the three prefab filters would crowd each other.</summary>
    public bool CompactPrefabFilters => ShownSidePanelWidth < 380;

    /// <summary>Show the size under the town name when a separate estimate column would crowd the table.</summary>
    public bool CompactTownTable => ShownSidePanelWidth < 440;

    /// <summary>The Messages panel's width (DIPs), as laid out.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CompactMessagesHeader))] private double _messagesPanelWidth;

    /// <summary>Show only the icons on Copy and Clear when their words would cut off the Messages title.</summary>
    public bool CompactMessagesHeader => MessagesPanelWidth < 370;

    public const int PrefabsTab = 0, PlacedTab = 1, IssuesTab = 2, WorldTab = 3, GenerateTab = 4, HistoryTab = 5;

    /// <summary>The selected side panel tab, from <see cref="PrefabsTab"/> to <see cref="HistoryTab"/>.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SideBarTitle))] private int _sidePanelTab;

    [ObservableProperty] private string _worldSizeText = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusSelectionText))] private string _selectionSizeText = "";
    [ObservableProperty] private string _zoomPercentText = "";

    /// <summary>Shows spawn details on one line in the status bar, or the size for tools that have one.</summary>
    public string StatusSelectionText => ShowSelectionText ? SpawnSelection.Status ?? SelectionSizeText : SelectionSizeText;

    /// <summary>log2 of the map scale (DIPs per metre), for the zoom slider.</summary>
    [ObservableProperty] private double _zoomLog;

    [ObservableProperty] private bool _autosave = true;

    // ---- validation ----------------------------------------------------------

    public System.Collections.ObjectModel.ObservableCollection<MapEditor.Core.Validate.ValidationIssue> Issues { get; } = [];

    /// <summary>The errors in <see cref="Issues"/>, for the Modern theme's status bar.</summary>
    public int ErrorCount => Issues.Count(i => i.Severity == MapEditor.Core.Validate.IssueSeverity.Error);

    /// <summary>The warnings in <see cref="Issues"/>, for the Modern theme's status bar.</summary>
    public int WarningCount => Issues.Count(i => i.Severity == MapEditor.Core.Validate.IssueSeverity.Warning);

    /// <summary>Whether the Modern theme's Issues icon shows a count.</summary>
    public bool HasIssueCount => ErrorCount + WarningCount > 0;

    /// <summary>The count on the Modern theme's Issues icon.</summary>
    public string IssueBadgeText => ErrorCount + WarningCount > 99 ? "99+" : (ErrorCount + WarningCount).ToString();

    /// <summary>Tells the Modern theme's counters that <see cref="Issues"/> changed.</summary>
    public void RefreshIssueCounts()
    {
        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(HasIssueCount));
        OnPropertyChanged(nameof(IssueBadgeText));
    }
    [ObservableProperty] private string _issuesText = "Press Validate (F7) to check the world.";

    /// <summary>Whether a Fix button fixed an issue since the world was opened, so the teleport list has something to show (#59).</summary>
    [ObservableProperty] private bool _hasFixedIssues;

    /// <summary>Formats the cursor readout in the game's own terms (E/W, N/S, metres).</summary>
    public static string FormatPoint(PointInfo p)
    {
        var parts = new List<string> { WorldQuery.FormatGameCoordinates(p.WorldX, p.WorldZ), $"height {p.HeightMetres:0.0} m" };
        if (p.Biome is not null) parts.Add(p.Biome);
        if (p.Road != RoadType.None) parts.Add(LocalizedText.Shared.Get("RoadSurface_" + p.Road));
        if (p.WaterSurface > 0 && p.HeightMetres <= p.WaterSurface + 0.5f) parts.Add($"water {p.WaterSurface - p.HeightMetres:0.0} m deep");
        if (p.Radiation) parts.Add("radiation");
        if (p.Prefab is not null) parts.Add($"{p.Prefab.Name} (rot {p.Prefab.Rotation})");
        return string.Join("  |  ", parts);
    }
}

public sealed record RoadPreset(string Name, RoadType Type, double Width)
{
    public override string ToString() => $"{Name}  ({Width:0.#} m)";
}

/// <summary>A road surface with its name and map colour, as the Road panel lists it.</summary>
public sealed record Swatch(string Label, uint Color, RoadType Road)
{
    public override string ToString() => Label;
}
