namespace MapEditor.Core.Ops;

/// <summary>A piece of a fact on the map card; the main numbers are strong.</summary>
public readonly record struct FactRun(string Text, bool Strong = false);

/// <summary>A planned town, as the map card tells it.</summary>
public readonly record struct TownFactValues(string Township, int MinTiles, int MaxTiles, int Tiles, int Pois, int Traders, int Parts,
    int Ground, int Replaced, int Roads, int RoadsOff);

/// <summary>The words of the Town and Bridge tools on the map card and over their Build button (#776).</summary>
public static class ToolCardText
{
    /// <summary>Between two facts on a line; the card breaks a line here before it breaks a fact.</summary>
    public const string Separator = " · ";

    public const string TownStart = "Drag a rectangle from one corner of the town. Hold Alt to start it anywhere.";
    public const string TownResize = "Drag the box's edges or corners to resize it.";
    public const string TownRoadClick = " Click a link road to turn it off or on.";

    public const string BridgeStart = "Click where the bridge starts, or click a bridge to select it.";
    public const string BridgeAim = "Click where the bridge ends. It locks to north-south or east-west and whole 9 m pieces.";
    public const string BridgePlanned = "Change the deck height if you like, then press Enter to build it with ramps.";
    public const string BridgeSelected = "Drag the middle to move it. Drag a ramp or deck end to resize it.";

    public static string TownInstruction(bool box, bool linkRoads) =>
        !box ? TownStart : linkRoads ? TownResize + TownRoadClick : TownResize;

    /// <summary>The size of the box while it is dragged, before there is a plan.</summary>
    public static string TownBox(int across, int up, int cellMetres, int cells) =>
        $"{across} × {up} tiles ({across * cellMetres} × {up * cellMetres} m), {cells} in all";

    public static string TownTooSmall(int width, int height) =>
        $"Too small for a town: {width} × {height} m. Drag at least 150 m each way (one street tile).";

    public static IReadOnlyList<IReadOnlyList<FactRun>> TownFacts(TownFactValues town)
    {
        var lines = new List<IReadOnlyList<FactRun>>
        {
            new FactRun[]
            {
                new(Count(town.Tiles, "tile"), Strong: true), new(Separator),
                new(Count(town.Pois, "POI"), Strong: true), new($" ({Count(town.Traders, "trader")})"), new(Separator),
                new(Count(town.Parts, "part"), Strong: true),
            },
        };
        var ground = new List<FactRun> { new($"Ground {town.Ground} m") };
        if (town.Replaced > 0) ground.AddRange([new(Separator), new($"Replaces {Count(town.Replaced, "prefab")} (red)")]);
        lines.Add(ground);
        if (town.Roads > 0)
            lines.Add([new(Count(town.Roads, "link road") + (town.RoadsOff > 0 ? $", {town.RoadsOff} turned off" : ""))]);
        else if (town.RoadsOff > 0)
            lines.Add([new($"{Count(town.RoadsOff, "link road")} turned off")]);
        if (town.Tiles < town.MinTiles || town.Tiles > town.MaxTiles)
            lines.Add([new($"RWG makes a {town.Township} {(town.MinTiles == town.MaxTiles ? $"{town.MinTiles}" : $"{town.MinTiles}–{town.MaxTiles}")} tiles on a world this size.")]);
        return lines;
    }

    /// <summary>What goes over the Build button. Critical when no town can be built; empty when there is nothing to say.</summary>
    public static (string Text, bool Critical) TownWarning(int tiles, IReadOnlyList<string> warnings)
    {
        string all = string.Join("; ", warnings);
        if (tiles == 0) return ($"Can't plan a town here: {all}.", true);
        return (all, false);
    }

    public static IReadOnlyList<IReadOnlyList<FactRun>> BridgeFacts(BridgeLine line, int deckLevel) =>
    [
        [
            new(Count(line.Pieces, "piece"), Strong: true), new(Separator),
            new($"{line.Length} m {(line.AlongZ ? "north-south" : "east-west")}"), new(Separator),
            new($"deck at {deckLevel} m"),
        ],
    ];

    /// <summary>What Rebuild all asks before it runs: it works the deck heights out again (<see cref="BridgeTool.RebuildEvery"/>).</summary>
    public static string RebuildQuestion(int bridges, bool roadPlan) => (bridges == 1
        ? "Rebuild the bridge?\n\nIt is built again where it is, with new ramps. Its deck height is worked out again from the ground, "
          + "so a height that you set is lost. If it no longer fits, it is removed."
        : $"Rebuild all {bridges} bridges?\n\nEach bridge is built again where it is, with new ramps. Deck heights are worked out again "
          + "from the ground, so heights that you set are lost. A bridge that no longer fits is removed.")
        + (roadPlan ? " The road plan of the Highways stage is cleared." : "") + " Ctrl+Z undoes all of this.";

    /// <summary>The facts as plain text, a line for each.</summary>
    public static string Plain(IEnumerable<IReadOnlyList<FactRun>> lines) =>
        string.Join("\n", lines.Select(line => string.Concat(line.Select(run => run.Text))));

    private static string Count(int count, string one) => $"{count} {one}{(count == 1 ? "" : "s")}";
}
