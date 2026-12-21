using MapEditor.Core.Layout;

namespace MapEditor.Core.Tests;

public class ListWheelTests
{
    [Theory]
    [InlineData(0, 0, 120, false)] // every row shows: the panel scrolls
    [InlineData(0, 0, -120, false)]
    [InlineData(0, 90, -120, true)]
    [InlineData(0, 90, 120, false)] // at the top
    [InlineData(40, 90, 120, true)]
    [InlineData(40, 90, -120, true)]
    [InlineData(90, 90, -120, false)] // at the end
    [InlineData(89.7, 90, -120, false)] // at the end, after layout rounding
    public void ListTakesTheWheelOnlyWhenItCanScrollThatWay(double offset, double scrollable, int delta, bool takes) =>
        Assert.Equal(takes, ListWheel.ListTakes(offset, scrollable, delta));
}
