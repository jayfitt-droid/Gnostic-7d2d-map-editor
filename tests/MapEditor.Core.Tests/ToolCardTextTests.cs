using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public class ToolCardTextTests
{
    private static readonly TownFactValues Town = new("Old West", 10, 20, Tiles: 18, Pois: 42, Traders: 1, Parts: 310,
        Ground: 41, Replaced: 7, Roads: 3, RoadsOff: 1);

    private static string Facts(TownFactValues town) => ToolCardText.Plain(ToolCardText.TownFacts(town));

    [Theory]
    [InlineData(LandTool.Rectangle, false, false, "Drag to draw a box of land. Hold Alt while you drag over land to make water.")]
    [InlineData(LandTool.Outline, false, false, "Hold the mouse button and trace the coast. Hold Alt to cut out water.")]
    [InlineData(LandTool.Brush, false, false, "Drag to paint land. Press [ or ] to change the brush size.")]
    [InlineData(LandTool.Erase, false, false, "Drag to paint water. Press [ or ] to change the brush size.")]
    [InlineData(LandTool.Picture, true, false, "Drag the picture to move it. Drag a corner to resize it.")]
    [InlineData(LandTool.Picture, false, false, "Click Import picture... to add a picture to trace over.")]
    [InlineData(LandTool.Select, false, true, "Click a box to select it. Drag it to move it, or drag a handle to resize it.")]
    [InlineData(LandTool.Select, false, false, "No boxes yet. Draw one with Rectangle.")]
    public void Land_instruction_matches_the_tool_and_draft(LandTool tool, bool hasPicture, bool hasBoxes, string expected) =>
        Assert.Equal(expected, ToolCardText.LandInstruction(tool, hasPicture, hasBoxes, tracing: false, pickSeaColour: false, brushUsed: false));

    [Theory]
    [InlineData(LandTool.Brush)]
    [InlineData(LandTool.Erase)]
    public void Land_brush_instruction_hides_after_a_stroke(LandTool tool) =>
        Assert.Empty(ToolCardText.LandInstruction(tool, hasPicture: false, hasBoxes: false, tracing: false, pickSeaColour: false, brushUsed: true));

    [Theory]
    [InlineData(false, "Click an area on the map to switch it between land and sea.")]
    [InlineData(true, "Click the sea in the picture.")]
    public void Land_trace_instruction_takes_priority_over_the_tool(bool pickSeaColour, string expected) =>
        Assert.Equal(expected, ToolCardText.LandInstruction(LandTool.Brush, hasPicture: true, hasBoxes: true, tracing: true, pickSeaColour, brushUsed: true));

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
    public void Town_instruction_mentions_link_roads_only_when_there_are_some()
    {
        Assert.Equal(ToolCardText.TownStart, ToolCardText.TownInstruction(box: false, linkRoads: false));
        Assert.Equal("Drag the box's edges or corners to resize it.", ToolCardText.TownInstruction(box: true, linkRoads: false));
        Assert.Equal("Drag the box's edges or corners to resize it. Click a link road to turn it off or on.",
            ToolCardText.TownInstruction(box: true, linkRoads: true));
    }

    [Fact]
    public void Town_warning_is_critical_only_without_a_town()
    {
        Assert.Equal(("2 lots found no POI", false), ToolCardText.TownWarning(18, ["2 lots found no POI"]));
        Assert.Equal(("", false), ToolCardText.TownWarning(18, []));
        Assert.Equal(("Can't plan a town here: 6 cells left out for water.", true),
            ToolCardText.TownWarning(0, ["6 cells left out for water"]));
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
        Assert.StartsWith("Rebuild the bridge?", ToolCardText.RebuildQuestion(1, roadPlan: false));
        Assert.StartsWith("Rebuild all 3 bridges?", ToolCardText.RebuildQuestion(3, roadPlan: false));
        Assert.DoesNotContain("road plan", ToolCardText.RebuildQuestion(3, roadPlan: false));
        Assert.Contains("The road plan of the Highways stage is cleared. Ctrl+Z", ToolCardText.RebuildQuestion(1, roadPlan: true));
        Assert.Contains("heights that you set are lost", ToolCardText.RebuildQuestion(3, roadPlan: false));
    }
}
