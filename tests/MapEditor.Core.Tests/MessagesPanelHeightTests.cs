using MapEditor.Core.Messages;

namespace MapEditor.Core.Tests;

public sealed class MessagesPanelHeightTests
{
    [Theory]
    [InlineData(480, 80)]
    [InlineData(300, MessagesPanelHeight.Min)]
    [InlineData(700, 300)]
    [InlineData(2160, MessagesPanelHeight.Max)]
    public void LargestLeavesTheWindowRoomForTheMap(double windowHeight, double largest) =>
        Assert.Equal(largest, MessagesPanelHeight.Largest(windowHeight));

    [Fact]
    public void AShortWindowShowsThePanelLowerAndATallOneGivesThePreferredHeightBack()
    {
        Assert.Equal(80, MessagesPanelHeight.Shown(600, 480));
        Assert.Equal(600, MessagesPanelHeight.Shown(600, 1200));
        Assert.Equal(160, MessagesPanelHeight.Shown(160, 480 + 400));
    }

    [Fact]
    public void ADragStartsFromTheShownHeightAndStaysWithinTheWindow()
    {
        Assert.Equal(70, MessagesPanelHeight.Dragged(600, 10, 480));
        Assert.Equal(200, MessagesPanelHeight.Dragged(160, -40, 1200));
        Assert.Equal(300, MessagesPanelHeight.Dragged(160, -500, 700));
        Assert.Equal(MessagesPanelHeight.Min, MessagesPanelHeight.Dragged(160, 500, 1200));
    }

    [Theory]
    [InlineData(-30)]
    [InlineData(0)]
    public void ADragThatLeavesTheSqueezedPanelWhereItIsKeepsThePreferredHeight(double change) =>
        Assert.Equal(600, MessagesPanelHeight.Dragged(600, change, 480));

    [Fact]
    public void ShownStaysWithinMinAndMax()
    {
        Assert.Equal(MessagesPanelHeight.Min, MessagesPanelHeight.Shown(10, 1200));
        Assert.Equal(MessagesPanelHeight.Max, MessagesPanelHeight.Shown(5000, 2160));
    }
}
