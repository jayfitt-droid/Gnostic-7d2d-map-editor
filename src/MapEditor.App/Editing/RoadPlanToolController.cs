using System.Windows;
using System.Windows.Input;
using MapEditor.App.Map;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.App.Editing;

/// <summary>Selection and live route previews for the Generate panel's road plan.</summary>
internal sealed class RoadPlanToolController
{
    public enum EditKind { ChangeRoute, JoinTowns, JoinTownToRoad }

    private sealed class Drag(RoadPlan plan, int? road, HighwayStage.Town? town)
    {
        public RoadPlan Plan { get; } = plan;
        public int? Road { get; } = road;
        public HighwayStage.Town? Town { get; } = town;
        public LatestRoadSearch Requests { get; } = new();
        public HighwayStage.RoadEditContext? Context { get; set; }
        public LatestRoadSearch.Request? Completed { get; set; }
        public RoadPlan? Result { get; set; }
        public bool Started { get; set; }
        public bool Preparing { get; set; }
        public bool Released { get; set; }
    }

    private readonly MapView _map;
    private readonly MainViewModel _vm;
    private readonly Func<Point, bool> _prefabOrSpawnAt;
    private readonly Func<IReadOnlyList<HighwayStage.Town>> _readTowns;
    private readonly Func<RoadPlan, int?, Task<HighwayStage.RoadEditContext?>> _prepare;
    private readonly Func<HighwayStage.RoadEditContext, RoadPlan, EditKind, bool> _commit;
    private IReadOnlyList<HighwayStage.Town>? _towns;
    private Drag? _drag;
    private Drag? _searching;
    private (RoadPlan Plan, int Road)? _selectPress;
    private PlannedRoad? _selected;
    private Point? _pointer;

    public RoadPlanToolController(MapView map, MainViewModel vm, Func<Point, bool> prefabOrSpawnAt,
        Func<IReadOnlyList<HighwayStage.Town>> readTowns, Func<RoadPlan, int?, Task<HighwayStage.RoadEditContext?>> prepare,
        Func<HighwayStage.RoadEditContext, RoadPlan, EditKind, bool> commit)
    {
        _map = map;
        _vm = vm;
        _prefabOrSpawnAt = prefabOrSpawnAt;
        _readTowns = readTowns;
        _prepare = prepare;
        _commit = commit;
        _map.ToolInput += OnToolInput;
        _map.CursorMoved += (_, point) =>
        {
            _pointer = point;
            UpdateHover();
        };
    }

    public bool IsDragging => _drag is not null;

    private World? _world;
    public World? World
    {
        get => _world;
        set
        {
            if (ReferenceEquals(_world, value)) return;
            _world = value;
            _selected = null;
            _pointer = null;
            InvalidateGround();
            Refresh();
        }
    }

    private RoadPlan? Plan => _vm.Generate.PlannedRoads;
    private bool Active => _vm.SelectedTool == EditorTool.RoadPlan && !_vm.IsLandMode;
    // An empty list isn't kept: before the game data loads there are no towns to read yet.
    private IReadOnlyList<HighwayStage.Town> Towns => _towns is { Count: > 0 } towns ? towns : _towns = _readTowns();

    public int? SelectedIndex
    {
        get
        {
            if (_selected is not { } selected || Plan is not { } plan) return null;
            int index = plan.Roads.IndexOf(selected, 0, ReferenceEqualityComparer.Instance);
            return index >= 0 ? index : null;
        }
    }

    public void SelectRoad(int index)
    {
        if (Plan is { } plan && (uint)index < plan.Roads.Length) _selected = plan.Roads[index];
        UpdateHover();
    }

    public bool CanGrab(Point point) => !_vm.IsBusy && Plan is { } plan && Hit(plan, point) is not null;

    public void InvalidateGround()
    {
        _towns = null;
        _selectPress = null;
        CancelDrag(releaseCapture: true);
    }

    public bool Escape()
    {
        if (_drag is not null)
        {
            CancelDrag(releaseCapture: true);
            UpdateHover();
            return true;
        }
        if (_selected is null) return false;
        _selected = null;
        UpdateHover();
        return true;
    }

    public void Refresh()
    {
        if (!Active || !ReferenceEquals(_drag?.Plan, Plan) || _vm.IsBusy && _drag is { Preparing: false })
            CancelDrag(releaseCapture: true);
        if (SelectedIndex is null) _selected = null;
        RefreshWarnings();
        UpdateHover();
    }

    public void RefreshWarnings() => _vm.Generate.UpdateOpenRoadWarning(_map.ShowRoadPlan(Plan, World));

    private void CancelDrag(bool releaseCapture = false)
    {
        if (_drag is not { } drag) return;
        try
        {
            ClearDrag();
            if (releaseCapture && !drag.Released) _map.ReleaseMouseCapture();
        }
        finally
        {
            DisposeIfIdle(drag);
        }
    }

    private void ClearDrag()
    {
        _drag = null;
        _map.ShowRoadDrag(null, [], false);
    }

    private void DisposeIfIdle(Drag drag)
    {
        if (!ReferenceEquals(_searching, drag)) drag.Context?.Dispose();
    }

    private RoadPlanPoint Grid(Point point) => new((float)point.X, (float)(World!.Size - point.Y));
    private Point MapPoint(RoadPlanPoint point) => new(point.X, World!.Size - point.Z);
    private (int Index, RoadPlanPoint Point)? Hit(RoadPlan plan, Point point, bool includeRemoved = true) =>
        World is null ? null : HighwayStage.NearestRoad(plan, Grid(point), (float)(7 / _map.Scale), includeRemoved);

    private void UpdateHover()
    {
        if (!Active)
        {
            if (_map.ShowRoadInteraction(null, null, null) && !_map.IsPanning && _map.Cursor is { } cursor
                && (cursor == Cursors.Hand || cursor == Cursors.SizeAll))
                _map.Cursor = null;
            return;
        }

        bool moving = _drag is { Started: true, Released: false };
        var hit = !moving && !_vm.IsBusy && Plan is { } plan && _pointer is { } point ? Hit(plan, point) : null;
        Point? handle = hit is { } road ? MapPoint(road.Point) : null;
        _map.ShowRoadInteraction(SelectedIndex, hit?.Index, handle);
        if (_map.IsPanning) return;
        bool town = !moving && !_vm.IsBusy && World is not null && Plan is not null && _pointer is { } at
            && HighwayStage.HitTown(Towns, Grid(at)) is not null;
        _map.Cursor = moving ? Cursors.SizeAll : handle.HasValue || town ? Cursors.Hand : null;
    }

    private void OnToolInput(object? sender, ToolInputEventArgs e)
    {
        if (World is null || Plan is not { } plan || _vm.IsLandMode) return;
        if (_vm.IsSelectTool)
        {
            if (e.Phase == ToolPhase.Down)
                _selectPress = !_vm.IsBusy && !_prefabOrSpawnAt(e.MapPoint) && Hit(plan, e.MapPoint) is { } hit
                    ? (plan, hit.Index) : null;
            if (e.Phase != ToolPhase.Up) return;
            var press = _selectPress;
            _selectPress = null;
            if (!_vm.IsBusy && !e.CaptureLost && !e.DragThresholdPassed && press is { } pick && ReferenceEquals(pick.Plan, plan))
            {
                _selected = plan.Roads[pick.Road];
                _vm.SelectedTool = EditorTool.RoadPlan;
            }
            return;
        }
        if (!Active) return;
        _pointer = e.CaptureLost ? null : e.MapPoint;
        if (e.Phase == ToolPhase.Down && !_vm.IsBusy && _drag is not { Released: true })
        {
            var hit = Hit(plan, e.MapPoint);
            int? town = hit is { } road && !plan.Roads[road.Index].Removed
                ? null : HighwayStage.HitTown(Towns, Grid(e.MapPoint));
            CancelDrag();
            _drag = new Drag(plan, hit?.Index, town is int id ? Towns[id] : null);
        }
        else if (_drag is { Released: false } drag)
        {
            if (e.CaptureLost) CancelDrag();
            else if (e.Phase == ToolPhase.Up && !e.DragThresholdPassed && !drag.Started)
            {
                _selected = drag.Road is int index ? plan.Roads[index] : null;
                CancelDrag();
            }
            else if (e.DragThresholdPassed || drag.Started)
            {
                var point = Grid(e.MapPoint);
                var join = drag.Town is not null;
                if (!join && (drag.Road is not int index || plan.Roads[index].Removed))
                {
                    if (e.Phase == ToolPhase.Up) CancelDrag();
                    return;
                }

                drag.Released = e.Phase == ToolPhase.Up;
                var targetTown = join ? HighwayStage.HitTown(Towns, point) : null;
                var targetRoad = join && targetTown is null ? Hit(plan, e.MapPoint, includeRemoved: false)?.Index : null;
                bool canSearch = !join || targetRoad is not null || targetTown is not null && targetTown != drag.Town!.Id;
                if (canSearch)
                    drag.Requests.Set(targetTown is null ? point : default, targetTown, targetRoad);
                else drag.Requests.Clear();

                if (!canSearch || join && (drag.Completed?.TargetTown != targetTown || drag.Completed?.TargetRoad != targetRoad))
                    drag.Result = null;
                if (drag.Result is null)
                {
                    bool failed = drag.Requests.IsCurrent(drag.Completed);
                    _map.ShowRoadDrag(null, RubberBand(drag, e.MapPoint), failed);
                }

                if (!canSearch && drag.Released)
                {
                    CancelDrag();
                    _vm.Status = "Release over another town or a planned road to join it.";
                }
                else if (!drag.Started)
                {
                    drag.Started = true;
                    _ = PrepareAsync(drag);
                }
                else
                {
                    FinishIfReady(drag);
                    StartSearch();
                }
            }
        }
        UpdateHover();
    }

    private Point[] RubberBand(Drag drag, Point end)
    {
        if (drag.Town is { } town) return [new(town.Centre.X, World!.Size - town.Centre.Y), end];
        var line = drag.Plan.Roads[drag.Road!.Value].Line;
        return [MapPoint(line[0]), end, MapPoint(line[^1])];
    }

    private async Task PrepareAsync(Drag drag)
    {
        try
        {
            drag.Preparing = true;
            var context = await _prepare(drag.Plan, drag.Town is null ? drag.Road : null);
            if (!ReferenceEquals(drag, _drag))
            {
                context?.Dispose();
                return;
            }
            if (context is null) CancelDrag();
            else
            {
                drag.Context = context;
                StartSearch();
            }
        }
        catch (Exception ex)
        {
            SearchFailed(drag, ex);
        }
        finally
        {
            drag.Preparing = false;
            UpdateHover();
        }
    }

    private void StartSearch()
    {
        if (_searching is not null || _drag is not { Context: { } context } drag || drag.Requests.Current is not { } request
            || ReferenceEquals(request, drag.Completed)) return;
        _ = SearchAsync(drag, context, request);
    }

    private async Task SearchAsync(Drag drag, HighwayStage.RoadEditContext context, LatestRoadSearch.Request request)
    {
        _searching = drag;
        try
        {
            var result = await Task.Run(() => request switch
            {
                { TargetTown: int town } => context.JoinTowns(drag.Town!.Id, town),
                { TargetRoad: int road } => context.JoinTownToRoad(drag.Town!.Id, road, request.Via),
                _ => context.ChangeRoute(request.Via),
            });
            if (ReferenceEquals(drag, _drag) && drag.Requests.IsCurrent(request))
            {
                drag.Completed = request;
                drag.Result = result;
                if (result is not null) _map.ShowRoadDrag(result, [], false);
                else if (_pointer is { } point) _map.ShowRoadDrag(null, RubberBand(drag, point), true);
                FinishIfReady(drag);
            }
            // The pointer moved on while this search ran. Still show the route it found, so the preview keeps up
            // during a long drag; only a result for the current request is ever committed.
            else if (ReferenceEquals(drag, _drag) && result is not null && drag.Requests.Current is { } current
                && current.TargetTown == request.TargetTown && current.TargetRoad == request.TargetRoad)
                _map.ShowRoadDrag(result, [], false);
        }
        catch (Exception ex)
        {
            if (drag.Requests.IsCurrent(request)) SearchFailed(drag, ex);
            else App.LogError(ex);
        }
        finally
        {
            _searching = null;
            if (!ReferenceEquals(drag, _drag)) context.Dispose();
            StartSearch();
        }
    }

    private void SearchFailed(Drag drag, Exception error)
    {
        App.LogError(error);
        if (!ReferenceEquals(drag, _drag)) return;
        CancelDrag();
        UpdateHover();
        _vm.Status = "Could not find the planned road route.";
    }

    private void FinishIfReady(Drag drag)
    {
        if (!drag.Released || drag.Completed is null || !drag.Requests.IsCurrent(drag.Completed)) return;
        var kind = drag.Completed switch
        {
            { TargetTown: not null } => EditKind.JoinTowns,
            { TargetRoad: not null } => EditKind.JoinTownToRoad,
            _ => EditKind.ChangeRoute,
        };
        try
        {
            ClearDrag();
            UpdateHover();
            if (drag.Result is not { } result)
            {
                _vm.Status = kind switch
                {
                    EditKind.JoinTowns => "No route could join these towns.",
                    EditKind.JoinTownToRoad => "No route could join the town to this road.",
                    _ => "No route could pass through that point.",
                };
                return;
            }
            if (!_commit(drag.Context!, result, kind) || kind != EditKind.ChangeRoute || drag.Road is not int index) return;
            var replacementBridge = result.Roads.LastOrDefault(r => r.Bridge is not null
                && !drag.Plan.Roads.Any(old => ReferenceEquals(old, r)));
            _selected = replacementBridge ?? result.Roads[index];
            UpdateHover();
        }
        finally
        {
            DisposeIfIdle(drag);
        }
    }
}
