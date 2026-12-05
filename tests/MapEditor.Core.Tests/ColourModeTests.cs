using MapEditor.Core.Theming;

namespace MapEditor.Core.Tests;

public sealed class ColourModeTests
{
    [Theory]
    [InlineData("System", ColourMode.System)]
    [InlineData("sYsTeM", ColourMode.System)]
    [InlineData("Light", ColourMode.Light)]
    [InlineData("lIgHt", ColourMode.Light)]
    [InlineData("Dark", ColourMode.Dark)]
    [InlineData("dArK", ColourMode.Dark)]
    [InlineData(null, ColourMode.System)]
    [InlineData("", ColourMode.System)]
    [InlineData("FutureMode", ColourMode.System)]
    [InlineData("1", ColourMode.System)]
    public void Parses_saved_text(string? value, ColourMode expected) =>
        Assert.Equal(expected, ColourModeSetting.Parse(value));

    [Theory]
    [InlineData(ColourMode.System, "System")]
    [InlineData(ColourMode.Light, "Light")]
    [InlineData(ColourMode.Dark, "Dark")]
    public void Saves_canonical_text(ColourMode mode, string expected) =>
        Assert.Equal(expected, ColourModeSetting.ToText(mode));
}
