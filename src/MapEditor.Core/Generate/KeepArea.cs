using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// An area that no Generate stage changes (#1006): a rectangle, given by two opposite corners, or a closed outline.
/// It never changes. An edit replaces the whole list (<see cref="GeneratorSettings.KeepAreas"/>), so undo can put the old one back.
/// </summary>
public sealed record KeepArea
{
    public KeepArea(Guid id, bool isBox, IReadOnlyList<LandPoint>? points)
    {
        Id = id;
        IsBox = isBox;
        Points = Array.AsReadOnly(points?.ToArray() ?? []);
    }

    public Guid Id { get; }

    /// <summary>A rectangle between two corners. Otherwise the points are an outline.</summary>
    public bool IsBox { get; }

    /// <summary>In world metres, with Z measured from the south.</summary>
    public IReadOnlyList<LandPoint> Points { get; }

    public static KeepArea Box(GridRect box) => new(Guid.NewGuid(), true, [new(box.X0, box.Z0), new(box.X1, box.Z1)]);

    public static KeepArea Outline(IReadOnlyList<LandPoint> points) => new(Guid.NewGuid(), false, points);

    /// <summary>
    /// The cells of <paramref name="cell"/> metres whose centre lies in the area, as runs of one row each. The same rule as an
    /// outline in Land mode.
    /// </summary>
    public IEnumerable<(int Z, int Start, int End)> Spans(int worldSize, int cell) => LandStroke.Spans(Corners, worldSize, cell);

    private IReadOnlyList<LandPoint> Corners => IsBox
        ? Points is [var a, var b] ? [a, new(b.X, a.Z), b, new(a.X, b.Z)] : []
        : Points;

    /// <summary>
    /// Fixes the list from a save: areas partly outside the world are cut to it, and ones with too few points or that cover no
    /// cell of the map are dropped. Each has an id of its own.
    /// </summary>
    internal static IReadOnlyList<KeepArea> Normalize(IEnumerable<KeepArea?> areas, int worldSize, int cell)
    {
        var ids = new HashSet<Guid>();
        var kept = new List<KeepArea>();
        foreach (var area in areas)
        {
            if (area is null) continue;
            var points = area.Points.Select(p => p.Clamp(worldSize)).ToArray();
            var id = area.Id != Guid.Empty && ids.Add(area.Id) ? area.Id : Guid.NewGuid();
            var fitted = id == area.Id && points.SequenceEqual(area.Points) ? area : new(id, area.IsBox, points);
            if (fitted.Spans(worldSize, cell).Any()) kept.Add(fitted);
        }
        return kept;
    }

    /// <summary>The size of the cells that Keep areas are made of: a cell of the biome map, or 8 m without one.</summary>
    public static int CellOf(Model.World world) => world.Biomes is { } biomes ? Math.Max(1, world.Size / biomes.Indices.Width) : 8;
}

/// <summary>What a stage left standing because of the Keep areas (#1006). A road that was cut counts too.</summary>
public sealed record KeptItems(int Towns = 0, int Groups = 0, int Features = 0, int Highways = 0, int Wilderness = 0, int Spawns = 0,
    int Bridges = 0, int Prefabs = 0, int Tunnels = 0)
{
    public static KeptItems None { get; } = new();

    /// <summary>The larger number of each kind: what stayed in a run of several stages, as each of them counts the same items again.</summary>
    public KeptItems Or(KeptItems other) => new(Math.Max(Towns, other.Towns), Math.Max(Groups, other.Groups), Math.Max(Features, other.Features),
        Math.Max(Highways, other.Highways), Math.Max(Wilderness, other.Wilderness), Math.Max(Spawns, other.Spawns), Math.Max(Bridges, other.Bridges),
        Math.Max(Prefabs, other.Prefabs), Math.Max(Tunnels, other.Tunnels));

    public int Total => Towns + Groups + Features + Highways + Wilderness + Spawns + Bridges + Prefabs + Tunnels;
}
