using MapEditor.Core.Theming;

namespace MapEditor.Core.Tests;

public sealed class TourTipPaletteTests
{
    [Theory]
    [InlineData(false, false, ColourMode.Dark)]
    [InlineData(true, false, ColourMode.Light)]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    public void Inverts_light_and_dark_and_keeps_high_contrast(bool editorIsDark, bool highContrast, ColourMode? expected) =>
        Assert.Equal(expected, TourTipPalette.OppositeMode(editorIsDark, highContrast));
}
