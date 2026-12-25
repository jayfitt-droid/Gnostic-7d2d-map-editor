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
        Assert.Equal(!small, MapCardLayout.Fits(width, height, 200, 50, 12, 0, 0));
    }

    [Theory]
    [InlineData(900, 316, 12)]   // Beside the mini map.
    [InlineData(552, 316, 12)]   // Just fits: 12 + 316 + 224.
    [InlineData(551, 316, 224)]  // Above it.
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
        Assert.Equal((316, 12), MapCardLayout.Place(900, miniMap: false, buttonsWidth: 40));
    }

    [Theory]
    [InlineData(500, 0, 0, true)]      // No legend.
    [InlineData(500, 150, 100, true)]  // The card ends left of the legend.
    [InlineData(400, 150, 100, true)]  // Under the legend, but the card starts below it.
    [InlineData(400, 150, 250, false)] // It meets the legend.
    public void TextGoesWhenTheCardMeetsTheLegend(double mapWidth, double legendWidth, double legendBottom, bool fits) =>
        Assert.Equal(fits, MapCardLayout.Fits(mapWidth, 400, 316, 80, 12 + 100, legendWidth, legendBottom));

    [Fact]
    public void TextGoesWhenTheCardDoesNotFitAboveTheMiniMap() =>
        Assert.False(MapCardLayout.Fits(400, 320, 316, 90, 224, 0, 0));

    [Fact]
    public void FullCardShowsEveryPart()
    {
        Assert.Equal(new(Header: true, Text: true, Facts: true, Chevron: true), Parts(facts: true));
        Assert.Equal(new(Header: true, Text: true, Facts: false, Chevron: true), Parts());
    }

    [Fact]
    public void CollapsedCardKeepsItsFactsAndItsChevron() =>
        Assert.Equal(new(Header: true, Text: false, Facts: true, Chevron: true), Parts(facts: true, collapsed: true));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CardThatDoesNotFitIsAsIfCollapsedWithoutItsChevron(bool collapsed) =>
        Assert.Equal(new(Header: true, Text: false, Facts: true, Chevron: false), Parts(facts: true, collapsed: collapsed, fits: false));

    [Fact]
    public void SmallMapHasOnlyTheFacts()
    {
        Assert.Equal(new(Header: false, Text: false, Facts: true, Chevron: false), Parts(facts: true, small: true));
        Assert.False(Parts(small: true).Any);
    }

    [Fact]
    public void CardWithNothingToSayIsHidden()
    {
        Assert.False(Parts(text: false).Any);
        Assert.False(Parts(text: false, collapsed: true).Any);
        Assert.Equal(new(Header: true, Text: false, Facts: true, Chevron: false), Parts(text: false, facts: true));
    }

    /// <summary>Each mix of text, facts, collapsed and small map.</summary>
    public static TheoryData<bool, bool, bool, bool> Mixes()
    {
        var mixes = new TheoryData<bool, bool, bool, bool>();
        for (int i = 0; i < 16; i++) mixes.Add((i & 1) != 0, (i & 2) != 0, (i & 4) != 0, (i & 8) != 0);
        return mixes;
    }

    [Theory]
    [MemberData(nameof(Mixes))]
    public void CardThatIsTurnedOffShowsNothing(bool text, bool facts, bool collapsed, bool small)
    {
        foreach (bool fits in new[] { false, true })
            Assert.Equal(default, Parts(text, facts, collapsed, small, fits, shown: false));
        // Turned on again, the same card is back.
        Assert.Equal(small ? facts : text || facts, Parts(text, facts, collapsed, small).Any);
    }

    private static MapCardParts Parts(bool text = true, bool facts = false, bool collapsed = false, bool small = false, bool fits = true,
        bool shown = true) =>
        MapCardLayout.Parts(shown, text, facts, collapsed, small, fits);
}
