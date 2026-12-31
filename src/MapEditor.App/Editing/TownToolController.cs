using System.ComponentModel;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using MapEditor.App.Map;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.App.Editing;

/// <summary>
/// The Town tool: drag a rectangle, and a town is planned in the 150 m cells inside it the way RWG would plan
/// one. The drag's start corner snaps to the world's shared 150 m grid (the one the Town sites stage uses), so
/// towns line up and street tiles join them; with Alt held it stays where the drag starts. The rectangle is whole
/// cells counted from that corner. The plan is only a preview until it is built (Enter), as one undo step; changing the
/// township, seed or options plans again. Before it is built, the box's edges and corners can be dragged to resize it
/// (in whole cells), and clicking a link road turns it off or back on.
/// </summary>
public sealed class TownToolController
{
    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly EditRunner _edits;

    private const int Cell = PrefabPlacer.StreetTileSize;

    private Point? _dragStart; // grid metres (x east, z north)
    private GridRect? _selection; // snapped to whole cells
    private GridRect? _drag; // the rectangle under the mouse, while dragging or after a drag too small for a cell
    private TownPlan? _plan;
    private bool _choosingDefault;
    private bool _replanPending;
    private CancellationTokenSource? _planningStreets; // while an organic town's outskirts are planned in the background
    private bool _buildWhenPlanned;

    [Flags]
    private enum Edges { None = 0, West = 1, East = 2, South = 4, North = 8 }

    private Edges _resize; // the edges being dragged, while resizing the box
    private GridRect _resizeFrom;

    // Link roads the user turned off, by the exit they start from, so a replan (new seed, options) keeps them off.
    private readonly HashSet<(int X, int Z)> _offExits = [];
    private readonly List<RoadPath> _offRoads = [];

    /// <summary>How near (in screen pixels) the mouse must be to the box's edge, or to a link road, to grab it.</summary>
    private const double GrabPixels = 8;

    public TownToolController(MapView map, MainViewModel vm, EditRunner edits)
    {
        _map = map;
        _vm = vm;
        _edits = edits;
        _map.ToolInput += OnToolInput;
        _map.CursorMoved += OnCursorMoved;
        _vm.PropertyChanged += OnOptionChanged;
    }

    public World? World { get; set; }
    public Func<BridgeOwners>? Bridges { get; set; }

    /// <summary>The project's tunnels, for the order of what stands on what.</summary>
    public Func<IReadOnlyList<PlacedTunnel>>? Tunnels { get; set; }

    public bool IsDragging => _dragStart is not null || _resize != Edges.None;

    private void OnOptionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_choosingDefault) return;
        if (e.PropertyName == nameof(MainViewModel.SelectedTownship) && !_vm.LoadingTownships && _vm.SelectedTownship is not null)
            _vm.TownshipPicked = true;
        if (e.PropertyName is nameof(MainViewModel.SelectedTownship) or nameof(MainViewModel.GeneratorPrefabs) && Organic)
            ReadPoisAhead();
        if (e.PropertyName == nameof(MainViewModel.IsBusy) && !_vm.IsBusy && _replanPending)
        {
            // Not inside the IsBusy setter: it runs in the busy work's finally block, and a throw there would skip
            // the other listeners that turn the controls back on.
            _ = _map.Dispatcher.BeginInvoke(() =>
            {
                if (!_replanPending || _vm.IsBusy) return;
                _replanPending = false;
                if (_selection is not null && _vm.IsTownTool) Replan();
            });
            return;
        }
        if (_selection is null) return;
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.SelectedTownship):
            case nameof(MainViewModel.TownSeed):
            case nameof(MainViewModel.TownReplace):
            case nameof(MainViewModel.TownRoads):
            case nameof(MainViewModel.TownLinkStyle):
            case nameof(MainViewModel.TownParts):
            case nameof(MainViewModel.TownAvoidRepeats):
            case nameof(MainViewModel.TownTraders):
            case nameof(MainViewModel.GeneratorPrefabs):
                ReplanWhenIdle();
                break;
        }
    }

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (World is not { } world || _vm.SelectedTool != EditorTool.Town) return;
        if (_vm.IsBusy)
        {
            if (e.Phase == ToolPhase.Up && _resize != Edges.None)
            {
                _selection = _resizeFrom;
                Refresh();
            }
            else if (e.Phase == ToolPhase.Up && _dragStart is not null)
                Clear();
            return;
        }
        var grid = new Point(Math.Clamp(e.MapPoint.X, 0, world.Size), Math.Clamp(world.Size - e.MapPoint.Y, 0, world.Size));
        switch (e.Phase)
        {
            case ToolPhase.Down when _selection is { } current && EdgesAt(current, grid) is var edges and not Edges.None:
                _resize = edges;
                _resizeFrom = current;
                break;
            case ToolPhase.Down when _plan is not null && RoadAt(grid) is { } road:
                ToggleRoad(road);
                break;
            case ToolPhase.Move when _resize != Edges.None && e.DragThresholdPassed:
                DropPlan();
                _offRoads.Clear();
                _selection = Resized(_resizeFrom, _resize, grid, world.Size);
                ShowPreview();
                break;
            case ToolPhase.Up when _resize != Edges.None:
                var resizedEdges = _resize;
                _resize = Edges.None;
                if (!e.DragThresholdPassed) break;
                _selection = Resized(_resizeFrom, resizedEdges, grid, world.Size);
                Replan();
                break;
            case ToolPhase.Down:
                _offExits.Clear();
                // The start corner snaps to the world's shared tile grid, so towns line up with each other and with
                // the Town sites stage's; Alt starts the grid exactly where the drag starts.
                if (!e.Modifiers.HasFlag(ModifierKeys.Alt))
                    grid = new Point(TownGenerator.NearestGridLine(grid.X, world.Size), TownGenerator.NearestGridLine(grid.Y, world.Size));
                _dragStart = grid;
                DropPlan();
                _drag = Rect(grid, grid);
                _selection = Snapped(grid, grid, world.Size);
                ShowPreview();
                break;
            case ToolPhase.Move when _dragStart is { } start:
                _drag = Rect(start, grid);
                _selection = Snapped(start, grid, world.Size);
                ShowPreview();
                break;
            case ToolPhase.Up when _dragStart is { } start:
                _dragStart = null;
                _drag = Rect(start, grid);
                _selection = Snapped(start, grid, world.Size);
                if (TownGenerator.CellsIn(world, _selection.Value).Count == 0)
                {
                    // Keep the red rectangle up so it is clear what was too small.
                    _selection = null;
                    ShowPreview();
                    _vm.Status = "Too small for a town: drag at least 150 m each way (one street tile).";
                    return;
                }
                _drag = null;
                Replan();
                break;
        }
    }

    private static GridRect Rect(Point a, Point b) =>
        new((int)Math.Min(a.X, b.X), (int)Math.Min(a.Y, b.Y), (int)Math.Ceiling(Math.Max(a.X, b.X)), (int)Math.Ceiling(Math.Max(a.Y, b.Y)));

    /// <summary>
    /// The drag from <paramref name="start"/> to <paramref name="end"/> cut down to whole 150 m cells counted from
    /// the start corner, and kept inside the world. Empty when it does not reach a whole cell either way.
    /// </summary>
    private static GridRect Snapped(Point start, Point end, int worldSize)
    {
        int sx = (int)Math.Round(start.X), sz = (int)Math.Round(start.Y);
        static int Count(double distance, int room) => Math.Min((int)(Math.Abs(distance) / Cell), room / Cell);
        double dx = end.X - sx, dz = end.Y - sz;
        int nx = Count(dx, dx >= 0 ? worldSize - sx : sx), nz = Count(dz, dz >= 0 ? worldSize - sz : sz);
        int x0 = dx >= 0 ? sx : sx - nx * Cell, z0 = dz >= 0 ? sz : sz - nz * Cell;
        return new GridRect(x0, z0, x0 + nx * Cell, z0 + nz * Cell);
    }

    /// <summary>Which edges of the box the point is on (two at a corner), within <see cref="GrabPixels"/>.</summary>
    private Edges EdgesAt(GridRect box, Point grid)
    {
        double t = GrabPixels / _map.Scale;
        bool alongX = grid.X >= box.X0 - t && grid.X <= box.X1 + t, alongZ = grid.Y >= box.Z0 - t && grid.Y <= box.Z1 + t;
        var edges = Edges.None;
        if (alongZ && Math.Abs(grid.X - box.X0) <= t) edges |= Edges.West;
        else if (alongZ && Math.Abs(grid.X - box.X1) <= t) edges |= Edges.East;
        if (alongX && Math.Abs(grid.Y - box.Z0) <= t) edges |= Edges.South;
        else if (alongX && Math.Abs(grid.Y - box.Z1) <= t) edges |= Edges.North;
        return edges;
    }

    /// <summary>
    /// The box with the dragged edges moved to the whole cell nearest the mouse, at least one cell from the edge
    /// opposite and inside the world. The other edges stay where they are.
    /// </summary>
    private static GridRect Resized(GridRect from, Edges edges, Point grid, int worldSize)
    {
        int x0 = from.X0, x1 = from.X1, z0 = from.Z0, z1 = from.Z1;
        static int Cells(double distance, int room) => Math.Clamp((int)Math.Round(distance / Cell), 1, Math.Max(1, room / Cell));
        if (edges.HasFlag(Edges.West)) x0 = x1 - Cells(x1 - grid.X, x1) * Cell;
        if (edges.HasFlag(Edges.East)) x1 = x0 + Cells(grid.X - x0, worldSize - x0) * Cell;
        if (edges.HasFlag(Edges.South)) z0 = z1 - Cells(z1 - grid.Y, z1) * Cell;
        if (edges.HasFlag(Edges.North)) z1 = z0 + Cells(grid.Y - z0, worldSize - z0) * Cell;
        return new GridRect(x0, z0, x1, z1);
    }

    private static (int X, int Z) ExitOf(RoadPath road) => ((int)MathF.Round(road.Points[0].X), (int)MathF.Round(road.Points[0].Y));

    /// <summary>The planned link road (on or off) under the point, if any.</summary>
    private RoadPath? RoadAt(Point grid)
    {
        if (_plan is not { } plan) return null;
        var p = new Vector2((float)grid.X, (float)grid.Y);
        float grab = (float)(GrabPixels / _map.Scale);
        return plan.Roads.Concat(_offRoads)
            .Select(r => (Road: r, Distance: DistanceTo(r.Points, p) - r.Radius))
            .Where(r => r.Distance <= grab)
            .OrderBy(r => r.Distance)
            .Select(r => r.Road)
            .FirstOrDefault();
    }

    private static float DistanceTo(IReadOnlyList<Vector2> line, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 1; i < line.Count; i++)
        {
            var ab = line[i] - line[i - 1];
            float t = Math.Clamp(Vector2.Dot(p - line[i - 1], ab) / Math.Max(ab.LengthSquared(), 1e-6f), 0, 1);
            best = Math.Min(best, Vector2.Distance(p, line[i - 1] + ab * t));
        }
        return best;
    }

    /// <summary>Turns a link road off (its exit is left unjoined) or back on.</summary>
    private void ToggleRoad(RoadPath road)
    {
        if (_plan is not { } plan) return;
        if (plan.Roads.Remove(road))
        {
            _offRoads.Add(road);
            _offExits.Add(ExitOf(road));
        }
        else if (_offRoads.Remove(road))
        {
            plan.Roads.Add(road);
            _offExits.Remove(ExitOf(road));
        }
        // The outskirts' streets go round the link roads and branch off them.
        _ = PlanOutskirtsAsync();
        ShowPreview();
    }

    /// <summary>Resize arrows over the box's edges and a hand over link roads, so it's clear they can be grabbed.</summary>
    private void OnCursorMoved(object? sender, Point? map)
    {
        if (World is not { } world || _vm.SelectedTool != EditorTool.Town || IsDragging || _map.IsPanning) return;
        Cursor? cursor = null;
        if (map is { } m && _selection is { } box)
        {
            var grid = new Point(m.X, world.Size - m.Y);
            cursor = EdgesAt(box, grid) switch
            {
                Edges.West or Edges.East => Cursors.SizeWE,
                Edges.North or Edges.South => Cursors.SizeNS,
                Edges.West | Edges.North or Edges.East | Edges.South => Cursors.SizeNWSE,
                Edges.West | Edges.South or Edges.East | Edges.North => Cursors.SizeNESW,
                _ => RoadAt(grid) is not null ? Cursors.Hand : null,
            };
        }
        if (_map.Cursor != cursor) _map.Cursor = cursor;
    }

    /// <summary>
    /// Offers the township RWG would put here: allowed in the biome at the centre, sized for the selection. Once the
    /// user has picked a township themselves, their pick is kept.
    /// </summary>
    private void ChooseDefaultTownship(World world, GridRect selection)
    {
        if (_vm.TownshipPicked) return;
        if (TownGenerator.DefaultTownshipIn(world, _vm.Biomes, _vm.Mixer, selection) is not { } choice) return;
        _choosingDefault = true;
        try
        {
            _vm.SelectedTownship = _vm.Townships.FirstOrDefault(t => t.Name == choice.Name) ?? _vm.SelectedTownship;
        }
        finally
        {
            _choosingDefault = false;
        }
    }

    /// <summary>Reroll: plans again with a new seed.</summary>
    public void Reroll() => _vm.TownSeed = Random.Shared.Next(1, 1_000_000);

    private void ReplanWhenIdle()
    {
        if (_vm.IsBusy)
        {
            _replanPending = true;
            ShowPreview();
        }
        else Replan();
    }

    private void DropPlan()
    {
        StopPlanningStreets();
        _plan = null;
    }

    private void Replan()
    {
        DropPlan();
        _offRoads.Clear();
        if (World is not { } world || _selection is not { } selection) { ShowPreview(); return; }
        // Each time, as the biome under the box can have changed since it was drawn (#999).
        ChooseDefaultTownship(world, selection);
        if (_vm.SelectedTownship is not { } township || Organic && OrganicTown.TownshipIn(world, _vm.Biomes, _vm.Mixer, selection) is null)
        {
            ShowPreview();
            return;
        }
        if (Organic) township = OrganicTown.TownshipIn(world, _vm.Biomes, _vm.Mixer, selection)!;
        if (TownObstacles.Find(world, _vm.GeneratorPrefabs, _vm.Generate.Settings, selection, Tunnels?.Invoke()) is { } inTheWay)
        {
            _plan = new TownPlan { Township = township, Warnings = { inTheWay } };
            ShowPreview();
            return;
        }
        var options = new TownOptions(township, _vm.TownSeed)
        {
            Organic = Organic,
            ReplacePrefabs = _vm.TownReplace,
            Bridges = Bridges?.Invoke(),
            Tunnels = Tunnels?.Invoke(),
            ConnectRoads = _vm.TownRoads,
            LinkStyle = _vm.TownLinkStyle,
            AddParts = _vm.TownParts,
            AvoidRepeats = _vm.TownAvoidRepeats,
            Traders = _vm.TownTraders,
        };
        _plan = TownGenerator.Plan(world, _vm.GeneratorPrefabs, _vm.Mixer, _vm.Biomes, selection, options);
        _offRoads.Clear();
        foreach (var road in _plan.Roads.Where(r => _offExits.Contains(ExitOf(r))).ToList())
        {
            _plan.Roads.Remove(road);
            _offRoads.Add(road);
        }
        _ = PlanOutskirtsAsync();
        ShowPreview();
    }

    private bool Organic => _vm.SelectedTownship is { } picked && OrganicTown.IsEntry(picked);

    /// <summary>
    /// Plans the streets and POIs round an organic town's tiles in the background, as a big town's take a second or two.
    /// The tiles show at once and the rest follows. A build asked for meanwhile starts when they are ready.
    /// </summary>
    private async Task PlanOutskirtsAsync()
    {
        StopPlanningStreets();
        if (!Organic || World is not { } world || _selection is not { } selection || _plan is not { Tiles.Count: > 0 } plan) return;
        plan.Outskirts = null;
        using var request = new CancellationTokenSource();
        var cancel = request.Token;
        _planningStreets = request;
        try
        {
            var draft = new OutskirtDraft(world, plan, selection);
            var (library, mixer, biomes) = (_vm.GeneratorPrefabs, _vm.Mixer, _vm.Biomes);
            var outskirts = await Task.Run(() => draft.Plan(library, mixer, biomes, cancel), cancel);
            if (cancel.IsCancellationRequested) return;
            plan.Outskirts = outskirts;
        }
        catch (Exception) when (cancel.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            App.LogError(ex);
            Clear();
            _vm.Status = "Could not plan the streets of the organic town.";
            return;
        }
        bool build = _buildWhenPlanned && !_vm.IsBusy;
        if (build) _buildWhenPlanned = false;
        StopPlanningStreets();
        ShowPreview();
        if (build) Accept();
    }

    /// <summary>Stops planning streets for a plan that changed or went away, and forgets a build that waited for them.</summary>
    private void StopPlanningStreets()
    {
        _planningStreets?.Cancel();
        _planningStreets = null;
        if (_buildWhenPlanned) _vm.Status = "The town was not built: its plan changed or was cancelled.";
        _buildWhenPlanned = false;
    }

    /// <summary>Reads the POIs' entrances while the user draws the box: the first town would wait a second or two for them.</summary>
    private void ReadPoisAhead()
    {
        var library = _vm.GeneratorPrefabs;
        _ = Task.Run(() => OutskirtDraft.ReadPois(library));
    }

    /// <summary>Raised when the Town tool commits a built town.</summary>
    public event EventHandler? TownBuilt;

    /// <summary>Enter: builds the planned town as one undo step.</summary>
    public bool Accept()
    {
        if (World is not { } world || _plan is not { Tiles.Count: > 0 } plan || _selection is not { } box) return false;
        if (_planningStreets is not null)
        {
            _buildWhenPlanned = true;
            _vm.Status = "The town is built as soon as its streets are planned.";
            return true;
        }
        // Something placed since the plan was made, such as a POI group with street tiles, can be in the way now.
        if (TownObstacles.Find(world, _vm.GeneratorPrefabs, _vm.Generate.Settings, box, Tunnels?.Invoke()) is not null)
        {
            Replan();
            return true;
        }
        string name = Organic ? "organic town" : plan.Township.Name;
        var session = _edits.Begin(world, $"Build {name}");
        var changed = GridRect.Empty;
        int featuresOut = 0;
        // On failure the plan stays, so it can be built again or cancelled.
        if (!_edits.Step(session, s =>
                (changed, featuresOut) = DrawnTown.Build(world, _vm.GeneratorPrefabs, plan, box,
                    _vm.Generate.Settings, Bridges?.Invoke(), s, Tunnels?.Invoke()))) return true;
        _map.InvalidateRegion(changed);
        _map.InvalidateRegion(session.Bounds);
        if (_edits.Commit(session)) TownBuilt?.Invoke(this, EventArgs.Empty);
        _vm.Status = $"Built {(Organic ? "an" : "a")} {name}: {plan.Tiles.Count} tiles, {plan.PoiCount + (plan.Outskirts?.Lots.Count ?? 0)} POIs"
                     + (plan.TraderCount > 0 ? $" ({plan.TraderCount} trader{(plan.TraderCount == 1 ? "" : "s")})" : "")
                     + GenerateSettingsText.Repeats(Repeats(plan))
                     + (plan.Roads.Count > 0 ? $", {plan.Roads.Count} link road{(plan.Roads.Count == 1 ? "" : "s")}" : "")
                     + (plan.Removed.Count > 0 ? $"; replaced {plan.Removed.Count} prefabs." : ".")
                     + GenerateSettingsText.FeaturesInTheWay(featuresOut);
        Clear();
        return true;
    }

    /// <summary>Esc: drops the plan and selection. Returns false if there was nothing to cancel.</summary>
    public bool Cancel()
    {
        if (_selection is null && _plan is null && _drag is null) return false;
        Clear();
        return true;
    }

    /// <summary>After undo/redo, a new world or a tool change: plans again on the current world, or clears.</summary>
    public void Refresh()
    {
        _dragStart = null;
        _resize = Edges.None;
        if (World is null || _vm.SelectedTool != EditorTool.Town)
        {
            Clear();
            if (!_map.IsPanning) _map.Cursor = null;
        }
        else if (_selection is not null) ReplanWhenIdle();
        else ShowPreview();
    }

    private void Clear()
    {
        _dragStart = null;
        _resize = Edges.None;
        _drag = null;
        _selection = null;
        DropPlan();
        _replanPending = false;
        _offExits.Clear();
        _offRoads.Clear();
        ShowPreview();
    }

    // ---- display -------------------------------------------------------------

    private void ShowPreview()
    {
        _vm.HasTownPlan = _plan is { Tiles.Count: > 0 };
        _vm.CanCancelTown = _selection is not null || _plan is not null || _drag is not null;
        IReadOnlyList<PoiBesideTown> tooClose = World is { } shown && _plan is { } near ? PoisBesideTown.TooClose(shown, _vm.GeneratorPrefabs, [near]) : [];
        ShowTexts(tooClose);
        if (World is not { } world || (_selection is null && _drag is null))
        {
            _map.TownPreview = null;
            return;
        }
        Rect MapRect(GridRect r) => new(r.X0, world.Size - r.Z1, r.X1 - r.X0, r.Z1 - r.Z0);
        var selection = _selection ?? GridRect.Empty;

        if (_plan is not { } plan)
        {
            var cells = TownGenerator.CellsIn(world, selection);
            int across = (selection.X1 - selection.X0) / Cell, up = (selection.Z1 - selection.Z0) / Cell;
            bool tooSmall = cells.Count == 0;
            _map.TownPreview = new TownPreview(MapRect(selection), [], [], [], [], [])
            {
                Drag = _drag is { } d ? MapRect(d) : null,
                Cells = cells.Select(c => MapRect(new GridRect(selection.X0 + c.Cx * Cell, selection.Z0 + c.Cz * Cell,
                    selection.X0 + c.Cx * Cell + Cell, selection.Z0 + c.Cz * Cell + Cell))).ToList(),
                TooSmall = tooSmall,
            };
            var drag = _drag ?? selection;
            if (!NoTownship)
                _vm.TownFacts = [[new(tooSmall
                    ? ToolCardText.TownTooSmall(drag.X1 - drag.X0, drag.Z1 - drag.Z0)
                    : ToolCardText.TownBox(across, up, Cell, cells.Count))]];
            return;
        }

        var removed = plan.Removed
            .Where(p => _vm.Prefabs.Find(p.Name) is not { IsPart: true })
            .Select(p => MapRect(PrefabPlacer.Footprint(world, p, _vm.Prefabs))).ToList();
        var roads = plan.Roads.Select(r => (IReadOnlyList<Point>)r.Points.Select(v => new Point(v.X, world.Size - v.Y)).ToList()).ToList();
        var off = _offRoads.Select(r => (IReadOnlyList<Point>)r.Points.Select(v => new Point(v.X, world.Size - v.Y)).ToList()).ToList();
        _map.TownPreview = TownPlanPreview.Create(world, _map, _vm.GeneratorPrefabs, plan, plan.Tiles, MapRect(selection))
            with { Removed = removed, Roads = roads, OffRoads = off, Handles = true, TooClose = [.. tooClose.Select(p => MapRect(p.Cells))] };
    }

    private int? Repeats(TownPlan plan) => plan.CountRepeats(_vm.GeneratorPrefabs, plan.Outskirts);

    /// <summary>A finished box that has no township to plan it with.</summary>
    private bool NoTownship => _selection is not null && !IsDragging && _vm.SelectedTownship is null;

    /// <summary>The map card's text and facts, and the warning over the Build button.</summary>
    private void ShowTexts(IReadOnlyList<PoiBesideTown> tooClose)
    {
        if (_vm.SelectedTool != EditorTool.Town || World is null)
        {
            _vm.TownCard = ToolCard.Empty;
            _vm.TownFacts = [];
            _vm.TownWarningCritical = false;
            _vm.TownWarning = "";
            return;
        }
        bool box = _plan is not null || _resize != Edges.None || _selection is not null && _dragStart is null;
        _vm.TownCard = ToolCards.Town(box, _vm.HasTownPlan, (_plan?.Roads.Count ?? 0) + _offRoads.Count > 0);

        var (warning, critical) = _plan is { } planned ? ToolCardText.TownWarning(planned.Tiles.Count,
                ToolCardText.SteepBanks(tooClose) is { } banks ? [.. planned.Warnings, banks] : planned.Warnings)
            : !NoTownship ? ("", false)
            : (_vm.Prefabs.Count == 0
                ? "No game data: set the game folder under Edit > Game Folder to plan towns."
                : "No townships to build in rwgmixer.xml.", true);
        _vm.TownWarningCritical = critical;
        _vm.TownWarning = warning;

        if (_plan is not { Tiles.Count: > 0 } plan)
        {
            // The size line of a box being dragged is added with its preview.
            _vm.TownFacts = [];
            return;
        }
        var (min, max) = plan.Township.Tiles;
        var outskirts = plan.Outskirts;
        _vm.TownFacts = ToolCardText.TownFacts(new TownFactValues(GameNames.Township(plan.Township.Name), min, max, plan.Tiles.Count,
            plan.PoiCount + (outskirts?.Lots.Count ?? 0), plan.TraderCount, plan.PartCount + (outskirts?.Parts.Count ?? 0), plan.Ground,
            plan.Removed.Count, plan.Roads.Count, _offRoads.Count)
        {
            Repeats = Repeats(plan), OutskirtStreets = outskirts?.StreetLength, PlanningStreets = _planningStreets is not null,
        });
    }
}
