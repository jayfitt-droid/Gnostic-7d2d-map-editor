using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public class RecentListTests
{
    [Fact]
    public void Pinned_paths_come_first_in_pin_order()
    {
        var display = RecentList.Display(["Newest", "Second pin", "First pin"], ["First pin", "Second pin"], max: 10);

        Assert.Equal(["First pin", "Second pin", "Newest"], display);
    }

    [Fact]
    public void Pinned_paths_are_excluded_from_the_unpinned_entries_ignoring_case()
    {
        var display = RecentList.Display(["WORLD.7dmap", "Other.7dmap"], ["World.7dmap"], max: 10);

        Assert.Equal(["World.7dmap", "Other.7dmap"], display);
    }

    [Fact]
    public void Pinned_paths_stay_visible_after_falling_off_the_recent_list()
    {
        var display = RecentList.Display(["New"], ["Old"], max: 10);

        Assert.Equal(["Old", "New"], display);
    }

    [Fact]
    public void Only_unpinned_entries_count_toward_the_limit()
    {
        var display = RecentList.Display(["First", "Pin", "Second", "Third"], ["Pin"], max: 2);

        Assert.Equal(["Pin", "First", "Second"], display);
    }
}
