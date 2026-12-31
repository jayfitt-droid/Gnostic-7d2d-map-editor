using MapEditor.Core.GameData;

namespace MapEditor.Core.Ops;

public enum PrefabFactKind { Footprint, Facing, Position, Tags, Zoning, Pieces, Size, Ground, OnGroup }

/// <summary>A row on the info card. <paramref name="Extra"/> goes after a thin line, and <paramref name="Angle"/> turns an icon that points north.</summary>
public sealed record PrefabFact(PrefabFactKind Kind, string Label, string Value, string Extra = "", int Angle = 0)
{
    /// <summary>What a screen reader reads for the row.</summary>
    public override string ToString() => Extra.Length == 0 ? $"{Label}: {Value}" : $"{Label}: {Value}, {Extra}";
}

/// <summary>What the info card tells about a prefab under its name and picture.</summary>
public sealed record PrefabCardFacts(IReadOnlyList<PrefabFact> Rows, string Note = "", string Warning = "")
{
    public static PrefabCardFacts Empty { get; } = new([]);
}

/// <summary>The words of the info card (#868).</summary>
public static class PrefabCardText
{
    private static readonly string[] Facing = ["North", "West", "South", "East"];

    /// <summary>A prefab that isn't in the game folder: only its name is known.</summary>
    public static PrefabCardFacts Unknown { get; } = new([], "Not in the game folder's prefabs, so it can only be replaced or deleted.");

    /// <summary>A prefab on the map, with <paramref name="riders"/> other prefabs on it and <paramref name="inTown"/> of it in its town.</summary>
    public static PrefabCardFacts Placed(PrefabInfo info, PrefabSpot spot, IReadOnlyCollection<string> problems, int riders, int inTown = 0)
    {
        var (width, depth) = info.Footprint(spot.Rotation);
        int front = info.FrontDirection(spot.Rotation);
        return new(
            [
                Footprint(width, depth),
                new(PrefabFactKind.Facing, "Facing", Facing[front], $"Rotation {spot.Rotation}", -90 * front),
                new(PrefabFactKind.Position, "Position", Where(spot), $"Y {spot.Y}"),
                .. Lists(info),
            ],
            string.Join(" ", new[]
            {
                riders switch { 0 => "", 1 => "1 prefab on it moves with it.", _ => $"{riders} prefabs on it move with it." },
                inTown > 1 ? $"This town has {inTown} of this POI." : "",
            }.Where(n => n.Length > 0)),
            problems.Count == 0 ? "" : "Warning: " + string.Join(", ", problems));
    }

    /// <summary>The line for a POI being placed or dragged, with how many others of it the town there has. Empty without any.</summary>
    public static string AlreadyInTown(int copies) => copies == 0 ? "" : $"Already in this town: {copies}";

    /// <summary>A prefab that isn't on the map yet: a trader, or a replacement.</summary>
    public static PrefabCardFacts Unplaced(PrefabInfo info) => new([Footprint(info.Size.X, info.Size.Z), .. Lists(info)]);

    public static PrefabCardFacts Group(int pieces, int width, int depth, int ground, int riders)
    {
        var rows = new List<PrefabFact>
        {
            new(PrefabFactKind.Pieces, "Pieces", $"{pieces}"),
            new(PrefabFactKind.Size, "Size", $"{width} × {depth} m"),
            new(PrefabFactKind.Ground, "Ground", $"{ground} m"),
        };
        if (riders > 0) rows.Add(new(PrefabFactKind.OnGroup, "On the group", ToolCardText.Count(riders, "prefab")));
        return new(rows);
    }

    /// <summary>A spot's place on the map, as the game tells it.</summary>
    public static string Where(PrefabSpot s) =>
        $"{(s.X >= 0 ? $"{s.X} E" : $"{-s.X} W")}, {(s.Z >= 0 ? $"{s.Z} N" : $"{-s.Z} S")}";

    private static PrefabFact Footprint(int width, int depth) => new(PrefabFactKind.Footprint, "Footprint", $"{width} × {depth} m");

    private static PrefabFact[] Lists(PrefabInfo info) =>
        [new(PrefabFactKind.Tags, "Tags", List(info.Tags)), new(PrefabFactKind.Zoning, "Zoning", List(info.Zoning))];

    // The game writes "none" for a prefab without a zone.
    private static string List(IReadOnlyList<string> words) => words.Count == 0 || words is ["none"] ? "None" : string.Join(", ", words);
}
