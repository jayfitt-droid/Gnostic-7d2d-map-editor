using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public class RecentListTests
{
    [Theory]
    // Pinned paths come first in pin order.
    [InlineData(new[] { "Newest", "Second pin", "First pin" }, new[] { "First pin", "Second pin" }, 10,
        new[] { "First pin", "Second pin", "Newest" })]
    // Pins are excluded from the unpinned entries, ignoring case.
    [InlineData(new[] { "WORLD.7dmap", "Other.7dmap" }, new[] { "World.7dmap" }, 10,
        new[] { "World.7dmap", "Other.7dmap" })]
    // Pins stay visible after falling off the recent list.
    [InlineData(new[] { "New" }, new[] { "Old" }, 10, new[] { "Old", "New" })]
    // Only unpinned entries count toward the limit.
    [InlineData(new[] { "First", "Pin", "Second", "Third" }, new[] { "Pin" }, 2,
        new[] { "Pin", "First", "Second" })]
    public void Display_puts_pins_first_and_limits_the_unpinned_entries(
        string[] recent, string[] pinned, int max, string[] expected)
    {
        Assert.Equal(expected, RecentList.Display(recent, pinned, max));
    }
}
