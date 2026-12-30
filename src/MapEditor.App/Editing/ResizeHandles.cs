using System.Windows;
using System.Windows.Input;
using MapEditor.App.Map;

namespace MapEditor.App.Editing;

/// <summary>Picking a box's resize handles on the map, and the cursor over each. <see cref="LandPreview.ResizeHandles"/> has the places.</summary>
internal static class ResizeHandles
{
    /// <summary>The handle at a map point, or null. <paramref name="scale"/> is the map's, so the reach on screen is the same at every zoom.</summary>
    public static Point? Hit(Point point, Rect box, double scale, bool cornersOnly = false)
    {
        double grab = 8 / scale, nearest = double.PositiveInfinity;
        Point? picked = null;
        foreach (var handle in LandPreview.ResizeHandles(box, cornersOnly))
        {
            var offset = point - handle;
            if (Math.Abs(offset.X) > grab || Math.Abs(offset.Y) > grab || offset.LengthSquared >= nearest) continue;
            nearest = offset.LengthSquared;
            picked = handle;
        }
        return picked;
    }

    public static Cursor CursorFor(Rect box, Point handle)
    {
        bool horizontal = handle.X == box.Left || handle.X == box.Right;
        bool vertical = handle.Y == box.Top || handle.Y == box.Bottom;
        if (!horizontal) return Cursors.SizeNS;
        if (!vertical) return Cursors.SizeWE;
        return (handle.X == box.Left) == (handle.Y == box.Top) ? Cursors.SizeNWSE : Cursors.SizeNESW;
    }
}
