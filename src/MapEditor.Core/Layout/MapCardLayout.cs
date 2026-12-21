namespace MapEditor.Core.Layout;

/// <summary>Where the map card sits at the map's bottom left, and when it leaves out its instruction (#773). In DIPs.</summary>
public static class MapCardLayout
{
    public const double Inset = 12, MaxWidth = 294;

    /// <summary>A map narrower or lower than this is small: the card shows only the facts.</summary>
    public const double SmallMapWidth = 320, SmallMapHeight = 300;

    public const double MiniMapSize = 200;

    public static bool IsSmallMap(double mapWidth, double mapHeight) => mapWidth < SmallMapWidth || mapHeight < SmallMapHeight;

    /// <summary>
    /// The card's largest width and its distance from the map's bottom edge. When the card doesn't fit beside the mini
    /// map, it sits above it, clear of the player buttons over the mini map. <paramref name="buttonsWidth"/> is 0 while
    /// those are hidden.
    /// </summary>
    public static (double Width, double Bottom) Place(double mapWidth, bool miniMap, double buttonsWidth)
    {
        double width = Math.Min(MaxWidth, mapWidth - 2 * Inset);
        // What the right edge's controls take, with their own margins.
        double taken = miniMap ? MiniMapSize + 2 * Inset : buttonsWidth > 0 ? buttonsWidth + 2 * Inset : 0;
        double bottom = Inset;
        if (Inset + width + taken > mapWidth)
        {
            if (miniMap)
            {
                bottom = taken;
                if (buttonsWidth > 0) width = Math.Min(width, mapWidth - buttonsWidth - 3 * Inset);
            }
            else width = Math.Min(width, mapWidth - Inset - taken);
        }
        return (Math.Max(0, width), bottom);
    }

    /// <summary>
    /// Whether a card of this size, with its instruction, stays on the map and clear of the legend at the top right.
    /// Without a legend, <paramref name="legendWidth"/> and <paramref name="legendBottom"/> are 0.
    /// </summary>
    public static bool FitsInstruction(double mapWidth, double mapHeight, double cardWidth, double cardHeight, double cardBottom,
        double legendWidth, double legendBottom)
    {
        if (IsSmallMap(mapWidth, mapHeight)) return false;
        double top = mapHeight - cardBottom - cardHeight;
        if (top < Inset) return false;
        double legendLeft = mapWidth - Inset - legendWidth;
        return legendWidth <= 0 || Inset + cardWidth <= legendLeft || top >= legendBottom;
    }
}
