using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;

namespace MapEditor.App.Map;

/// <summary>Draws the project's tunnels on the map view. How they look is in <see cref="TunnelLook"/>.</summary>
internal static class TunnelDrawing
{
    private static readonly Brush AsphaltFill = Fill(TunnelLook.Road(RoadType.Asphalt));
    private static readonly Brush GravelFill = Fill(TunnelLook.Road(RoadType.Gravel));
    private static readonly Brush SelectedTint = Fill(TunnelLook.SelectedTint);
    private static readonly Pen EdgePen = Dashed(TunnelLook.Line), SelectedEdgePen = Dashed(TunnelLook.SelectedLine);
    private static readonly Pen BarPen = Solid(TunnelLook.Line, TunnelLook.BarWidth), SelectedBarPen = Solid(TunnelLook.SelectedLine, TunnelLook.BarWidth);
    private static readonly Pen BarHaloPen = Solid(TunnelLook.BarHaloColour, TunnelLook.BarHalo);

    /// <param name="toScreen">Turns a point in grid metres into one on screen.</param>
    public static void Draw(DrawingContext dc, TunnelOutline tunnel, bool selected, Func<Vector2, Point> toScreen)
    {
        Point[] left = [.. tunnel.Left.Select(toScreen)], right = [.. tunnel.Right.Select(toScreen)];
        var road = Line([.. left, .. right.Reverse()], closed: true);
        dc.DrawGeometry(tunnel.Tunnel.Surface == RoadType.Gravel ? GravelFill : AsphaltFill, null, road);
        if (selected) dc.DrawGeometry(SelectedTint, null, road);
        dc.DrawGeometry(null, selected ? SelectedEdgePen : EdgePen, Line(left, closed: false));
        dc.DrawGeometry(null, selected ? SelectedEdgePen : EdgePen, Line(right, closed: false));
        foreach (var portal in new[] { tunnel.StartPortal, tunnel.EndPortal })
        {
            var (a, b) = (toScreen(portal.From), toScreen(portal.To));
            var (from, to) = TunnelLook.Bar(new((float)a.X, (float)a.Y), new((float)b.X, (float)b.Y));
            (a, b) = (new(from.X, from.Y), new(to.X, to.Y));
            dc.DrawLine(BarHaloPen, a, b);
            dc.DrawLine(selected ? SelectedBarPen : BarPen, a, b);
        }
    }

    /// <summary>The selected tunnel's label, beside the middle of its road: right of a road that runs north, below one that runs east.</summary>
    public static void DrawLabel(DrawingContext dc, TunnelOutline tunnel, Func<Vector2, Point> toScreen, Brush background, double pixelsPerDip)
    {
        var text = new FormattedText(TunnelText.Label(tunnel.Tunnel), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12,
            Brushes.White, pixelsPerDip);
        var (at, aside) = tunnel.MiddleOfRoad;
        // On screen y runs down.
        var way = new System.Windows.Vector(aside.X, -aside.Y);
        if (way.X < -0.01 || way.X < 0.01 && way.Y < 0) way = -way;
        var side = toScreen(at) + way * ((toScreen(at + aside * tunnel.Tunnel.Width / 2) - toScreen(at)).Length + 12);
        // The nearest corner or side of the box keeps that distance from the road.
        var middle = side + way * (Math.Abs(way.X) * text.Width / 2 + Math.Abs(way.Y) * text.Height / 2);
        var corner = new Point(middle.X - text.Width / 2, middle.Y - text.Height / 2);
        dc.DrawRoundedRectangle(background, null, new Rect(corner.X - 4, corner.Y - 2, text.Width + 8, text.Height + 4), 3, 3);
        dc.DrawText(text, corner);
    }

    private static StreamGeometry Line(Point[] points, bool closed)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], isFilled: closed, isClosed: closed);
            context.PolyLineTo(points[1..], isStroked: !closed, isSmoothJoin: true);
        }
        geometry.Freeze();
        return geometry;
    }

    private static SolidColorBrush Fill(uint argb)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private static Pen Solid(uint colour, double width)
    {
        var pen = new Pen(Fill(colour), width);
        pen.Freeze();
        return pen;
    }

    private static Pen Dashed(uint colour)
    {
        // A pen counts its dashes in its own widths.
        var pen = new Pen(Fill(colour), TunnelLook.EdgeWidth)
        {
            DashCap = PenLineCap.Flat, DashStyle = new([TunnelLook.DashLength / TunnelLook.EdgeWidth, TunnelLook.GapLength / TunnelLook.EdgeWidth], 0),
        };
        pen.Freeze();
        return pen;
    }
}
