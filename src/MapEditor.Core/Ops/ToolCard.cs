namespace MapEditor.Core.Ops;

/// <summary>A key or mouse action on the map card, and the word between it and the one before it: none, "+" (hold together) or "or".</summary>
public readonly record struct KeyCap(string Text, string Before = "");

/// <summary>A line of the map card: what the keys do, then the keys.</summary>
public sealed record KeyRow(string Label, IReadOnlyList<KeyCap> Keys);

/// <summary>What the map card says about a tool now (#911): an instruction with its mouse actions strong, then the keys that work.</summary>
public sealed record ToolCard(IReadOnlyList<FactRun> Instruction, IReadOnlyList<KeyRow> Rows)
{
    public static ToolCard Empty { get; } = new([], []);

    public bool IsEmpty => Instruction.Count == 0 && Rows.Count == 0;

    /// <summary>
    /// Makes a card from text with **strong** parts, and rows whose keys have spaces between them: "Q E", "Shift + Drag",
    /// "Double-click or Enter".
    /// </summary>
    public static ToolCard Of(string instruction, params (string Label, string Keys)[] rows) => new(
        instruction.Split("**").Select((text, i) => new FactRun(text, Strong: i % 2 == 1)).Where(run => run.Text.Length > 0).ToArray(),
        rows.Select(row => new KeyRow(row.Label, Keys(row.Keys))).ToArray());

    private static KeyCap[] Keys(string text)
    {
        var keys = new List<KeyCap>();
        string before = "";
        foreach (string word in text.Split(' '))
        {
            if (word is "+" or "or")
            {
                before = word;
                continue;
            }
            keys.Add(new(word, before));
            before = "";
        }
        return [.. keys];
    }
}

/// <summary>The map card of every tool and state. A key is listed only where it does something.</summary>
public static class ToolCards
{
    private static readonly (string, string) Rotate = ("Rotate", "Q E"), Size = ("Change size", "[ ]"), Remove = ("Remove", "Del"),
        Raise = ("Raise / lower", "PgUp PgDn"), Cancel = ("Cancel", "Esc"), Deselect = ("Deselect", "Esc"),
        StopPlacing = ("Stop placing", "Esc"), CutWater = ("Cut out water", "Alt + Drag");

    // ---- Navigate ----

    public static ToolCard Select { get; } = ToolCard.Of(
        "**Click** a POI, trader, street tile or spawn point to select it. **Drag** to move it.", Rotate, Raise, Remove);

    public static ToolCard MultiSelect { get; } = ToolCard.Of(
        "**Drag** a box around items to select them. **Drag** a selected item to move the group.",
        ("Add to selection", "Shift + Drag"), ("Toggle one item", "Shift + Click"), ("Rotate group", "Q E"),
        ("Raise / lower prefabs", "PgUp PgDn"), Remove);

    public static ToolCard CameraPath { get; } = ToolCard.Of(
        "**Click** to add points. **Drag** a point to move it. **Click** a grey line to select that path.",
        ("Remove point", "Right-click or Del"));

    public static ToolCard Ruler { get; } = ToolCard.Of(
        "**Click** to add points or **drag** to measure a single line.",
        ("Finish", "Double-click or Enter"), ("Remove last point", "Backspace"), ("Clear ruler", "Esc"));

    // ---- Terrain ----

    public static ToolCard RaiseGround { get; } = ToolCard.Of("**Drag** to raise the ground.", Size);
    public static ToolCard LowerGround { get; } = ToolCard.Of("**Drag** to lower the ground.", Size);
    public static ToolCard Flatten { get; } = ToolCard.Of("**Drag** to level the ground.", ("Sample height", "Ctrl + Click"), Size);
    public static ToolCard Smooth { get; } = ToolCard.Of("**Drag** to soften bumps and steps.", Size);
    public static ToolCard Roughen { get; } = ToolCard.Of("**Drag** to add natural-looking bumps.", Size);
    public static ToolCard Erode { get; } = ToolCard.Of(
        "**Drag** to move soil downhill. Water cuts gullies and weather softens steep slopes.", Size);
    public static ToolCard Stamp { get; } = ToolCard.Of("**Click** to press the stamp into the ground.", Rotate, Size);

    private static readonly ToolCard RangeStart = ToolCard.Of("**Drag** to trace the area of the range."),
        RangeTraced = ToolCard.Of("Set the options, then build the range.", ("Build", "Enter"), Cancel);

    public static ToolCard MountainRange(bool canBuild) => canBuild ? RangeTraced : RangeStart;

    // ---- Paint ----

    public static ToolCard Biome { get; } = ToolCard.Of("**Drag** to paint the biome picked in the list. It paints in 8 m cells.", Size);
    public static ToolCard Radiation { get; } = ToolCard.Of(
        "**Drag** to add radiation. It paints in 32 m cells.", ("Erase", "Shift + Drag"), Size);

    public static ToolCard Water(int seaLevel) => ToolCard.Of(
        $"**Click** low ground to flood it up to the water level. Sea level is {seaLevel} m.",
        ("Drain", "Shift + Click"), ("Sample level", "Ctrl + Click"));

    // ---- Build ----

    public static ToolCard Road { get; } = ToolCard.Of("**Click** to add points.",
        ("Finish", "Double-click or Enter"), ("Remove last point", "Backspace"), Cancel, ("Erase roads", "Shift + Drag"));

    public static ToolCard BridgeStart { get; } = ToolCard.Of("**Click** where the bridge starts, or **click** a bridge to select it.");
    public static ToolCard BridgeAim { get; } = ToolCard.Of(
        "**Click** where the bridge ends. It locks to north-south or east-west and whole 9 m pieces.", Cancel);
    public static ToolCard BridgePlanned { get; } = ToolCard.Of(
        "Change the deck height if you like, then build the bridge.", ("Build with ramps", "Enter"), Cancel);
    public static ToolCard BridgeSelected { get; } = ToolCard.Of(
        "**Drag** the middle to move it. **Drag** a ramp or deck end to resize it.", Remove, Deselect);

    private const string TownResize = "**Drag** the box's edges or corners to resize it.";
    private const string TownRoadClick = " **Click** a link road to turn it off or on.";
    private static readonly (string, string) BuildTown = ("Build", "Enter");
    private static readonly ToolCard TownStart = ToolCard.Of("**Drag** a box from one corner of the town.", ("Start anywhere", "Alt + Drag")),
        TownBox = ToolCard.Of(TownResize, Cancel), TownPlan = ToolCard.Of(TownResize, BuildTown, Cancel),
        TownRoads = ToolCard.Of(TownResize + TownRoadClick, BuildTown, Cancel);

    /// <summary>Only a plan with tiles can be built, and only such a plan has link roads.</summary>
    public static ToolCard Town(bool box, bool canBuild, bool linkRoads) =>
        !box ? TownStart : !canBuild ? TownBox : linkRoads ? TownRoads : TownPlan;

    public static ToolCard PrefabPick { get; } = ToolCard.Of(
        "Pick a prefab in the Prefabs tab to place it, or **click** one on the map to select it.");
    public static ToolCard PrefabPlace { get; } = ToolCard.Of("**Click** to place the prefab.", Rotate, StopPlacing);
    public static ToolCard PrefabSelected { get; } = ToolCard.Of(
        "**Drag** the prefab to move it, or pick one in the Prefabs tab to place it.", Rotate, Raise, Remove, Deselect);
    public static ToolCard PrefabReplace { get; } = ToolCard.Of(
        "Pick the replacement in the Prefabs tab, then click Replace on the prefab's card.", Cancel);

    private static readonly ToolCard GroupPlace = ToolCard.Of("**Click** to place the group.", Rotate, StopPlacing),
        GroupBlocked = ToolCard.Of("Can't place the group here.", Rotate, StopPlacing);

    public static ToolCard Group(bool blocked) => blocked ? GroupBlocked : GroupPlace;

    private static readonly ToolCard TraderPlace = ToolCard.Of(
            "**Click** to place the trader picked in the tool panel. Random picks another one.", Rotate),
        NoTraders = ToolCard.Of("No trader prefabs found. Set the game folder under Edit > Game Folder.");

    public static ToolCard Trader(bool any) => any ? TraderPlace : NoTraders;

    public static ToolCard Spawn { get; } = ToolCard.Of("**Click** to add a spawn point. **Drag** to move it.", Rotate, Remove);

    // ---- the Generate panel's tools ----

    public static ToolCard GenerateArea { get; } = ToolCard.Of(
        "**Drag** a box over the tiles to generate. Generate in the panel then remakes only those tiles.");
    public static ToolCard Features { get; } = ToolCard.Of(
        "**Click** empty ground to place the feature picked in the Generate panel. **Click** a feature to pick it.");
    public static ToolCard RoadPlan { get; } = ToolCard.Of(
        "**Click** a road to select it, or **drag** it to change its route. **Drag** from a town to another town or a road to join them.",
        ("Remove road", "Del"), ("Undo", "Ctrl + Z"));

    private static readonly (string, string) DeleteArea = ("Delete area", "Del");
    private static readonly ToolCard
        KeepRectangle = ToolCard.Of("**Drag** from empty ground to draw a Keep area. **Click** an area to select it, or **drag** it to move it."),
        KeepOutline = ToolCard.Of("**Drag** from empty ground to trace a Keep area. **Click** an area to select it, or **drag** it to move it."),
        KeepRectangleSelected = ToolCard.Of("**Drag** the area to move it, or **drag** a handle to resize it.", DeleteArea, Deselect),
        KeepOutlineSelected = ToolCard.Of("**Drag** the area to move it. To give it another shape, delete it and trace it again.", DeleteArea, Deselect);

    /// <param name="outlineTool">Whether a new area is traced and not a rectangle.</param>
    /// <param name="selected">Whether the selected area is a rectangle, or null if none is selected.</param>
    public static ToolCard KeepArea(bool outlineTool, bool? selected) => selected switch
    {
        true => KeepRectangleSelected,
        false => KeepOutlineSelected,
        _ => outlineTool ? KeepOutline : KeepRectangle,
    };

    // ---- Land mode ----

    private static readonly (string, string) RemoveBox = ("Remove box", "Del");
    private static readonly ToolCard
        // Its button in the panel has the keyboard, so Esc doesn't reach the map.
        TraceSea = ToolCard.Of("**Click** the sea in the picture."),
        Trace = ToolCard.Of("**Click** an area on the map to switch it between land and sea.", ("Cancel trace", "Esc")),
        LandRectangle = ToolCard.Of("**Drag** to draw a box of land.", CutWater),
        LandRectangleSelected = ToolCard.Of("**Drag** to draw a box of land.", CutWater, RemoveBox),
        LandOutline = ToolCard.Of("**Drag** to trace the coast.", CutWater),
        LandBrush = ToolCard.Of("**Drag** to paint land.", Size),
        LandErase = ToolCard.Of("**Drag** to paint water.", Size),
        LandPicture = ToolCard.Of("**Drag** the picture to move it. **Drag** a corner to resize it."),
        LandNoPicture = ToolCard.Of("Click Import picture... to add a picture to trace over."),
        LandBoxes = ToolCard.Of("**Click** a box to select it. **Drag** it to move it, or **drag** a handle to resize it."),
        LandBoxSelected = ToolCard.Of("**Drag** the box to move it, or **drag** a handle to resize it.", RemoveBox, Deselect),
        LandNoBoxes = ToolCard.Of("No boxes yet. Draw one with Rectangle.");

    public static ToolCard Land(LandTool tool, bool hasPicture, bool hasBoxes, bool boxSelected, bool tracing, bool pickSeaColour, bool brushUsed)
    {
        if (tracing) return pickSeaColour ? TraceSea : Trace;
        return tool switch
        {
            LandTool.Rectangle => boxSelected ? LandRectangleSelected : LandRectangle,
            LandTool.Outline => LandOutline,
            LandTool.Brush when !brushUsed => LandBrush,
            LandTool.Erase when !brushUsed => LandErase,
            LandTool.Picture => hasPicture ? LandPicture : LandNoPicture,
            LandTool.Select => !hasBoxes ? LandNoBoxes : boxSelected ? LandBoxSelected : LandBoxes,
            _ => ToolCard.Empty,
        };
    }
}
