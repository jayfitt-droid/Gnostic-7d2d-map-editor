using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class TownDistrictLegendTests
{
    [Fact]
    public void Rows_group_tiles_by_district_name_and_keep_the_colour()
    {
        var rows = TownDistrictLegend.Rows<string>([("commercial", "red"), ("downtown", "red"), ("commercial", "red")]);

        Assert.Equal([("Commercial", "red"), ("Downtown", "red")], rows);
    }

    [Fact]
    public void Rows_sort_by_tile_count_then_name()
    {
        var rows = TownDistrictLegend.Rows<string>(
            [("downtown", "red"), ("rural", "green"), ("commercial", "blue"), ("rural", "green")]);

        Assert.Equal([("Rural", "green"), ("Commercial", "blue"), ("Downtown", "red")], rows);
    }

    [Fact]
    public void Labels_capitalize_the_first_letter_and_replace_underscores()
    {
        var row = Assert.Single(TownDistrictLegend.Rows<string>([("wasteland_commercial", "blue")]));

        Assert.Equal("Wasteland commercial", row.Label);
    }

    [Fact]
    public void No_tiles_give_no_rows()
    {
        Assert.Empty(TownDistrictLegend.Rows<string>([]));
    }
}
