using System.Windows;
using System.Windows.Media;
using static MapEditor.App.Map.Freezables;

namespace MapEditor.App.Map;

internal sealed record CameraPathOverlay(IReadOnlyList<Point> Curve, IReadOnlyList<Point> Handles, int? Selected);

public partial class MapView
{
    private static readonly Pen CameraPathOutline = Frozen(new Pen(Brushes.Black, 4));
    private static readonly Pen CameraPathLine = Frozen(new Pen(Brushes.DeepSkyBlue, 2));
    private static readonly Pen CameraHandleOutline = Frozen(new Pen(Brushes.Black, 1.5));
    private CameraPathOverlay? _cameraPath;

    internal CameraPathOverlay? CameraPath
    {
        get => _cameraPath;
        set
        {
            if (ReferenceEquals(_cameraPath, value)) return;
            _cameraPath = value;
            InvalidateVisual();
        }
    }

    private void DrawCameraPath(DrawingContext dc)
    {
        if (_cameraPath is not { Handles.Count: > 0 } path) return;
        if (path.Curve.Count > 1)
        {
            var curve = new StreamGeometry();
            using (var context = curve.Open())
            {
                context.BeginFigure(MapToScreen(path.Curve[0]), false, false);
                context.PolyLineTo(path.Curve.Skip(1).Select(MapToScreen).ToArray(), true, true);
            }
            curve.Freeze();
            dc.DrawGeometry(null, CameraPathOutline, curve);
            dc.DrawGeometry(null, CameraPathLine, curve);

            int middle = path.Curve.Count / 2;
            var tip = MapToScreen(path.Curve[middle]);
            Vector direction = tip - MapToScreen(path.Curve[middle - 1]);
            if (direction.LengthSquared > 0)
            {
                direction.Normalize();
                Vector normal = new(-direction.Y, direction.X);
                DrawArrow(CameraPathOutline);
                DrawArrow(CameraPathLine);

                void DrawArrow(Pen pen)
                {
                    dc.DrawLine(pen, tip, tip - direction * 10 + normal * 5);
                    dc.DrawLine(pen, tip, tip - direction * 10 - normal * 5);
                }
            }
        }
        for (int i = 0; i < path.Handles.Count; i++)
        {
            var at = MapToScreen(path.Handles[i]);
            Brush fill = path.Selected == i ? Brushes.Gold : Brushes.DeepSkyBlue;
            if (i == 0) dc.DrawRectangle(fill, CameraHandleOutline, new Rect(at.X - 5, at.Y - 5, 10, 10));
            else dc.DrawEllipse(fill, CameraHandleOutline, at, 4, 4);
        }
    }
}
