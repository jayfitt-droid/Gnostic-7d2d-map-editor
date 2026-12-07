using System.Windows;
using System.Windows.Media;
using MapEditor.Core.GameLink;
using static MapEditor.App.Map.Freezables;

namespace MapEditor.App.Map;

/// <summary>Draws the playtest path independently of the live marker's opacity.</summary>
public sealed class PlayerTrailOverlay : FrameworkElement
{
    private const double OutlineWidth = 7;

    private static readonly Pen Outline = TrailPen(Brushes.Black, OutlineWidth);
    private static readonly Pen Stroke = TrailPen(Frozen(new SolidColorBrush(Color.FromRgb(255, 220, 0))), 4);

    private MapView? _map;
    private GameLinkTrail? _trail;
    private StreamGeometry? _geometry;
    private Rect _geometryArea;
    private Point _geometryOrigin;
    private double _geometryScale;

    internal void Attach(MapView map, GameLinkTrail trail)
    {
        _map = map;
        _trail = trail;
        map.ViewChanged += (_, _) =>
        {
            if (trail.PointCount > 0) InvalidateVisual();
        };
    }

    internal void TrailChanged()
    {
        _geometry = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_map is not { } map || _trail is not { PointCount: > 0 } trail) return;
        Rect visible = map.VisibleMapRect;
        double outlineMargin = OutlineWidth / (2 * map.Scale);
        visible.Inflate(outlineMargin, outlineMargin);
        if (_geometry is null || _geometryScale != map.Scale || !_geometryArea.Contains(visible))
        {
            // Keep a margin around the viewport so nearby pans can reuse the frozen geometry.
            _geometryArea = visible;
            _geometryArea.Inflate(visible.Width / 4, visible.Height / 4);
            _geometryOrigin = map.VisibleMapRect.TopLeft;
            _geometryScale = map.Scale;
            _geometry = BuildGeometry(map, trail, _geometryArea);
        }

        Point offset = map.MapToScreen(_geometryOrigin);
        dc.PushTransform(new TranslateTransform(offset.X, offset.Y));
        dc.DrawGeometry(null, Outline, _geometry);
        dc.DrawGeometry(null, Stroke, _geometry);
        dc.Pop();
    }

    private static StreamGeometry BuildGeometry(MapView map, GameLinkTrail trail, Rect area)
    {
        double minimumSquared = 1 / (map.Scale * map.Scale);
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            foreach (var segment in trail.Segments)
            {
                var points = segment.Points;
                if (points.Count < 2 || !area.IntersectsWith(new Rect(ToPoint(segment.Min), ToPoint(segment.Max))))
                    continue;

                Point last = ToPoint(points[0]);
                bool drawing = false;
                for (int i = 1; i < points.Count; i++)
                {
                    Point next = ToPoint(points[i]);
                    if (i < points.Count - 1 && (next - last).LengthSquared < minimumSquared) continue;

                    if (area.IntersectsWith(new Rect(last, next)))
                    {
                        if (!drawing) path.BeginFigure(map.MapToScreen(last), isFilled: false, isClosed: false);
                        path.LineTo(map.MapToScreen(next), isStroked: true, isSmoothJoin: false);
                        drawing = true;
                    }
                    else drawing = false;
                    last = next;
                }
            }
        }
        return Frozen(geometry);
    }

    private static Point ToPoint(GameLinkTrailPoint point) => new(point.MapX, point.MapY);

    private static Pen TrailPen(Brush brush, double width) => Frozen(new Pen(brush, width)
    {
        LineJoin = PenLineJoin.Round,
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
    });
}
