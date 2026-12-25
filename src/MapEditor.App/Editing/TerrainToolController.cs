using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.App.Editing;

/// <summary>Turns tool input on the map into terrain and layer edits, one undo step per stroke.</summary>
public sealed class TerrainToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;
    private World? _world;
    private EditSession? _session;
    private EditorTool _strokeTool;
    private Point _last; // grid coords (x east, z north) of the last dab asked for
    private static readonly TimeSpan SliceBudget = TimeSpan.FromMilliseconds(12);
    private readonly DabQueue<(Point At, Func<Point, GridRect> Dab)> _dabs; // asked for by the open stroke, not made yet
    private bool _sliceQueued;
    private Noise? _noise;
    private Erosion.Stroke? _erosion;
    private int _erosionSeed;
    private int _biomeStrokeSeed;
    private bool _erase; // Shift held at stroke start: erase radiation or roads, drain water
    private readonly List<Vector2> _roadPoints = []; // grid metres, while a road is being drawn
    private readonly List<BridgeEnd?> _roadDecks = []; // for each road point, the bridge end it snapped to

    public TerrainToolController(MapView map, MainViewModel vm, EditRunner edits)
    {
        _map = map;
        _vm = vm;
        _edits = edits;
        var clock = Stopwatch.StartNew();
        _dabs = new(dab => _map.InvalidateRegion(dab.Dab(dab.At)), () => clock.Elapsed);
        _map.ToolInput += OnToolInput;
    }

    public World? World
    {
        get => _world;
        set
        {
            if (ReferenceEquals(_world, value)) return;
            EndStroke();
            _world = value;
        }
    }

    /// <summary>Every bridge end a road can snap to (the Bridge tool's bridges and the Highways stage's), asked for as the mouse moves.</summary>
    public Func<IReadOnlyList<BridgeEnd>>? BridgeEnds { get; set; }

    public Func<IReadOnlyList<StoredPrefabInfo>>? StoredPrefabs { get; set; }

    /// <summary>Reports a committed Raise or Smooth stroke or a completed road.</summary>
    public event EventHandler<EditorTool>? ToolEditCommitted;

    /// <summary>A terrain brush stroke or a stamp changed the world (#773).</summary>
    public event Action<EditorTool>? BrushUsed;

    public bool IsStroking => _session is not null;

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (e.Phase == ToolPhase.Up)
        {
            EndStroke();
            return;
        }
        if (World is not { } world) return;
        var grid = new Point(e.MapPoint.X, world.Size - e.MapPoint.Y);
        if (e.Phase == ToolPhase.Move)
        {
            if (_session is not null && _strokeTool is not (EditorTool.Stamp or EditorTool.Water))
                StrokeTo(world, grid);
            return;
        }

        // Only the terrain, paint and road tools act here. Every other tool, the Ruler included, has its own controller.
        var tool = _vm.SelectedTool;
        if (tool is not (EditorTool.Raise or EditorTool.Lower or EditorTool.Flatten or EditorTool.Smooth or EditorTool.Noise or EditorTool.Erode
            or EditorTool.Stamp or EditorTool.Biome or EditorTool.Radiation or EditorTool.Water or EditorTool.Road)) return;
        // No edits while the world is being saved or replaced; a stroke already under way may finish.
        if (_vm.IsBusy) return;

        // Ctrl+click samples the height under the cursor into the Flatten target (or the water level).
        if (e.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (tool == EditorTool.Water)
                SampleWaterLevel(world, grid);
            else if (world.Height.Contains((int)grid.X, (int)grid.Y))
            {
                _vm.FlattenHeight = SampleFlattenHeight(world, grid);
                _vm.Status = $"Flatten height set to {_vm.FlattenHeight:0.0} m";
            }
            return;
        }

        // Road clicks add points; Shift+drag with the road tool erases roads like a brush.
        bool erase = e.Modifiers.HasFlag(ModifierKeys.Shift);
        if (tool == EditorTool.Road && !erase)
        {
            if (e.ClickCount >= 2) FinishRoad();
            else AddRoadPoint(world, grid, e.Modifiers);
            return;
        }

        BeginStroke(world, grid, tool, erase);
    }

    private void BeginStroke(World world, Point grid, EditorTool tool, bool erase)
    {
        EndStroke();
        if (tool == EditorTool.Biome && _vm.SelectedBiome is { } biome && LayerPaint.CantPaintBiome(world, biome.Color) is { } why)
        {
            _vm.Status = why;
            return;
        }
        if (tool == EditorTool.Radiation && LayerPaint.CantPaintRadiation(world) is { } noRadiation)
        {
            _vm.Status = noRadiation;
            return;
        }
        if (tool == EditorTool.Erode && !(_vm.ErodeWater || _vm.ErodeWeather))
        {
            _vm.Status = "Select Water, Weather, or both to erode the ground.";
            return;
        }
        string label = _vm.Tools.First(t => t.Tool == tool).Label;
        _erase = erase;
        if (_erase && tool == EditorTool.Radiation) label = "Erase radiation";
        if (_erase && tool == EditorTool.Water) label = "Drain water";
        if (tool == EditorTool.Road) label = "Erase road";
        _session = _edits.Begin(world, label);
        _strokeTool = tool;
        if (tool == EditorTool.Biome) _biomeStrokeSeed = unchecked(_biomeStrokeSeed + 1);
        _noise = tool == EditorTool.Noise ? new Noise(Environment.TickCount) : null;

        if (tool == EditorTool.Flatten && !_vm.FlattenLocked && world.Height.Contains((int)grid.X, (int)grid.Y))
            _vm.FlattenHeight = SampleFlattenHeight(world, grid);

        if (tool == EditorTool.Stamp)
            Apply(_ => PlaceStamp(world, grid));
        else if (tool == EditorTool.Water)
            Apply(_ => FillWater(world, grid));
        else
        {
            _dabs.Add((grid, BrushDab(world)));
            MakeSlice();
        }
        _last = grid;
    }

    /// <summary>Makes part of the stroke; if it fails, the whole stroke is rolled back and ends.</summary>
    private void Apply(Action<EditSession> change)
    {
        if (_session is { } session && !_edits.Step(session, change))
        {
            _session = null;
            _noise = null;
            _erosion = null;
        }
    }

    /// <summary>
    /// Makes queued dabs for a short while. The rest wait for the next mouse move or until the window has dealt with
    /// input and drawing, whichever comes first, so a slow brush can't freeze it.
    /// </summary>
    private void MakeSlice()
    {
        if (_dabs.IsEmpty) return;
        Apply(_ => _dabs.MakeSlice(SliceBudget));
        if (_dabs.IsEmpty || _sliceQueued) return;
        _sliceQueued = true;
        // Below Input and Render. Once the stroke has ended the queue is empty, and this does nothing.
        _map.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _sliceQueued = false;
            MakeSlice();
        });
    }

    private BrushTip StrokeTip => _strokeTool == EditorTool.Road ? _vm.RoadEraserTip : _vm.BrushTip;

    private void StrokeTo(World world, Point grid)
    {
        // Space dabs a quarter of the radius apart so fast drags still give an even stroke.
        double spacing = Math.Max(1, StrokeTip.Radius * 0.25);
        var delta = grid - _last;
        double length = delta.Length;
        if (length >= spacing)
        {
            int steps = (int)(length / spacing);
            var dab = BrushDab(world);
            for (int i = 1; i <= steps; i++)
                _dabs.Add((_last + delta * (i * spacing / length), dab));
            _last += delta * (steps * spacing / length);
        }
        MakeSlice();
    }

    /// <summary>
    /// Makes a dab of the stroke's tool at a point, with the brush settings as they are now: the dab may be made later.
    /// Returns the cells to redraw.
    /// </summary>
    private Func<Point, GridRect> BrushDab(World world)
    {
        var tip = StrokeTip;
        switch (_strokeTool)
        {
            case EditorTool.Erode:
                var erosion = new ErosionSettings((float)_vm.BrushStrength, 0, _vm.ErodeWater, _vm.ErodeWeather, _vm.SeaLevel);
                return at =>
                {
                    // Keep advancing across strokes as well as within a stroke. The hydraulic tile hash mixes each seed.
                    _erosionSeed = unchecked(_erosionSeed + 1);
                    _erosion ??= new Erosion.Stroke(world, _vm.Prefabs, StoredPrefabs?.Invoke());
                    return _erosion.Dab((float)at.X, (float)at.Y, tip, erosion with { Seed = _erosionSeed }, _session!);
                };
            case EditorTool.Biome:
                if (_vm.SelectedBiome is not { } biome) return _ => GridRect.Empty;
                uint color = biome.Color;
                float blend = (float)(_vm.BiomeBrushBlend / 100), jitter = (float)(_vm.BiomeBrushJitter / 100);
                return at => LayerPaint.PaintBiome(world, (float)at.X, (float)at.Y, tip, color, _session!, blend: blend,
                    seed: _biomeStrokeSeed, jitter: jitter);
            case EditorTool.Radiation:
                return at => LayerPaint.PaintRadiation(world, (float)at.X, (float)at.Y, tip, _erase, _session!);
            case EditorTool.Road:
                return at => RoadOp.Erase(world, (float)at.X, (float)at.Y, tip, _session!);
        }

        var mode = _strokeTool switch
        {
            EditorTool.Raise => BrushMode.Raise,
            EditorTool.Lower => BrushMode.Lower,
            EditorTool.Flatten => BrushMode.Flatten,
            EditorTool.Smooth => BrushMode.Smooth,
            _ => BrushMode.Noise,
        };
        var settings = new BrushSettings(mode, tip.Radius, (float)_vm.BrushStrength,
            (float)_vm.FlattenHeight, NoiseScale: (float)_vm.NoiseScale, Shape: tip.Shape, Falloff: tip.Falloff,
            RotationDegrees: tip.RotationDegrees);
        return at => TerrainBrush.Dab(world.Height, (float)at.X, (float)at.Y, settings, _session!, _noise);
    }

    private void PlaceStamp(World world, Point grid)
    {
        if (_vm.SelectedStamp is not { } name)
        {
            _vm.Status = "Pick a stamp first (the game's stamps load from the game folder).";
            return;
        }
        var stamp = _vm.Stamps.Get(name);
        bool waterStamp = StampOp.IsWaterStamp(name);
        int groundOffset = _vm.Generate.Settings.GroundOffset;
        var placement = new StampPlacement((float)grid.X, (float)grid.Y, (float)_vm.StampSize, (float)_vm.StampRotation,
            (float)_vm.StampStrength, _vm.StampAdditive, HeightOffset: _vm.StampAdditive ? 0 : groundOffset,
            ApplyWater: waterStamp || _vm.StampWater,
            // Water borders are sea; other stamps fill to the level their ground is made for (the sea level unless Keep ground is on).
            WaterLevel: name.StartsWith("water_border", StringComparison.OrdinalIgnoreCase)
                ? _vm.SeaLevel : (byte)Math.Clamp(StampOp.DefaultWaterLevel + groundOffset, 1, 255));
        var result = StampOp.ApplyAndMeasure(world, stamp, placement, _session!);
        _map.InvalidateRegion(result.Rect);
        _vm.Status = StampStatus(name, result, placement);
    }

    /// <summary>What a stamp did, so a soft stamp (or one with no water) is not mistaken for nothing (#24).</summary>
    private static string StampStatus(string name, StampResult r, StampPlacement p)
    {
        if (r.Rect.IsEmpty) return $"{name} is off the map.";
        var parts = new List<string>();
        if (r.Lowered >= 0.1f) parts.Add($"up to {r.Lowered:0.#} m lower");
        if (r.Raised >= 0.1f) parts.Add($"up to {r.Raised:0.#} m higher");
        if (parts.Count == 0) parts.Add("the ground did not change");
        if (r.WaterCells > 0) parts.Add($"{Area(r.WaterCells)} of new water");
        else if (p.ApplyWater) parts.Add($"no new water: the ground here stays above the {p.WaterLevel} m water level");
        return $"Stamped {name}: {string.Join(", ", parts)}.";
    }

    private void FillWater(World world, Point grid)
    {
        int x = (int)grid.X, z = (int)grid.Y;
        if (!world.Height.Contains(x, z)) return;
        if (_erase)
        {
            var drained = WaterFill.Drain(world, x, z, _session!);
            _vm.Status = drained.Cells > 0 ? $"Drained {Area(drained.Cells)} of water." : "There is no water here to drain.";
            _map.InvalidateRegion(drained.Bounds);
            return;
        }
        byte level = (byte)Math.Clamp(Math.Round(_vm.WaterLevel), 1, 255);
        var filled = WaterFill.Fill(world, x, z, level, _session!);
        if (filled.Cells == 0)
            _vm.Status = $"The ground here is above {level} m; click lower ground or raise the water level.";
        else
            _vm.Status = $"Filled {Area(filled.Cells)} to {level} m."
                + (filled.Cells > (long)world.Size * world.Size / 4 ? " That flooded much of the map; Ctrl+Z undoes it." : "");
        _map.InvalidateRegion(filled.Bounds);
    }

    // ---- roads -------------------------------------------------------------

    public bool IsDrawingRoad => _roadPoints.Count > 0;

    private void AddRoadPoint(World world, Point grid, ModifierKeys modifiers)
    {
        if (!world.Height.Contains((int)grid.X, (int)grid.Y)) return;
        var (point, end, bridge) = SnapRoadPoint(world, new Vector2((float)grid.X, (float)grid.Y), modifiers);
        // Clicking the last point again adds nothing.
        if (_roadPoints.Count > 0 && Vector2.Distance(_roadPoints[^1], point) < 1) return;
        _roadPoints.Add(point);
        _roadDecks.Add(bridge);
        // Carrying a road on: take its surface and width, so the two join without a step.
        if (_roadPoints.Count == 1)
        {
            _startHeading = end?.Direction ?? bridge?.Outward;
            if (end is not null) _vm.SelectedRoadPreset = new RoadPreset("", end.Type, MatchWidth(end));
        }
        UpdateRoadPreview();
        if (_roadPoints.Count == 1 && bridge is not null)
            _vm.Status = $"Starting at a bridge deck, {bridge.Value.DeckLevel:0} m. " + _vm.Status;
        else if (_roadPoints.Count == 1 && end is not null)
            _vm.Status = $"Carrying on a {_vm.RoadWidth:0.#} m {end.Type.ToString().ToLowerInvariant()} road. " + _vm.Status;
    }

    /// <summary>A measured road width, as the nearest preset of its surface when it is within a metre of one.</summary>
    private double MatchWidth(RoadEnd end)
    {
        double width = end.Radius * 2;
        var preset = _vm.RoadPresets.Where(p => p.Type == end.Type).MinBy(p => Math.Abs(p.Width - width));
        return preset is not null && Math.Abs(preset.Width - width) <= 1 ? preset.Width : Math.Round(width * 2) / 2;
    }

    /// <summary>Within this many degrees of north, south, east or west (or of the road being carried on), a segment snaps to it.</summary>
    private const double AngleSnapDegrees = 5;

    /// <summary>How near (in screen pixels) the mouse must be to a road's end to snap to it.</summary>
    private const double EndSnapPixels = 20;

    private Vector2? _startHeading; // the way the road being carried on was heading, if the first point snapped to its end

    /// <summary>
    /// Where a click at <paramref name="grid"/> puts the next road point: on a road end nearby, else with the segment
    /// from the last point turned onto a nearby compass direction (or the heading of the road being carried on).
    /// Alt turns snapping off.
    /// </summary>
    private (Vector2 Point, RoadEnd? End, BridgeEnd? Bridge) SnapRoadPoint(World world, Vector2 grid, ModifierKeys modifiers)
    {
        if (modifiers.HasFlag(ModifierKeys.Alt)) return (grid, null, null);
        float reach = (float)Math.Clamp(EndSnapPixels / _map.Scale, 6, 60);
        // A bridge's end first: the road meets the deck at its height.
        if (BridgeEnds?.Invoke() is { Count: > 0 } ends && BridgeTool.FindEnd(ends, grid, reach) is { } bridge) return (bridge.Point, null, bridge);
        if (world.Roads is { } roads && RoadEnds.Find(roads, grid, reach) is { } end) return (end.Point, end, null);
        if (_roadPoints.Count == 0) return (grid, null, null);

        var from = _roadPoints[^1];
        var d = grid - from;
        if (d.Length() < 1) return (grid, null, null);
        IEnumerable<Vector2> headings = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];
        if (_roadPoints.Count == 1 && _startHeading is { } h) headings = headings.Prepend(h);
        double cos = Math.Cos(AngleSnapDegrees * Math.PI / 180);
        foreach (var heading in headings)
        {
            float along = Vector2.Dot(d, heading);
            if (along > 0 && along / d.Length() >= cos) return (from + heading * along, null, null);
        }
        return (grid, null, null);
    }

    /// <summary>Where the road tool would put a point for the mouse at <paramref name="mapPoint"/> (map coordinates), for the preview.</summary>
    public RoadSnap? SnapCursor(Point mapPoint)
    {
        if (World is not { } world || _vm.SelectedTool != EditorTool.Road) return null;
        var grid = new Vector2((float)mapPoint.X, (float)(world.Size - mapPoint.Y));
        var (point, end, bridge) = SnapRoadPoint(world, grid, Keyboard.Modifiers);
        return new RoadSnap(new Point(point.X, world.Size - point.Y), end is not null || bridge is not null);
    }

    /// <summary>Removes the last point of the road being drawn.</summary>
    public void UndoRoadPoint()
    {
        if (_roadPoints.Count == 0) return;
        _roadPoints.RemoveAt(_roadPoints.Count - 1);
        _roadDecks.RemoveAt(_roadDecks.Count - 1);
        if (_roadPoints.Count == 0) _startHeading = null;
        UpdateRoadPreview();
    }

    /// <summary>Drops the road being drawn. Returns false if there was none.</summary>
    public bool CancelRoad()
    {
        if (_roadPoints.Count == 0) return false;
        _roadPoints.Clear();
        _roadDecks.Clear();
        _startHeading = null;
        UpdateRoadPreview();
        _vm.Status = "Road cancelled.";
        return true;
    }

    /// <summary>Draws the road being edited into the world as one undo step.</summary>
    public void FinishRoad()
    {
        if (World is not { } world || _roadPoints.Count == 0) return;
        if (_roadPoints.Count < 2)
        {
            _vm.Status = "A road needs at least two points.";
            return;
        }
        var road = new RoadPath([.. _roadPoints], _vm.RoadType, (float)_vm.RoadWidth / 2, _vm.RoadGrade);
        var session = _edits.Begin(world, _vm.RoadType == RoadType.Asphalt ? "Asphalt road" : "Gravel road");
        var rect = GridRect.Empty;
        float length = RoadOp.Length(_roadPoints);
        // A road that starts or ends on a bridge deck is brought to the deck's height there.
        float? startDeck = _roadDecks[0]?.DeckLevel, endDeck = _roadDecks.Count > 1 ? _roadDecks[^1]?.DeckLevel : null;
        float reach = Math.Min(60, length / 2);
        Func<World, List<Vector2>, float[]>? profile = (startDeck is not null || endDeck is not null) && road.Grade
            ? (w, line) => BridgeTool.ApproachProfile(w, line, road.Type, startDeck, endDeck, reach)
            : null;
        // On failure the points stay, so the road can be tried again or cancelled.
        if (!_edits.Step(session, s => rect = RoadOp.Draw(world, road, s, profile, _vm.Prefabs))) return;
        _roadPoints.Clear();
        _roadDecks.Clear();
        _startHeading = null;
        UpdateRoadPreview();
        _map.InvalidateRegion(rect);
        _vm.Status = $"Drew {length:N0} m of {_vm.RoadType.ToString().ToLowerInvariant()} road.";
        if (_edits.Commit(session)) ToolEditCommitted?.Invoke(this, EditorTool.Road);
    }

    private void UpdateRoadPreview()
    {
        if (World is not { } world || _roadPoints.Count == 0)
        {
            _map.RoadPreview = null;
            return;
        }
        _map.RoadPreview = new RoadPreview(
            [.. _roadPoints.Select(p => new Point(p.X, world.Size - p.Y))], _vm.RoadWidth, _vm.RoadType == RoadType.Asphalt);
        _vm.Status = $"{_roadPoints.Count} points, {RoadOp.Length(_roadPoints):N0} m. Double-click or Enter to finish, Backspace removes a point, Esc cancels.";
    }

    internal void RefreshRoadSnaps()
    {
        if (!_roadDecks.Any(deck => deck.HasValue)) return;
        var ends = (BridgeEnds?.Invoke() ?? []).ToLookup(end => (end.Point, end.Outward));
        for (int i = 0; i < _roadDecks.Count; i++)
        {
            if (_roadDecks[i] is { } deck)
                _roadDecks[i] = ends[(deck.Point, deck.Outward)].Select(end => (BridgeEnd?)end).FirstOrDefault();
        }
    }

    /// <summary>Refreshes the preview after the road type or width changes.</summary>
    public void RefreshRoadPreview()
    {
        if (_roadPoints.Count > 0) UpdateRoadPreview();
    }

    /// <summary>The ground height under <paramref name="grid"/> as a Flatten target: whole metres if asked, else to 0.1 m.</summary>
    private double SampleFlattenHeight(World world, Point grid)
    {
        double h = World.HeightToMetres(world.Height[(int)grid.X, (int)grid.Y]);
        return _vm.FlattenWholeMetres ? Math.Round(h, MidpointRounding.AwayFromZero) : Math.Round(h, 1);
    }

    private void SampleWaterLevel(World world, Point grid)
    {
        int x = (int)grid.X, z = (int)grid.Y;
        if (!world.Height.Contains(x, z)) return;
        byte surface = world.Water?[x, z] ?? 0;
        float ground = World.HeightToMetres(world.Height[x, z]);
        // On existing water take its surface; on land, the level that just reaches this point.
        _vm.WaterLevel = surface > 0 && ground <= surface + 0.5f ? surface : Math.Min(255, Math.Ceiling(ground) + 1);
        _vm.Status = $"Water level set to {_vm.WaterLevel:0} m";
    }

    private static string Area(long cells) =>
        cells >= 1_000_000 ? $"{cells / 1e6:0.00} km²" : $"{cells:N0} m²";

    /// <summary>Commits the open stroke as one undo step if it changed anything.</summary>
    public void EndStroke()
    {
        // The dabs still waiting belong to the stroke. If one fails, the stroke is rolled back and there is nothing to commit.
        if (!_dabs.IsEmpty) Apply(_ => _dabs.MakeAll());
        if (_session is not { } session) return;
        _session = null;
        _noise = null;
        _erosion = null;
        if (!_edits.Commit(session)) return;
        BrushUsed?.Invoke(_strokeTool);
        if (_strokeTool is EditorTool.Raise or EditorTool.Smooth) ToolEditCommitted?.Invoke(this, _strokeTool);
    }
}
