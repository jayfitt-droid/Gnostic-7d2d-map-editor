using MapEditor.Core.Layout;

namespace MapEditor.Core.Tests;

public class MapCardLayoutTests
{
    [Theory]
    [InlineData(320, 300, false)]
    [InlineData(319, 900, true)]
    [InlineData(900, 299, true)]
    public void SmallMapShowsOnlyFacts(double width, double height, bool small)
    {
        Assert.Equal(small, MapCardLayout.IsSmallMap(width, height));
        Assert.Equal(!small, MapCardLayout.FitsInstruction(width, height, 200, 50, 12, 0, 0));
    }

    [Theory]
    [InlineData(900, 294, 12)]   // Beside the mini map.
    [InlineData(530, 294, 12)]   // Just fits: 12 + 294 + 224.
    [InlineData(529, 294, 224)]  // Above it.
    [InlineData(300, 276, 224)]  // The map width minus 24.
    public void CardSitsAboveTheMiniMapWhenTheyDontFitSideBySide(double mapWidth, double width, double bottom) =>
        Assert.Equal((width, bottom), MapCardLayout.Place(mapWidth, miniMap: true, buttonsWidth: 0));

    [Fact]
    public void CardStaysClearOfThePlayerButtons()
    {
        // Above the mini map, the buttons are beside the card.
        Assert.Equal((254, 224), MapCardLayout.Place(330, miniMap: true, buttonsWidth: 40));
        // Without a mini map the buttons are at the bottom: the card gets narrower instead.
        Assert.Equal((254, 12), MapCardLayout.Place(330, miniMap: false, buttonsWidth: 40));
        Assert.Equal((294, 12), MapCardLayout.Place(900, miniMap: false, buttonsWidth: 40));
    }

    [Theory]
    [InlineData(500, 0, 0, true)]      // No legend.
    [InlineData(500, 150, 100, true)]  // The card ends left of the legend.
    [InlineData(400, 150, 100, true)]  // Under the legend, but the card starts below it.
    [InlineData(400, 150, 250, false)] // It meets the legend.
    public void InstructionGoesWhenTheCardMeetsTheLegend(double mapWidth, double legendWidth, double legendBottom, bool fits) =>
        Assert.Equal(fits, MapCardLayout.FitsInstruction(mapWidth, 400, 294, 80, 12 + 100, legendWidth, legendBottom));

    [Fact]
    public void InstructionGoesWhenTheCardDoesNotFitAboveTheMiniMap() =>
        Assert.False(MapCardLayout.FitsInstruction(400, 320, 294, 90, 224, 0, 0));
}
