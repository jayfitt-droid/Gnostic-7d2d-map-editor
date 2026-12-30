using System.Globalization;
using System.Windows;
using System.Windows.Media;
using static MapEditor.App.Map.Freezables;

namespace MapEditor.App.Map;

/// <summary>
/// A Keep area's cells in map coordinates, the box round them, where its number goes, and how far a drag has moved the cells. The box
/// and the number have moved already.
/// </summary>
internal sealed record KeepAreaPicture(Geometry Cells, Rect Bounds, Point Middle, Vector Offset, bool IsBox);

/// <summary>The Keep areas in the order of the list, the selected one or -1, and the line of an outline that is being traced.</summary>
internal sealed record KeepAreaOverlay(IReadOnlyList<KeepAreaPicture> Areas, int Selected, bool Handles, IReadOnlyList<Point>? Trace);

public sealed partial class MapView
{
    private static readonly Color KeepColour = Color.FromRgb(0x35, 0xE0, 0xD0);
    private static readonly Brush KeepBrush = Frozen(new SolidColorBrush(KeepColour));
    // The dark line under the edge keeps it clear on snow and on water.
    private static readonly Brush KeepShadow = Frozen(new SolidColorBrush(Color.FromArgb(170, 4, 48, 44)));
    private static readonly Pen KeepPen = Frozen(new Pen(KeepBrush, 2)), KeepShadowPen = Frozen(new Pen(KeepShadow, 4));
    private static readonly Pen SelectedKeepPen = Frozen(new Pen(KeepBrush, 3.5)), SelectedKeepShadowPen = Frozen(new Pen(KeepShadow, 6));
    private static readonly Pen KeepClosurePen = DashedBoxPen(KeepBrush, 1.5, 4, 3);
    private static readonly Brush KeepLabelBackground = Frozen(new SolidColorBrush(Color.FromArgb(215, 6, 66, 60)));
    private static readonly GradientStopCollection KeepStripes = MakeKeepStripes();

    private KeepAreaOverlay? _keepAreas;

    internal KeepAreaOverlay? KeepAreas
    {
        get => _keepAreas;
        set
        {
            _keepAreas = value;
            InvalidateVisual();
        }
    }

    private static GradientStopCollection MakeKeepStripes()
    {
        Color stripe = Color.FromArgb(115, KeepColour.R, KeepColour.G, KeepColour.B), clear = Color.FromArgb(0, KeepColour.R, KeepColour.G, KeepColour.B);
        var stops = new GradientStopCollection([new(stripe, 0), new(stripe, 0.22), new(clear, 0.32), new(clear, 0.9), new(stripe, 1)]);
        stops.Freeze();
        return stops;
    }

    private void DrawKeepAreas(DrawingContext dc, Rect visible)
    {
        if (_keepAreas is not { } keep) return;
        // The stripes are as wide on screen at every zoom, and move with the map.
        const double stripe = 6.5;
        var origin = MapToScreen(new Point(0, 0));
        var start = new Point(origin.X % (2 * stripe), origin.Y % (2 * stripe));
        var stripes = new LinearGradientBrush(KeepStripes, start, new Point(start.X + stripe, start.Y + stripe))
        {
            MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Repeat,
        };
        stripes.Freeze();

        var margin = 8 / _scale;
        // The selected one last, so that no other edge covers it.
        foreach (int i in Enumerable.Range(0, keep.Areas.Count).OrderBy(i => i == keep.Selected))
        {
            var area = keep.Areas[i];
            if (!Rect.Inflate(area.Bounds, margin, margin).IntersectsWith(visible)) continue;
            // In screen coordinates, so the edge and the stripes keep their width. The cells themselves are not made again.
            var at = MapToScreen(new Point(area.Offset.X, area.Offset.Y));
            var cells = new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { area.Cells }, Transform = new MatrixTransform(_scale, 0, 0, _scale, at.X, at.Y) };
            bool selected = i == keep.Selected;
            dc.DrawGeometry(stripes, null, cells);
            dc.DrawGeometry(null, selected ? SelectedKeepShadowPen : KeepShadowPen, cells);
            dc.DrawGeometry(null, selected ? SelectedKeepPen : KeepPen, cells);

            var text = new FormattedText((i + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 13, Brushes.White, PixelsPerDip);
            var middle = MapToScreen(area.Middle);
            dc.DrawRoundedRectangle(KeepLabelBackground, null,
                new Rect(middle.X - text.Width / 2 - 6, middle.Y - text.Height / 2 - 2, text.Width + 12, text.Height + 4), 4, 4);
            dc.DrawText(text, new Point(middle.X - text.Width / 2, middle.Y - text.Height / 2));
            if (selected && keep.Handles && area.IsBox)
                DrawResizeHandles(dc, new Rect(MapToScreen(area.Bounds.TopLeft), MapToScreen(area.Bounds.BottomRight)));
        }

        if (keep.Trace is not { } trace) return;
        var path = TraceGeometry(trace, closed: false);
        dc.DrawLine(KeepClosurePen, MapToScreen(trace[^1]), MapToScreen(trace[0]));
        dc.DrawGeometry(null, KeepShadowPen, path);
        dc.DrawGeometry(null, KeepPen, path);
    }
}
