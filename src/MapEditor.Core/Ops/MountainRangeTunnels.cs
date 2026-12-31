using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>A mountain range with the tunnels of the roads through it, as the preview shows it and Build makes it.</summary>
public sealed class RangeWithTunnels
{
    private readonly IReadOnlyList<PrefabInstance> _pieces;
    private readonly IReadOnlySet<(int X, int Z)> _paint;

    internal RangeWithTunnels(MountainRange.HeightPatch patch, IReadOnlyList<PlacedTunnel> tunnels, IReadOnlyList<PrefabInstance> pieces,
        IReadOnlySet<(int X, int Z)> paint, IReadOnlyList<TunnelRefusal> gaps) =>
        (Patch, Tunnels, _pieces, _paint, Gaps) = (patch, tunnels, pieces, paint, gaps);

    /// <summary>A range that keeps its gap along every road.</summary>
    public static RangeWithTunnels WithGaps(MountainRange.HeightPatch patch, IReadOnlyList<TunnelRefusal>? gaps = null) =>
        new(patch, [], [], new HashSet<(int X, int Z)>(), gaps ?? []);

    /// <summary>The final ground: the range, and the ways in to the tunnels.</summary>
    public MountainRange.HeightPatch Patch { get; }
    public IReadOnlyList<PlacedTunnel> Tunnels { get; }

    /// <summary>For each place where the range is high enough over a road but keeps its gap, why there is no tunnel.</summary>
    public IReadOnlyList<TunnelRefusal> Gaps { get; }

    /// <summary>
    /// Makes the range and its tunnels in the world they were planned for, which must not have changed since. The road plan stays.
    /// </summary>
    /// <param name="tunnels">The project's list, which gets the new ones.</param>
    public void Apply(World world, List<PlacedTunnel> tunnels, EditSession session)
    {
        Patch.Apply(world, session);
        if (Tunnels.Count == 0) return;
        if (world.Roads is { } roads)
        {
            foreach (var area in TunnelTool.Blocks(_paint)) session.Touch(roads, area);
            foreach (var (x, z) in _paint) roads[x, z] = (byte)RoadType.None;
        }
        session.TouchList(world.Prefabs, p => p.Clone(), Patch.Bounds);
        world.Prefabs.AddRange(_pieces.Select(p => p.CloneAsNew()));
        session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
        tunnels.AddRange(Tunnels.Select(t => t.Clone()));
    }
}

/// <summary>
/// Plans a mountain range over the roads that go through it, with tunnels. The range is raised and the tunnels are built on a copy of
/// the world, so what the preview shows is what Build makes.
/// </summary>
/// <param name="prefabs">The prefabs to use in place of the world's, as copies.</param>
/// <param name="standing">The tunnels in the world.</param>
/// <param name="bridges">The Bridge tool's bridges.</param>
/// <param name="generated">The generated roads (Highways and Wilderness).</param>
public sealed class MountainRangeTunnels(World world, PrefabLibrary library, MountainRange.ProtectedOutline protection, CrossingRoads roads,
    IReadOnlyList<PlacedTunnel> standing, IReadOnlyList<PlacedBridge>? bridges = null, IReadOnlyList<HighwayRoad>? generated = null,
    IReadOnlyList<PrefabInstance>? prefabs = null)
{
    /// <summary>The most road before a portal that the range leaves to the tunnel's cutting, in metres.</summary>
    private const double WayIn = 40;

    /// <summary>How far before a portal the road is checked, and how much ground may stay on its middle and on its lanes' edges, in metres.</summary>
    private const double Checked = 60, MostOnMiddle = 1, MostOnEdge = 2.5;

    /// <summary>A part of a road that goes under the range, in metres along it.</summary>
    private sealed record Stretch(Road Road, double From, double To);

    private sealed record Road(TunnelRoad Of, TunnelLine Line, TunnelField Field)
    {
        internal double Half => Of.Width / 2.0;
    }

    private sealed record Built(Road Road, TunnelPlan Plan, PlacedTunnel Tunnel)
    {
        internal TunnelLayout Layout { get; } = new(Tunnel);
        internal double From => Plan.Start!.Value.Along;
        internal double To => Plan.End!.Value.Along;
    }

    private readonly Road[] _roads = [.. roads.Through.Select(r =>
    {
        var line = new TunnelLine(r.Points);
        return new Road(r, line, new(line, r.Width / 2.0 + TunnelCutting.Verge));
    })];

    // Kept between previews of the same area. Each one puts back what it changed.
    private World? _copy;

    /// <summary>Whether a road goes right through. One that changes its surface counts too, so that the panel can say why it gets no tunnel.</summary>
    public bool HasRoads => _roads.Length > 0 || roads.TooWide.Count > 0 || roads.ChangesSurface;

    /// <summary>The range with as many tunnels as fit, or only the range where none does. A basin gets none.</summary>
    /// <remarks>It reads the world, and writes only to its own copy. One call at a time.</remarks>
    public RangeWithTunnels Plan(MountainRange.Delta delta, CancellationToken cancel = default)
    {
        if (_roads.Length == 0 || delta.Tiles.All(t => t.Max() < CrossingRoads.InsideHeight + TunnelTool.Cover))
            return RangeWithTunnels.WithGaps(MountainRange.Prepare(world, protection, delta, cancel), [.. OthersUnder(delta)]);

        var copy = _copy ??= Copy(cancel);
        var gaps = new List<TunnelRefusal>();
        // First every road is buried from side to side, which shows where the range is high enough. After that the range keeps its gap
        // but for the tunnels and the ways in to them, and a place whose tunnel no longer fits keeps it too, until all of them fit.
        List<Stretch> hidden = [.. _roads.Select(r => new Stretch(r, 0, r.Line.Length))];
        for (bool first = true; hidden.Count > 0; first = false)
        {
            cancel.ThrowIfCancellationRequested();
            var session = new EditSession("Mountain range", copy);
            try
            {
                var patch = MountainRange.Prepare(world, ProtectionWithout(hidden, cancel), delta, cancel);
                patch.Apply(copy, session);
                var (built, refused) = Build(copy, session, first ? _roads : [.. _roads.Where(r => hidden.Any(h => h.Road == r))], cancel);
                if (first)
                {
                    gaps.AddRange(refused.Select(r => r.Plan.Refusal!.Value));
                    hidden = [.. built.Select(b => WithWaysIn(b, patch))];
                    continue;
                }
                var dropped = hidden.FindAll(s => !built.Any(b => b.Road == s.Road && b.From < s.To && b.To > s.From));
                gaps.AddRange(dropped.Select(s => refused.FirstOrDefault(r => r.Road == s.Road && r.Plan.From < s.To && r.Plan.To > s.From)
                    .Plan?.Refusal ?? TunnelRefusal.TooShort));
                // The mountain over a place without a tunnel can block the tunnels beside it, and so can two close tunnels each other.
                // So the others are checked when that mountain is gone, and of each road the shortest goes first.
                if (dropped.Count == 0)
                {
                    dropped = [.. hidden.Where(s => IsBlocked(copy, s, built)).GroupBy(s => s.Road).Select(g => g.MinBy(s => s.To - s.From)!)];
                    gaps.AddRange(dropped.Select(_ => TunnelRefusal.BlockedApproach));
                }
                if (dropped.Count == 0) return Finish(copy, session, patch, built, gaps, delta);
                hidden.RemoveAll(dropped.Contains);
            }
            finally { session.Rollback(); }
        }
        return RangeWithTunnels.WithGaps(MountainRange.Prepare(world, protection, delta, cancel), [.. gaps, .. OthersUnder(delta)]);
    }

    private RangeWithTunnels Finish(World copy, EditSession session, MountainRange.HeightPatch patch, List<Built> built, List<TunnelRefusal> gaps,
        MountainRange.Delta delta)
    {
        var paint = new HashSet<(int X, int Z)>();
        foreach (var tile in session.Touched.Where(t => ReferenceEquals(t.Source, copy.Roads)))
            for (int z = tile.Cells.Z0; z < tile.Cells.Z1; z++)
                for (int x = tile.Cells.X0; x < tile.Cells.X1; x++)
                    if (copy.Roads![x, z] != world.Roads![x, z]) paint.Add((x, z));
        return new(patch.With(copy, session, paint), [.. built.Select(b => b.Tunnel)], [.. copy.Prefabs.Skip(copy.Prefabs.Count - built.Sum(b => b.Tunnel.Prefabs.Count))],
            paint, [.. gaps, .. OthersUnder(delta)]);
    }

    /// <summary>Why the roads that can't get a tunnel keep their gap, where the range is high enough for one.</summary>
    private IEnumerable<TunnelRefusal> OthersUnder(MountainRange.Delta delta)
    {
        return [.. roads.EndsInside.Where(IsUnder).Select(r => EndsAtTunnel(r) ? TunnelRefusal.OverlapsTunnel : TunnelRefusal.NoOpening),
            .. roads.TooWide.Where(IsUnder).Select(_ => TunnelRefusal.TooWide)];

        bool IsUnder(TunnelRoad road) => road.Points.Any(p => delta.At((int)p.X, (int)p.Z) >= CrossingRoads.InsideHeight + TunnelTool.Cover);

        bool EndsAtTunnel(TunnelRoad road) => standing.Any(t => new[] { t.Start, t.End }.Any(o =>
        {
            var (x, z, _) = new TunnelLine(t.Line).At(o.Along);
            return new[] { road.Points[0], road.Points[^1] }.Any(p => CrossingRoads.IsInside(protection.Outline, new(p.X, p.Z)) && (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z) < t.Width * t.Width);
        }));
    }

    /// <summary>A copy of what a tunnel changes. The other layers are only read.</summary>
    private World Copy(CancellationToken cancel)
    {
        var height = world.Height.Clone();
        cancel.ThrowIfCancellationRequested();
        var copy = new World { Name = world.Name, Size = world.Size, Height = height, Roads = world.Roads?.Clone(), Water = world.Water };
        copy.Prefabs.AddRange((prefabs ?? world.ShownPrefabs).Select(p => p.Clone()));
        return copy;
    }

    /// <summary>The protected ground without the paint of the hidden parts of the roads. Where two of the roads cross, the paint counts.</summary>
    private MountainRange.ProtectedOutline ProtectionWithout(List<Stretch> hidden, CancellationToken cancel)
    {
        var paint = _copy!.Roads!;
        var cells = new Dictionary<(int X, int Z), byte>();
        foreach (var part in hidden.GroupBy(h => h.Road))
        {
            cancel.ThrowIfCancellationRequested();
            foreach (var (x, z, cell) in part.Key.Field.Cells())
                if (paint.Contains(x, z) && RoadPaint.IsRoad(paint[x, z]) && part.Any(h => cell.Along >= h.From && cell.Along <= h.To)
                    && !_roads.Any(r => r != part.Key && r.Field.TryGet(x, z, out _)))
                    cells[(x, z)] = paint[x, z];
        }
        try
        {
            foreach (var (x, z) in cells.Keys) paint[x, z] = 0;
            return protection.WithRoads(world, paint, cancel);
        }
        finally
        {
            foreach (var ((x, z), was) in cells) paint[x, z] = was;
        }
    }

    /// <summary>Plans and builds the tunnels of the roads in <paramref name="copy"/>, one road after the other.</summary>
    private (List<Built> Built, List<(Road Road, TunnelPlan Plan)> Refused) Build(World copy, EditSession session, IReadOnlyList<Road> which, CancellationToken cancel)
    {
        var tunnels = standing.Select(t => t.Clone()).ToList();
        var built = new List<Built>();
        var refused = new List<(Road, TunnelPlan)>();
        foreach (var road in which)
            foreach (var plan in TunnelTool.PlanRoad(copy, library, tunnels, road.Of, bridges, generated, cancel))
            {
                cancel.ThrowIfCancellationRequested();
                if (plan.Refusal is not null) refused.Add((road, plan));
                else if (TunnelTool.TryAdd(copy, library, tunnels, plan, session, generated, bridges, out var refusal, out _) is { } tunnel) built.Add(new(road, plan, tunnel));
                else refused.Add((road, plan with { Refusal = refusal }));
            }
        return (built, refused);
    }

    /// <summary>A tunnel with the road before its portals, up to the first open ground or <see cref="WayIn"/>.</summary>
    private Stretch WithWaysIn(Built built, MountainRange.HeightPatch patch)
    {
        var line = built.Road.Line;
        double from = built.From, to = built.To, least = Math.Max(0, from - WayIn), most = Math.Min(line.Length, to + WayIn);
        while (from > least && IsUnder(from)) from--;
        while (to < most && IsUnder(to)) to++;
        return new(built.Road, from, to);

        bool IsUnder(double along)
        {
            var (x, z, floor) = line.At(along);
            int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
            return world.Height.Contains(cx, cz) && World.HeightToMetres(patch.ReadHeight(world.Height, cx, cz)) - floor > 0.5;
        }
    }

    /// <summary>Whether ground stays on the road in front of a portal, or anywhere the range didn't keep its gap.</summary>
    private bool IsBlocked(World copy, Stretch stretch, List<Built> built)
    {
        var (road, line) = (stretch.Road, stretch.Road.Line);
        Built[] own = [.. built.Where(b => b.Road == road)];
        double from = stretch.From, to = stretch.To;
        foreach (var b in own.Where(b => b.From < to && b.To > from)) (from, to) = (Math.Min(from, b.From - Checked), Math.Max(to, b.To + Checked));
        for (double along = Math.Max(0, from); along <= Math.Min(line.Length, to); along++)
        {
            var (dx, dz) = line.Direction(line.SegmentAt(along));
            var (x, z, floor) = line.At(along);
            double edge = road.Half - 0.5;
            if (Over(x, z) > MostOnMiddle || Over(x - dz * edge, z + dx * edge) > MostOnEdge || Over(x + dz * edge, z - dx * edge) > MostOnEdge) return true;

            // The mountain over a tunnel doesn't count, and neither does ground that lay on the road before the range.
            double Over(double px, double pz)
            {
                int cx = (int)Math.Floor(px), cz = (int)Math.Floor(pz);
                return copy.Height.Contains(cx, cz) && !own.Any(b => b.Layout.KeepsGround(cx, cz))
                    ? World.HeightToMetres(copy.Height[cx, cz]) - Math.Max(floor, World.HeightToMetres(world.Height[cx, cz])) : 0;
            }
        }
        return false;
    }
}
