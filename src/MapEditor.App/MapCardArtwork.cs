using System.Windows;
using System.Windows.Media;
using MapEditor.Core.Layout;

namespace MapEditor.App;

/// <summary>Fixed line artwork for the right half of the map card's header: curves that bend towards a horizontal line.</summary>
public static class MapCardArtwork
{
    public const double Width = 134;

    public static Geometry Lines { get; } = Build();

    private static Geometry Build()
    {
        const double height = MapCardLayout.HeaderHeight, line = 23.5, step = 4;
        var geometry = new StreamGeometry();
        using (var drawing = geometry.Open())
        {
            for (double x = 8; x < Width + 14; x += step)
            {
                // Down from the top edge, out to the right, then back along the line.
                drawing.BeginFigure(new Point(x, 0), isFilled: false, isClosed: false);
                drawing.BezierTo(new Point(x + 0.5, 6), new Point(x + 7, 11.5), new Point(x + 7, 16), isStroked: true, isSmoothJoin: true);
                drawing.BezierTo(new Point(x + 7, 20.5), new Point(x - 1, 22.5), new Point(x - 14, line - 0.4), isStroked: true, isSmoothJoin: true);
            }
            for (double x = -24; x < Width; x += step)
            {
                // Up from the bottom edge, bending right into the line.
                drawing.BeginFigure(new Point(x, height), isFilled: false, isClosed: false);
                drawing.BezierTo(new Point(x + 3.5, 32), new Point(x + 10, 25.5), new Point(x + 26, line + 0.4), isStroked: true, isSmoothJoin: true);
            }
        }
        geometry.Freeze();
        return geometry;
    }
}
