using MapEditor.Core.Layout;

namespace MapEditor.Core.Tests;

public sealed class ToolbarFitTests
{
    private static readonly Dictionary<ToolbarStep, double> Needed = new()
    {
        [ToolbarStep.AllWords] = 1700,
        [ToolbarStep.ToolNames] = 1390,
        [ToolbarStep.ActionWords] = 1360,
        [ToolbarStep.Icons] = 1050,
        [ToolbarStep.TightIcons] = 920,
    };

    [Theory]
    [InlineData(1920, ToolbarStep.AllWords)]
    [InlineData(1700, ToolbarStep.AllWords)]
    [InlineData(1699.9, ToolbarStep.ToolNames)]
    [InlineData(1390, ToolbarStep.ToolNames)]
    [InlineData(1389.9, ToolbarStep.Icons)]
    [InlineData(1050, ToolbarStep.Icons)]
    [InlineData(1049.9, ToolbarStep.TightIcons)]
    [InlineData(800, ToolbarStep.TightIcons)]
    public void ANarrowerToolbarDropsTheActionWordsThenTheToolNamesThenTheSpace(double available, ToolbarStep step) =>
        Assert.Equal(step, ToolbarFit.Pick(available, Needed, toolNames: true, actionWords: true));

    [Theory]
    [InlineData(1920, ToolbarStep.ActionWords)]
    [InlineData(1360, ToolbarStep.ActionWords)]
    [InlineData(1359.9, ToolbarStep.Icons)]
    [InlineData(1049.9, ToolbarStep.TightIcons)]
    public void AShortWindowKeepsTheActionWordsThatFitWithoutTheToolNames(double available, ToolbarStep step) =>
        Assert.Equal(step, ToolbarFit.Pick(available, Needed, toolNames: false, actionWords: true));

    [Theory]
    [InlineData(1920, ToolbarStep.Icons)]
    [InlineData(1050, ToolbarStep.Icons)]
    [InlineData(1049.9, ToolbarStep.TightIcons)]
    public void ACompactToolbarShowsNoWords(double available, ToolbarStep step) =>
        Assert.Equal(step, ToolbarFit.Pick(available, Needed, toolNames: false, actionWords: false));

    [Fact]
    public void AnotherButtonMovesEveryStep()
    {
        var wider = Needed.ToDictionary(n => n.Key, n => n.Value + 40);
        Assert.Equal(ToolbarStep.ToolNames, ToolbarFit.Pick(1700, wider, toolNames: true, actionWords: true));
        Assert.Equal(ToolbarStep.Icons, ToolbarFit.Pick(1390, wider, toolNames: true, actionWords: true));
        Assert.Equal(ToolbarStep.TightIcons, ToolbarFit.Pick(1050, wider, toolNames: true, actionWords: true));
    }
}
