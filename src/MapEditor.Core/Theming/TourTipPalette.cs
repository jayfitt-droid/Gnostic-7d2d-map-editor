namespace MapEditor.Core.Theming;

public static class TourTipPalette
{
    /// <summary>Gives the opposite mode, or null to use Windows high contrast.</summary>
    public static ColourMode? OppositeMode(bool editorIsDark, bool highContrast) =>
        highContrast ? null : editorIsDark ? ColourMode.Light : ColourMode.Dark;
}
