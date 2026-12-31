using MapEditor.Core.Messages;

namespace MapEditor.Core.Ops;

/// <summary>A piece of text on the map card. The mouse actions and the main numbers are strong.</summary>
public readonly record struct FactRun(string Text, bool Strong = false);

/// <summary>A planned town, as the map card tells it.</summary>
public readonly record struct TownFactValues(string Township, int MinTiles, int MaxTiles, int Tiles, int Pois, int Traders, int Parts,
    int Ground, int Replaced, int Roads, int RoadsOff)
{
    /// <summary>The length of the streets round an organic town's street tiles, in metres. Null for a town of street tiles alone.</summary>
    public float? OutskirtStreets { get; init; }

    /// <summary>How many POIs repeat in the town. Null when the option to avoid that is off.</summary>
    public int? Repeats { get; init; }

    /// <summary>The streets round an organic town's street tiles are still being planned.</summary>
    public bool PlanningStreets { get; init; }
}

/// <summary>Facts for the map card, and text for build controls. <see cref="ToolCards"/> has the instructions.</summary>
public static class ToolCardText
{
    /// <summary>Between two facts on a line; the card breaks a line here before it breaks a fact.</summary>
    public const string Separator = " · ";

    public static IReadOnlyList<IReadOnlyList<FactRun>> GroupFacts(PoiGroup group, PoiGroupPlan plan)
    {
        var lines = new List<IReadOnlyList<FactRun>>();
        if (plan.Blocked is { } problem)
            lines.Add([new(problem)]);
        else
        {
            lines.Add([new(Count(group.File.Pieces.Count - group.MissingCount, "piece"), true), new(Separator),
                new($"{plan.Bounds.X1 - plan.Bounds.X0} × {plan.Bounds.Z1 - plan.Bounds.Z0} m")]);
            lines.Add([new("Ground "), new($"{plan.Ground} m", true)]);
            if (plan.Cut > 0) lines.Add([new("Cut "), new($"{Volume(plan.Cut)} m³", true), new($", up to {plan.DeepestCut:0.#} m deep")]);
            if (plan.Fill > 0) lines.Add([new("Fill "), new($"{Volume(plan.Fill)} m³", true), new($", up to {plan.HighestFill:0.#} m high")]);
            if (plan.Replaced.Count > 0) lines.Add([new($"Replaces {Count(plan.Replaced.Count, "prefab")} (red)")]);
            if (plan.WetPercent > 0) lines.Add([new($"{plan.WetPercent}% under water")]);
        }
        if (group.MissingCount > 0) lines.Add([new($"{Count(group.MissingCount, "missing piece")} left out")]);
        return lines;
    }

    private static string Volume(double value)
    {
        double unit = Math.Pow(10, Math.Floor(Math.Log10(value)) - 2);
        int decimals = Math.Max(0, (int)-Math.Log10(unit));
        return (Math.Round(value / unit) * unit).ToString("#,0." + new string('#', decimals));
    }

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
        if (town.Repeats is { } repeats) lines.Add([new(Repeats(repeats))]);
        var ground = new List<FactRun> { new($"Ground {town.Ground} m") };
        if (town.Replaced > 0) ground.AddRange([new(Separator), new($"Replaces {Count(town.Replaced, "prefab")} (red)")]);
        lines.Add(ground);
        if (town.Roads > 0)
            lines.Add([new(Count(town.Roads, "link road") + (town.RoadsOff > 0 ? $", {town.RoadsOff} turned off" : ""))]);
        else if (town.RoadsOff > 0)
            lines.Add([new($"{Count(town.RoadsOff, "link road")} turned off")]);
        if (town.OutskirtStreets is { } streets)
            lines.Add([new($"{streets / 1000:0.0} km of streets round the tiles")]);
        else if (town.PlanningStreets)
            lines.Add([new("Planning the streets round the tiles…")]);
        else if (town.Tiles < town.MinTiles || town.Tiles > town.MaxTiles)
            lines.Add([new($"RWG makes a {town.Township} {(town.MinTiles == town.MaxTiles ? $"{town.MinTiles}" : $"{town.MinTiles}–{town.MaxTiles}")} tiles on a world this size.")]);
        return lines;
    }

    /// <summary>"12 POIs repeat": how many POIs are copies of another in the same town.</summary>
    public static string Repeats(int repeats) => repeats switch
    {
        0 => "no POIs repeat",
        1 => "1 POI repeats",
        _ => $"{repeats:N0} POIs repeat",
    };

    /// <summary>What goes over the Build button. Critical when no town can be built; empty when there is nothing to say.</summary>
    public static (string Text, bool Critical) TownWarning(int tiles, IReadOnlyList<string> warnings)
    {
        string all = string.Join("; ", warnings);
        if (tiles == 0) return ($"Can't plan a town here: {all}.", true);
        return (all.Length == 0 ? "" : char.ToUpperInvariant(all[0]) + all[1..], false);
    }

    /// <summary>How many POIs <see cref="SteepBanks"/> names.</summary>
    private const int NamedPois = 3;

    /// <summary>
    /// The POIs that get a steep bank when the planned towns are built, without a full stop, for <see cref="TownWarning"/>. Null for none.
    /// </summary>
    public static string? SteepBanks(IReadOnlyList<PoiBesideTown> pois, int towns = 1)
    {
        if (pois.Count == 0) return null;
        string named = string.Join(", ", pois.Take(NamedPois).Select(p =>
            $"{p.Name} ({(int)MathF.Round(p.Gap)} m away, {Math.Abs(p.Rise)} m {(p.Rise > 0 ? "higher" : "lower")})"));
        if (pois.Count > NamedPois) named += $" and {pois.Count - NamedPois:N0} more";
        string town = towns == 1 ? "the town" : "a town";
        return pois.Count == 1 ? $"1 POI is close to {town} at a different height, so a steep bank will form beside it: {named}"
            : $"{pois.Count:N0} POIs are close to {town} at a different height, so a steep bank will form beside them: {named}";
    }

    public static string MountainRangeRoadWarning(int roads) => roads switch
    {
        0 => "",
        1 => "This range covers a planned road. The road plan stays as it is, and Build roads will lay the road over the new ground. To get a road cut, build the roads first.",
        _ => $"This range covers {roads} planned roads. The road plan stays as it is, and Build roads will lay them over the new ground. To get a road cut, build the roads first.",
    };

    public static IReadOnlyList<IReadOnlyList<FactRun>> BridgeFacts(BridgeLine line, int deckLevel) =>
    [
        [
            new(Count(line.Pieces, "piece"), Strong: true), new(Separator),
            new($"{line.Length} m {(line.AlongZ ? "north-south" : "east-west")}"), new(Separator),
            new($"deck at {deckLevel} m"),
        ],
    ];

    /// <summary>What Rebuild all asks before it runs: it works the deck heights out again (<see cref="BridgeTool.RebuildEvery"/>).</summary>
    public static MessageBoxContent RebuildQuestion(int bridges, bool roadPlan)
    {
        string plan = roadPlan ? " The road plan of the Highways stage is cleared." : "";
        return bridges == 1
            ? new("Rebuild the bridge?", "It's built again where it is, with new ramps.")
            {
                BoxTitle = "A deck height that you set is lost.",
                Box = "The height is worked out again from the ground. The bridge keeps its height where a tunnel leaves no other room. If the bridge no longer fits, it's removed." + plan,
                Body = "Ctrl+Z undoes all of this.",
            }
            : new($"Rebuild all {bridges} bridges?", "Each bridge is built again where it is, with new ramps.")
            {
                BoxTitle = "Deck heights that you set are lost.",
                Box = "The heights are worked out again from the ground. A bridge keeps its height where a tunnel leaves no other room. A bridge that no longer fits is removed." + plan,
                Body = "Ctrl+Z undoes all of this.",
            };
    }

    /// <summary>The facts as plain text, a line for each.</summary>
    public static string Plain(IEnumerable<IReadOnlyList<FactRun>> lines) =>
        string.Join("\n", lines.Select(line => string.Concat(line.Select(run => run.Text))));

    internal static string Count(int count, string one) => $"{count} {one}{(count == 1 ? "" : "s")}";
}
