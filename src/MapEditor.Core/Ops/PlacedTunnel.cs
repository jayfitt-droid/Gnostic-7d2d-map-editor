using System.Text.Json.Serialization;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>A point of a tunnel road's centreline, in grid metres, with the road's height there as the heightmap has it.</summary>
public readonly record struct TunnelPoint(float X, float Z, float Floor);

/// <summary>How a tunnel looks. Saved as a number: only add members at the end.</summary>
public enum TunnelStyle
{
    /// <summary>Walls of rock that follow the road, with a flat concrete portal along the map grid at each opening.</summary>
    RockWithConcretePortals = 0,
}

/// <summary>
/// Where a tunnel begins or ends: a plane along the map grid, at the cell edge <paramref name="At"/> on z
/// (<paramref name="AlongZ"/>) or x. <paramref name="Inward"/> is 1 when the tunnel lies on the plane's higher side, or -1.
/// <paramref name="Along"/> is where the centreline crosses it, in metres from the line's first point.
/// </summary>
public readonly record struct TunnelOpening(bool AlongZ, int At, int Inward, float Along)
{
    /// <summary>The row of cells just inside the opening.</summary>
    [JsonIgnore] public int InnerRow => Inward > 0 ? At : At - 1;

    /// <summary>The row of cells just outside the opening.</summary>
    [JsonIgnore] public int OuterRow => Inward > 0 ? At - 1 : At;
}

/// <summary>
/// A tunnel in the world, kept in the project's list. Its prefabs are worked out from these values alone
/// (<see cref="TunnelShape"/>), so their files are not saved.
/// </summary>
public sealed class PlacedTunnel
{
    /// <summary>The road's centreline through the tunnel, and a little past each opening.</summary>
    public List<TunnelPoint> Line { get; set; } = [];

    /// <summary>The width of the road, in metres.</summary>
    public float Width { get; set; }

    /// <summary>
    /// From the road's height to the bottom of the portal's beam and the top of the arch, in metres. The road's surface is a
    /// block above its height in the heightmap, so the room under the beam is a metre less.
    /// </summary>
    public float InsideHeight { get; set; }

    /// <summary>Asphalt or gravel. Saved as a number.</summary>
    public RoadType Surface { get; set; }

    public TunnelStyle Style { get; set; }

    /// <summary>The opening nearer the line's first point.</summary>
    public TunnelOpening Start { get; set; }

    public TunnelOpening End { get; set; }

    /// <summary>
    /// What building it changed, compressed (see <see cref="GroundRecord"/>), in the order made: the heights of the approach
    /// at the start, those of the approach at the end, and the road paint between the openings.
    /// </summary>
    public List<byte[]> Grounds { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long GroundOrder { get; set; }

    public List<PlacedPrefab> Prefabs { get; set; } = [];

    /// <summary>Metres of road between the openings.</summary>
    [JsonIgnore] public float Length => End.Along - Start.Along;

    public PlacedTunnel Clone() => new()
    {
        Line = [.. Line], Width = Width, InsideHeight = InsideHeight, Surface = Surface, Style = Style, Start = Start, End = End,
        Grounds = [.. Grounds], GroundOrder = GroundOrder, Prefabs = [.. Prefabs.Select(p => p.Clone())],
    };

    /// <summary>
    /// Fills in what a hand-edited project.json can lack, drops empty list entries, and removes tunnels with values that can't
    /// be built from.
    /// </summary>
    internal static List<PlacedTunnel> Normalize(List<PlacedTunnel?>? tunnels, int worldSize)
    {
        var kept = new List<PlacedTunnel>();
        foreach (var tunnel in tunnels ?? [])
        {
            if (tunnel is null) continue;
            tunnel.Line ??= [];
            tunnel.Grounds ??= [];
            tunnel.Grounds.RemoveAll(g => g is null);
            tunnel.Prefabs ??= [];
            tunnel.Prefabs.RemoveAll(p => p is null || string.IsNullOrWhiteSpace(p.Name));
            if (tunnel.IsPossible(worldSize)) kept.Add(tunnel);
        }
        return kept;
    }

    private bool IsPossible(int worldSize)
    {
        if (!(Width >= TunnelTool.MinWidth && Width <= TunnelTool.MaxWidth)
            || !(InsideHeight >= TunnelTool.MinInsideHeight && InsideHeight <= TunnelTool.MaxInsideHeight)
            || Surface is not (RoadType.Asphalt or RoadType.Gravel) || !Enum.IsDefined(Style) || Line.Count < 2) return false;
        // The line can run a little off the map past an opening.
        foreach (var p in Line)
            if (!(p.X >= -worldSize && p.X <= 2 * worldSize && p.Z >= -worldSize && p.Z <= 2 * worldSize && p.Floor >= 0 && p.Floor <= 255))
                return false;
        var line = new TunnelLine(Line);
        return IsOnLine(Start) && IsOnLine(End) && Start.Along < End.Along;

        bool IsOnLine(TunnelOpening opening)
        {
            if (opening.Inward is not (1 or -1) || opening.At <= 0 || opening.At >= worldSize
                || !(opening.Along >= 0 && opening.Along <= line.Length + 0.01)) return false;
            var (x, z, _) = line.At(opening.Along);
            return Math.Abs((opening.AlongZ ? z : x) - opening.At) < 1;
        }
    }
}
