using System.Collections.Immutable;
using System.Windows;
using System.Windows.Media;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using static MapEditor.App.Map.Freezables;

namespace MapEditor.App.Map;

public sealed partial class MapView
{
    private static readonly Brush PlannedRoadBrush = Frozen(new SolidColorBrush(Color.FromRgb(235, 54, 64)));
    private static readonly Brush SelectedRoadBrush = Frozen(new SolidColorBrush(Color.FromRgb(58, 149, 255)));
    private static readonly Brush HoverRoadBrush = Frozen(new SolidColorBrush(Color.FromRgb(255, 146, 151)));
    private static readonly Brush HoverSelectedRoadBrush = Frozen(new SolidColorBrush(Color.FromRgb(146, 200, 255)));
    private static readonly Brush RoadPlanOutline = Frozen(new SolidColorBrush(Color.FromRgb(38, 26, 35)));
    private static readonly Pen RoadPlanWarningPen = Frozen(new Pen(Brushes.Black, 1.5));
    private static readonly Pen RoadPlanBandPen = Frozen(new Pen(SelectedRoadBrush, 2) { DashStyle = DashStyles.Dash });
    private static readonly Pen RoadPlanInvalidBandPen = Frozen(new Pen(Brushes.Orange, 3) { DashStyle = DashStyles.Dash });
    private static readonly Pen RoadPlanBandOutline = Frozen(new Pen(RoadPlanOutline, 4));

    private RoadPlan? _roadPlan;
    private int _roadPlanSize;
    private readonly record struct RoadPlanPath(PlannedRoad Road, StreamGeometry Geometry, Rect Bounds);
    private readonly record struct RoadPlanStyle(bool Country, bool Removed, bool Selected, bool Hover);

    private RoadPlanPath[]? _roadPlanPaths;
    private RoadPlanPath[]? _roadDragPaths;
    private PlannedRoad[] _roadDragRoads = [];
    private int _roadPlanZoomBucket;
    private readonly Dictionary<RoadPlanStyle, (Pen Outline, Pen Surface)> _roadPlanPens = [];
    private double _roadPlanPenScale;
    private Grid<byte>? _roadPlanBuiltRoads;
    private int _roadPlanBuiltRoadVersion;
    private ImmutableArray<(int RoadIndex, RoadPlanPoint End)> _openRoadEnds = [];
    private HashSet<PlannedRoad> _hiddenPlanRoads = new(ReferenceEqualityComparer.Instance);
    private Point[] _roadDragBand = [];
    private bool _roadDragWarning;
    private int? _selectedPlanRoad;
    private int? _hoverPlanRoad;
    private Point? _roadGrabHandle;

    public bool ShowRoadInteraction(int? selected, int? hover, Point? handle)
    {
        if ((selected, hover, handle) == (_selectedPlanRoad, _hoverPlanRoad, _roadGrabHandle)) return false;
        (_selectedPlanRoad, _hoverPlanRoad, _roadGrabHandle) = (selected, hover, handle);
        InvalidateVisual();
        return true;
    }

    public void ShowRoadDrag(RoadPlan? preview, Point[] band, bool warning)
    {
        _roadDragBand = band;
        _roadDragWarning = warning;
        _roadDragPaths = null;
        if (_roadPlan is { } plan && preview is not null)
        {
            var originalLines = plan.Roads.Select(r => r.Line).ToHashSet();
            var previewLines = preview.Roads.Select(r => r.Line).ToHashSet();
            _roadDragRoads = [.. preview.Roads.Where(r => !originalLines.Contains(r.Line))];
            _hiddenPlanRoads = new(plan.Roads.Where(r => !previewLines.Contains(r.Line)), ReferenceEqualityComparer.Instance);
        }
        else
        {
            _roadDragRoads = [];
            _hiddenPlanRoads.Clear();
        }
        InvalidateVisual();
    }

    public ImmutableArray<(int RoadIndex, RoadPlanPoint End)> ShowRoadPlan(RoadPlan? plan, World? world)
    {
        if (world is null) plan = null;
        int size = world?.Size ?? 0;
        bool planChanged = !ReferenceEquals(plan, _roadPlan) || size != _roadPlanSize;
        if (planChanged)
        {
            _roadPlan = plan;
            _roadPlanSize = size;
            _roadPlanPaths = null;
            // Road indexes belong to the old plan: a deleted road shortens the list.
            (_selectedPlanRoad, _hoverPlanRoad, _roadGrabHandle) = (null, null, null);
            ShowRoadDrag(null, [], false);
        }
        var roads = plan is null ? null : world?.Roads;
        int version = roads?.Version ?? 0;
        if (planChanged || !ReferenceEquals(roads, _roadPlanBuiltRoads) || version != _roadPlanBuiltRoadVersion)
        {
            _roadPlanBuiltRoads = roads;
            _roadPlanBuiltRoadVersion = version;
            _openRoadEnds = plan is null ? [] : HighwayStage.OpenRoadEnds(world!, plan);
            InvalidateVisual();
        }
        return _openRoadEnds;
    }

    private RoadPlanPath[] MakeRoadPlanPaths(IEnumerable<PlannedRoad> roads, int zoomBucket)
    {
        double tolerance = Math.ScaleB(0.125, -zoomBucket);
        return [.. roads.Select(road => MakeRoadPlanPath(road, tolerance))];
    }

    private RoadPlanPath MakeRoadPlanPath(PlannedRoad road, double tolerance)
    {
        // Use the full line for dashed roads to keep the dash positions along the route.
        var line = road.Removed ? road.Line : RoadPlanLine.Simplify(road.Line, tolerance);
        var geometry = new StreamGeometry();
        if (!line.IsDefaultOrEmpty)
        {
            using var context = geometry.Open();
            context.BeginFigure(RoadPlanMapPoint(line[0]), isFilled: false, isClosed: false);
            context.PolyLineTo(line.Skip(1).Select(RoadPlanMapPoint).ToArray(), isStroked: true, isSmoothJoin: true);
        }
        geometry.Freeze();
        return new(road, geometry, geometry.Bounds);
    }

    private Point RoadPlanMapPoint(RoadPlanPoint p) => new(p.X, _roadPlanSize - p.Z);

    private void DrawRoadPlan(DrawingContext dc)
    {
        if (_roadPlan is null) return;
        if (_roadPlanPenScale != _scale)
        {
            _roadPlanPens.Clear();
            _roadPlanPenScale = _scale;
        }

        // Rebuild at powers of two. Keep the line within a quarter device pixel throughout each bucket.
        int zoomBucket = Math.ILogB(_scale * PixelsPerDip);
        if (_roadPlanZoomBucket != zoomBucket)
        {
            _roadPlanZoomBucket = zoomBucket;
            _roadPlanPaths = _roadDragPaths = null;
        }
        _roadPlanPaths ??= MakeRoadPlanPaths(_roadPlan.Roads, zoomBucket);
        _roadDragPaths ??= MakeRoadPlanPaths(_roadDragRoads, zoomBucket);

        var visible = VisibleMapRect;
        visible.Inflate(7 / _scale, 7 / _scale);
        var active = new List<(PlannedRoad Road, StreamGeometry Path, bool Selected, bool Hover)>();
        dc.PushTransform(new MatrixTransform(_scale, 0, 0, _scale, -_origin.X * _scale, -_origin.Y * _scale));
        for (int i = 0; i < _roadPlanPaths.Length; i++)
        {
            var (road, path, bounds) = _roadPlanPaths[i];
            if (_hiddenPlanRoads.Contains(road) || !visible.IntersectsWith(bounds)) continue;
            bool selected = IsPartOf(i, road, _selectedPlanRoad), hover = IsPartOf(i, road, _hoverPlanRoad);
            if (selected || hover) active.Add((road, path, selected, hover));
            else DrawPath(road, path, selected: false, hover: false);
        }
        foreach (var (road, path, selected, hover) in active)
            DrawPath(road, path, selected, hover);
        foreach (var (road, path, bounds) in _roadDragPaths)
            if (visible.IntersectsWith(bounds)) DrawPath(road, path, selected: true, hover: false);
        dc.Pop();
        foreach (var town in _roadPlan.Unconnected)
            DrawWarning(town);
        foreach (var (_, end) in _openRoadEnds)
            DrawWarning(end);
        for (int i = 1; i < _roadDragBand.Length; i++)
        {
            var from = MapToScreen(_roadDragBand[i - 1]);
            var to = MapToScreen(_roadDragBand[i]);
            dc.DrawLine(RoadPlanBandOutline, from, to);
            dc.DrawLine(_roadDragWarning ? RoadPlanInvalidBandPen : RoadPlanBandPen, from, to);
        }
        if (_roadGrabHandle is { } handle)
        {
            var at = MapToScreen(handle);
            dc.DrawEllipse(_hoverPlanRoad is int index && IsPartOf(index, _roadPlan.Roads[index], _selectedPlanRoad)
                ? HoverSelectedRoadBrush : HoverRoadBrush, RoadPlanWarningPen, at, 5, 5);
        }

        bool IsPartOf(int i, PlannedRoad road, int? other) =>
            other is int index && (i == index || road.Crossing is int crossing && _roadPlan.Roads[index].Crossing == crossing);

        void DrawWarning(RoadPlanPoint location)
        {
            var point = MapToScreen(RoadPlanMapPoint(location));
            dc.DrawEllipse(Brushes.Gold, RoadPlanWarningPen, point, 8, 8);
            dc.DrawLine(RoadPlanWarningPen, point + new Vector(0, -4), point + new Vector(0, 1));
            dc.DrawEllipse(Brushes.Black, null, point + new Vector(0, 4), 1, 1);
        }

        void DrawPath(PlannedRoad road, StreamGeometry path, bool selected, bool hover)
        {
            var style = new RoadPlanStyle(road.Kind == HighwayKind.Country, road.Removed, selected, hover);
            var (outline, surface) = RoadPlanPens(style);
            if (road.Removed) dc.PushOpacity(0.62);
            dc.DrawGeometry(null, outline, path);
            dc.DrawGeometry(null, surface, path);
            if (road.Removed) dc.Pop();
        }
    }

    private (Pen Outline, Pen Surface) RoadPlanPens(RoadPlanStyle style)
    {
        if (_roadPlanPens.TryGetValue(style, out var pens)) return pens;
        double radius = style.Country ? HighwayStage.CountryRadius : HighwayStage.HighwayRadius;
        double width = Math.Clamp(radius * _scale, 3, 8) + (style.Hover ? 1 : 0);
        var brush = style.Selected ? style.Hover ? HoverSelectedRoadBrush : SelectedRoadBrush
            : style.Hover ? HoverRoadBrush : PlannedRoadBrush;
        pens = (Stroke(RoadPlanOutline, width + 2), Stroke(brush, width));
        _roadPlanPens.Add(style, pens);
        return pens;

        Pen Stroke(Brush colour, double thickness) => Frozen(new Pen(colour, thickness / _scale)
        {
            DashStyle = style.Removed ? new DashStyle([10 / thickness, 6 / thickness], 0) : DashStyles.Solid,
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round,
        });
    }
}
