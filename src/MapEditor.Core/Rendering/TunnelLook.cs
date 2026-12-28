using System.Numerics;
using MapEditor.Core.Model;

namespace MapEditor.Core.Rendering;

/// <summary>
/// How tunnels look, on the map and in an exported map picture: the road between the portals in its own colour, faded, with both
/// edges dashed, and a solid bar on a dark halo at each portal. Sizes are in screen DIPs, or in pixels of the picture. Colours
/// are straight ARGB.
/// </summary>
public static class TunnelLook
{
    /// <summary>How opaque the road is, of 255.</summary>
    public const byte RoadOpacity = 128;

    public const uint Line = 0xFFF5F5F5;
    public const uint BarHaloColour = 0xB4000000;

    /// <summary>A selected tunnel, in the map's selection colours. The tint lies over the road.</summary>
    public const uint SelectedLine = 0xFF50DCFF;
    public const uint SelectedTint = 0x2850DCFF;

    public const double EdgeWidth = 1.5;
    public const double DashLength = 7, GapLength = 4;
    public const double BarWidth = 3, BarHalo = 5.5;

    /// <summary>A portal's bar is never shorter, so that a tunnel can be found on a map of the whole world.</summary>
    public const double MinBar = 6;

    /// <summary>The colour of the road between the portals.</summary>
    public static uint Road(RoadType surface) => (uint)RoadOpacity << 24 | MapRenderer.RoadColour(surface);

    /// <summary>A portal's bar as drawn, from its ends on screen.</summary>
    public static (Vector2 From, Vector2 To) Bar(Vector2 from, Vector2 to)
    {
        float length = Vector2.Distance(from, to);
        if (length >= MinBar || length <= 0) return (from, to);
        var (middle, reach) = ((from + to) / 2, (to - from) * (float)(MinBar / 2 / length));
        return (middle - reach, middle + reach);
    }
}
