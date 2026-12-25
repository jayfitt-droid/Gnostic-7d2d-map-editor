namespace MapEditor.Core.Layout;

/// <summary>The parts of the map card to show; none of them hides the card. The text is the instruction, the keys and the footer.</summary>
public readonly record struct MapCardParts(bool Header, bool Text, bool Facts, bool Chevron)
{
    public bool Any => Header || Facts;
}

/// <summary>Where the map card sits at the map's bottom left, and which of its parts show (#773, #911). In DIPs.</summary>
public static class MapCardLayout
{
    public const double Inset = 12, MaxWidth = 316, HeaderHeight = 39;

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
    /// The parts to show: none while the user keeps the card off (<paramref name="shown"/>). A collapsed card, or one
    /// that doesn't fit, keeps its header and facts. The chevron shows only while there is text that it can show or hide.
    /// </summary>
    public static MapCardParts Parts(bool shown, bool hasText, bool hasFacts, bool collapsed, bool smallMap, bool fits)
    {
        if (!shown) return default;
        if (smallMap) return new(false, false, hasFacts, false);
        bool canShowText = hasText && fits;
        return new(hasText || hasFacts, canShowText && !collapsed, hasFacts, canShowText);
    }

    /// <summary>
    /// Whether the full card, of this size, stays on the map and clear of the legend at the top right.
    /// Without a legend, <paramref name="legendWidth"/> and <paramref name="legendBottom"/> are 0.
    /// </summary>
    public static bool Fits(double mapWidth, double mapHeight, double cardWidth, double cardHeight, double cardBottom,
        double legendWidth, double legendBottom)
    {
        if (IsSmallMap(mapWidth, mapHeight)) return false;
        double top = mapHeight - cardBottom - cardHeight;
        if (top < Inset) return false;
        double legendLeft = mapWidth - Inset - legendWidth;
        return legendWidth <= 0 || Inset + cardWidth <= legendLeft || top >= legendBottom;
    }
}
