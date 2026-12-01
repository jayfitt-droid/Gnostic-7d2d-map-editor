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
    public void ShownStaysWithinMinAndMax()
    {
        Assert.Equal(MessagesPanelHeight.Min, MessagesPanelHeight.Shown(10, 1200));
        Assert.Equal(MessagesPanelHeight.Max, MessagesPanelHeight.Shown(5000, 2160));
    }
}
