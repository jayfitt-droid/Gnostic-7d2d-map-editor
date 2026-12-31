using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public class ToolCardTextTests
{
    private static readonly TownFactValues Town = new("Old West", 10, 20, Tiles: 18, Pois: 42, Traders: 1, Parts: 310,
        Ground: 41, Replaced: 7, Roads: 3, RoadsOff: 1);

    private static string Facts(TownFactValues town) => ToolCardText.Plain(ToolCardText.TownFacts(town));

    [Fact]
    public void Town_facts_tell_the_whole_plan() =>
        Assert.Equal("18 tiles · 42 POIs (1 trader) · 310 parts\nGround 41 m · Replaces 7 prefabs (red)\n3 link roads, 1 turned off",
            Facts(Town));

    [Fact]
    public void Town_facts_use_the_singular() =>
        Assert.Equal("1 tile · 1 POI (1 trader) · 1 part\nGround 41 m · Replaces 1 prefab (red)\n1 link road\n"
                     + "RWG makes a Old West 10–20 tiles on a world this size.",
            Facts(Town with { Tiles = 1, Pois = 1, Parts = 1, Replaced = 1, Roads = 1, RoadsOff = 0 }));

    [Fact]
    public void Town_facts_give_one_number_for_a_fixed_town_size() =>
        Assert.EndsWith("\nRWG makes a Old West 4 tiles on a world this size.", Facts(Town with { MinTiles = 4, MaxTiles = 4 }));

    [Fact]
    public void Facts_of_an_organic_town_give_its_streets_and_no_size_of_the_games() =>
        Assert.EndsWith("\n3 link roads, 1 turned off\n3.7 km of streets round the tiles", Facts(Town with { Tiles = 1, OutskirtStreets = 3690 }));

    [Fact]
    public void Facts_of_an_organic_town_say_that_its_streets_are_being_planned() =>
        Assert.EndsWith("\n3 link roads, 1 turned off\nPlanning the streets round the tiles…", Facts(Town with { Tiles = 1, PlanningStreets = true }));

    [Fact]
    public void Town_facts_without_traders_replaced_prefabs_parts_or_roads() =>
        Assert.Equal("18 tiles · 42 POIs (0 traders) · 0 parts\nGround 41 m",
            Facts(Town with { Traders = 0, Parts = 0, Replaced = 0, Roads = 0, RoadsOff = 0 }));

    [Theory]
    [InlineData(1, "1 link road turned off")]
    [InlineData(3, "3 link roads turned off")]
    public void Town_facts_with_every_link_road_turned_off(int off, string expected) =>
        Assert.EndsWith("\n" + expected, Facts(Town with { Roads = 0, RoadsOff = off }));

    [Fact]
    public void Town_facts_make_the_main_numbers_strong() =>
        Assert.Equal(["18 tiles", "42 POIs", "310 parts"],
            ToolCardText.TownFacts(Town).SelectMany(line => line).Where(run => run.Strong).Select(run => run.Text));

    [Fact]
    public void Town_warning_is_critical_only_without_a_town()
    {
        Assert.Equal(("2 lots found no POI", false), ToolCardText.TownWarning(18, ["2 lots found no POI"]));
        Assert.Equal(("", false), ToolCardText.TownWarning(18, []));
        Assert.Equal(("Can't plan a town here: 6 cells left out for water.", true),
            ToolCardText.TownWarning(0, ["6 cells left out for water"]));
    }

    [Theory]
    [InlineData("No road within 2 km of the town", "no road within 2 km of the town")]
    [InlineData("No traders; no town exit faces a road within 2 km", "no traders", "no town exit faces a road within 2 km")]
    [InlineData("2 lots found no POI; no traders", "2 lots found no POI", "no traders")]
    public void Town_warning_starts_with_a_capital(string expected, params string[] warnings) =>
        Assert.Equal((expected, false), ToolCardText.TownWarning(18, warnings));

    [Fact]
    public void Town_warning_keeps_its_case_after_the_start_of_the_sentence() =>
        Assert.Equal(("Can't plan a town here: no gateway district in rwgmixer.xml; no traders.", true),
            ToolCardText.TownWarning(0, ["no gateway district in rwgmixer.xml", "no traders"]));

    [Fact]
    public void Mountain_range_warning_describes_what_happens_to_planned_roads()
    {
        Assert.Equal("This range covers a planned road. The road plan stays as it is, and Build roads will lay the road over the new ground. To get a road cut, build the roads first.",
            ToolCardText.MountainRangeRoadWarning(1));
        Assert.Equal("This range covers 2 planned roads. The road plan stays as it is, and Build roads will lay them over the new ground. To get a road cut, build the roads first.",
            ToolCardText.MountainRangeRoadWarning(2));
    }

    [Fact]
    public void Bridge_facts_give_pieces_length_direction_and_deck()
    {
        var facts = ToolCardText.BridgeFacts(new BridgeLine(AlongZ: true, 100, 200, 14), 38);
        Assert.Equal("14 pieces · 126 m north-south · deck at 38 m", ToolCardText.Plain(facts));
        Assert.Equal("14 pieces", Assert.Single(facts[0], run => run.Strong).Text);
        Assert.StartsWith("1 piece · 9 m east-west", ToolCardText.Plain(ToolCardText.BridgeFacts(new BridgeLine(false, 100, 200, 1), 38)));
    }

    [Fact]
    public void Rebuild_question_counts_the_bridges()
    {
        var one = ToolCardText.RebuildQuestion(1, roadPlan: true);
        var three = ToolCardText.RebuildQuestion(3, roadPlan: false);
        Assert.Equal("Rebuild the bridge?", one.Heading);
        Assert.Equal("Rebuild all 3 bridges?", three.Heading);
        Assert.EndsWith("The road plan of the Highways stage is cleared.", one.Box);
        Assert.DoesNotContain("road plan", three.ToText());
        Assert.Equal("Deck heights that you set are lost.", three.BoxTitle);
        Assert.Contains("no longer fits is removed", three.Box);
        Assert.Equal("Ctrl+Z undoes all of this.", three.Body);
    }
}
