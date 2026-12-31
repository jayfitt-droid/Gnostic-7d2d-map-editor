using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>
/// A road to put into tunnels: its centreline with the road's height at each point, in grid metres. It can run well past the
/// mountain on both sides.
/// </summary>
public sealed record TunnelRoad(IReadOnlyList<TunnelPoint> Points, float Width, float InsideHeight, RoadType Surface,
    TunnelStyle Style = TunnelStyle.RockWithConcretePortals);

/// <summary>Why a covered stretch of road can't become a tunnel.</summary>
public enum TunnelRefusal
{
    /// <summary>Less than <see cref="TunnelTool.MinLength"/> is covered well enough from side to side.</summary>
    TooShort,
    /// <summary>The road's line starts or ends inside the mountain, so there is no opening there.</summary>
    NoOpening,
    OutsideMap,
    /// <summary>The floor or the roof would be below or above the heights the game has.</summary>
    OutsideHeights,
    /// <summary>A bend is too tight for the tunnel's width.</summary>
    BendTooTight,
    /// <summary>Water covers the ground there, or would run into the cutting.</summary>
    UnderWater,
    /// <summary>A prefab or a placed group is on or near the pieces: see <see cref="TunnelPlan.Prefab"/>.</summary>
    OverlapsPrefab,
    OverlapsTunnel,
    /// <summary>The ground beside the tunnel is so low that the bottom of its pieces would show.</summary>
    LowGroundBeside,
    /// <summary>A bridge or its ramp lies in the tunnel's buffer.</summary>
    OverlapsBridge,
    /// <summary>Another road or overly wide road paint lies on or near the pieces, or the road bends back into the tunnel's buffer.</summary>
    OverlapsRoad,
    /// <summary>Ground would stay on the road in front of an opening. Only <see cref="MountainRangeTunnels"/> gives this one.</summary>
    BlockedApproach,
    /// <summary>The road is wider than a tunnel and its verges. Only <see cref="MountainRangeTunnels"/> gives this one.</summary>
    TooWide,
}

/// <summary>
/// One covered stretch of a <see cref="TunnelRoad"/>: a tunnel that can be built, or the reason why not.
/// <see cref="From"/> and <see cref="To"/> are metres along the road: the openings, or where the cover starts and stops when
/// an opening is missing.
/// </summary>
public sealed record TunnelPlan
{
    public required TunnelRoad Road { get; init; }
    public required float From { get; init; }
    public required float To { get; init; }
    public float Length => To - From;
    public TunnelRefusal? Refusal { get; init; }

    /// <summary>The prefab in the way, for <see cref="TunnelRefusal.OverlapsPrefab"/>.</summary>
    public string? Prefab { get; init; }

    /// <summary>The openings, measured along the road. Null where none was found.</summary>
    public TunnelOpening? Start { get; init; }
    public TunnelOpening? End { get; init; }

    /// <summary>The tunnel as it will be built, without what the building changes. Null when an opening is missing.</summary>
    internal PlacedTunnel? Tunnel { get; init; }

    /// <summary>The openings of the stretches before and after this one, where its cuttings stop.</summary>
    internal TunnelOpening? Before { get; init; }
    internal TunnelOpening? After { get; init; }

    /// <summary>The road's other tunnels, as planned. The ground over them must stay, whether or not they are built.</summary>
    internal IReadOnlyList<TunnelLayout> Siblings { get; init; } = [];

    /// <summary>The tunnels that stood in the world at the time of the planning.</summary>
    internal IReadOnlyList<TunnelLayout> Standing { get; init; } = [];
}

/// <summary>
/// Finds where a road can run through a tunnel, and builds it. Every change is made in the caller's <see cref="EditSession"/>.
/// </summary>
public static class TunnelTool
{
    public const float MinWidth = 4.5f, MaxWidth = 18, MinInsideHeight = 5, MaxInsideHeight = 16;

    /// <summary>The least ground above the inside height, in metres.</summary>
    public const float Cover = 3;

    /// <summary>The shortest tunnel, in metres along the road.</summary>
    public const float MinLength = 20;

    /// <summary>The lowest and highest layer of blocks a tunnel can have.</summary>
    private const int LowestBlock = 1, HighestBlock = 254;

    /// <summary>The road past each opening that is saved with a tunnel, in metres.</summary>
    private const double Margin = 64;

    /// <summary>A bend needs this much more than half the road's width as its radius, measured over <see cref="BendSpan"/> to each side.</summary>
    private const double BendRoom = 6, BendSpan = 5;

    /// <summary>How far along the road an opening is tried at a time, in metres.</summary>
    private const double Step = 0.5;

    /// <summary>A road may meet its portal at a slant up to this: 1 m of the way in for each 2 m to the side.</summary>
    private const double SteepestSlant = 0.447;

    // ---- planning ----

    /// <summary>
    /// The stretches of a road that lie deep enough under the ground, in order along it. The ground must be at least the
    /// inside height plus <see cref="Cover"/> above the road over the whole width of the portals and the shell. A stretch
    /// that isn't covered from side to side gets no tunnel.
    /// </summary>
    /// <param name="standing">The tunnels in the world.</param>
    /// <param name="bridges">The Bridge tool's bridges, whose decks and ramps must stay out of the buffer.</param>
    /// <param name="roads">The generated roads (Highways and Wilderness), including stage bridges.</param>
    public static IReadOnlyList<TunnelPlan> Plan(World world, PrefabLibrary library, IReadOnlyList<PlacedTunnel> standing, TunnelRoad road,
        IReadOnlyList<PlacedBridge>? bridges = null, IReadOnlyList<HighwayRoad>? roads = null) =>
        PlanRoad(world, library, standing, road, bridges, roads, CancellationToken.None);

    /// <summary>The same as <see cref="Plan"/>, for a preview that can be cancelled.</summary>
    internal static IReadOnlyList<TunnelPlan> PlanRoad(World world, PrefabLibrary library, IReadOnlyList<PlacedTunnel> standing, TunnelRoad road,
        IReadOnlyList<PlacedBridge>? bridges, IReadOnlyList<HighwayRoad>? roads, CancellationToken cancel)
    {
        road = Checked(road);
        if (road.Points.Count < 2) return [];
        var line = new TunnelLine(road.Points);
        double half = road.Width / 2.0;
        var field = new TunnelField(line, half + TunnelLayout.Side + 9);
        var (stretches, low) = CoveredStretches(world, field, half, road.InsideHeight + Cover);
        var found = new List<(TunnelPlan Plan, TunnelLayout? Layout)>();
        foreach (var (from, to, atEdge) in stretches)
        {
            cancel.ThrowIfCancellationRequested();
            found.Add(PlanStretch(world, road, field, half, low, from, to, atEdge));
        }

        // One after the other: a tunnel must also leave room for those before it on the same road.
        TunnelLayout[] stood = [.. standing.Select(t => new TunnelLayout(t))];
        var earlier = WithoutTunnels(world, stood);
        var sameRoadStood = new List<TunnelLayout>();
        var otherRoadStood = new List<PlacedTunnel>();
        for (int i = 0; i < standing.Count; i++)
            if (TunnelBuffer.IsSameRoad(field, stood[i])) sameRoadStood.Add(stood[i]);
            else otherRoadStood.Add(standing[i]);
        var taken = stood.SelectMany(CellsOf).ToList();
        var bridgeOwners = new BridgeOwners(bridges ?? [], roads);
        var groupSites = ReadGroupBlends(world, library);
        var plans = new List<TunnelPlan>();
        for (int i = 0; i < found.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var (plan, layout) = found[i];
            if (layout is null || plan.Refusal is not null)
            {
                plans.Add(plan);
                continue;
            }
            var (before, after) = AdjacentOpenings(field, found, i, sameRoadStood, plan.Start!.Value, plan.End!.Value);
            TunnelLayout[] siblings = [.. found.Where(f => f.Layout is not null && f.Layout != layout && f.Plan.Refusal is null).Select(f => f.Layout!)];
            plan = plan with { Before = before, After = after, Siblings = siblings, Standing = stood };
            var cuttings = Cuttings(world, library, field, plan, layout, stood, earlier);
            var (refusal, prefab) = Obstacle(world, library, line, layout, cuttings, taken, otherRoadStood, bridgeOwners, groupSites, roads);
            plan = plan with { Refusal = refusal, Prefab = prefab };
            if (plan.Refusal is null) taken.AddRange(CellsOf(layout));
            else found[i] = (plan, layout);
            plans.Add(plan);
        }
        return plans;
    }

    private static (TunnelOpening? Before, TunnelOpening? After) AdjacentOpenings(TunnelField road,
        List<(TunnelPlan Plan, TunnelLayout? Layout)> found, int index, List<TunnelLayout> sameRoadStood,
        TunnelOpening start, TunnelOpening end)
    {
        // A stretch too short for a tunnel has no portal to stop at.
        TunnelOpening? before = found.Take(index).LastOrDefault(f => f.Plan.Refusal != TunnelRefusal.TooShort).Plan?.End;
        TunnelOpening? after = found.Skip(index + 1).FirstOrDefault(f => f.Plan.Refusal != TunnelRefusal.TooShort).Plan?.Start;
        foreach (var other in sameRoadStood)
            foreach (var opening in new[] { other.Tunnel.Start, other.Tunnel.End })
            {
                var (x, z, _) = other.Field.Line.At(opening.Along);
                if (!road.TryGet((int)Math.Floor(x), (int)Math.Floor(z), out var cell)) continue;
                var here = opening with { Along = (float)cell.Along };
                if (cell.Along < start.Along && !(before?.Along > cell.Along)) before = here;
                if (cell.Along > end.Along && !(after?.Along < cell.Along)) after = here;
            }
        return (before, after);
    }

    private static IEnumerable<GridRect> CellsOf(TunnelLayout layout) => layout.Boxes.Select(b => b.Cells);

    private static TunnelRoad Checked(TunnelRoad road)
    {
        if (!(road.Width >= MinWidth && road.Width <= MaxWidth)) throw new ArgumentOutOfRangeException(nameof(road), "The width is out of range.");
        if (!(road.InsideHeight >= MinInsideHeight && road.InsideHeight <= MaxInsideHeight))
            throw new ArgumentOutOfRangeException(nameof(road), "The inside height is out of range.");
        if (road.Surface is not (RoadType.Asphalt or RoadType.Gravel)) throw new ArgumentException("A tunnel road is asphalt or gravel.", nameof(road));
        var points = new List<TunnelPoint>(road.Points.Count);
        foreach (var p in road.Points)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Z) || !float.IsFinite(p.Floor))
                throw new ArgumentException("A point of the road isn't a number.", nameof(road));
            if (points.Count == 0 || points[^1].X != p.X || points[^1].Z != p.Z) points.Add(p);
        }
        return road with { Points = points };
    }

    /// <summary>
    /// The stretches where the ground is at least <paramref name="needed"/> metres above the road from side to side, and the
    /// cells where it isn't. Nothing covers the road outside the map. A stretch that reaches the map's edge is marked.
    /// </summary>
    private static (List<(double From, double To, bool AtEdge)> Stretches, List<(int X, int Z, TunnelCell Cell)> Low) CoveredStretches(
        World world, TunnelField field, double half, double needed)
    {
        // For each metre of the road: whether any cell of the map is beside it, whether one isn't covered, and whether one lies
        // outside the map.
        var seen = new bool[Math.Max(1, (int)Math.Ceiling(field.Line.Length))];
        var open = new bool[seen.Length];
        var outside = new bool[seen.Length];
        var low = new List<(int X, int Z, TunnelCell Cell)>();
        foreach (var (x, z, cell) in field.Cells())
        {
            if (cell.Offset > half + TunnelLayout.Side || cell.Beyond > 0) continue;
            int metre = Math.Clamp((int)cell.Along, 0, open.Length - 1);
            if (!InWorld(world, x, z))
            {
                outside[metre] = true;
                continue;
            }
            seen[metre] = true;
            // The heightmap's steps are smaller than this.
            if (World.HeightToMetres(world.Height[x, z]) >= cell.Floor + needed - 0.01) continue;
            low.Add((x, z, cell));
            open[metre] = true;
        }
        var stretches = new List<(double, double, bool)>();
        for (int i = 0; i < open.Length; i++)
        {
            if (open[i] || !seen[i]) continue;
            int end = i;
            // A metre without a cell of its own, on a tight bend, belongs to the stretch.
            while (end < open.Length && !open[end] && (seen[end] || !outside[end])) end++;
            bool atEdge = outside.AsSpan(Math.Max(0, i - 1), Math.Min(open.Length, end + 1) - Math.Max(0, i - 1)).Contains(true);
            stretches.Add((i, end == open.Length ? field.Line.Length : end, atEdge));
            i = end;
        }
        return (stretches, low);
    }

    private static bool InWorld(World world, int x, int z) => (uint)x < (uint)world.Size && (uint)z < (uint)world.Size;

    private static (TunnelPlan, TunnelLayout?) PlanStretch(World world, TunnelRoad road, TunnelField field, double half,
        List<(int X, int Z, TunnelCell Cell)> low, double from, double to, bool atEdge)
    {
        double length = field.Line.Length;
        // A flat portal can lie outside the stretch at the middle of a slanted road.
        double slack = TunnelLayout.NearReach(half + TunnelLayout.Side);
        var beforeIt = low.Where(c => c.Cell.Along < from && c.Cell.Along > from - 2 * slack).ToList();
        var afterIt = low.Where(c => c.Cell.Along >= to && c.Cell.Along < to + 2 * slack).ToList();
        TunnelOpening? start = from <= 0 ? null : FindOpening(world, road, field, half, beforeIt, from - slack, to, atStart: true);
        TunnelOpening? end = to >= length ? null : FindOpening(world, road, field, half, afterIt, to + slack, from, atStart: false);
        var plan = new TunnelPlan { Road = road, From = start?.Along ?? (float)from, To = end?.Along ?? (float)to, Start = start, End = end };
        if (atEdge) return (plan with { Refusal = to - from >= MinLength ? TunnelRefusal.OutsideMap : TunnelRefusal.TooShort }, null);
        bool missing = from <= 0 || to >= length;
        if (missing || start is null || end is null)
            return (plan with { Refusal = missing && to - from >= MinLength ? TunnelRefusal.NoOpening : TunnelRefusal.TooShort }, null);

        // Go deeper until the ground covers the bottom layers of the pieces, which can stick out beside a slanted road. Past
        // two pieces that would leave only a stub of the tunnel.
        var (outerStart, outerEnd) = (start.Value, end.Value);
        while (end.Value.Along - start.Value.Along >= MinLength)
        {
            var tunnel = Make(road, field.Line, start.Value, end.Value);
            var layout = new TunnelLayout(tunnel);
            plan = plan with { From = start.Value.Along, To = end.Value.Along, Start = start, End = end, Tunnel = tunnel };
            if (Bare(world, layout) is not { } bare)
                return (plan with { Refusal = Limits(world, road, tunnel, layout) }, layout);
            double toStart = Distance(field.Line, start.Value, bare), toEnd = Distance(field.Line, end.Value, bare);
            if (Math.Min(Distance(field.Line, outerStart, bare), Distance(field.Line, outerEnd, bare)) > 2 * TunnelField.Tile)
                return (plan with { Refusal = TunnelRefusal.LowGroundBeside }, layout);
            bool atStart = toStart <= toEnd;
            var next = atStart
                ? FindOpening(world, road, field, half, beforeIt, start.Value.Along + 1, to, atStart: true)
                : FindOpening(world, road, field, half, afterIt, end.Value.Along - 1, from, atStart: false);
            if (next is null) break;
            if (atStart) start = next;
            else end = next;
        }
        return (plan with { Refusal = TunnelRefusal.TooShort, Tunnel = null }, null);
    }

    private static double Distance(TunnelLine line, TunnelOpening opening, (int X, int Z) cell)
    {
        var (x, z, _) = line.At(opening.Along);
        return Math.Sqrt((x - cell.X) * (x - cell.X) + (z - cell.Z) * (z - cell.Z));
    }

    /// <summary>
    /// The first opening from <paramref name="first"/> towards <paramref name="last"/> with ground deep enough over everything
    /// behind its wall. <paramref name="low"/> are the cells on this side that aren't covered.
    /// </summary>
    private static TunnelOpening? FindOpening(World world, TunnelRoad road, TunnelField field, double half,
        List<(int X, int Z, TunnelCell Cell)> low, double first, double last, bool atStart)
    {
        var line = field.Line;
        int sign = atStart ? 1 : -1;
        // The road must reach past the wall on its outer side.
        double room = half + 4, near = TunnelLayout.NearReach(half + TunnelLayout.Side);
        first = Math.Clamp(first, room, Math.Max(room, line.Length - room));
        TunnelOpening? tried = null;
        for (double along = first; atStart ? along <= last : along >= last; along += sign * Step)
        {
            if (OpeningAt(line, along, sign) is not { } opening) continue;
            if (opening.Along < room || opening.Along > line.Length - room || opening == tried) continue;
            tried = opening;
            // A candidate from the search can lie a little outside it.
            if (atStart ? opening.Along < first - 0.01 : opening.Along > first + 0.01) continue;
            if (IsCrossedOnce(line, opening, sign, near) && !low.Any(c => !TunnelLayout.Outside(opening, atStart, half, c.X, c.Z, c.Cell))
                && IsPortalCovered(world, field, opening, half, road.InsideHeight)) return opening;
        }
        return null;
    }

    /// <summary>The plane across the road nearest to a place on it: along x or z, whichever the road is squarer to, at a cell's edge.</summary>
    private static TunnelOpening? OpeningAt(TunnelLine line, double along, int sign)
    {
        var (dx, dz) = line.Direction(line.SegmentAt(along));
        bool alongZ = Math.Abs(dz) >= Math.Abs(dx);
        var (x, z, _) = line.At(along);
        int at = (int)Math.Floor((alongZ ? z : x) + 0.5);
        double? crossing = null;
        for (int i = line.SegmentAt(Math.Max(0, along - 2)); i < line.Segments && line.Along(i) <= along + 2; i++)
        {
            double a = alongZ ? line.Point(i).Z : line.Point(i).X, b = alongZ ? line.Point(i + 1).Z : line.Point(i + 1).X;
            if (a == b || Math.Min(a, b) > at || Math.Max(a, b) < at) continue;
            double place = line.Along(i) + (at - a) / (b - a) * (line.Along(i + 1) - line.Along(i));
            if (crossing is not { } best || Math.Abs(place - along) < Math.Abs(best - along)) crossing = place;
        }
        if (crossing is not { } found || Math.Abs(found - along) > 2) return null;
        return new(alongZ, at, (alongZ ? dz : dx) * sign > 0 ? 1 : -1, (float)found);
    }

    /// <summary>Whether the road goes straight enough through an opening that it doesn't bend back to the wall.</summary>
    private static bool IsCrossedOnce(TunnelLine line, TunnelOpening opening, int sign, double near)
    {
        double to = opening.Along + near;
        for (int i = line.SegmentAt(Math.Max(0, opening.Along - near)); i < line.Segments && line.Along(i) <= to; i++)
        {
            var (dx, dz) = line.Direction(i);
            if ((opening.AlongZ ? dz : dx) * sign * opening.Inward < SteepestSlant) return false;
        }
        return true;
    }

    /// <summary>Whether the ground covers the beam and the whole doorway, which can be higher than the arch on a sloping road.</summary>
    private static bool IsPortalCovered(World world, TunnelField field, TunnelOpening opening, double half, double insideHeight)
    {
        if (TunnelPortal.At(field, opening, half, insideHeight) is not { } portal) return false;
        for (int c = portal.From - TunnelPortal.Jamb; c <= portal.To + TunnelPortal.Jamb; c++)
            foreach (int row in new[] { opening.InnerRow, opening.InnerRow + opening.Inward })
            {
                var (x, z) = TunnelPortal.Cell(opening, row, c);
                if (InWorld(world, x, z) && Surface(world, x, z) < portal.Beam + TunnelPortal.BeamHeight) return false;
            }
        return true;
    }

    private static int Surface(World world, int x, int z) => TunnelLayout.SurfaceBlock(World.HeightToMetres(world.Height[x, z]));

    /// <summary>The first cell where the bottom layers of a piece would come out of the ground.</summary>
    private static (int X, int Z)? Bare(World world, TunnelLayout layout)
    {
        foreach (var box in layout.Boxes)
        {
            var cells = box.Cells.Clamp(world.Size, world.Size);
            for (int z = cells.Z0; z < cells.Z1; z++)
                for (int x = cells.X0; x < cells.X1; x++)
                    if (Surface(world, x, z) < box.Bottom + TunnelLayout.BaseLayers) return (x, z);
        }
        return null;
    }

    /// <summary>The tunnel's record. It keeps only the part of the road near the tunnel.</summary>
    private static PlacedTunnel Make(TunnelRoad road, TunnelLine line, TunnelOpening start, TunnelOpening end)
    {
        int first = line.SegmentAt(Math.Max(0, start.Along - Margin)), last = line.SegmentAt(Math.Min(line.Length, end.Along + Margin)) + 1;
        double skipped = line.Along(first);
        return new()
        {
            Line = [.. road.Points.Skip(first).Take(last - first + 1)],
            Width = road.Width, InsideHeight = road.InsideHeight, Surface = road.Surface, Style = road.Style,
            Start = start with { Along = (float)(start.Along - skipped) }, End = end with { Along = (float)(end.Along - skipped) },
        };
    }

    /// <summary>What the map's edge, the game's heights and the road's bends rule out.</summary>
    private static TunnelRefusal? Limits(World world, TunnelRoad road, PlacedTunnel tunnel, TunnelLayout layout)
    {
        if (layout.Boxes.Any(b => b.Cells.Clamp(world.Size, world.Size) != b.Cells)) return TunnelRefusal.OutsideMap;
        if (layout.Boxes.Any(b => b.Bottom < LowestBlock || b.Top > HighestBlock)) return TunnelRefusal.OutsideHeights;
        return IsTooTight(layout.Field.Line, road.Width / 2.0, tunnel.Start.Along, tunnel.End.Along) ? TunnelRefusal.BendTooTight : null;
    }

    private static bool IsTooTight(TunnelLine line, double half, double from, double to)
    {
        double radius = half + BendRoom;
        for (double along = Math.Max(BendSpan, from); along <= Math.Min(to, line.Length - BendSpan); along++)
        {
            var (a, b, c) = (line.At(along - BendSpan), line.At(along), line.At(along + BendSpan));
            double abX = b.X - a.X, abZ = b.Z - a.Z, bcX = c.X - b.X, bcZ = c.Z - b.Z, acX = c.X - a.X, acZ = c.Z - a.Z;
            // The circle through three points: the product of the sides over four times the area.
            double sides = Math.Sqrt((abX * abX + abZ * abZ) * (bcX * bcX + bcZ * bcZ) * (acX * acX + acZ * acZ));
            if (sides < radius * 2 * Math.Abs(abX * bcZ - abZ * bcX)) return true;
        }

        // Two parts of the road beside each other, as in a hairpin, need room for both shells. A half circle that just fits
        // is this long.
        double apart = 2 * (half + TunnelLayout.Side), turn = 1.6 * apart;
        const double step = 4;
        for (double i = from; i < to; i += step)
        {
            var a = line.At(i);
            for (double j = i + turn; j < to; j += step)
            {
                var b = line.At(j);
                if ((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z) < apart * apart) return true;
            }
        }
        return false;
    }

    internal static List<(PlacedGroupSites.Site Site, int Blend, string Prefab)> ReadGroupBlends(World world, PrefabLibrary library) =>
        [.. world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!)
            .Select(g => (PlacedGroupSites.For(world, library, g), Math.Max(g.Key.Blend, PrefabPlacer.StreetTileBlend), g.First().Name))];

    /// <summary>
    /// What stands in the way of a tunnel. Bridges and other tunnels must stay out of the whole buffer. A road, prefab or placed group
    /// that stands already only has to be <see cref="TunnelBuffer.Margin"/> away from the pieces, because the
    /// <paramref name="cuttings"/> spare its ground (<see cref="TunnelCutting"/>).
    /// </summary>
    private static (TunnelRefusal? Refusal, string? Prefab) Obstacle(World world, PrefabLibrary library, TunnelLine roadLine,
        TunnelLayout layout, List<List<(int X, int Z, ushort Height)>> cuttings, List<GridRect> takenBoxes, IReadOnlyList<PlacedTunnel> otherRoadTunnels, BridgeOwners bridgeOwners,
        List<(PlacedGroupSites.Site Site, int Blend, string Prefab)> groupSites, IReadOnlyList<HighwayRoad>? roads)
    {
        var buffer = TunnelBuffer.Planned(layout, cuttings.SelectMany(c => c));
        // The game replaces blocks of another prefab in the box, so the boxes count, at any height.
        var boxes = CellsOf(layout).ToArray();
        GridRect[] near = [.. boxes.Select(b => TunnelBuffer.Expand(b, TunnelBuffer.Margin))];
        if (boxes.Any(b => takenBoxes.Any(s => GroupGroundEdit.Overlaps(b, s)))) return (TunnelRefusal.OverlapsTunnel, null);
        if (otherRoadTunnels.Any(t => TunnelBuffer.Overlaps(buffer, TunnelBuffer.Of(t)))) return (TunnelRefusal.OverlapsTunnel, null);
        if (bridgeOwners.Areas(world, library).Any(a => TunnelBuffer.Overlaps(buffer, a))) return (TunnelRefusal.OverlapsBridge, null);
        var heights = new Dictionary<int, ushort>();
        foreach (var (x, z, height) in cuttings.SelectMany(c => c))
            heights[x + z * world.Size] = Math.Min(height, heights.GetValueOrDefault(x + z * world.Size, height));
        var ground = TunnelBuffer.PlannedGround(layout, heights.Keys.Select(key => (key % world.Size, key / world.Size)));
        if (bridgeOwners.BanksReach(world, library, ground, heights)) return (TunnelRefusal.OverlapsBridge, null);

        foreach (var (site, blend, name) in groupSites)
            if (TunnelBuffer.Overlaps(near, site, blend)) return (TunnelRefusal.OverlapsPrefab, name);

        foreach (var prefab in world.Prefabs)
        {
            if (prefab.Group is not null || TunnelPrefabs.IsPiece(prefab.Name)) continue;
            var footprint = PrefabPlacer.Footprint(world, prefab, library);
            var info = library.Find(prefab.Name);
            if (bridgeOwners.IsBridgePiece(prefab) || info?.IsBridge == true || info is null && PrefabInfo.HasBridgeName(prefab.Name))
            {
                if (TunnelBuffer.Overlaps(buffer, footprint)) return (TunnelRefusal.OverlapsBridge, prefab.Name);
                continue;
            }
            if (boxes.Any(b => GroupGroundEdit.Overlaps(b, footprint))) return (TunnelRefusal.OverlapsPrefab, prefab.Name);
            // Parts (props) beside the pieces don't count.
            if (info is not { IsPart: true } && TunnelBuffer.Overlaps(near, footprint)) return (TunnelRefusal.OverlapsPrefab, prefab.Name);
        }

        if (world.Water is not null)
            foreach (var box in boxes)
                for (int z = box.Z0; z < box.Z1; z++)
                    for (int x = box.X0; x < box.X1; x++)
                        if (layout.At(x, z).Part != TunnelPart.None && WetGround.At(world, x, z)) return (TunnelRefusal.UnderWater, null);

        if (BendsBack(roadLine, layout.Half, buffer) || RoadNear(world, roadLine, layout.Half, near, roads)) return (TunnelRefusal.OverlapsRoad, null);
        return (RunsIntoCutting(world, cuttings) ? TunnelRefusal.UnderWater : null, null);
    }

    /// <summary>Whether a strongly bent road (hairpin) comes back into the tunnel's <paramref name="buffer"/> beside itself.</summary>
    private static bool BendsBack(TunnelLine roadLine, double half, IReadOnlyList<GridRect> buffer)
    {
        double ownReach = half + TunnelCutting.Verge;
        var passed = new List<(double Along, double X, double Z)>();
        for (double s = 0; s <= roadLine.Length; s += 2)
        {
            var (x, z, _) = roadLine.At(s);
            if (TunnelBuffer.Contains(buffer, (int)Math.Floor(x), (int)Math.Floor(z))) passed.Add((s, x, z));
        }
        double minSpan = 4 * ownReach;
        for (int i = 0; i < passed.Count; i++)
        {
            var a = passed[i];
            for (int j = i + 1; j < passed.Count; j++)
            {
                var b = passed[j];
                double arc = b.Along - a.Along;
                if (arc <= minSpan) continue;
                double dx = b.X - a.X, dz = b.Z - a.Z;
                if (dx * dx + dz * dz < 0.25 * arc * arc) return true;
            }
        }

        return false;
    }

    /// <summary>Whether another road or too wide paint of the road itself is in <paramref name="near"/>.</summary>
    private static bool RoadNear(World world, TunnelLine roadLine, double half, IReadOnlyList<GridRect> near, IReadOnlyList<HighwayRoad>? roads)
    {
        double ownReach = half + TunnelCutting.Verge;
        var ownField = new TunnelField(roadLine, ownReach);
        bool IsOwn(int x, int z) => ownField.TryGet(x, z, out var cell) && cell.Offset <= ownReach;

        if (world.Roads is { } paint)
            foreach (var rect in near)
            {
                var r = rect.Clamp(world.Size, world.Size);
                for (int z = r.Z0; z < r.Z1; z++)
                {
                    var row = paint.Row(z);
                    for (int x = r.X0; x < r.X1; x++)
                        if (RoadPaint.IsRoad(row[x]) && !IsOwn(x, z)) return true;
                }
            }

        // Paint can be erased by hand while the record of the road still has the ground. A road that mostly runs along this line is the
        // road itself: its paint was looked at above.
        var bounds = TunnelBuffer.BoundsOf(near);
        foreach (var road in roads ?? [])
        {
            if (road.Kind == HighwayKind.Bridge) continue;
            int own = 0, other = 0;
            foreach (var (x, z) in CellsOf(road))
                if (!TunnelBuffer.Contains(near, x, z)) continue;
                else if (IsOwn(x, z)) own++;
                else other++;
            if (other > own) return true;
        }
        return false;

        IEnumerable<(int X, int Z)> CellsOf(HighwayRoad road)
        {
            bool recorded = false;
            if (road.Ground.Length > 0 && !GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(road.Ground), bounds)) yield break;
            foreach (var (z, x0, count) in GroundRecord.RoadRuns(road.Ground))
            {
                recorded = true;
                if (z >= bounds.Z0 && z < bounds.Z1)
                    for (int x = Math.Max(x0, bounds.X0); x < Math.Min(x0 + count, bounds.X1); x++) yield return (x, z);
            }
            // Only for a road without recorded paint: the line may have been drawn with other corners than this.
            if (recorded || road.Points.Count < 2) yield break;
            foreach (var p in RoadOp.Centreline([.. road.Points.Select(p => new System.Numerics.Vector2(p[0], p[1]))], RoadOp.CornerRounding(road.Type)))
                yield return ((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
        }
    }

    /// <summary>Whether water would run into the cuttings.</summary>
    private static bool RunsIntoCutting(World world, List<List<(int X, int Z, ushort Height)>> cuttings) => world.Water is { } water
        && cuttings.SelectMany(c => c).Any(c => water[c.X, c.Z] is > 0 and var level && WetGround.IsWet(c.Height, level));

    /// <summary>The approaches on both sides. Both are worked out before either is cut.</summary>
    /// <param name="earlier">The heights without the tunnels that stand (<see cref="WithoutTunnels"/>).</param>
    private static List<List<(int X, int Z, ushort Height)>> Cuttings(World world, PrefabLibrary library, TunnelField road, TunnelPlan plan,
        TunnelLayout layout, IReadOnlyList<TunnelLayout> standing, IReadOnlyDictionary<int, ushort>? earlier) =>
        [.. new TunnelCutting.Side[] { new(plan.Start!.Value, true, plan.Before), new(plan.End!.Value, false, plan.After) }
            .Select(side => TunnelCutting.Find(world, library, road, layout, side, [.. plan.Siblings, .. standing], earlier))];

    // ---- building ----

    /// <summary>
    /// Builds a planned tunnel and returns its record: cuts the road's approaches down to it, removes the road paint between
    /// the openings and adds the prefabs. The caller adds the record to its list. The road paint outside the openings stays
    /// as it is. For several tunnels of one road use <see cref="Add"/>, which gives the same ground in any order.
    /// </summary>
    public static PlacedTunnel Place(World world, PrefabLibrary library, TunnelPlan plan, EditSession session) =>
        Place(world, library, plan, plan.Standing, session);

    private static PlacedTunnel Place(World world, PrefabLibrary library, TunnelPlan plan, IReadOnlyList<TunnelLayout> standing, EditSession session)
    {
        if (plan.Refusal is not null || plan.Tunnel is null) throw new ArgumentException("The plan was refused.", nameof(plan));
        var tunnel = plan.Tunnel.Clone();
        var layout = new TunnelLayout(tunnel);
        var road = new TunnelField(new TunnelLine(plan.Road.Points), layout.Half + TunnelLayout.Side);
        var cuttings = Cuttings(world, library, road, plan, layout, standing, WithoutTunnels(world, standing));
        return Build(world, tunnel, layout, cuttings, session);
    }

    private static PlacedTunnel Build(World world, PlacedTunnel tunnel, TunnelLayout layout,
        List<List<(int X, int Z, ushort Height)>> cuttings, EditSession session)
    {
        foreach (var cells in cuttings) tunnel.Grounds.Add(Lower(world, cells, session));
        tunnel.Grounds.Add(RemovePaint(world, layout, session));

        var made = InstancesOf(world, TunnelShape.Pieces(tunnel));
        session.TouchList(world.Prefabs, p => p.Clone(), BoundsOf(layout).Clamp(world.Size, world.Size));
        world.Prefabs.AddRange(made);
        tunnel.Prefabs = [.. made.Select(PlacedPrefab.Of)];
        tunnel.GroundOrder = world.Prefabs.Any(p => p.Group is not null) ? GroupGroundEdit.NextOrder(world) : 0;
        return tunnel;
    }

    /// <summary>The pieces as prefabs to put in the world.</summary>
    internal static List<PrefabInstance> InstancesOf(World world, IEnumerable<TunnelPiece> pieces) => [.. pieces.Select(piece => new PrefabInstance
    {
        Name = piece.Name,
        Position = new Int3(world.GridToWorld(piece.X), piece.Y, world.GridToWorld(piece.Z)),
        // The export can then write it at ground level without knowing the prefab.
        GroundLevel = true,
        GroundLevelOffset = TunnelShape.YOffset,
    })];

    /// <summary>
    /// Builds a planned tunnel and adds it to <paramref name="tunnels"/>. A plan that overlaps one of them, because that was
    /// built after the planning, is an error and changes nothing.
    /// </summary>
    /// <param name="generator">For the generated roads. Its road plan is cleared too.</param>
    public static PlacedTunnel Add(World world, PrefabLibrary library, List<PlacedTunnel> tunnels, TunnelPlan plan, EditSession session,
        GeneratorSettings? generator = null, IReadOnlyList<PlacedBridge>? bridges = null)
    {
        var made = TryAdd(world, library, tunnels, plan, session, generator is null ? null : GeneratorStages.RoadsOf(generator, highways: true), bridges,
            out var refusal, out string? prefab)
            ?? throw new ArgumentException($"The plan is blocked ({refusal}{(prefab is null ? "" : $", {prefab}")}).", nameof(plan));
        if (generator is not null) GeneratorStages.ClearRoadPlan(generator, session);
        return made;
    }

    /// <summary>
    /// The same with the generated roads given. It leaves the road plan as it is, and returns null and changes nothing when something is in the way.
    /// </summary>
    internal static PlacedTunnel? TryAdd(World world, PrefabLibrary library, List<PlacedTunnel> tunnels, TunnelPlan plan, EditSession session,
        IReadOnlyList<HighwayRoad>? roads, IReadOnlyList<PlacedBridge>? bridges, out TunnelRefusal? refusal, out string? prefab)
    {
        if (plan.Refusal is not null || plan.Tunnel is null) throw new ArgumentException("The plan was refused.", nameof(plan));
        TunnelLayout[] standing = [.. tunnels.Select(t => new TunnelLayout(t))];
        var roadLine = new TunnelLine(plan.Road.Points);
        var roadField = new TunnelField(roadLine, plan.Tunnel.Width / 2.0 + TunnelLayout.Side + 9);
        var layout = new TunnelLayout(plan.Tunnel);
        var otherRoad = standing.Where(t => !TunnelBuffer.IsSameRoad(roadField, t)).Select(t => t.Tunnel).ToList();
        var cuttings = Cuttings(world, library, roadField, plan, layout, standing, WithoutTunnels(world, standing));
        (refusal, prefab) = Obstacle(world, library, roadLine, layout, cuttings,
            [.. standing.SelectMany(CellsOf)], otherRoad, new BridgeOwners(bridges ?? [], roads), ReadGroupBlends(world, library), roads);
        if (refusal is not null) return null;
        var made = plan.Tunnel.Clone();
        session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
        Build(world, made, new TunnelLayout(made), cuttings, session);
        tunnels.Add(made);
        return made;
    }

    /// <summary>
    /// The heights from before the tunnels that stand now, where they changed them. Each cutting is worked out from that ground
    /// and a cell gets the lowest of them, so the order of building and of deleting makes no difference.
    /// </summary>
    internal static Dictionary<int, ushort>? WithoutTunnels(World world, IEnumerable<TunnelLayout> standing)
    {
        // Newest first, and in each the cutting made last.
        byte[][] records = [.. standing.Reverse().SelectMany(t => t.Tunnel.Grounds.AsEnumerable().Reverse())];
        return records.Length == 0 ? null : GroundRecord.HeightsWithout(world, records,
            records.SelectMany(GroundRecord.ChangedHeights).Select(c => c.X + c.Z * world.Size).Distinct());
    }

    /// <summary>Whether two records are of the same tunnel: undo and redo put copies in the list.</summary>
    public static bool IsSame(PlacedTunnel a, PlacedTunnel b) =>
        a.Start == b.Start && a.End == b.End && a.Width == b.Width && a.InsideHeight == b.InsideHeight && a.Line.SequenceEqual(b.Line);

    internal static GridRect BoundsOf(TunnelLayout layout) => layout.Boxes.Aggregate(GridRect.Empty, (bounds, b) => bounds.Union(b.Cells));

    private static byte[] Lower(World world, List<(int X, int Z, ushort Height)> cells, EditSession session)
    {
        // Another tunnel's cutting is as low already. The record has the height wanted there too, for when that tunnel goes.
        var low = cells.Where(c => c.Height >= world.Height[c.X, c.Z]).OrderBy(c => c.Z).ThenBy(c => c.X)
            .Select(c => new GroundRecord.EasedCell(c.X, c.Z, c.Height, c.Height)).ToList();
        cells.RemoveAll(c => c.Height >= world.Height[c.X, c.Z]);
        var areas = Blocks(cells.Select(c => (c.X, c.Z)));
        var record = GroundRecord.Capture(world, areas, () =>
        {
            foreach (var area in areas) session.Touch(world.Height, area);
            foreach (var (x, z, height) in cells) world.Height[x, z] = height;
        }, heightsOnly: true);
        return low.Count == 0 ? record : GroundRecord.AddHeights(record, low);
    }

    private static byte[] RemovePaint(World world, TunnelLayout layout, EditSession session)
    {
        if (world.Roads is not { } roads) return [];
        var cells = new List<(int X, int Z)>();
        foreach (var (x, z, cell) in layout.Field.Cells())
        {
            // The outer row of the wall still has the road in front of the mountain. A road painted by hand can be up to
            // half the width plus the verge wide, so clear that whole strip inside the tunnel.
            if (cell.Offset > layout.Half + TunnelCutting.Verge || !InWorld(world, x, z) || !RoadPaint.IsRoad(roads[x, z])) continue;
            var (part, portal) = layout.At(x, z);
            if (part == TunnelPart.None || portal is not null && (portal.Opening.AlongZ ? z : x) == portal.Opening.OuterRow) continue;
            cells.Add((x, z));
        }
        var areas = Blocks(cells);
        return GroundRecord.Capture(world, areas, () =>
        {
            foreach (var area in areas) session.Touch(roads, area);
            foreach (var (x, z) in cells) roads[x, z] = (byte)RoadType.None;
        });
    }

    /// <summary>The blocks of cells that <see cref="GroundRecord"/> works in, for the cells that change.</summary>
    internal static List<GridRect> Blocks(IEnumerable<(int X, int Z)> cells)
    {
        const int block = GroundRecord.Block;
        return [.. cells.Select(c => (X: c.X / block, Z: c.Z / block)).Distinct().OrderBy(b => b.Z).ThenBy(b => b.X)
            .Select(b => new GridRect(b.X * block, b.Z * block, (b.X + 1) * block, (b.Z + 1) * block))];
    }
}
