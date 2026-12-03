using MapEditor.Core.Layout;

namespace MapEditor.Core.Tests;

public sealed class SidePanelWidthTests
{
    [Theory]
    [InlineData(1000, 700)]
    [InlineData(944, 644)]
    [InlineData(952, 652)]
    [InlineData(500, SidePanelWidth.Min)]
    [InlineData(1600, SidePanelWidth.Max)]
    public void LargestLeavesRoomForTheMap(double layoutWidth, double largest) =>
        Assert.Equal(largest, SidePanelWidth.Largest(layoutWidth));

    [Fact]
    public void AWindowResizeRestoresThePreferredWidth()
    {
        double preferred = SidePanelWidth.Dragged(SidePanelWidth.Default, 500, 1600);

        Assert.Equal(700, SidePanelWidth.Shown(preferred, 1000));
        Assert.Equal(900, SidePanelWidth.Shown(preferred, 1600));
        Assert.Equal(400, SidePanelWidth.Shown(400, 1000));
    }

    [Fact]
    public void ADragStartsFromTheShownWidthAndStaysWithinTheLayout()
    {
        Assert.Equal(650, SidePanelWidth.Dragged(900, -50, 1000));
        Assert.Equal(450, SidePanelWidth.Dragged(400, 50, 1600));
        Assert.Equal(700, SidePanelWidth.Dragged(400, 500, 1000));
        Assert.Equal(SidePanelWidth.Min, SidePanelWidth.Dragged(400, -500, 1600));
        Assert.Equal(SidePanelWidth.Max, SidePanelWidth.Dragged(400, 800, 1600));
    }

    [Theory]
    [InlineData(30)]
    [InlineData(0)]
    public void ADragThatLeavesThePanelInPlaceKeepsThePreferredWidth(double change) =>
        Assert.Equal(900, SidePanelWidth.Dragged(900, change, 1000));

    [Fact]
    public void ShownStaysWithinMinAndMax()
    {
        Assert.Equal(SidePanelWidth.Min, SidePanelWidth.Shown(10, 1600));
        Assert.Equal(SidePanelWidth.Max, SidePanelWidth.Shown(5000, 1600));
    }
}
