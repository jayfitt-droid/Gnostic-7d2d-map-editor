using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;
using MapEditor.Core.Validate;
using static MapEditor.App.Map.Freezables;

namespace MapEditor.App.Map;

/// <summary>
/// Pan/zoom view of a world. Raster layers come from a tiled mip pyramid rendered on background
/// threads; prefabs and spawns are drawn as vectors on top.
/// "Map coordinates" here are metres from the north-west corner: u east, v south.
/// </summary>
public sealed partial class MapView : FrameworkElement
{
    private const double MaxScale = 16; // DIPs per metre
    private const double ZoomStep = 1.25;

    private readonly TileCache _cache = new(768);
    private readonly ConcurrentStack<(TileKey Key, int Epoch)> _queue = new();
    private readonly ConcurrentDictionary<(TileKey Key, int Epoch), byte> _pending = new();
    // Bumped for every tile an edit touches; cached tiles with an older epoch are redrawn.
    private readonly ConcurrentDictionary<(int Level, int X, int Y), int> _epochs = new();
    private volatile HashSet<TileKey> _wanted = [];
    private int _workers;
    private int _generation;
    private int _invalidateQueued;

    private MapRenderer? _renderer;
    private volatile MountainRange.HeightPatch? _mountainRangePreview;
    private IReadOnlyList<TunnelOutline> _mountainRangeTunnels = [];
    private IReadOnlyList<Point>? _mountainRangeTrace;
    private bool _mountainRangeTraceClosed;
    private double _scale = 1;
    private Point _origin; // map coords at the control's top-left
    private bool _needsFit;
    private bool _fitted; // the view has not moved since FitToView
    private (Window Window, Point Position, Size Size)? _viewportBeforeLayout;
    private Point? _dragStart;
    private Point _dragOrigin;
    private bool _toolDrag;
    private DragThreshold _toolDragThreshold;
    private Point? _mouseMap;

    // Prefab outlines are drawn in software (see OverlayRaster); colours are premultiplied BGRA.
    // Every outline gets a dark halo and every footprint a light tint, so they read on any biome colour.
    private static readonly uint PrefabColour = PoiColours.Premultiply(PoiColours.Prefab);
    private static readonly uint PrefabTint = PoiColours.Premultiply(PoiColours.PrefabTint);
    private static readonly uint PartColour = PoiColours.Premultiply(PoiColours.Part);
    private static readonly uint StreetTileColour = PoiColours.Premultiply(PoiColours.StreetTile);
    private static readonly uint StreetTileTint = PoiColours.Premultiply(PoiColours.StreetTileTint);
    private static readonly uint TraderColour = PoiColours.Premultiply(PoiColours.Trader);
    private static readonly uint TraderTint = PoiColours.Premultiply(PoiColours.TraderTint);
    private static readonly uint HaloColour = PoiColours.Premultiply(PoiColours.Halo);
    private static readonly Brush DimBrush = Frozen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)));
    private readonly OverlayRaster _overlay = new();
    private readonly OverlayRaster _townOverlay = new(); // its own bitmap: sharing one would wipe the prefab layer
    private readonly OverlayRaster _searchOverlay = new();
    private static readonly uint SearchColour = OverlayRaster.Premultiply(Color.FromArgb(255, 170, 255, 40));
    private const double SearchMarkMinDips = 10;
    private readonly OverlayRaster _repeatOverlay = new();
    private static readonly uint RepeatColour = OverlayRaster.Premultiply(Color.FromRgb(255, 20, 147));
    private static readonly uint RepeatTint = OverlayRaster.Premultiply(Color.FromArgb(100, 255, 20, 147));
    private static readonly uint PlacingCopyTint = OverlayRaster.Premultiply(Color.FromArgb(190, 255, 20, 147));
    private static readonly uint PlacingCopyRing = OverlayRaster.Premultiply(Colors.White);
    // Small, as a zoomed-out town can have many; the few copies of the POI being placed are larger.
    private const double RepeatMarkMinDips = 6, PlacingCopyMinDips = 14;
    private static readonly uint LotColour = OverlayRaster.Premultiply(Color.FromArgb(150, 120, 200, 255));
    private static readonly Pen HoverPen = Frozen(new Pen(Brushes.White, 2));
    private static readonly Pen SelectedPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(80, 220, 255)), 2.5));
    private static readonly Brush SelectedFill = Frozen(new SolidColorBrush(Color.FromArgb(40, 80, 220, 255)));
    private static readonly Pen GhostPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(120, 255, 140)), 2));
    private static readonly Brush GhostFill = Frozen(new SolidColorBrush(Color.FromArgb(60, 120, 255, 140)));
    private static readonly Pen GhostWarnPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 90, 80)), 2));
    private static readonly Brush GhostWarnFill = Frozen(new SolidColorBrush(Color.FromArgb(60, 255, 90, 80)));
    private static readonly Pen LotPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(120, 200, 255)), 2) { DashStyle = DashStyles.Dash });
    private static readonly Brush SelectedSpawnFill = Frozen(new SolidColorBrush(Color.FromRgb(80, 220, 255)));
    private static readonly Brush HoverFill = Frozen(new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)));
    private static readonly Brush SpawnFill = Frozen(new SolidColorBrush(Color.FromRgb(60, 220, 90)));
    private static readonly Pen SpawnPen = Frozen(new Pen(Brushes.Black, 1));
    private static readonly Pen SpawnFacingPen = Frozen(new Pen(Brushes.White, 2.5) { EndLineCap = PenLineCap.Triangle });
    private static readonly Pen DeadEndPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 191, 64)), 2.5));
    private static readonly Pen DeadEndHaloPen = Frozen(new Pen(Brushes.Black, 5));
    private static readonly Pen EdgeShadowPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), 6));
    private static readonly Pen EdgePen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(120, 128, 128, 128)), 1));
    private static readonly Pen CursorPen = Frozen(new Pen(Brushes.White, 1.5));
    private static readonly Pen CursorShadowPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 3.5));
    // Yellow on a dark halo, so the trace shows on snow as well as on dark ground and water.
    // Round joins, because a traced path has sharp turns and miter joins would make spikes there.
    private static readonly Pen MountainTraceHaloPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), 6)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
    });
    private static readonly Pen MountainTracePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 225, 50)), 3)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
    });

    public MapView()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
        SizeChanged += (_, e) =>
        {
            if (_viewportBeforeLayout is not null) return;
            // A view still showing the whole world refits; otherwise the point in the middle stays in the middle.
            if (_needsFit || _fitted) FitToView();
            else if (e.PreviousSize.Width > 0)
                _origin = new Point(_origin.X + (e.PreviousSize.Width - e.NewSize.Width) / 2 / _scale,
                    _origin.Y + (e.PreviousSize.Height - e.NewSize.Height) / 2 / _scale);
            OnViewChanged();
        };
    }

    public event EventHandler? ViewChanged;

    /// <summary>What shows around the world (the theme's canvas backdrop).</summary>
    public Brush Backdrop
    {
        get => (Brush)GetValue(BackdropProperty);
        set => SetValue(BackdropProperty, value);
    }

    public static readonly DependencyProperty BackdropProperty = DependencyProperty.Register(
        nameof(Backdrop), typeof(Brush), typeof(MapView),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Raised with the map coordinate under the mouse, or null when it leaves.</summary>
    public event EventHandler<Point?>? CursorMoved;

    public MapRenderer? Renderer
    {
        get => _renderer;
        set
        {
            _renderer = value;
            RefreshWorldOverlays();
            ResetTiles();
            _needsFit = true;
            if (ActualWidth > 0) FitToView();
            InvalidateVisual();
        }
    }

    private PrefabLibrary _prefabs = PrefabLibrary.Empty;
    private PrefabDetailCache _detail = new(PrefabLibrary.Empty);
    private List<DeadEnd> _deadEnds = [];

    public PrefabLibrary Prefabs
    {
        get => _prefabs;
        set
        {
            if (ReferenceEquals(_prefabs, value)) return;
            _prefabs = value;
            _detail = new PrefabDetailCache(value);
            _detail.Built += QueueInvalidate;
            RefreshWorldOverlays();
            InvalidateVisual();
        }
    }

    /// <summary>Refreshes overlays after a world or library change, commit, undo or redo.</summary>
    internal void RefreshWorldOverlays()
    {
        _deadEnds = _renderer is { } renderer ? DeadEnds.Find(renderer.World, _prefabs) : [];
        if (ShowDeadEnds) InvalidateVisual();
        InvalidatePrefabLayers();
    }

    internal void InvalidatePrefabLayers()
    {
        InvalidateBuiltTownDistricts();
        _builtTierPois = null;
        _builtTierRows = [];
        _legendDrawing = null;
        if (ShowPoiTiers || ShowRepeatPois) InvalidateVisual();
    }

    private void InvalidateBuiltTownDistricts()
    {
        _builtDistrictTiles = null;
        _builtLegendTiles = [];
        _legendDrawing = null;
        if (ShowTownDistricts) InvalidateVisual();
    }

    private RwgMixer _districtMixer = RwgMixer.Empty;

    internal RwgMixer DistrictMixer
    {
        set
        {
            if (ReferenceEquals(_districtMixer, value)) return;
            _districtMixer = value;
            InvalidateBuiltTownDistricts();
        }
    }

    /// <summary>When true, left-button drags go to <see cref="ToolInput"/>; the right button still pans.</summary>
    public bool ToolActive { get; set; }

    /// <summary>Left-button presses, drags and releases while <see cref="ToolActive"/> is set, in map coordinates.</summary>
    public event EventHandler<ToolInputEventArgs>? ToolInput;
    public event EventHandler<ToolInputEventArgs>? LandToolInput;

    /// <summary>Gives a pending tool action first use of a map gesture.</summary>
    internal Func<ToolInputEventArgs, bool>? PreviewToolInput { get; set; }

    private LandPreview? _landPreview;
    public LandPreview? LandPreview
    {
        get => _landPreview;
        set { _landPreview = value; InvalidateVisual(); }
    }

    private LandOutline? _landOutline;

    /// <summary>The saved drawing in map coordinates, shown over the ground outside Land mode.</summary>
    public LandOutline? LandOutline
    {
        get => _landOutline;
        set { _landOutline = value; InvalidateVisual(); }
    }

    /// <summary>Show the world's 150 m grid over the coast in Land mode.</summary>
    public bool ShowLandGrid
    {
        get => (bool)GetValue(ShowLandGridProperty);
        set => SetValue(ShowLandGridProperty, value);
    }

    public static readonly DependencyProperty ShowLandGridProperty = DependencyProperty.Register(
        nameof(ShowLandGrid), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private void SendToolInput(ToolInputEventArgs e)
    {
        if (LandPreview is not null) LandToolInput?.Invoke(this, e);
        else if (PreviewToolInput?.Invoke(e) != true) ToolInput?.Invoke(this, e);
    }

    private void SendPointerToolInput(ToolPhase phase, Point mapPoint, MouseEventArgs e, int clickCount = 1, bool captureLost = false)
    {
        var windowPoint = e.GetPosition(Window.GetWindow(this));
        if (phase == ToolPhase.Down)
            _toolDragThreshold = new DragThreshold(windowPoint.X, windowPoint.Y,
                SystemParameters.MinimumHorizontalDragDistance, SystemParameters.MinimumVerticalDragDistance);
        else if (!captureLost)
            _toolDragThreshold.Update(windowPoint.X, windowPoint.Y);

        SendToolInput(new ToolInputEventArgs(phase, mapPoint, Keyboard.Modifiers, clickCount)
        {
            DragThresholdPassed = _toolDragThreshold.Passed,
            CaptureLost = captureLost,
        });
    }

    private BrushCursor? _brushCursor;

    /// <summary>Outline drawn under the mouse to show what a tool will affect.</summary>
    public BrushCursor? BrushCursor
    {
        get => _brushCursor;
        set
        {
            _brushCursor = value;
            InvalidateVisual();
        }
    }

    private RoadPreview? _roadPreview;

    /// <summary>
    /// With no tool active (the Select tool), whether a left press at a map point grabs something there: if so it goes
    /// to the tool as a drag.
    /// </summary>
    public Func<Point, bool>? GrabTest { get; set; }

    /// <summary>True while a right drag is panning the map.</summary>
    public bool IsPanning => _dragStart is not null;

    /// <summary>The road being drawn, shown with a rubber band to the mouse.</summary>
    public RoadPreview? RoadPreview
    {
        get => _roadPreview;
        set
        {
            _roadPreview = value;
            InvalidateVisual();
        }
    }

    private Func<Point?, IReadOnlyList<BridgePreview>>? _bridgePreviews;

    /// <summary>The Bridge tool's previews for the mouse at a map point: the bridge being aimed, and the one selected.</summary>
    public Func<Point?, IReadOnlyList<BridgePreview>>? BridgePreviews
    {
        get => _bridgePreviews;
        set
        {
            _bridgePreviews = value;
            InvalidateVisual();
        }
    }

    private Func<Point?, RulerOverlay?>? _rulerOverlay;

    /// <summary>The ruler's measurement, including its live leg at the cursor.</summary>
    public Func<Point?, RulerOverlay?>? RulerOverlay
    {
        get => _rulerOverlay;
        set
        {
            _rulerOverlay = value;
            InvalidateVisual();
        }
    }

    private Func<Point, RoadSnap?>? _roadSnapper;

    /// <summary>Snaps the mouse for the road tool: the rubber band runs to the snapped point, and road ends get a ring.</summary>
    public Func<Point, RoadSnap?>? RoadSnapper
    {
        get => _roadSnapper;
        set
        {
            _roadSnapper = value;
            InvalidateVisual();
        }
    }

    public MapLayers Layers
    {
        get => (MapLayers)GetValue(LayersProperty);
        set => SetValue(LayersProperty, value);
    }

    public static readonly DependencyProperty LayersProperty = DependencyProperty.Register(
        nameof(Layers), typeof(MapLayers), typeof(MapView),
        new FrameworkPropertyMetadata(MapLayers.All, (d, e) =>
        {
            var view = (MapView)d;
            view._layers = (int)(MapLayers)e.NewValue;
            view.ResetTiles();
        }));

    // Copy of Layers that worker threads can read.
    private volatile int _layers = (int)MapLayers.All;

    public bool ShowPrefabs
    {
        get => (bool)GetValue(ShowPrefabsProperty);
        set => SetValue(ShowPrefabsProperty, value);
    }

    public static readonly DependencyProperty ShowPrefabsProperty = DependencyProperty.Register(
        nameof(ShowPrefabs), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Draws prefabs from above (roads, pavements, buildings) once they are big enough on screen.</summary>
    public bool ShowPrefabDetail
    {
        get => (bool)GetValue(ShowPrefabDetailProperty);
        set => SetValue(ShowPrefabDetailProperty, value);
    }

    public static readonly DependencyProperty ShowPrefabDetailProperty = DependencyProperty.Register(
        nameof(ShowPrefabDetail), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Darkens the map under the prefab and spawn overlays so they stand out.</summary>
    public bool DimMap
    {
        get => (bool)GetValue(DimMapProperty);
        set => SetValue(DimMapProperty, value);
    }

    public static readonly DependencyProperty DimMapProperty = DependencyProperty.Register(
        nameof(DimMap), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowSpawns
    {
        get => (bool)GetValue(ShowSpawnsProperty);
        set => SetValue(ShowSpawnsProperty, value);
    }

    public static readonly DependencyProperty ShowSpawnsProperty = DependencyProperty.Register(
        nameof(ShowSpawns), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowWorldGrid
    {
        get => (bool)GetValue(ShowWorldGridProperty);
        set => SetValue(ShowWorldGridProperty, value);
    }

    public static readonly DependencyProperty ShowWorldGridProperty = DependencyProperty.Register(
        nameof(ShowWorldGrid), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowDeadEnds
    {
        get => (bool)GetValue(ShowDeadEndsProperty);
        set => SetValue(ShowDeadEndsProperty, value);
    }

    public static readonly DependencyProperty ShowDeadEndsProperty = DependencyProperty.Register(
        nameof(ShowDeadEnds), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowTownDistricts
    {
        get => (bool)GetValue(ShowTownDistrictsProperty);
        set => SetValue(ShowTownDistrictsProperty, value);
    }

    public static readonly DependencyProperty ShowTownDistrictsProperty = DependencyProperty.Register(
        nameof(ShowTownDistricts), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool ShowPoiTiers
    {
        get => (bool)GetValue(ShowPoiTiersProperty);
        set => SetValue(ShowPoiTiersProperty, value);
    }

    public static readonly DependencyProperty ShowPoiTiersProperty = DependencyProperty.Register(
        nameof(ShowPoiTiers), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Marks every POI that is in the same town more than once (#1055).</summary>
    public bool ShowRepeatPois
    {
        get => (bool)GetValue(ShowRepeatPoisProperty);
        set => SetValue(ShowRepeatPoisProperty, value);
    }

    public static readonly DependencyProperty ShowRepeatPoisProperty = DependencyProperty.Register(
        nameof(ShowRepeatPois), typeof(bool), typeof(MapView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The POIs of the world's towns now.</summary>
    public Func<TownPois>? TownPois { get; set; }

    private PrefabGhost? _prefabGhost;

    private PrefabGhost? _groupGhost;
    public PrefabGhost? GroupGhost
    {
        get => _groupGhost;
        set { _groupGhost = value; InvalidateVisual(); }
    }

    /// <summary>The prefab the Prefabs tool is about to place or drop.</summary>
    public PrefabGhost? PrefabGhost
    {
        get => _prefabGhost;
        set
        {
            _prefabGhost = value;
            InvalidateVisual();
        }
    }

    private Point? _spawnGhost;

    /// <summary>Where the Spawn tool would add a spawn point (map pixels), drawn see-through under the cursor.</summary>
    public Point? SpawnGhost
    {
        get => _spawnGhost;
        set
        {
            if (_spawnGhost == value) return;
            _spawnGhost = value;
            InvalidateVisual();
        }
    }

    private TerrainTileOverlay? _terrainTiles;

    /// <summary>The Generate panel's tile types and area, or null to show none.</summary>
    public TerrainTileOverlay? TerrainTiles
    {
        get => _terrainTiles;
        set
        {
            _terrainTiles = value;
            InvalidateVisual();
        }
    }

    private IReadOnlyList<TownPreview> _townPreviews = [];
    private Dictionary<PrefabInstance, (Rect MapRect, uint Tint, uint Outline)>? _builtDistrictTiles;
    private IReadOnlyList<TownDistrictLegend.BuiltTile> _builtLegendTiles = [];
    private Dictionary<PrefabInstance, (Rect MapRect, uint Tint, uint Outline)>? _builtTierPois;
    private IReadOnlyList<(string Label, int Count, (byte R, byte G, byte B) Colour)> _builtTierRows = [];

    /// <summary>The Generate panel's planned towns, drawn like the Town tool's preview.</summary>
    public IReadOnlyList<TownPreview> TownPreviews
    {
        get => _townPreviews;
        set
        {
            _townPreviews = value;
            _legendDrawing = null;
            InvalidateVisual();
        }
    }

    private TownPreview? _townPreview;

    /// <summary>The Town tool's selection and planned town.</summary>
    public TownPreview? TownPreview
    {
        get => _townPreview;
        set
        {
            _townPreview = value;
            _legendDrawing = null;
            InvalidateVisual();
        }
    }

    private IReadOnlySet<PrefabInstance>? _hiddenPrefabs;

    /// <summary>Prefabs not drawn: one being dragged and what stands on it, so only its ghost under the cursor shows.</summary>
    public IReadOnlySet<PrefabInstance>? HiddenPrefabs
    {
        get => _hiddenPrefabs;
        set
        {
            if (ReferenceEquals(_hiddenPrefabs, value)) return;
            _hiddenPrefabs = value;
            InvalidateVisual();
        }
    }

    private bool Hidden(PrefabInstance p) => _hiddenPrefabs?.Contains(p) == true;

    private PrefabInstance? _selectedPrefab;

    public PrefabInstance? SelectedPrefab
    {
        get => _selectedPrefab;
        set
        {
            _selectedPrefab = value;
            InvalidateVisual();
        }
    }

    private TunnelOwners _tunnels = TunnelOwners.None;

    /// <summary>The project's tunnels. Each is drawn as one road, in place of its pieces.</summary>
    public TunnelOwners Tunnels
    {
        get => _tunnels;
        set
        {
            if (ReferenceEquals(_tunnels, value)) return;
            _tunnels = value;
            InvalidateVisual();
        }
    }

    private PlacedTunnel? _selectedTunnel;

    public PlacedTunnel? SelectedTunnel
    {
        get => _selectedTunnel;
        set
        {
            if (ReferenceEquals(_selectedTunnel, value)) return;
            _selectedTunnel = value;
            InvalidateVisual();
        }
    }

    private SpawnPoint? _selectedSpawn;

    public SpawnPoint? SelectedSpawn
    {
        get => _selectedSpawn;
        set
        {
            _selectedSpawn = value;
            InvalidateVisual();
        }
    }

    private MultiSelectionOverlay? _groupSelection;
    internal MultiSelectionOverlay? GroupSelection
    {
        get => _groupSelection;
        set { _groupSelection = value; InvalidateVisual(); }
    }

    private MultiSelectionOverlay? _multiSelection;

    public MultiSelectionOverlay? MultiSelection
    {
        get => _multiSelection;
        set
        {
            if (_multiSelection is null && value is null) return;
            _multiSelection = value;
            InvalidateVisual();
        }
    }

    private bool _showLots;

    /// <summary>Outlines the POI lots of street tiles, so POIs can be dropped into them.</summary>
    public bool ShowLots
    {
        get => _showLots;
        set
        {
            _showLots = value;
            InvalidateVisual();
        }
    }

    private IReadOnlyList<PrefabInstance> _searchMatches = [];

    /// <summary>The prefabs the Placed search found, marked on the map whether or not the prefab layer shows.</summary>
    public IReadOnlyList<PrefabInstance> SearchMatches
    {
        get => _searchMatches;
        set
        {
            if (_searchMatches.Count == 0 && value.Count == 0) return;
            _searchMatches = value;
            InvalidateVisual();
        }
    }

    private PrefabInstance? _hoverPrefab;

    public PrefabInstance? HoverPrefab
    {
        get => _hoverPrefab;
        set
        {
            if (ReferenceEquals(_hoverPrefab, value)) return;
            _hoverPrefab = value;
            InvalidateVisual();
        }
    }

    /// <summary>DIPs per metre.</summary>
    public double Scale => _scale;

    /// <summary>The part of the map currently on screen, in map coordinates.</summary>
    public Rect VisibleMapRect => new(_origin, new Size(ActualWidth / _scale, ActualHeight / _scale));

    public Point ScreenToMap(Point p) => new(_origin.X + p.X / _scale, _origin.Y + p.Y / _scale);

    public Point MapToScreen(Point m) => new((m.X - _origin.X) * _scale, (m.Y - _origin.Y) * _scale);

    /// <summary>Keeps map points at the same window positions when docked controls change the viewport.</summary>
    internal void PreservePositionOnNextLayout()
    {
        if (_viewportBeforeLayout is not null || _renderer is null || !IsLoaded || Window.GetWindow(this) is not { } window) return;
        _viewportBeforeLayout = (window, TranslatePoint(new Point(), window), RenderSize);
        LayoutUpdated += RestoreViewportPosition;
        InvalidateArrange();
    }

    private void RestoreViewportPosition(object? sender, EventArgs e)
    {
        if (_viewportBeforeLayout is not { } before) return;
        CancelViewportPreservation();
        if (Window.GetWindow(this) != before.Window) return;

        // Layout can move the viewport without resizing it, so measure its offset after arrange.
        var offset = TranslatePoint(new Point(), before.Window) - before.Position;
        if (offset.X == 0 && offset.Y == 0 && RenderSize == before.Size) return;
        _origin += offset / _scale;
        OnViewChanged();
    }

    private void CancelViewportPreservation()
    {
        _viewportBeforeLayout = null;
        LayoutUpdated -= RestoreViewportPosition;
    }

    public void FitToView()
    {
        if (_renderer is null || ActualWidth <= 0 || ActualHeight <= 0) return;
        _needsFit = false;
        int size = _renderer.World.Size;
        SetScale(Math.Min(ActualWidth, ActualHeight) / size * 0.95);
        CenterOn(new Point(size / 2.0, size / 2.0));
        _fitted = true;
    }

    public void CenterOn(Point map)
    {
        CancelViewportPreservation();
        _origin = new Point(map.X - ActualWidth / 2 / _scale, map.Y - ActualHeight / 2 / _scale);
        _fitted = false;
        OnViewChanged();
    }

    /// <summary>Zooms about the middle of the view to <paramref name="scale"/> DIPs per metre (the zoom slider).</summary>
    public void ZoomTo(double scale) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), scale / _scale);

    public void ZoomBy(double factor) => ZoomAt(new Point(ActualWidth / 2, ActualHeight / 2), factor);

    public void ZoomIn() => ZoomBy(ZoomStep);

    public void ZoomOut() => ZoomBy(1 / ZoomStep);

    private double MinScale => _renderer is null ? 0.01 : Math.Min(ActualWidth, ActualHeight) / _renderer.World.Size / 4;

    private void SetScale(double scale)
    {
        _scale = Math.Clamp(scale, Math.Max(MinScale, 1e-4), MaxScale);
        // Show crisp metre-sized pixels when zoomed in, smooth filtering when zoomed out.
        RenderOptions.SetBitmapScalingMode(this, _scale * PixelsPerDip >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
    }

    private void ZoomAt(Point screen, double factor)
    {
        CancelViewportPreservation();
        var anchor = ScreenToMap(screen);
        SetScale(_scale * factor);
        _origin = new Point(anchor.X - screen.X / _scale, anchor.Y - screen.Y / _scale);
        _fitted = false;
        OnViewChanged();
    }

    private void OnViewChanged()
    {
        InvalidateVisual();
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private double PixelsPerDip => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    // ---- input -------------------------------------------------------------

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        ZoomAt(e.GetPosition(this), Math.Pow(ZoomStep, e.Delta / 120.0));
        e.Handled = true;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        Focus();
        // One drag at a time: a second button pressed mid-drag is ignored.
        if (_toolDrag || _dragStart is not null)
        {
            e.Handled = true;
            return;
        }
        var pointer = e.GetPosition(this);
        var map = ScreenToMap(pointer);
        if (e.ChangedButton == MouseButton.Left && _renderer is not null && (ToolActive || GrabTest?.Invoke(map) == true))
        {
            _toolDrag = true;
            _mouseMap = map;
            CaptureMouse();
            SendPointerToolInput(ToolPhase.Down, map, e, e.ClickCount);
            e.Handled = true;
            return;
        }
        // A right drag pans with any tool.
        if (e.ChangedButton == MouseButton.Right)
        {
            _dragStart = pointer;
            _dragOrigin = _origin;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_toolDrag && e.ChangedButton == MouseButton.Left)
        {
            _toolDrag = false;
            SendPointerToolInput(ToolPhase.Up, ScreenToMap(e.GetPosition(this)), e);
            ReleaseMouseCapture();
            return;
        }
        if (_dragStart is not { } start || e.ChangedButton != MouseButton.Right) return;
        _dragStart = null;
        ReleaseMouseCapture();
        Cursor = null;
        e.Handled = true;
        // A right click that hardly moved is a click, not a pan: ask for the map's menu at that point.
        var p = e.GetPosition(this);
        if (_renderer is not null && LandPreview is null
            && Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
            MenuRequested?.Invoke(this, ScreenToMap(p));
    }

    /// <summary>A right click without a drag, at this map point (x east, y down, in cells). The owner shows the map's menu.</summary>
    public event EventHandler<Point>? MenuRequested;

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_dragStart is { } start)
        {
            _origin = new Point(_dragOrigin.X - (p.X - start.X) / _scale, _dragOrigin.Y - (p.Y - start.Y) / _scale);
            _fitted = false;
            OnViewChanged();
        }
        var map = ScreenToMap(p);
        if (_toolDrag) SendPointerToolInput(ToolPhase.Move, map, e);
        _mouseMap = map;
        if (_brushCursor is not null || LandPreview?.Brush is not null || _roadPreview is not null || _roadSnapper is not null || _prefabGhost is not null
            || _bridgePreviews is not null || _rulerOverlay is not null) InvalidateVisual();
        CursorMoved?.Invoke(this, map);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        // Losing capture mid-stroke (for example on alt-tab) still has to finish the stroke.
        if (_toolDrag)
        {
            _toolDrag = false;
            SendPointerToolInput(ToolPhase.Up, _mouseMap ?? default, e, captureLost: true);
        }
        // And a pan, so the next press isn't taken for a second button mid-drag.
        if (_dragStart is not null)
        {
            _dragStart = null;
            Cursor = null;
        }
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _mouseMap = null;
        if (_brushCursor is not null || LandPreview?.Brush is not null || _bridgePreviews is not null || _rulerOverlay is not null) InvalidateVisual();
        CursorMoved?.Invoke(this, null);
    }

    // ---- rendering ---------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Backdrop, null, new Rect(RenderSize));
        if (_renderer is null)
        {
            SetLegendSize(default);
            return;
        }

        // The world sits on the backdrop like a page in Paint: a soft shadow and a thin edge.
        var world = new Rect(MapToScreen(new Point(0, 0)), MapToScreen(new Point(_renderer.World.Size, _renderer.World.Size)));
        dc.DrawRectangle(null, EdgeShadowPen, new Rect(world.X + 2, world.Y + 2, world.Width, world.Height));
        dc.DrawRectangle(null, EdgePen, Rect.Inflate(world, 0.5, 0.5));
        if (LandPreview is { } drawing)
        {
            SetLegendSize(default);
            DrawLand(dc, world, drawing);
            if (_mouseMap is { } mouse && world.Contains(MapToScreen(mouse)))
                DrawBrushCursor(dc, drawing.Brush);
            return;
        }

        double dpi = PixelsPerDip;
        double metresPerDevicePixel = 1 / (_scale * dpi);
        int top = _renderer.Levels - 1;
        int level = Math.Clamp((int)Math.Floor(Math.Log2(Math.Max(metresPerDevicePixel, 1))), 0, top);
        int gen = _generation;

        var visible = VisibleMapRect;
        var wanted = new HashSet<TileKey>();
        var topKey = new TileKey(top, 0, 0, gen);
        wanted.Add(topKey);

        int tileMetres = MapRenderer.TileSize << level;
        int across = _renderer.TilesAcross(level);
        int tx0 = Math.Max(0, (int)Math.Floor(visible.Left / tileMetres));
        int ty0 = Math.Max(0, (int)Math.Floor(visible.Top / tileMetres));
        int tx1 = Math.Min(across - 1, (int)Math.Floor(visible.Right / tileMetres));
        int ty1 = Math.Min(across - 1, (int)Math.Floor(visible.Bottom / tileMetres));

        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
                wanted.Add(new TileKey(level, tx, ty, gen));
        _wanted = wanted;

        // Request the top tile first so there is always something to fall back to.
        if (!_cache.TryGet(topKey, out _, out int topEpoch) || topEpoch != Epoch(topKey)) Request(topKey);
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
            {
                var key = new TileKey(level, tx, ty, gen);
                var rect = TileRect(level, tx, ty, dpi);
                if (_cache.TryGet(key, out var bitmap, out int epoch))
                {
                    // A stale tile is still drawn until its replacement is ready, so edits do not flicker.
                    dc.DrawImage(bitmap, rect);
                    if (epoch != Epoch(key)) Request(key);
                    continue;
                }
                Request(key);
                DrawFallback(dc, key, rect, top, dpi);
            }

        if (DimMap) dc.DrawRectangle(DimBrush, null, new Rect(RenderSize));
        if (ShowWorldGrid) DrawWorldGrid(dc, visible);
        if (ShowTownDistricts && _builtDistrictTiles is null) CacheBuiltTownDistricts(_renderer.World);
        if (ShowPoiTiers && _builtTierPois is null) CacheBuiltPoiTiers(_renderer.World);
        if (ShowPrefabs) DrawPrefabs(dc, visible);
        else if (ShowTownDistricts || ShowPoiTiers) DrawPrefabLayers(dc, visible);
        if (ShowSpawns) DrawSpawns(dc, visible);
        if (ShowDeadEnds) DrawDeadEnds(dc, visible);
        DrawRepeatPois(dc, visible);
        DrawSearchMatches(dc, visible);
        DrawKeepAreas(dc, visible);
        DrawTerrainTiles(dc);
        DrawTownPreview(dc);
        DrawPrefabLegends(dc);
        DrawRoadPlan(dc);
        DrawTunnels(dc, visible, _mountainRangeTunnels, null);
        if (_mountainRangeTrace is { Count: > 1 } trace)
        {
            var path = TraceGeometry(trace, _mountainRangeTraceClosed);
            dc.DrawGeometry(null, MountainTraceHaloPen, path);
            dc.DrawGeometry(null, MountainTracePen, path);
        }
        DrawPrefabGhost(dc);
        DrawCopiesLabel(dc);
        DrawSpawnGhost(dc);
        DrawRoadPreview(dc);
        DrawBridgePreviews(dc);
        DrawMultiSelection(dc, visible, _groupSelection);
        DrawMultiSelection(dc, visible, _multiSelection);
        DrawBrushCursor(dc, _brushCursor);
        DrawRuler(dc);
        DrawCameraPath(dc);
        if (LandOutline is { } outline)
        {
            foreach (var (bounds, cutsWater) in outline.Boxes)
                dc.DrawRectangle(null, cutsWater ? WaterBoxPen : LandBoxPen, new Rect(MapToScreen(bounds.TopLeft), MapToScreen(bounds.BottomRight)));
            foreach (var stroke in outline.Strokes)
            {
                var pen = stroke.CutsWater ? WaterBoxPen : LandBoxPen;
                if (stroke.Points.Count == 1)
                    dc.DrawEllipse(pen.Brush, null, MapToScreen(stroke.Points[0]), 1.5, 1.5);
                else
                    dc.DrawGeometry(null, pen, TraceGeometry(stroke.Points, stroke.Closed));
            }
        }
    }

    private static readonly Brush LandSea = Frozen(new SolidColorBrush(Color.FromRgb((byte)(CoastColours.DeepWater >> 16),
        (byte)((CoastColours.DeepWater >> 8) & 0xFF), (byte)(CoastColours.DeepWater & 0xFF))));
    private static readonly Pen LandBoxPen = DashedBoxPen(Brushes.PaleGreen, 1.15, 6, 4);
    private static readonly Pen WaterBoxPen = DashedBoxPen(Brushes.LightSkyBlue, 1.35, 2, 4);
    private static readonly Pen SelectedLandBoxPen = Frozen(new Pen(Brushes.White, 1.5));
    private static readonly Pen LandHandlePen = Frozen(new Pen(CursorShadowPen.Brush, 1));
    private static readonly Pen LandTraceClosurePen = DashedBoxPen(LandBoxPen.Brush, 1, 4, 3);
    private static readonly Pen WaterTraceClosurePen = DashedBoxPen(WaterBoxPen.Brush, 1, 4, 3);

    private static Pen DashedBoxPen(Brush brush, double width, double dash, double gap) =>
        Frozen(new Pen(brush, width) { DashCap = PenLineCap.Flat, DashStyle = new DashStyle([dash / width, gap / width], 0) });

    private void DrawLand(DrawingContext dc, Rect world, LandPreview drawing)
    {
        if (drawing.Coast is { } coast) dc.DrawImage(coast, world);
        else dc.DrawRectangle(LandSea, null, world);

        if (drawing.Picture is { } picture)
        {
            var bounds = new Rect(MapToScreen(picture.Bounds.TopLeft), MapToScreen(picture.Bounds.BottomRight));
            var image = new DrawingGroup { Opacity = picture.Opacity };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            image.Children.Add(new ImageDrawing(picture.Image, bounds));
            dc.DrawDrawing(image);
            if (picture.Selected) DrawLandSelection(dc, bounds, cornersOnly: true);
        }

        if (drawing.PictureTrace is { } pictureTrace)
        {
            var clip = new Rect(MapToScreen(pictureTrace.PictureBounds.TopLeft), MapToScreen(pictureTrace.PictureBounds.BottomRight));
            var image = new DrawingGroup { ClipGeometry = new RectangleGeometry(clip) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.NearestNeighbor);
            image.Children.Add(new ImageDrawing(pictureTrace.Image, world));
            dc.DrawDrawing(image);
        }

        if (ShowLandGrid)
        {
            dc.PushClip(new RectangleGeometry(world));
            DrawWorldGrid(dc, VisibleMapRect, landPreview: true);
            dc.Pop();
        }

        Rect? selection = null;
        for (int i = 0; i < drawing.Boxes.Count; i++)
        {
            var (bounds, cutsWater) = drawing.Boxes[i];
            var rect = new Rect(MapToScreen(bounds.TopLeft), MapToScreen(bounds.BottomRight));
            if (drawing.Selected == i) selection = rect;
            else dc.DrawRectangle(null, cutsWater ? WaterBoxPen : LandBoxPen, rect);
        }
        if (drawing.Trace is { Points.Count: > 1 } trace)
        {
            var path = TraceGeometry(trace.Points, closed: false);
            dc.DrawLine(trace.CutsWater ? WaterTraceClosurePen : LandTraceClosurePen,
                MapToScreen(trace.Points[^1]), MapToScreen(trace.Points[0]));
            dc.DrawGeometry(null, CursorShadowPen, path);
            dc.DrawGeometry(null, SelectedLandBoxPen, path);
        }
        // Draw the selection over all other boxes so their outlines cannot cover its handles.
        if (selection is { } box) DrawLandSelection(dc, box);
    }

    private static void DrawLandSelection(DrawingContext dc, Rect box, bool cornersOnly = false)
    {
        if (!cornersOnly) dc.DrawRectangle(null, CursorShadowPen, box);
        dc.DrawRectangle(null, SelectedLandBoxPen, box);
        DrawResizeHandles(dc, box, cornersOnly);
    }

    private static void DrawResizeHandles(DrawingContext dc, Rect box, bool cornersOnly = false)
    {
        if (box.Width > 0 && box.Height > 0)
            foreach (var handle in LandPreview.ResizeHandles(box, cornersOnly))
            {
                bool corner = (handle.X == box.Left || handle.X == box.Right) && (handle.Y == box.Top || handle.Y == box.Bottom);
                double size = corner ? 7 : 5;
                dc.DrawRectangle(Brushes.White, LandHandlePen, new Rect(handle.X - size / 2, handle.Y - size / 2, size, size));
            }
    }

    private StreamGeometry TraceGeometry(IReadOnlyList<Point> points, bool closed)
    {
        var path = new StreamGeometry();
        using var context = path.Open();
        context.BeginFigure(MapToScreen(points[0]), isFilled: false, isClosed: closed);
        context.PolyLineTo(points.Skip(1).Select(MapToScreen).ToArray(), isStroked: true, isSmoothJoin: true);
        return path;
    }

    private void DrawRoadPreview(DrawingContext dc)
    {
        var snap = _mouseMap is { } mouse && _roadSnapper is { } snapper ? snapper(mouse) : null;
        if (_roadPreview is not { MapPoints.Count: > 0 } road)
        {
            if (snap is { OnEnd: true }) DrawRoadEndMark(dc, MapToScreen(snap.MapPoint));
            return;
        }
        var points = road.MapPoints.Select(MapToScreen).ToList();
        if (_mouseMap is { } m) points.Add(MapToScreen(snap?.MapPoint ?? m));

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(points[0], false, false);
            g.PolyLineTo(points.Skip(1).ToList(), true, true);
        }
        geometry.Freeze();
        var surface = new Pen(road.Asphalt ? RoadAsphaltBrush : RoadGravelBrush, Math.Max(3, road.WidthMetres * _scale))
        {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        };
        dc.DrawGeometry(null, surface, geometry);
        dc.DrawGeometry(null, CursorPen, geometry);
        foreach (var p in points.Take(road.MapPoints.Count))
            dc.DrawEllipse(Brushes.White, CursorShadowPen, p, 3, 3);
        if (snap is { OnEnd: true }) DrawRoadEndMark(dc, points[^1]);
    }

    private static readonly Brush BridgeDeckBrush = Frozen(new SolidColorBrush(Color.FromArgb(120, 120, 190, 255)));
    private static readonly Brush BridgePlannedBrush = Frozen(new SolidColorBrush(Color.FromArgb(150, 120, 255, 160)));
    private static readonly Brush BridgeGhostBrush = Frozen(new SolidColorBrush(Color.FromArgb(90, 255, 220, 120)));
    private static readonly Brush BridgeLabelBackground = Frozen(new SolidColorBrush(Color.FromArgb(200, 20, 20, 24)));
    private static readonly Pen DeckEndPen = Frozen(new Pen(Brushes.White, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
    private static readonly Pen DeckEndShadowPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), 5.5)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
    });
    private static readonly Brush RampBrush = Frozen(new SolidColorBrush(Color.FromArgb(35, 255, 255, 255)));
    private static readonly Pen RampPen = Frozen(new Pen(Brushes.White, 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Brush RampWarnBrush = Frozen(new SolidColorBrush(Color.FromArgb(70, 255, 150, 40)));
    private static readonly Pen RampWarnPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 150, 40)), 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Pen BridgeJointPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(200, 20, 20, 24)), 1));

    /// <summary>The bridge being aimed, planned, selected or dragged: the deck's footprint split into its 9 m pieces, with a label.</summary>
    private void DrawBridgePreviews(DrawingContext dc)
    {
        if (_bridgePreviews is not { } source) return;
        foreach (var bridge in source(_mouseMap))
        {
            // The ramps first, so the deck sits on top where they meet (#43).
            foreach (var ramp in bridge.Ramps)
            {
                var r = new Rect(MapToScreen(ramp.MapRect.TopLeft), MapToScreen(ramp.MapRect.BottomRight));
                dc.DrawRectangle(ramp.Warning ? RampWarnBrush : RampBrush, null, r);
                dc.DrawRectangle(null, CursorShadowPen, r);
                var pen = bridge.Kind == BridgePreviewKind.Selected ? CursorPen : ramp.Warning ? RampWarnPen : RampPen;
                dc.DrawRectangle(null, pen, r);
            }
            var box = new Rect(MapToScreen(bridge.MapRect.TopLeft), MapToScreen(bridge.MapRect.BottomRight));
            var fill = bridge.Kind switch
            {
                BridgePreviewKind.Planned => BridgePlannedBrush,
                BridgePreviewKind.Dragging => BridgeGhostBrush,
                _ => BridgeDeckBrush,
            };
            dc.DrawRectangle(fill, null, box);
            // The joints between pieces.
            for (int i = 1; i < bridge.Pieces; i++)
            {
                double f = i / (double)bridge.Pieces;
                if (bridge.AlongZ) dc.DrawLine(BridgeJointPen, new Point(box.Left, box.Top + box.Height * f), new Point(box.Right, box.Top + box.Height * f));
                else dc.DrawLine(BridgeJointPen, new Point(box.Left + box.Width * f, box.Top), new Point(box.Left + box.Width * f, box.Bottom));
            }
            dc.DrawRectangle(null, CursorShadowPen, box);
            dc.DrawRectangle(null, CursorPen, box);
            // A bar across each deck end, a little wider than the deck, so it's plain where the deck stops and a ramp starts.
            if (bridge.Ramps.Count > 0)
            {
                const double Over = 4;
                if (bridge.AlongZ)
                    foreach (double y in new[] { box.Top, box.Bottom })
                    {
                        dc.DrawLine(DeckEndShadowPen, new Point(box.Left - Over, y), new Point(box.Right + Over, y));
                        dc.DrawLine(DeckEndPen, new Point(box.Left - Over, y), new Point(box.Right + Over, y));
                    }
                else
                    foreach (double x in new[] { box.Left, box.Right })
                    {
                        dc.DrawLine(DeckEndShadowPen, new Point(x, box.Top - Over), new Point(x, box.Bottom + Over));
                        dc.DrawLine(DeckEndPen, new Point(x, box.Top - Over), new Point(x, box.Bottom + Over));
                    }
            }
            if (bridge.Label.Length == 0) continue;
            var text = new FormattedText(bridge.Label, System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, PixelsPerDip);
            // Beside the deck, clear of the ramps: right of a north-south bridge, level with its middle; below an east-west one.
            var at = bridge.AlongZ
                ? new Point(box.Right + 12, box.Top + (box.Height - text.Height) / 2)
                : new Point(box.Left + (box.Width - text.Width) / 2, box.Bottom + 10);
            dc.DrawRoundedRectangle(BridgeLabelBackground, null, new Rect(at.X - 4, at.Y - 2, text.Width + 8, text.Height + 4), 3, 3);
            dc.DrawText(text, at);
        }
    }

    private static readonly Pen RulerLivePen = Frozen(new Pen(Brushes.White, 1.5) { DashStyle = DashStyles.Dash });

    /// <summary>Draws the ruler in screen space so its strokes, markers and labels stay the same size at any zoom.</summary>
    private void DrawRuler(DrawingContext dc)
    {
        if (_rulerOverlay is not { } source) return;
        Point? pointer = _mouseMap is null ? null : ScreenToMap(Mouse.GetPosition(this));
        if (source(pointer) is not { } ruler) return;

        var points = ruler.MapPoints.Select(MapToScreen).ToArray();
        for (int i = 1; i < points.Length; i++)
        {
            bool live = ruler.LastLegIsLive && i == points.Length - 1;
            dc.DrawLine(CursorShadowPen, points[i - 1], points[i]);
            dc.DrawLine(live ? RulerLivePen : CursorPen, points[i - 1], points[i]);
        }
        for (int i = 0; i < points.Length; i++)
        {
            bool live = ruler.LastLegIsLive && i == points.Length - 1;
            dc.DrawEllipse(live ? null : Brushes.White, CursorShadowPen, points[i], 3.5, 3.5);
            if (live) dc.DrawEllipse(null, CursorPen, points[i], 3.5, 3.5);
        }

        var viewport = new Rect(RenderSize);
        var used = new List<Rect>();
        DrawPointerLabel(dc, $"Total {ruler.Measurement.TotalLengthMetres:0.0} m", points[^1] + new Vector(0, 10), viewport, used);
        for (int i = 0; i < ruler.Measurement.Legs.Count; i++)
        {
            var from = points[i];
            var to = points[i + 1];
            var bounds = new Rect(from, to);
            bounds.Intersect(viewport);
            if (bounds.IsEmpty) continue;
            // Centre on the visible bounds so the label stays close when an end is off screen.
            var at = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2 - 26);
            var leg = ruler.Measurement.Legs[i];
            DrawPointerLabel(dc, $"{leg.LengthMetres:0.0} m  /  {leg.HeightDifferenceMetres:+0.0;-0.0;0.0} m  /  {leg.SlopePercent:+0.0;-0.0;0.0}%",
                at, viewport, used);
        }
    }

    private void DrawPointerLabel(DrawingContext dc, string label, Point at, Rect viewport, List<Rect> used)
    {
        var text = new FormattedText(label, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, Brushes.White, PixelsPerDip);
        double width = text.Width + 8, height = text.Height + 4;
        double bottom = Math.Max(0, viewport.Height - height);
        var box = new Rect(Math.Clamp(at.X - width / 2, 0, Math.Max(0, viewport.Width - width)),
            Math.Clamp(at.Y, 0, bottom), width, height);

        // Short legs can share the same screen space when zoomed out. Move their labels apart in screen units.
        if (used.Any(box.IntersectsWith))
        {
            double step = height + 3;
            for (double offset = step; offset <= viewport.Height; offset += step)
            {
                var shifted = box;
                shifted.Y -= offset;
                if (shifted.Y >= 0 && !used.Any(shifted.IntersectsWith))
                {
                    box = shifted;
                    break;
                }
                shifted.Y = box.Y + offset;
                if (shifted.Y <= bottom && !used.Any(shifted.IntersectsWith))
                {
                    box = shifted;
                    break;
                }
            }
        }

        used.Add(box);
        dc.DrawRoundedRectangle(BridgeLabelBackground, null, box, 3, 3);
        dc.DrawText(text, new Point(box.X + 4, box.Y + 2));
    }

    /// <summary>A ring on the road end the next click would snap to.</summary>
    private static void DrawRoadEndMark(DrawingContext dc, Point at)
    {
        dc.DrawEllipse(null, CursorShadowPen, at, 8, 8);
        dc.DrawEllipse(null, CursorPen, at, 8, 8);
        dc.DrawEllipse(Brushes.White, CursorShadowPen, at, 3, 3);
    }

    private static readonly uint TownPoiColour = OverlayRaster.Premultiply(Color.FromArgb(255, 255, 200, 90));
    private static readonly uint TownRemovedColour = OverlayRaster.Premultiply(Color.FromArgb(255, 255, 70, 60));
    private static readonly uint TownRemovedTint = OverlayRaster.Premultiply(Color.FromArgb(70, 255, 70, 60));
    private static readonly Pen TownSelectionPen = Frozen(new Pen(Brushes.White, 1.5) { DashStyle = DashStyles.Dash });
    private static readonly Pen TownStreetPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(220, 30, 30, 34)), 3));
    private static readonly Pen TownRoadPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(120, 255, 140)), 3)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
    });

    /// <summary>
    /// The planned town: tiles tinted by district with their streets, POIs (traders in magenta), prefabs it
    /// replaces in red, link roads in green, POIs that stay too close in a red outline, and the dragged selection.
    /// </summary>
    private void DrawTownPreview(DrawingContext dc)
    {
        var towns = _townPreview is { } one ? _townPreviews.Append(one).ToList() : _townPreviews;
        if (towns.Count == 0) return;
        var visible = VisibleMapRect;
        towns = [.. towns.Where(t => t.Selection.IntersectsWith(visible) || t.Tiles.Any(x => x.MapRect.IntersectsWith(visible))
            || t.Groups.Any(x => x.MapRect.IntersectsWith(visible)) || t.TooClose.Any(x => x.IntersectsWith(visible)) || t.Drag is not null)];
        // One overlay for every town, so many planned towns cost one image.
        _townOverlay.Begin(ActualWidth, ActualHeight, PixelsPerDip);
        foreach (var town in towns) FillTown(town);
        _townOverlay.End(dc, RenderSize);
        foreach (var town in towns) DrawTownLines(dc, town);
    }

    private void CacheBuiltTownDistricts(World world)
    {
        var tiles = TownDistrictLegend.BuiltTiles(world, _prefabs, _districtMixer);
        _builtDistrictTiles = new(tiles.Count);
        foreach (var tile in tiles)
        {
            var r = tile.Footprint;
            var rect = new Rect(r.X0, world.Size - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0);
            var (red, green, blue) = tile.Colour;
            var colour = Color.FromRgb(red, green, blue);
            _builtDistrictTiles[tile.Prefab] = (rect, OverlayRaster.Premultiply(FootprintTint(colour)),
                OverlayRaster.Premultiply(colour));
        }
        _builtLegendTiles = tiles;
        _legendDrawing = null;
    }

    private void CacheBuiltPoiTiers(World world)
    {
        var pois = PoiTierLegend.BuiltPois(world, _prefabs);
        _builtTierPois = new(pois.Count, ReferenceEqualityComparer.Instance);
        foreach (var poi in pois)
        {
            var (red, green, blue) = poi.Colour;
            var colour = Color.FromRgb(red, green, blue);
            _builtTierPois[poi.Prefab] = (PrefabMapRect(poi.Prefab, world.Size / 2),
                OverlayRaster.Premultiply(FootprintTint(colour)), OverlayRaster.Premultiply(colour));
        }
        _builtTierRows = PoiTierLegend.BuiltRows(pois);
        _legendDrawing = null;
    }

    private void DrawPrefabLayers(DrawingContext dc, Rect visible)
    {
        var districts = ShowTownDistricts ? _builtDistrictTiles : null;
        var pois = ShowPoiTiers ? _builtTierPois : null;
        if (districts is not { Count: > 0 } && pois is not { Count: > 0 }) return;
        _overlay.Begin(ActualWidth, ActualHeight, PixelsPerDip);
        if (districts is not null) DrawFootprints(districts, visible);
        if (pois is not null) DrawFootprints(pois, visible);
        _overlay.End(dc, RenderSize);
    }

    private void DrawFootprints(Dictionary<PrefabInstance, (Rect MapRect, uint Tint, uint Outline)> footprints, Rect visible)
    {
        foreach (var (prefab, footprint) in footprints)
        {
            if (Hidden(prefab) || !footprint.MapRect.IntersectsWith(visible)) continue;
            var screen = new Rect(MapToScreen(footprint.MapRect.TopLeft), MapToScreen(footprint.MapRect.BottomRight));
            _overlay.Fill(screen, footprint.Tint);
            _overlay.Outline(screen, footprint.Outline, HaloColour);
        }
    }

    private static Color FootprintTint(Color colour) => Color.FromArgb(FootprintTintAlpha, colour.R, colour.G, colour.B);

    private DrawingGroup? _legendDrawing;
    private (bool Districts, bool Tiers, double Width, double Dpi) _legendLayout;
    private Size _drawnLegendSize;

    private void DrawPrefabLegends(DrawingContext dc)
    {
        var layout = (ShowTownDistricts, ShowPoiTiers, RenderSize.Width, PixelsPerDip);
        if (_legendDrawing is null || _legendLayout != layout)
        {
            _legendLayout = layout;
            _legendDrawing = BuildPrefabLegends(layout.Width, layout.PixelsPerDip, out _drawnLegendSize);
        }
        dc.DrawDrawing(_legendDrawing);
        SetLegendSize(_drawnLegendSize);
    }

    private DrawingGroup BuildPrefabLegends(double viewWidth, double dpi, out Size size)
    {
        static (string Name, (byte R, byte G, byte B) Colour) District(TownTilePreview tile) =>
            (tile.DistrictName, (tile.Colour.R, tile.Colour.G, tile.Colour.B));

        // Use every planned tile so the cards stay the same while panning or zooming.
        var active = _townPreview?.Tiles ?? [];
        var planned = _townPreviews.SelectMany(town => town.Tiles).Concat(active).Select(District);
        var built = ShowTownDistricts ? _builtLegendTiles : [];
        var districts = TownDistrictLegend.MergeRows(planned, built);
        var counts = TownDistrictLegend.Counts(TownDistrictLegend.Rows(active.Select(District)), districts);
        var districtCard = MeasureLegend("Districts", Icons.Map, districts.Select(row =>
            (row.Label, row.Colour, counts.TryGetValue(row, out int count) ? (int?)count : null)), dpi);
        var tierCard = ShowPoiTiers ? MeasureLegend("POI tiers", Icons.Layers, _builtTierRows.Select(row =>
            (row.Label, row.Colour, (int?)row.Count)), dpi, showBars: true) : null;

        double width = Math.Max(districtCard?.Width ?? 0, tierCard?.Width ?? 0);
        double left = Math.Max(LegendMargin, viewWidth - LegendMargin - width);
        double top = LegendMargin;
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            if (districtCard is not null)
                top = DrawLegend(dc, districtCard, left, top, width) + LegendMargin;
            if (tierCard is not null)
                top = DrawLegend(dc, tierCard, left, top, width) + LegendMargin;
        }
        size = new Size(width, width > 0 ? top - LegendMargin : 0);
        return Frozen(drawing);
    }

    /// <summary>
    /// The widest legend's width and the legends' bottom edge, both 0 without one. The legends are at the top right,
    /// and the map card keeps clear of them (#773).
    /// </summary>
    public Size LegendSize { get; private set; }

    public event Action? LegendSizeChanged;

    private void SetLegendSize(Size size)
    {
        if (size == LegendSize) return;
        LegendSize = size;
        LegendSizeChanged?.Invoke();
    }

    private sealed record LegendRow(FormattedText Label, Brush Fill, FormattedText? Count, double BarFraction);
    private sealed record LegendCard(Geometry Icon, FormattedText Title, FormattedText? Total, LegendRow[] Rows,
        double Width, double RowHeight, double LabelWidth, double CountWidth);

    private static LegendCard? MeasureLegend(string title, Geometry icon,
        IEnumerable<(string Label, (byte R, byte G, byte B) Colour, int? Count)> entries, double dpi,
        bool showBars = false)
    {
        var data = entries.ToArray();
        if (data.Length == 0) return null;
        FormattedText Text(string label, Typeface typeface, double size, Brush brush) =>
            new(label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, size, brush, dpi);

        var heading = Text(title, LegendTitleTypeface, 16, Brushes.White);
        var total = showBars ? Text($"{data.Sum(row => row.Count):N0} total", LegendTypeface, 13, LegendMuted) : null;
        int max = showBars ? data.Max(row => row.Count) ?? 0 : 0;
        var rows = data.Select(row => new LegendRow(Text(row.Label, LegendTypeface, 14, Brushes.White),
            Frozen(new SolidColorBrush(Color.FromRgb(row.Colour.R, row.Colour.G, row.Colour.B))),
            row.Count is { } count ? Text(count.ToString("N0"), LegendCountTypeface, 14, Brushes.White) : null,
            max > 0 ? row.Count.GetValueOrDefault() / (double)max : 0)).ToArray();
        double labelWidth = rows.Max(row => row.Label.Width);
        double countWidth = rows.Max(row => row.Count?.Width ?? 0);
        double rowHeight = rows.Max(row => Math.Max(row.Label.Height, row.Count?.Height ?? 0)) + 7;
        double headerWidth = LegendIconSize + LegendGap + heading.Width + LegendColumnGap +
            (total?.Width ?? LegendArtworkClip.Rect.Width);
        double rowWidth = LegendSwatchSize + LegendGap + labelWidth +
            (countWidth > 0 ? LegendColumnGap + countWidth : 0) + (showBars ? 88 + LegendColumnGap : 0);
        double width = Math.Ceiling(2 * LegendPadding + Math.Max(headerWidth, rowWidth));
        return new LegendCard(icon, heading, total, rows, width, rowHeight, labelWidth, countWidth);
    }

    private static double DrawLegend(DrawingContext dc, LegendCard card, double left, double top, double width)
    {
        double right = left + width;
        double x = left + LegendPadding;
        double headerBottom = top + LegendHeaderHeight;
        double bottom = headerBottom + 12 + card.Rows.Length * card.RowHeight;
        dc.DrawRoundedRectangle(LegendBackground, LegendBorder, new Rect(left, top, width, bottom - top), 8, 8);
        if (card.Total is null)
        {
            dc.PushTransform(Frozen(new TranslateTransform(right - LegendPadding - LegendArtworkClip.Rect.Width, top + 4)));
            dc.PushClip(LegendArtworkClip);
            dc.DrawGeometry(LegendArtworkFill, null, ToolHeaderArtwork.Dots);
            dc.Pop();
            dc.Pop();
        }
        dc.PushTransform(Frozen(new TranslateTransform(x, top + (LegendHeaderHeight - LegendIconSize) / 2)));
        dc.DrawGeometry(null, LegendIconPen, card.Icon);
        dc.Pop();
        dc.DrawText(card.Title, new Point(x + LegendIconSize + LegendGap, top + (LegendHeaderHeight - card.Title.Height) / 2));
        if (card.Total is { } total)
            dc.DrawText(total, new Point(right - LegendPadding - total.Width, top + (LegendHeaderHeight - total.Height) / 2));
        dc.DrawLine(LegendBorder, new Point(left + 1, headerBottom), new Point(right - 1, headerBottom));

        double labelX = x + LegendSwatchSize + LegendGap;
        double countRight = right - LegendPadding;
        double barX = labelX + card.LabelWidth + LegendColumnGap;
        double barWidth = countRight - card.CountWidth - LegendColumnGap - barX;
        double middle = headerBottom + 6 + card.RowHeight / 2;
        foreach (var row in card.Rows)
        {
            dc.DrawRoundedRectangle(row.Fill, null, new Rect(x, middle - LegendSwatchSize / 2, LegendSwatchSize, LegendSwatchSize), 3, 3);
            dc.DrawText(row.Label, new Point(labelX, middle - row.Label.Height / 2));
            if (card.Total is not null)
            {
                dc.DrawRoundedRectangle(LegendTrack, null, new Rect(barX, middle - 3, barWidth, 6), 3, 3);
                if (row.BarFraction > 0)
                    dc.DrawRoundedRectangle(row.Fill, null, new Rect(barX, middle - 3, barWidth * row.BarFraction, 6), 3, 3);
            }
            if (row.Count is { } count)
                dc.DrawText(count, new Point(countRight - count.Width, middle - count.Height / 2));
            middle += card.RowHeight;
        }
        return bottom;
    }

    private const double LegendMargin = 12, LegendPadding = 12, LegendHeaderHeight = 40, LegendIconSize = 24;
    private const double LegendSwatchSize = 14, LegendGap = 8, LegendColumnGap = 12;
    private const byte FootprintTintAlpha = 105;
    private static readonly Typeface LegendTypeface = new("Segoe UI");
    private static readonly Typeface LegendTitleTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface LegendCountTypeface = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush LegendBackground = Frozen(new SolidColorBrush(Color.FromArgb(248, 24, 25, 30)));
    private static readonly Brush LegendMuted = Frozen(new SolidColorBrush(Color.FromRgb(175, 179, 190)));
    private static readonly Brush LegendTrack = Frozen(new SolidColorBrush(Color.FromRgb(54, 56, 64)));
    private static readonly Brush LegendArtworkFill = Frozen(new SolidColorBrush(Color.FromArgb(78, 145, 177, 223)));
    private static readonly RectangleGeometry LegendArtworkClip = Frozen(new RectangleGeometry(new Rect(0, 0, 84, 32)));
    private static readonly Pen LegendBorder = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(62, 65, 75))), 1));
    private static readonly Pen LegendIconPen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromRgb(97, 177, 255))), 1.5)
    {
        StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
    });

    private void FillTown(TownPreview town)
    {
        Rect Screen(Rect map) => new(MapToScreen(map.TopLeft), MapToScreen(map.BottomRight));
        foreach (var r in town.Removed)
        {
            _townOverlay.Fill(Screen(r), TownRemovedTint);
            _townOverlay.Outline(Screen(r), TownRemovedColour, HaloColour);
        }
        foreach (var t in town.Tiles)
        {
            var c = t.Colour;
            _townOverlay.Fill(Screen(t.MapRect), OverlayRaster.Premultiply(FootprintTint(c)));
            _townOverlay.Outline(Screen(t.MapRect), OverlayRaster.Premultiply(c), HaloColour);
        }
        foreach (var r in town.Pois) _townOverlay.Outline(Screen(r), TownPoiColour, HaloColour);
        foreach (var r in town.Traders)
        {
            _townOverlay.Fill(Screen(r), TraderTint);
            _townOverlay.Outline(Screen(r), TraderColour, HaloColour);
        }
    }

    private void DrawGroupPreview(DrawingContext dc, GroupPreview group)
    {
        var screen = new Rect(MapToScreen(group.MapRect.TopLeft), MapToScreen(group.MapRect.BottomRight));
        double scale = screen.Width / group.MapRect.Width;
        if (group.Picture is { } picture)
        {
            dc.PushOpacity(GhostPictureOpacity);
            dc.DrawImage(picture, screen);
            dc.Pop();
        }
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, screen.X, screen.Y));
        // The transform also scales the pen, so its width is given in map metres.
        var pen = GhostPen.Clone();
        pen.Thickness /= scale;
        dc.DrawGeometry(group.Picture is null ? GhostFill : null, pen, group.Outline);
        dc.Pop();
    }

    private void DrawTownLines(DrawingContext dc, TownPreview town)
    {
        Rect Screen(Rect map) => new(MapToScreen(map.TopLeft), MapToScreen(map.BottomRight));
        foreach (var group in town.Groups) DrawGroupPreview(dc, group);
        // Streets from each tile's middle to its exits, so the layout reads at a glance.
        foreach (var t in town.Tiles)
        {
            var s = Screen(t.MapRect);
            var centre = new Point(s.X + s.Width / 2, s.Y + s.Height / 2);
            if ((t.Exits & 1) != 0) dc.DrawLine(TownStreetPen, centre, new Point(centre.X, s.Top));
            if ((t.Exits & 2) != 0) dc.DrawLine(TownStreetPen, centre, new Point(s.Right, centre.Y));
            if ((t.Exits & 4) != 0) dc.DrawLine(TownStreetPen, centre, new Point(centre.X, s.Bottom));
            if ((t.Exits & 8) != 0) dc.DrawLine(TownStreetPen, centre, new Point(s.Left, centre.Y));
        }
        foreach (var street in town.Streets)
            for (int i = 1; i < street.Count; i++)
                dc.DrawLine(TownStreetPen, MapToScreen(street[i - 1]), MapToScreen(street[i]));
        foreach (var road in town.Roads)
            for (int i = 1; i < road.Count; i++)
                dc.DrawLine(TownRoadPen, MapToScreen(road[i - 1]), MapToScreen(road[i]));
        foreach (var road in town.OffRoads)
            for (int i = 1; i < road.Count; i++)
                dc.DrawLine(TownRoadOffPen, MapToScreen(road[i - 1]), MapToScreen(road[i]));
        // While dragging: the cells the town will take, and the rectangle under the mouse (red if too small).
        foreach (var c in town.Cells) dc.DrawRectangle(TownCellFill, TownCellPen, Screen(c));
        if (town.Drag is { } drag)
        {
            var s = Screen(drag);
            dc.DrawRectangle(town.TooSmall ? TownTooSmallFill : null, town.TooSmall ? TownTooSmallPen : TownDragPen, s);
            if (town.TooSmall)
            {
                var text = new FormattedText("Too small: at least 150 × 150 m", System.Globalization.CultureInfo.CurrentUICulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, PixelsPerDip);
                var at = new Point(s.Left, s.Bottom + 4);
                dc.DrawRoundedRectangle(TownLabelBackground, null, new Rect(at.X - 4, at.Y - 2, text.Width + 8, text.Height + 4), 3, 3);
                dc.DrawText(text, at);
            }
        }
        foreach (var poi in town.TooClose)
        {
            // A small POI still shows when the map is zoomed out.
            var s = Screen(poi);
            s.Inflate(Math.Max(2, (10 - s.Width) / 2), Math.Max(2, (10 - s.Height) / 2));
            dc.DrawRectangle(null, CursorShadowPen, s);
            dc.DrawRectangle(null, TownTooClosePen, s);
        }
        if (town.Selection.Width > 0 && town.Selection.Height > 0)
        {
            var box = Screen(town.Selection);
            dc.DrawRectangle(null, CursorShadowPen, box);
            dc.DrawRectangle(null, TownSelectionPen, box);
            // Grab handles on the corners and the middle of each edge.
            if (town.Handles)
                foreach (var x in new[] { box.Left, box.Left + box.Width / 2, box.Right })
                    foreach (var y in new[] { box.Top, box.Top + box.Height / 2, box.Bottom })
                        if (x != box.Left + box.Width / 2 || y != box.Top + box.Height / 2)
                            dc.DrawRectangle(Brushes.White, CursorShadowPen, new Rect(x - 3.5, y - 3.5, 7, 7));
        }
    }

    private static readonly Pen AreaPen = Frozen(new Pen(Brushes.White, 1.5) { DashStyle = DashStyles.Dash });

    /// <summary>The area to generate as a dashed box.</summary>
    private void DrawTerrainTiles(DrawingContext dc)
    {
        if (_terrainTiles is not { } t) return;
        Rect Screen(Rect map) => new(MapToScreen(map.TopLeft), MapToScreen(map.BottomRight));
        foreach (var box in new[] { t.Area, t.Drag })
        {
            if (box is not { } r) continue;
            var s = Screen(r);
            dc.DrawRectangle(null, CursorShadowPen, s);
            dc.DrawRectangle(null, box == t.Drag ? TownDragPen : AreaPen, s);
        }
    }

    private static readonly Pen TownRoadOffPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 110, 90)), 2)
    {
        DashStyle = DashStyles.Dash,
    });

    private static readonly Brush TownCellFill = Frozen(new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)));
    private static readonly Pen TownCellPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)), 1));
    private static readonly Pen TownDragPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)), 1)
    {
        DashStyle = DashStyles.Dot,
    });
    private static readonly Brush TownTooSmallFill = Frozen(new SolidColorBrush(Color.FromArgb(50, 255, 60, 50)));
    private static readonly Pen TownTooSmallPen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 80, 70)), 2)
    {
        DashStyle = DashStyles.Dash,
    });
    private static readonly Pen TownTooClosePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 80, 70)), 2));
    private static readonly Brush TownLabelBackground = Frozen(new SolidColorBrush(Color.FromArgb(200, 120, 20, 20)));

    private static readonly Brush RoadAsphaltBrush = Frozen(new SolidColorBrush(Color.FromArgb(150, 40, 40, 46)));
    private static readonly Brush RoadGravelBrush = Frozen(new SolidColorBrush(Color.FromArgb(150, 180, 154, 106)));

    private void DrawBrushCursor(DrawingContext dc, BrushCursor? brush)
    {
        if (brush is null || _mouseMap is not { } m) return;
        var centre = MapToScreen(m);
        double half = brush.SizeMetres / 2 * _scale;
        if (brush.Square)
        {
            var square = new Rect(centre.X - half, centre.Y - half, half * 2, half * 2);
            dc.PushTransform(new RotateTransform(brush.RotationDegrees, centre.X, centre.Y));
            if (brush.Picture is { } picture)
            {
                dc.PushOpacity(StampPictureOpacity);
                dc.DrawImage(picture, square);
                dc.Pop();
            }
            dc.DrawRectangle(null, CursorShadowPen, square);
            dc.DrawRectangle(null, CursorPen, square);
            dc.DrawLine(CursorPen, centre, new Point(centre.X, centre.Y - half)); // marks the stamp's "up"
            dc.Pop();
        }
        else
        {
            dc.DrawEllipse(null, CursorShadowPen, centre, half, half);
            dc.DrawEllipse(null, CursorPen, centre, half, half);
        }
    }

    private int Epoch(TileKey key) => _epochs.GetValueOrDefault((key.Level, key.X, key.Y));

    internal void ShowMountainRangeTrace(IReadOnlyList<Point>? points, bool closed = false)
    {
        _mountainRangeTrace = points;
        _mountainRangeTraceClosed = closed;
        InvalidateVisual();
    }

    /// <param name="tunnels">The tunnels that Build makes too.</param>
    internal void ShowMountainRangePreview(MountainRange.HeightPatch? preview, IReadOnlyList<TunnelOutline>? tunnels = null)
    {
        _mountainRangeTunnels = tunnels ?? [];
        if (ReferenceEquals(preview, _mountainRangePreview)) return;
        var previous = _mountainRangePreview;
        _mountainRangePreview = preview;
        if (previous is not null)
            foreach (var area in previous.ChangedTiles) InvalidateRegionTiles(area);
        if (preview is not null)
            foreach (var area in preview.ChangedTiles) InvalidateRegionTiles(area);
        InvalidateVisual();
    }

    /// <summary>
    /// Marks every tile covering edited cells (grid cells, z from the south) as stale at every level,
    /// widened so hillshading at the edge picks up the new neighbours.
    /// </summary>
    public void InvalidateRegion(GridRect cells)
    {
        if (_renderer is null || cells.IsEmpty) return;
        InvalidateRegionTiles(cells);
        InvalidateVisual();
    }

    private void InvalidateRegionTiles(GridRect cells)
    {
        if (_renderer is null || cells.IsEmpty) return;
        int size = _renderer.World.Size;
        double u0 = cells.X0, u1 = cells.X1, v0 = size - cells.Z1, v1 = size - cells.Z0;
        for (int level = 0; level < _renderer.Levels; level++)
        {
            int step = MapRenderer.MetresPerPixel(level);
            int tileMetres = MapRenderer.TileSize << level;
            int across = _renderer.TilesAcross(level);
            int tx0 = Math.Max(0, (int)((u0 - 2 * step) / tileMetres)), tx1 = Math.Min(across - 1, (int)((u1 + 2 * step) / tileMetres));
            int ty0 = Math.Max(0, (int)((v0 - 2 * step) / tileMetres)), ty1 = Math.Min(across - 1, (int)((v1 + 2 * step) / tileMetres));
            for (int ty = ty0; ty <= ty1; ty++)
                for (int tx = tx0; tx <= tx1; tx++)
                    _epochs.AddOrUpdate((level, tx, ty), 1, (_, e) => e + 1);
        }
    }

    private void DrawFallback(DrawingContext dc, TileKey key, Rect clip, int top, double dpi)
    {
        for (int a = key.Level + 1; a <= top; a++)
        {
            int shift = a - key.Level;
            var parent = new TileKey(a, key.X >> shift, key.Y >> shift, key.Generation);
            if (!_cache.TryGet(parent, out var bitmap, out _)) continue;
            dc.PushClip(new RectangleGeometry(clip));
            dc.DrawImage(bitmap, TileRect(parent.Level, parent.X, parent.Y, dpi));
            dc.Pop();
            return;
        }
    }

    /// <summary>Tile bounds in DIPs, snapped to device pixels so neighbouring tiles meet without seams.</summary>
    private Rect TileRect(int level, int tx, int ty, double dpi)
    {
        double metres = MapRenderer.TileSize << level;
        var a = MapToScreen(new Point(tx * metres, ty * metres));
        var b = MapToScreen(new Point((tx + 1) * metres, (ty + 1) * metres));
        double Snap(double v) => Math.Round(v * dpi) / dpi;
        return new Rect(new Point(Snap(a.X), Snap(a.Y)), new Point(Snap(b.X), Snap(b.Y)));
    }

    /// <summary>The thinnest a grid cell may be on screen, in DIPs, before the grid is left out as clutter.</summary>
    private const double WorldGridMinCell = 8;

    /// <summary>From <see cref="WorldGridMinCell"/> up to this cell size the grid fades in, so it doesn't pop up as a dense mesh.</summary>
    private const double WorldGridFullCell = 48;

    private static readonly Pen WorldGridPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 1));
    private static readonly Pen WorldGridShadowPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(55, 0, 0, 0)), 1));

    /// <summary>
    /// The world's shared 150 m street-tile grid, counted from its south-west corner as the Town sites stage and the
    /// Town tool count it (<see cref="TownGenerator.NearestGridLine"/>), so the lines are where towns snap.
    /// </summary>
    private void DrawWorldGrid(DrawingContext dc, Rect visible, bool landPreview = false)
    {
        double cell = TownGenerator.Tile * _scale;
        if (_renderer is null || !landPreview && cell < WorldGridMinCell) return;
        int size = _renderer.World.Size;
        int last = size / TownGenerator.Tile * TownGenerator.Tile;
        var corner = MapToScreen(new Point(0, 0));
        var far = MapToScreen(new Point(size, size));
        // Lines on whole device pixels (plus half a pixel for a 1-pixel pen) stay sharp instead of smearing over two.
        double dip = 1 / PixelsPerDip;
        double Crisp(double v) => (Math.Floor(v / dip) + 0.5) * dip;

        var vertical = new List<double>();
        var horizontal = new List<double>();
        for (int g = 0; g <= last; g += TownGenerator.Tile)
        {
            // Map x runs east; map y runs south, so grid z = g is map y = size - g.
            if (g >= visible.Left - 1 && g <= visible.Right + 1) vertical.Add(Crisp(MapToScreen(new Point(g, 0)).X));
            double y = size - g;
            if (y >= visible.Top - 1 && y <= visible.Bottom + 1) horizontal.Add(Crisp(MapToScreen(new Point(0, y)).Y));
        }

        // Keep the Land mode grid visible when the whole map fits, even on large worlds.
        dc.PushOpacity(Math.Clamp((cell - WorldGridMinCell) / (WorldGridFullCell - WorldGridMinCell), landPreview ? 0.35 : 0.15, 1));
        // A faint dark line one pixel beside each light one keeps the grid readable on snow and sand.
        foreach (var x in vertical) dc.DrawLine(WorldGridShadowPen, new Point(x + dip, corner.Y), new Point(x + dip, far.Y));
        foreach (var y in horizontal) dc.DrawLine(WorldGridShadowPen, new Point(corner.X, y + dip), new Point(far.X, y + dip));
        foreach (var x in vertical) dc.DrawLine(WorldGridPen, new Point(x, corner.Y), new Point(x, far.Y));
        foreach (var y in horizontal) dc.DrawLine(WorldGridPen, new Point(corner.X, y), new Point(far.X, y));
        dc.Pop();
    }

    private void DrawPrefabs(DrawingContext dc, Rect visible)
    {
        var world = _renderer!.World;
        int half = world.Size / 2;
        _overlay.Begin(ActualWidth, ActualHeight, PixelsPerDip);
        Rect Screen(Rect map) => new(MapToScreen(map.TopLeft), MapToScreen(map.BottomRight));

        // Prefabs big enough on screen are drawn from above, street tiles first so POIs sit on them. Those keep
        // their outline but lose the tint, which would wash the picture out.
        var detailed = new HashSet<PrefabInstance>(ReferenceEqualityComparer.Instance);
        if (ShowPrefabDetail)
        {
            double devicePerMetre = _scale * PixelsPerDip;
            foreach (bool tiles in new[] { true, false })
                foreach (var p in world.ShownPrefabs)
                {
                    if (Hidden(p) || _tunnels.Owns(p)) continue;
                    if (p.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase) != tiles) continue;
                    if (Prefabs.Find(p.Name) is not { } info) continue;
                    var (sx, sz) = info.Footprint(p.Rotation);
                    if (Math.Min(sx, sz) * devicePerMetre < DetailMinPixels) continue;
                    var rect = PrefabMapRect(p, half);
                    if (!rect.IntersectsWith(visible)) continue;
                    if (_detail.Get(info, p.Rotation) is not { } picture) continue;
                    dc.DrawImage(picture, Screen(rect));
                    detailed.Add(p);
                }
        }

        // Street tiles first, then their lots, then POIs and parts on top.
        foreach (var p in world.ShownPrefabs)
        {
            if (Hidden(p)) continue;
            if (!p.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)) continue;
            (Rect MapRect, uint Tint, uint Outline)? district =
                ShowTownDistricts && _builtDistrictTiles!.TryGetValue(p, out var cached) ? cached : null;
            var rect = district?.MapRect ?? PrefabMapRect(p, half);
            if (!rect.IntersectsWith(visible)) continue;
            var screen = Screen(rect);
            if (district is { } tile) _overlay.Fill(screen, tile.Tint);
            if (!detailed.Contains(p))
            {
                if (district is null) _overlay.Fill(screen, StreetTileTint);
                // Until its picture shows, a tile's streets are sketched from its shape and turn.
                if (rect.Width * _scale * PixelsPerDip >= StreetLineMinPixels) DrawStreetLines(p, screen);
            }
            _overlay.Outline(screen, district?.Outline ?? StreetTileColour, HaloColour);
        }
        // Lots are only worth drawing once a 25 m lot is a few pixels across.
        if (_showLots && _scale >= 0.2)
        {
            foreach (var p in world.ShownPrefabs)
            {
                if (Hidden(p)) continue;
                if (Prefabs.Find(p.Name) is not { Markers.Count: > 0 } info) continue;
                if (!PrefabMapRect(p, half).IntersectsWith(visible)) continue;
                foreach (var m in info.RotatedMarkers(p.Rotation))
                {
                    if (m.Type != MarkerType.POISpawn) continue;
                    var lot = FootprintMapRect(p.Position.X + m.Start.X, p.Position.Z + m.Start.Z, m.Size.X, m.Size.Z);
                    _overlay.Outline(Screen(lot), LotColour);
                }
            }
        }
        var traders = new List<(Rect Rect, bool Detailed)>();
        foreach (var p in world.ShownPrefabs)
        {
            if (Hidden(p) || _tunnels.Owns(p)) continue;
            if (p.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)) continue;
            var rect = PrefabMapRect(p, half);
            if (!rect.IntersectsWith(visible)) continue;
            if (Prefabs.Find(p.Name)?.IsPart == true)
            {
                // Parts are small props; outline them only once they are big enough to tell apart.
                if (_scale >= 0.5) _overlay.Outline(Screen(rect), PartColour);
                continue;
            }
            if (Prefabs.Find(p.Name)?.IsTrader == true)
            {
                traders.Add((rect, detailed.Contains(p)));
                continue;
            }
            var screen = Screen(rect);
            if (ShowPoiTiers && _builtTierPois!.TryGetValue(p, out var tier))
            {
                _overlay.Fill(screen, tier.Tint);
                _overlay.Outline(screen, tier.Outline, HaloColour);
            }
            else
            {
                if (!detailed.Contains(p)) _overlay.Fill(screen, PrefabTint);
                _overlay.Outline(screen, PrefabColour, HaloColour);
            }
        }
        // Traders last, in their own colour with a double line, so they stand out from the town around them.
        foreach (var (rect, isDetailed) in traders)
        {
            var s = Screen(rect);
            if (!isDetailed) _overlay.Fill(s, TraderTint);
            _overlay.Outline(s, TraderColour, HaloColour);
            if (s.Width > 8 && s.Height > 8) _overlay.Outline(Rect.Inflate(s, -1 / PixelsPerDip, -1 / PixelsPerDip), TraderColour);
            else _overlay.Outline(Rect.Inflate(s, 3, 3), TraderColour, HaloColour); // keep them findable when zoomed out
        }
        _overlay.End(dc, RenderSize);
        DrawTunnels(dc, visible, _tunnels.Outlines, _selectedTunnel);

        if (_hoverPrefab is { } hover && !ReferenceEquals(hover, _selectedPrefab) && !Hidden(hover))
        {
            var rect = PrefabMapRect(hover, half);
            dc.DrawRectangle(HoverFill, HoverPen, new Rect(MapToScreen(rect.TopLeft), MapToScreen(rect.BottomRight)));
        }
        if (_selectedPrefab is { } selected && !Hidden(selected))
        {
            var rect = PrefabMapRect(selected, half);
            var screen = new Rect(MapToScreen(rect.TopLeft), MapToScreen(rect.BottomRight));
            dc.DrawRectangle(SelectedFill, SelectedPen, screen);
            if (Prefabs.Find(selected.Name) is { } info) DrawFrontArrow(dc, screen, info.FrontDirection(selected.Rotation), SelectedPen);
        }
    }

    private void DrawTunnels(DrawingContext dc, Rect visible, IReadOnlyList<TunnelOutline> tunnels, PlacedTunnel? selectedTunnel)
    {
        if (tunnels.Count == 0) return;
        int size = _renderer!.World.Size;
        Point Screen(System.Numerics.Vector2 p) => MapToScreen(new Point(p.X, size - p.Y));
        // A portal's bar is wider than the road, and never very short on screen.
        double reach = TunnelLook.MinBar / _scale;
        var shown = Rect.Inflate(visible, reach, reach);
        TunnelOutline? selected = null;
        foreach (var tunnel in tunnels)
        {
            var b = tunnel.Bounds;
            if (!shown.IntersectsWith(new Rect(b.X0, size - b.Z1, b.X1 - b.X0, b.Z1 - b.Z0))) continue;
            if (ReferenceEquals(tunnel.Tunnel, selectedTunnel)) selected = tunnel;
            else TunnelDrawing.Draw(dc, tunnel, selected: false, Screen);
        }
        if (selected is null) return;
        TunnelDrawing.Draw(dc, selected, selected: true, Screen);
        TunnelDrawing.DrawLabel(dc, selected, Screen, BridgeLabelBackground, PixelsPerDip);
    }

    /// <summary>
    /// A thick lime ring around each Placed search match, a little outside its footprint so the prefab's own outline
    /// still shows. Drawn in software like the prefab outlines, so thousands of matches stay cheap. When zoomed out
    /// a match is never drawn smaller than <see cref="SearchMarkMinDips"/>, so it can still be found.
    /// </summary>
    private void DrawSearchMatches(DrawingContext dc, Rect visible)
    {
        if (_searchMatches.Count == 0) return;
        int half = _renderer!.World.Size / 2;
        double px = 1 / PixelsPerDip;
        _searchOverlay.Begin(ActualWidth, ActualHeight, PixelsPerDip);
        foreach (var p in _searchMatches)
        {
            if (MarkRect(p, half, visible, SearchMarkMinDips) is not { } mark) continue;
            var s = Rect.Inflate(mark, 3, 3);
            _searchOverlay.Outline(s, SearchColour, HaloColour);
            _searchOverlay.Outline(Rect.Inflate(s, -px, -px), SearchColour);
        }
        _searchOverlay.End(dc, RenderSize);
    }

    /// <summary>A prefab's footprint on screen, at least <paramref name="min"/> DIPs each way. Null when it is out of view.</summary>
    private Rect? MarkRect(PrefabInstance p, int half, Rect visible, double min)
    {
        var rect = PrefabMapRect(p, half);
        // Rings reach a few DIPs past the footprint, so a prefab just off screen can still show one.
        if (!rect.IntersectsWith(Rect.Inflate(visible, (min + 4) / _scale, (min + 4) / _scale))) return null;
        var s = new Rect(MapToScreen(rect.TopLeft), MapToScreen(rect.BottomRight));
        double w = Math.Max(s.Width, min), h = Math.Max(s.Height, min);
        return new Rect(s.X + s.Width / 2 - w / 2, s.Y + s.Height / 2 - h / 2, w, h);
    }

    /// <summary>
    /// The Repeat POIs layer, and on top of it the copies of the POI being placed or dragged, which are stronger and have a
    /// white ring. Both show whether or not the prefab layer does.
    /// </summary>
    private void DrawRepeatPois(DrawingContext dc, Rect visible)
    {
        var repeated = ShowRepeatPois ? TownPois?.Invoke().Repeated ?? [] : [];
        var copies = _prefabGhost?.Copies ?? [];
        if (repeated.Count == 0 && copies.Count == 0) return;
        int half = _renderer!.World.Size / 2;
        double px = 1 / PixelsPerDip;
        _repeatOverlay.Begin(ActualWidth, ActualHeight, PixelsPerDip);
        foreach (var p in repeated)
        {
            if (Hidden(p) || MarkRect(p, half, visible, RepeatMarkMinDips) is not { } s) continue;
            _repeatOverlay.Fill(s, RepeatTint);
            _repeatOverlay.Outline(s, RepeatColour, HaloColour);
            _repeatOverlay.Outline(Rect.Inflate(s, -px, -px), RepeatColour);
        }
        foreach (var p in copies)
        {
            if (Hidden(p) || MarkRect(p, half, visible, PlacingCopyMinDips) is not { } s) continue;
            _repeatOverlay.Fill(s, PlacingCopyTint);
            _repeatOverlay.Outline(Rect.Inflate(s, 2, 2), PlacingCopyRing, HaloColour);
            _repeatOverlay.Outline(Rect.Inflate(s, 2 - px, 2 - px), PlacingCopyRing);
        }
        _repeatOverlay.End(dc, RenderSize);
    }

    /// <summary>Under the prefab being placed or dragged: how many copies of it the town there has. The map card can be hidden.</summary>
    private void DrawCopiesLabel(DrawingContext dc)
    {
        if (_groupGhost is not null || _prefabGhost is not { Copies.Count: > 0 } ghost) return;
        var bottom = MapToScreen(new Point(ghost.MapRect.X + ghost.MapRect.Width / 2, ghost.MapRect.Bottom));
        DrawPointerLabel(dc, PrefabCardText.AlreadyInTown(ghost.Copies.Count), bottom + new Vector(0, 8), new Rect(RenderSize), []);
    }

    private void DrawPrefabGhost(DrawingContext dc)
    {
        if ((_groupGhost ?? _prefabGhost) is not { } ghost) return;
        void DrawReplacements()
        {
            foreach (var r in ghost.Replaces)
                dc.DrawRectangle(GhostReplaceFill, GhostReplacePen, new Rect(MapToScreen(r.TopLeft), MapToScreen(r.BottomRight)));
        }
        if (_groupGhost is null) DrawReplacements();
        if (ghost.Lot is { } lot)
            dc.DrawRectangle(null, ghost.LotFits ? LotPen : GhostWarnPen, new Rect(MapToScreen(lot.TopLeft), MapToScreen(lot.BottomRight)));
        var screen = new Rect(MapToScreen(ghost.MapRect.TopLeft), MapToScreen(ghost.MapRect.BottomRight));
        var pen = ghost.Warning ? GhostWarnPen : GhostPen;
        // The prefab seen from above, see-through so the map under it still shows, for lining it up with roads.
        // Until its picture is built (Built redraws) the plain tint stands in.
        if ((ghost.Picture ?? (ghost.Info is { } info ? _detail.Get(info, ghost.Rotation) : null)) is { } picture)
        {
            dc.PushOpacity(GhostPictureOpacity);
            dc.DrawImage(picture, screen);
            dc.Pop();
            dc.DrawRectangle(ghost.Warning ? GhostWarnFill : null, pen, screen);
        }
        else dc.DrawRectangle(ghost.Warning ? GhostWarnFill : GhostFill, pen, screen);
        if (_groupGhost is not null) DrawReplacements();
        if (ghost.Front >= 0) DrawFrontArrow(dc, screen, ghost.Front, pen);
    }

    /// <summary>An arrow from the centre of <paramref name="screen"/> toward the prefab's front (0 N, 1 W, 2 S, 3 E).</summary>
    private static void DrawFrontArrow(DrawingContext dc, Rect screen, int front, Pen pen)
    {
        var c = new Point(screen.X + screen.Width / 2, screen.Y + screen.Height / 2);
        var dir = front switch { 0 => new Vector(0, -1), 1 => new Vector(-1, 0), 2 => new Vector(0, 1), _ => new Vector(1, 0) };
        double reach = (front % 2 == 0 ? screen.Height : screen.Width) / 2;
        if (reach < 6) return;
        double head = Math.Min(10, reach * 0.4);
        var tip = c + dir * reach * 0.9;
        var side = new Vector(-dir.Y, dir.X);
        dc.DrawLine(pen, c, tip);
        dc.DrawLine(pen, tip, tip - dir * head + side * head * 0.6);
        dc.DrawLine(pen, tip, tip - dir * head - side * head * 0.6);
    }

    /// <summary>A footprint whose south-west corner is at world (x, z), in map coordinates.</summary>
    public Rect FootprintMapRect(int x, int z, int sizeX, int sizeZ)
    {
        int size = _renderer?.World.Size ?? 0;
        int half = size / 2;
        return new Rect(x + half, size - (z + half + sizeZ), sizeX, sizeZ);
    }

    private const double GhostPictureOpacity = 0.75;

    /// <summary>The stamp picture is fainter than a prefab's, so the ground it lands on still shows.</summary>
    private const double StampPictureOpacity = 0.6;

    private static readonly Brush GhostReplaceFill = Frozen(new SolidColorBrush(Color.FromArgb(90, 255, 70, 60)));
    private static readonly Pen GhostReplacePen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(255, 80, 70)), 2));

    /// <summary>On-screen size (device pixels, shorter side) at which a prefab is drawn from above.</summary>
    private const double DetailMinPixels = 40;

    /// <summary>On-screen size (device pixels) at which a street tile without its picture gets sketched streets.</summary>
    private const double StreetLineMinPixels = 12;

    private static readonly uint StreetLineColour = OverlayRaster.Premultiply(Color.FromArgb(235, 60, 60, 66));

    /// <summary>
    /// Sketches a 10 m road from the middle of a street tile to each of its <see cref="HighwayStage.StreetExits"/>,
    /// which roads use too. A tile with no known street, such as a runway, gets none (#1000).
    /// </summary>
    private void DrawStreetLines(PrefabInstance p, Rect screen)
    {
        if (Prefabs.Find(p.Name) is not { } info) return;
        int exits = HighwayStage.StreetExits(info, p.Rotation);
        if (exits == 0) return;
        double half = Math.Max(5 * _scale, 1 / PixelsPerDip);
        var c = new Point(screen.X + screen.Width / 2, screen.Y + screen.Height / 2);
        if ((exits & 1) != 0) _overlay.Bar(new Rect(c.X - half, screen.Top, half * 2, c.Y - screen.Top + half), StreetLineColour);
        if ((exits & 2) != 0) _overlay.Bar(new Rect(c.X - half, c.Y - half, screen.Right - c.X + half, half * 2), StreetLineColour);
        if ((exits & 4) != 0) _overlay.Bar(new Rect(c.X - half, c.Y - half, half * 2, screen.Bottom - c.Y + half), StreetLineColour);
        if ((exits & 8) != 0) _overlay.Bar(new Rect(screen.Left, c.Y - half, c.X - screen.Left + half, half * 2), StreetLineColour);
    }

    /// <summary>A prefab's footprint in map coordinates (its position is the south-west min corner in world coords).</summary>
    private Rect PrefabMapRect(PrefabInstance p, int half)
    {
        var (sx, sz) = Prefabs.Find(p.Name)?.Footprint(p.Rotation) ?? (WorldQuery.MissingPrefabSize, WorldQuery.MissingPrefabSize);
        int size = half * 2;
        double u = p.Position.X + half;
        double vTop = size - (p.Position.Z + half + sz);
        return new Rect(u, vTop, sx, sz);
    }

    /// <summary>A new spawn point as it would be added: facing north, like <see cref="DrawSpawns"/> draws them.</summary>
    private void DrawSpawnGhost(DrawingContext dc)
    {
        if (_spawnGhost is not { } m || _renderer is null) return;
        var c = MapToScreen(m);
        dc.PushOpacity(0.6);
        dc.DrawLine(CursorShadowPen, c, c + new Vector(0, -16));
        dc.DrawLine(SpawnFacingPen, c, c + new Vector(0, -16));
        dc.DrawEllipse(SpawnFill, SpawnPen, c, 5, 5);
        dc.Pop();
    }

    private void DrawSpawns(DrawingContext dc, Rect visible)
    {
        var world = _renderer!.World;
        int half = world.Size / 2;
        foreach (var s in world.ShownSpawns)
        {
            var m = new Point(s.X + half, world.Size - (s.Z + half));
            if (!visible.Contains(m)) continue;
            DrawSpawn(dc, MapToScreen(m), s.RotationY, ReferenceEquals(s, _selectedSpawn));
        }
    }

    private static void DrawSpawn(DrawingContext dc, Point centre, float rotation, bool selected)
    {
        // The tick shows which way the player faces: RotationY is degrees clockwise from north.
        double a = rotation * Math.PI / 180;
        var facing = new Vector(Math.Sin(a), -Math.Cos(a));
        dc.DrawLine(CursorShadowPen, centre, centre + facing * 16);
        dc.DrawLine(SpawnFacingPen, centre, centre + facing * 16);
        dc.DrawEllipse(selected ? SelectedSpawnFill : SpawnFill, SpawnPen, centre, selected ? 7 : 5, selected ? 7 : 5);
    }

    private void DrawDeadEnds(DrawingContext dc, Rect visible)
    {
        int size = _renderer!.World.Size;
        foreach (var end in _deadEnds)
        {
            var map = new Point(end.X + 0.5, size - end.Z - 0.5);
            if (!visible.Contains(map)) continue;
            var centre = MapToScreen(map);
            // Keep the marker the same size on screen at every zoom. The bar crosses the street.
            var bar = (end.Dir & 1) == 0 ? new Vector(8, 0) : new Vector(0, 8);
            dc.DrawEllipse(null, DeadEndHaloPen, centre, 5, 5);
            dc.DrawLine(DeadEndHaloPen, centre - bar, centre + bar);
            dc.DrawEllipse(null, DeadEndPen, centre, 5, 5);
            dc.DrawLine(DeadEndPen, centre - bar, centre + bar);
        }
    }

    private void DrawMultiSelection(DrawingContext dc, Rect visible, MultiSelectionOverlay? selection)
    {
        if (selection is null) return;
        Rect Screen(Rect r) => new(MapToScreen(r.TopLeft), MapToScreen(r.BottomRight));
        foreach (var (bounds, front) in selection.Prefabs)
        {
            if (!bounds.IntersectsWith(visible)) continue;
            var screen = Screen(bounds);
            dc.DrawRectangle(SelectedFill, SelectedPen, screen);
            if (front >= 0) DrawFrontArrow(dc, screen, front, SelectedPen);
        }
        if (selection.Replaced is { } replaced)
            foreach (var bounds in replaced)
                if (bounds.IntersectsWith(visible)) dc.DrawRectangle(GhostReplaceFill, GhostReplacePen, Screen(bounds));
        foreach (var (centre, rotation) in selection.Spawns)
            if (visible.Contains(centre)) DrawSpawn(dc, MapToScreen(centre), rotation, selected: true);
        if (selection.Box is { } box)
            dc.DrawRectangle(SelectedFill, SelectedPen, Screen(box));
    }

    // ---- tile generation ---------------------------------------------------

    private void ResetTiles()
    {
        Interlocked.Increment(ref _generation);
        _cache.Clear();
        _queue.Clear();
        _pending.Clear();
        _epochs.Clear();
        InvalidateVisual();
    }

    private void Request(TileKey key)
    {
        var item = (key, Epoch(key));
        if (!_pending.TryAdd(item, 0)) return;
        _queue.Push(item);
        StartWorkerIfRoom();
    }

    private void WorkerLoop()
    {
        var buffer = new uint[MapRenderer.TileSize * MapRenderer.TileSize];
        try
        {
            while (_queue.TryPop(out var item))
            {
                var (key, epoch) = item;
                try
                {
                    var renderer = _renderer;
                    // Skip work no longer needed: old layers, off screen, or superseded by a newer edit.
                    if (renderer is null || key.Generation != _generation || !_wanted.Contains(key) || epoch != Epoch(key)) continue;
                    renderer.RenderTile(key.Level, key.X, key.Y, (MapLayers)_layers, buffer, _mountainRangePreview);
                    if (key.Generation != _generation) continue;
                    // A newer edit may have touched the tile meanwhile. It is still shown, with its old epoch, so the
                    // ground keeps up with a fast stroke; the redraw below sees that epoch and asks for the current one.
                    var bitmap = BitmapSource.Create(MapRenderer.TileSize, MapRenderer.TileSize, 96, 96,
                        PixelFormats.Pbgra32, null, buffer, MapRenderer.TileSize * 4);
                    bitmap.Freeze();
                    _cache.Add(key, bitmap, epoch);
                    QueueInvalidate();
                }
                catch (Exception ex)
                {
                    // One bad tile (say, the world changed under it) must not stop this worker; the tile is
                    // asked for again next time the view or the world changes.
                    App.LogError(ex);
                }
                finally
                {
                    _pending.TryRemove(item, out _);
                }
            }
        }
        finally
        {
            Interlocked.Decrement(ref _workers);
        }

        // A tile pushed just as this worker gave up would otherwise wait for the next request.
        if (!_queue.IsEmpty) StartWorkerIfRoom();
    }

    private void StartWorkerIfRoom()
    {
        if (Interlocked.Increment(ref _workers) <= Math.Max(1, Environment.ProcessorCount - 1))
            Task.Run(WorkerLoop);
        else
            Interlocked.Decrement(ref _workers);
    }

    private void QueueInvalidate()
    {
        if (Interlocked.Exchange(ref _invalidateQueued, 1) == 1) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            _invalidateQueued = 0;
            InvalidateVisual();
        });
    }
}
