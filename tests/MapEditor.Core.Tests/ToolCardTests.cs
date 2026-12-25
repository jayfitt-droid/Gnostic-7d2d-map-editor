using System.Reflection;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public class ToolCardTests
{
    /// <summary>The card as text: strong parts in stars, then a line for each key row.</summary>
    private static string Text(ToolCard card) => string.Join("\n", card.Rows
        .Select(row => $"{row.Label}: {string.Concat(row.Keys.Select(key => (key.Before.Length > 0 ? $" {key.Before} " : " ") + key.Text)).Trim()}")
        .Prepend(string.Concat(card.Instruction.Select(run => run.Strong ? $"*{run.Text}*" : run.Text))));

    [Fact]
    public void Card_text_marks_the_strong_parts()
    {
        var card = ToolCard.Of("**Click** or **drag** it.");
        Assert.Equal([new("Click", true), new(" or "), new("drag", true), new(" it.")], card.Instruction);
        Assert.Empty(card.Rows);
    }

    [Fact]
    public void Card_keys_know_what_goes_between_them()
    {
        var card = ToolCard.Of("", ("Turn", "Q E"), ("Add", "Shift + Drag"), ("Finish", "Double-click or Enter"));
        Assert.Empty(card.Instruction);
        Assert.False(card.IsEmpty);
        Assert.Equal([new("Q"), new("E")], card.Rows[0].Keys);
        Assert.Equal([new("Shift"), new("Drag", "+")], card.Rows[1].Keys);
        Assert.Equal([new("Double-click"), new("Enter", "or")], card.Rows[2].Keys);
    }

    /// <summary>Text in a row is split at its spaces, so a hint written as words would show each word as a key.</summary>
    [Fact]
    public void Every_card_key_is_a_real_key_or_mouse_action()
    {
        string[] real = ["Q", "E", "Z", "[", "]", "Del", "Esc", "Enter", "Backspace", "PgUp", "PgDn", "Shift", "Ctrl", "Alt",
            "Click", "Right-click", "Double-click", "Drag"];
        // The fields hold every card, also those of the properties and of the methods that pick one. Only Water makes its own.
        var cards = typeof(ToolCards).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(field => field.FieldType == typeof(ToolCard)).Select(field => (ToolCard)field.GetValue(null)!)
            .Append(ToolCards.Water(51)).ToList();
        Assert.Contains(ToolCards.CameraPath, cards);
        Assert.Contains(ToolCards.Trader(any: true), cards);
        Assert.DoesNotContain(cards.SelectMany(card => card.Rows).SelectMany(row => row.Keys, (row, key) => (row.Label, key.Text)),
            key => !real.Contains(key.Text));
    }

    [Fact]
    public void Navigate_and_spawn_cards_say_what_the_design_says()
    {
        Assert.Equal("*Click* a POI, trader, street tile or spawn point to select it. *Drag* to move it.\n"
                     + "Rotate: Q E\nRaise / lower: PgUp PgDn\nRemove: Del", Text(ToolCards.Select));
        Assert.Equal("*Drag* a box around items to select them. *Drag* a selected item to move the group.\n"
                     + "Add to selection: Shift + Drag\nToggle one item: Shift + Click\nRotate group: Q E\n"
                     + "Raise / lower prefabs: PgUp PgDn\nRemove: Del", Text(ToolCards.MultiSelect));
        Assert.Equal("*Click* to add points. *Drag* a point to move it. *Click* a grey line to select that path.\n"
                     + "Remove point: Right-click or Del", Text(ToolCards.CameraPath));
        Assert.Equal("*Click* to add points or *drag* to measure a single line.\n"
                     + "Finish: Double-click or Enter\nRemove last point: Backspace\nClear ruler: Esc", Text(ToolCards.Ruler));
        Assert.Equal("*Click* to add a spawn point. *Drag* to move it.\nRotate: Q E\nRemove: Del", Text(ToolCards.Spawn));
    }

    [Fact]
    public void Water_card_gives_the_sea_level() =>
        Assert.Equal("*Click* low ground to flood it up to the water level. Sea level is 51 m.\nDrain: Shift + Click\nSample level: Ctrl + Click",
            Text(ToolCards.Water(51)));

    [Fact]
    public void Mountain_range_card_has_keys_only_once_a_range_is_traced()
    {
        Assert.Equal("*Drag* to trace the area of the range.", Text(ToolCards.MountainRange(canBuild: false)));
        Assert.Equal("Set the options, then build the range.\nBuild: Enter\nCancel: Esc", Text(ToolCards.MountainRange(canBuild: true)));
    }

    [Theory]
    [InlineData(false, false, false, "*Drag* a box from one corner of the town.\nStart anywhere: Alt + Drag")]
    [InlineData(true, false, false, "*Drag* the box's edges or corners to resize it.\nCancel: Esc")]
    [InlineData(true, true, false, "*Drag* the box's edges or corners to resize it.\nBuild: Enter\nCancel: Esc")]
    [InlineData(true, true, true, "*Drag* the box's edges or corners to resize it. *Click* a link road to turn it off or on.\nBuild: Enter\nCancel: Esc")]
    public void Town_card_follows_the_plan(bool box, bool canBuild, bool linkRoads, string expected) =>
        Assert.Equal(expected, Text(ToolCards.Town(box, canBuild, linkRoads)));

    [Fact]
    public void Bridge_cards_list_the_keys_of_their_state()
    {
        Assert.Empty(ToolCards.BridgeStart.Rows);
        Assert.EndsWith("\nCancel: Esc", Text(ToolCards.BridgeAim));
        Assert.EndsWith("\nBuild with ramps: Enter\nCancel: Esc", Text(ToolCards.BridgePlanned));
        Assert.EndsWith("\nRemove: Del\nDeselect: Esc", Text(ToolCards.BridgeSelected));
    }

    [Fact]
    public void Prefab_cards_list_the_keys_of_their_state()
    {
        Assert.Empty(ToolCards.PrefabPick.Rows);
        Assert.Equal("*Click* to place the prefab.\nRotate: Q E\nStop placing: Esc", Text(ToolCards.PrefabPlace));
        Assert.EndsWith("\nRotate: Q E\nRaise / lower: PgUp PgDn\nRemove: Del\nDeselect: Esc", Text(ToolCards.PrefabSelected));
        Assert.Equal("*Click* to place the group.\nRotate: Q E\nStop placing: Esc", Text(ToolCards.Group(blocked: false)));
        Assert.Equal("Can't place the group here.\nRotate: Q E\nStop placing: Esc", Text(ToolCards.Group(blocked: true)));
        Assert.EndsWith("\nRotate: Q E", Text(ToolCards.Trader(any: true)));
        Assert.Equal("No trader prefabs found. Set the game folder under Edit > Game Folder.", Text(ToolCards.Trader(any: false)));
    }

    [Theory]
    [InlineData(LandTool.Rectangle, false, false, false, "*Drag* to draw a box of land.\nCut out water: Alt + Drag")]
    [InlineData(LandTool.Rectangle, false, true, true, "*Drag* to draw a box of land.\nCut out water: Alt + Drag\nRemove box: Del")]
    [InlineData(LandTool.Outline, false, false, false, "*Drag* to trace the coast.\nCut out water: Alt + Drag")]
    [InlineData(LandTool.Brush, false, false, false, "*Drag* to paint land.\nChange size: [ ]")]
    [InlineData(LandTool.Erase, false, false, false, "*Drag* to paint water.\nChange size: [ ]")]
    [InlineData(LandTool.Picture, true, false, false, "*Drag* the picture to move it. *Drag* a corner to resize it.")]
    [InlineData(LandTool.Picture, false, false, false, "Click Import picture... to add a picture to trace over.")]
    [InlineData(LandTool.Select, false, false, false, "No boxes yet. Draw one with Rectangle.")]
    [InlineData(LandTool.Select, false, true, false, "*Click* a box to select it. *Drag* it to move it, or *drag* a handle to resize it.")]
    [InlineData(LandTool.Select, false, true, true, "*Drag* the box to move it, or *drag* a handle to resize it.\nRemove box: Del\nDeselect: Esc")]
    public void Land_card_matches_the_tool_and_draft(LandTool tool, bool hasPicture, bool hasBoxes, bool boxSelected, string expected) =>
        Assert.Equal(expected, Text(ToolCards.Land(tool, hasPicture, hasBoxes, boxSelected, tracing: false, pickSeaColour: false, brushUsed: false)));

    [Theory]
    [InlineData(LandTool.Brush)]
    [InlineData(LandTool.Erase)]
    public void Land_brush_card_is_empty_after_a_stroke(LandTool tool) =>
        Assert.True(ToolCards.Land(tool, hasPicture: false, hasBoxes: false, boxSelected: false, tracing: false, pickSeaColour: false, brushUsed: true).IsEmpty);

    [Theory]
    [InlineData(false, "*Click* an area on the map to switch it between land and sea.\nCancel trace: Esc")]
    [InlineData(true, "*Click* the sea in the picture.")]
    public void Land_trace_card_takes_priority_over_the_tool(bool pickSeaColour, string expected) =>
        Assert.Equal(expected, Text(ToolCards.Land(LandTool.Brush, hasPicture: true, hasBoxes: true, boxSelected: false, tracing: true, pickSeaColour, brushUsed: true)));
}
