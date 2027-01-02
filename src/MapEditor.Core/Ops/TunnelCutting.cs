using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>
/// The open cuttings that lead a road to a tunnel's openings. Where the ground lies over the road or the level strip beside it,
/// it goes down to the road, with banks that rise at <see cref="BankSlope"/>. The ground only ever gets lower.
/// <para>
/// The banks spread from the edge of the road's bed, lowest first, until they come out of the ground. Each cell gets the lowest
/// bank of all cut parts of the road, so neighbours never differ by more than the slope, unless the ground did before.
/// </para>
/// </summary>
internal sealed class TunnelCutting
{
    /// <summary>How much the entrance banks rise per metre, the same as for Open Cutting.</summary>
    internal const double BankSlope = OpenCutting.Slope;

    // A little less steep than the banks, so that they have come out of the ground at the ends.
    internal const double FaceSlope = BankSlope * 10 / 11;

    /// <summary>The level ground beside the road, in metres from its edge.</summary>
    internal const double Verge = 3;

    // The bed's edge is a row of points this far apart. That is close enough for banks without ripples.
    private const double EdgeStep = 0.5;

    // Ground less than this above the bed is levelled, but the banks beside it stay.
    private const double Noise = 0.05;

    /// <summary>Which side of a tunnel to cut, and the next tunnel's opening on that side, where the cutting stops.</summary>
    internal readonly record struct Side(TunnelOpening Opening, bool AtStart, TunnelOpening? Stop);

    /// <summary>
    /// The cells that get lower, with their new heights. Ground under a prefab or a placed group stays, as do the ground over
    /// the tunnels and other roads beside the cutting. The ground round them slopes down from them.
    /// </summary>
    /// <param name="road">The whole road. Its other parts aren't cut here, but the banks never go below them.</param>
    /// <param name="tunnel">The tunnel the cutting leads to.</param>
    /// <param name="others">The other tunnels, planned or standing.</param>
    /// <param name="earlier">Heights to use instead of the world's, by x + z * the world's size.</param>
    internal static List<(int X, int Z, ushort Height)> Find(World world, PrefabLibrary library, TunnelField road, TunnelLayout tunnel, Side side,
        IReadOnlyList<TunnelLayout> others, IReadOnlyDictionary<int, ushort>? earlier = null)
    {
        const double open = 0.5;
        double runOut = RunOut(tunnel);
        double past = TunnelLayout.NearReach(tunnel.Half + TunnelLayout.Side);
        int direction = side.AtStart ? -1 : 1;
        double portal = side.Opening.Along;
        double limit = side.Stop is { } stop
            ? stop.Along - direction * Math.Min(past, Math.Abs(stop.Along - portal) / 4)
            : side.AtStart ? 0 : road.Line.Length;
        double end = portal;
        for (; (limit - end) * direction > 0; end += direction)
        {
            var (x, z, floor) = road.Line.At(end);
            if (GroundAt(x, z, floor) > floor + open) continue;
            end += direction * runOut;
            break;
        }
        end = direction < 0 ? Math.Max(end, limit) : Math.Min(end, limit);
        double from = side.AtStart ? end : Math.Max(0, portal - past);
        double to = side.AtStart ? Math.Min(road.Line.Length, portal + past) : end;
        side = side with { Opening = side.Opening with { Along = (float)(portal - from) } };
        var sites = PlacedGroupSites.Read(world, library);
        TunnelLayout[] tunnels = [tunnel, .. others];
        // A tunnel keeps only the ground over its bore, not the whole boxes of its prefabs.
        var corners = tunnels.SelectMany(t => t.Boxes).Select(b => (b.Cells.X0, b.Bottom, b.Cells.Z0)).ToHashSet();
        var prefabs = world.Prefabs.Where(p => !(p.Name.StartsWith(TunnelShape.NamePrefix, StringComparison.Ordinal)
            && corners.Contains((world.WorldToGrid(p.Position.X), p.Position.Y, world.WorldToGrid(p.Position.Z)))));
        GridRect[] keep = [.. prefabs.Select(p => PrefabPlacer.Footprint(world, p, library)), .. sites.Areas];
        return new TunnelCutting(world, road, from, to, tunnels, side, keep, sites, earlier).Run();

        double GroundAt(double x, double z, double fallback)
        {
            int cx = (int)Math.Floor(x), cz = (int)Math.Floor(z);
            if ((uint)cx >= (uint)world.Size || (uint)cz >= (uint)world.Size) return fallback;
            ushort raw = world.Height[cx, cz];
            return World.HeightToMetres(earlier?.GetValueOrDefault(cx + cz * world.Size, raw) ?? raw);
        }
    }

    /// <summary>
    /// The boxes of a tunnel, and the road with its verges from each opening to where the cutting ends, without holes and straight across at
    /// the end. The records have only the cells that got lower, so where the ground was low already they are full of holes.
    /// </summary>
    internal static IEnumerable<GridRect> WithRoadsOut(PlacedTunnel placed)
    {
        var tunnel = new TunnelLayout(placed);
        return tunnel.Boxes.Select(b => b.Cells).Concat(RoadsOut(placed, tunnel));
    }

    /// <summary>The same without the boxes.</summary>
    internal static IEnumerable<GridRect> RoadsOut(PlacedTunnel placed) => RoadsOut(placed, new(placed));

    private static IEnumerable<GridRect> RoadsOut(PlacedTunnel placed, TunnelLayout tunnel)
    {
        TunnelOpening[] openings = [placed.Start, placed.End];
        double[] lengths = [.. openings.Select(_ => RunOut(tunnel))];
        foreach (var (i, record) in placed.Grounds.Take(2).Index())
            foreach (var row in GroundRecord.ChangedCells(record))
                for (int x = row.X0; x < row.X1; x++)
                    if (tunnel.Field.TryGet(x, row.Z0, out var cell) && cell.Offset <= tunnel.Half)
                        lengths[i] = Math.Max(lengths[i], Math.Abs(cell.Along - openings[i].Along));
        foreach (var (x, z, cell) in tunnel.Field.Cells())
            if (cell.Offset <= tunnel.Half + Verge && cell.Beyond <= 0 && (cell.Along < openings[0].Along ? openings[0].Along - cell.Along <= lengths[0]
                : cell.Along > openings[1].Along && cell.Along - openings[1].Along <= lengths[1])) yield return new(x, z, x + 1, z + 1);
    }

    /// <summary>How far the cutting goes on where the ground is open, in metres.</summary>
    private static double RunOut(TunnelLayout tunnel) => Math.Max(6, tunnel.Half + Verge);

    private enum State : byte
    {
        Free,
        /// <summary>The road and the level strip beside it. Banks don't cut into it.</summary>
        Bed,
        /// <summary>A bank that got lower.</summary>
        Bank,
        /// <summary>A bank that comes out of the ground here.</summary>
        Outcrop,
    }

    private struct Cell
    {
        /// <summary>The height of the lowest bank, and the height to hold because of ground that stays. The higher one counts.</summary>
        internal float Low, High;
        internal int Source, Guard;
        internal State State;
    }

    private sealed class Tile(GridRect[] near, TunnelLayout[] tunnels)
    {
        internal readonly Cell[] Cells = new Cell[Size * Size];
        /// <summary>The areas to keep that touch this tile.</summary>
        internal readonly GridRect[] Near = near;
        internal readonly TunnelLayout[] Tunnels = tunnels;
        internal const int Size = 32, Shift = 5;
    }

    /// <summary>A point of the bed's edge, and whether the ground beside it was cut.</summary>
    private struct EdgePoint
    {
        internal double X, Z, Floor;
        internal bool Cut;
    }

    /// <summary>A cell that keeps its height, with ground beside it that would go lower.</summary>
    private readonly record struct Guard(double X, double Z, double Height);

    private readonly World _world;
    private readonly TunnelLine _line;
    private readonly TunnelField _field;
    private readonly TunnelField _road;
    private readonly double _from, _to;
    private readonly TunnelLayout[] _tunnels;
    private readonly IReadOnlyDictionary<int, ushort>? _earlier;
    private readonly Side _side;
    private readonly GridRect[] _keep;
    private readonly PlacedGroupSites _sites;
    private readonly double _half, _flat;
    private readonly Wall _wall;
    private readonly Tile?[] _tiles;
    private readonly int _tilesAcross;
    private readonly List<(int X, int Z, ushort Height)> _found = [];
    private readonly List<Guard> _guards = [];

    // The bed's edge as a ring: the left side, the end of the line, the right side backwards, and the start of the line.
    private readonly EdgePoint[] _edge;
    private readonly double[] _leftAlong, _rightAlong;
    private readonly int _capPoints;

    private TunnelCutting(World world, TunnelField road, double from, double to, TunnelLayout[] tunnels, Side side, GridRect[] keep,
        PlacedGroupSites sites, IReadOnlyDictionary<int, ushort>? earlier)
    {
        (_world, _road, _from, _to, _tunnels, _side) = (world, road, from, to, tunnels, side);
        (_keep, _sites, _earlier) = (keep, sites, earlier);
        (_half, _flat) = (tunnels[0].Half, tunnels[0].Half + Verge);
        _line = road.Line.Part(from, to);
        _field = new(_line, _flat + 2);
        _tilesAcross = (world.Size + Tile.Size - 1) >> Tile.Shift;
        _tiles = new Tile?[_tilesAcross * _tilesAcross];
        _wall = WallAt(side.Opening);
        _capPoints = (int)Math.Ceiling(2 * _flat / EdgeStep) + 1;
        (_edge, _leftAlong, _rightAlong) = FindEdge();
    }

    private List<(int X, int Z, ushort Height)> Run()
    {
        var bed = LowerBed();
        var touching = Spread(bed);
        HoldBack(touching);
        foreach (var (x, z) in BankCells())
        {
            ushort raw = TerrainBrush.ToRaw(Math.Max(At(x, z).Low, At(x, z).High));
            _found.Add((x, z, raw));
        }
        _found.RemoveAll(c => c.Height >= Ground(c.X, c.Z));
        EaseEnd();
        return _found;
    }

    /// <summary>
    /// Raises the cutting where it is lower than a bank from the ground beside it: at its far end, so that no wall stands before the
    /// next portal, and where the run-out and the side banks of a short valley meet.
    /// </summary>
    private void EaseEnd()
    {
        if (_found.Count == 0) return;
        var cuts = _found.Select((cell, index) => (cell, index))
            .ToDictionary(p => p.cell.X + p.cell.Z * _world.Size, p => p.index);
        var queue = new Queue<int>();
        for (int i = 0; i < _found.Count; i++) queue.Enqueue(i);
        int bank = (int)Math.Ceiling(BankSlope * 257);
        while (queue.TryDequeue(out int i))
        {
            var (x, z, raw) = _found[i];
            ushort ground = Ground(x, z);
            int held = raw;
            foreach (var (dx, dz) in Sides)
            {
                int nx = x + dx, nz = z + dz;
                if (!InWorld(nx, nz) || IsThroughWall(x, z, nx, nz)) continue;
                ushort adjacent = Ground(nx, nz);
                int slope = Math.Max(bank, Math.Abs(adjacent - ground));
                ushort height = cuts.TryGetValue(nx + nz * _world.Size, out int next) ? _found[next].Height : adjacent;
                held = Math.Max(held, height - slope);
            }
            if (held == raw) continue;
            _found[i] = (x, z, (ushort)held);
            foreach (var (dx, dz) in Sides)
                if (InWorld(x + dx, z + dz) && cuts.TryGetValue(x + dx + (z + dz) * _world.Size, out int next))
                    queue.Enqueue(next);
        }
        _found.RemoveAll(c => c.Height == Ground(c.X, c.Z));
    }

    // ---- the bed ----

    /// <summary>Levels the ground on the road and beside it. Returns the cells where enough of it went away to need banks.</summary>
    private List<(int X, int Z)> LowerBed()
    {
        var cut = new List<(int X, int Z)>();
        foreach (var (x, z, cell) in _field.Cells())
        {
            if (cell.Offset > _flat || cell.Beyond > 0 || !InWorld(x, z) || !IsOpen(x, z, cell) || KeepsGround(x, z)
                || OtherPart(x, z) is not null) continue;
            At(x, z).State = State.Bed;
            ushort raw = Ground(x, z), floor = TerrainBrush.ToRaw((float)cell.Floor);
            if (floor >= raw) continue;
            _found.Add((x, z, floor));
            if (World.HeightToMetres(raw) - cell.Floor > Noise) cut.Add((x, z));
        }
        return cut;
    }

    private bool IsOpen(int x, int z, TunnelCell cell) => TunnelLayout.Outside(_side.Opening, _side.AtStart, _half, x, z, cell);

    /// <summary>The points of the bed's edge, as a ring round the whole line, and how far along the line those of each side are.</summary>
    private (EdgePoint[] Edge, double[] LeftAlong, double[] RightAlong) FindEdge()
    {
        List<EdgePoint> left = [], right = [];
        List<double> leftAlong = [], rightAlong = [];
        for (int i = 0; i < _line.Segments; i++)
        {
            double from = _line.Along(i), length = _line.Along(i + 1) - from;
            if (length <= 0) continue;
            var (dx, dz) = _line.Direction(i);
            int steps = Math.Max(1, (int)Math.Ceiling(length / EdgeStep));
            for (int k = 0; k < steps; k++) Add(from + length * k / steps, dx, dz);
            if (i + 1 >= _line.Segments)
            {
                Add(_line.Length, dx, dz);
                continue;
            }
            // Round a corner the edge turns about its point.
            var (nx, nz) = _line.Direction(i + 1);
            int turns = (int)Math.Ceiling(Math.Sqrt((nx - dx) * (nx - dx) + (nz - dz) * (nz - dz)) * _flat / EdgeStep);
            for (int k = 0; k < turns; k++)
            {
                double t = (double)k / turns, tx = dx + (nx - dx) * t, tz = dz + (nz - dz) * t, size = Math.Sqrt(tx * tx + tz * tz);
                if (size > 1e-6) Add(_line.Along(i + 1), tx / size, tz / size);
            }
        }
        var edge = new EdgePoint[left.Count + right.Count + 2 * _capPoints];
        left.CopyTo(edge);
        AddCap(left.Count, left[^1], right[^1]);
        for (int i = 0; i < right.Count; i++) edge[left.Count + _capPoints + i] = right[^(i + 1)];
        AddCap(left.Count + _capPoints + right.Count, right[0], left[0]);
        return (edge, [.. leftAlong], [.. rightAlong]);

        void Add(double along, double dx, double dz)
        {
            var (x, z, floor) = _line.At(along);
            left.Add(new() { X = x - dz * _flat, Z = z + dx * _flat, Floor = floor });
            right.Add(new() { X = x + dz * _flat, Z = z - dx * _flat, Floor = floor });
            leftAlong.Add(along);
            rightAlong.Add(along);
        }

        void AddCap(int first, EdgePoint a, EdgePoint b)
        {
            for (int i = 0; i < _capPoints; i++)
            {
                double t = (double)i / (_capPoints - 1);
                edge[first + i] = new() { X = a.X + (b.X - a.X) * t, Z = a.Z + (b.Z - a.Z) * t, Floor = a.Floor };
            }
        }
    }

    /// <summary>The edge point nearest to a cell just outside the bed.</summary>
    private int EdgeBeside(int x, int z, TunnelCell cell)
    {
        double px = x + 0.5, pz = z + 0.5;
        var (dx, dz) = _line.Direction(cell.Segment);
        var (cx, cz, _) = _line.At(cell.Along);
        double toLeft = (pz - cz) * dx - (px - cx) * dz;
        int lefts = _leftAlong.Length, rights = _rightAlong.Length, index;
        if (cell.Beyond > 0 && Math.Abs(toLeft) < _flat)
        {
            int place = (int)Math.Round((_flat - toLeft) / (2 * _flat) * (_capPoints - 1));
            index = cell.Along > _line.Length / 2 ? lefts + place : lefts + _capPoints + rights + _capPoints - 1 - place;
        }
        else
        {
            var along = toLeft > 0 ? _leftAlong : _rightAlong;
            int found = Array.BinarySearch(along, cell.Along);
            if (found < 0) found = Math.Min(~found, along.Length - 1);
            index = toLeft > 0 ? found : lefts + _capPoints + rights - 1 - found;
        }
        return Nearer(index, i => Square(_edge[i].X - px) + Square(_edge[i].Z - pz));
    }

    /// <summary>Walks along the edge from a point for as long as <paramref name="cost"/> gets less.</summary>
    private int Nearer(int index, Func<int, double> cost)
    {
        double best = cost(index);
        foreach (int step in new[] { 1, _edge.Length - 1 })
            for (int next = (index + step) % _edge.Length; cost(next) is var value && value < best; next = (next + step) % _edge.Length)
                (index, best) = (next, value);
        return index;
    }

    /// <summary>Marks the edge beside a cut cell of the bed, so that banks rise from it.</summary>
    private void CutEdge(int index)
    {
        for (int k = -3; k <= 3; k++)
        {
            int i = (index + k + _edge.Length) % _edge.Length;
            ref var point = ref _edge[i];
            int x = (int)Math.Floor(point.X), z = (int)Math.Floor(point.Z);
            // Inside a tight bend the edge of one part of the road lies in the bed of another, and past an opening in the mountain.
            if (_field.TryGet(x, z, out var cell) && (IsCap(i) || cell.Offset > _flat - 1) && IsOpen(x, z, cell)) point.Cut = true;
        }
    }

    /// <summary>Whether a point of the edge lies across one of the line's ends.</summary>
    private bool IsCap(int index)
    {
        int lefts = _leftAlong.Length, second = lefts + _capPoints + _rightAlong.Length;
        return index >= lefts && index < lefts + _capPoints || index >= second;
    }

    // ---- the banks ----

    /// <summary>
    /// Spreads the banks from the cut edge of the bed, lowest first. Returns the pairs of a bank's cell and one beside it that
    /// keeps its ground.
    /// </summary>
    private List<(int X, int Z, int KeptX, int KeptZ)> Spread(List<(int X, int Z)> bed)
    {
        var starts = new List<(int X, int Z, int Edge)>();
        foreach (var (x, z) in bed)
            foreach (var (dx, dz) in Sides)
            {
                var (nx, nz) = (x + dx, z + dz);
                if (!InWorld(nx, nz) || At(nx, nz).State == State.Bed || !_field.TryGet(nx, nz, out var cell) || !IsOpen(nx, nz, cell)) continue;
                int start = EdgeBeside(nx, nz, cell);
                CutEdge(start);
                starts.Add((nx, nz, start));
            }
        var queue = new PriorityQueue<(int X, int Z), float>();
        foreach (var (x, z, start) in starts)
            for (int k = -3; k <= 3; k++) Reach(x, z, Next(start, k));

        var touching = new List<(int X, int Z, int KeptX, int KeptZ)>();
        while (queue.TryDequeue(out var next, out float height))
        {
            var (x, z) = next;
            ref var cell = ref At(x, z);
            if (cell.State != State.Free || height > cell.Low) continue;
            cell.State = TerrainBrush.ToRaw(height) < Ground(x, z) ? State.Bank : State.Outcrop;
            if (cell.State == State.Outcrop) continue;
            int edge = cell.Source - 1;
            foreach (var (dx, dz) in Sides)
            {
                var (nx, nz) = (x + dx, z + dz);
                if (!InWorld(nx, nz) || IsThroughWall(x, z, nx, nz)) continue;
                if (At(nx, nz).State == State.Bed || KeepsGround(nx, nz)) touching.Add((x, z, nx, nz));
                else Reach(nx, nz, edge);
            }
        }
        return touching;

        void Reach(int x, int z, int edge)
        {
            ref var cell = ref At(x, z);
            if (cell.State != State.Free || !_edge[edge].Cut || KeepsGround(x, z)) return;
            float best = Bank(edge, x, z);
            // The lowest bank can come from the next points along the edge.
            for (int step = -1; step <= 1; step += 2)
                for (int next = Next(edge, step); _edge[next].Cut && Bank(next, x, z) is var value && value < best; next = Next(next, step))
                    (edge, best) = (next, value);
            if (cell.Source > 0 && best >= cell.Low) return;
            (cell.Low, cell.Source) = (best, edge + 1);
            queue.Enqueue((x, z), best);
        }

        int Next(int edge, int step) => (edge + step + _edge.Length) % _edge.Length;
    }

    /// <summary>
    /// Makes the banks slope down from the ground that stays. Where that is too near the road, the ground between them becomes
    /// one even slope instead of ending in a step.
    /// </summary>
    private void HoldBack(List<(int X, int Z, int KeptX, int KeptZ)> touching)
    {
        var queue = new PriorityQueue<(int X, int Z), float>();
        foreach (var (x, z, keptX, keptZ) in touching)
        {
            double height = World.HeightToMetres(Ground(keptX, keptZ));
            if (At(keptX, keptZ).State == State.Bed && _field.TryGet(keptX, keptZ, out var road)) height = Math.Min(height, road.Floor);
            Hold(new(keptX + 0.5, keptZ + 0.5, height), x, z);
        }
        // The banks go through the road's other parts, whose own cutting takes away the ground over them, but not below them.
        foreach (var (x, z) in BankCells())
            if (OtherPart(x, z) is { } floor) Hold(new(x + 0.5, z + 0.5, Math.Min(World.HeightToMetres(Ground(x, z)), floor)), x, z);
        while (queue.TryDequeue(out var next, out float negative))
        {
            var (x, z) = next;
            var cell = At(x, z);
            if (-negative < cell.High) continue;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if ((dx != 0 || dz != 0) && InWorld(x + dx, z + dz)) Reach(x + dx, z + dz, cell.Guard);
        }

        void Hold(Guard guard, int x, int z)
        {
            if (Held(guard, x, z) <= At(x, z).High) return;
            _guards.Add(guard);
            Reach(x, z, _guards.Count);
        }

        void Reach(int x, int z, int guard)
        {
            ref var cell = ref At(x, z);
            if (cell.State != State.Bank) return;
            float height = Held(_guards[guard - 1], x, z);
            if (height <= cell.High) return;
            (cell.High, cell.Guard) = (height, guard);
            queue.Enqueue((x, z), -height);
        }

        // How high the ground must be at a cell of a bank to come down from the guard, or 0 when the bank is that high anyway.
        // The way to the guard goes round a portal's wall, where the mountain over the tunnel ends.
        float Held(Guard guard, int x, int z)
        {
            var cell = At(x, z);
            double toKept = BankSlope * Distance(guard.X, guard.Z, x + 0.5, z + 0.5);
            if (guard.Height - toKept <= cell.Low) return 0;
            double floor = _edge[cell.Source - 1].Floor, toRoad = Math.Max(0, cell.Low - floor);
            // The slope is too short for the banks' rise, so it rises evenly from the road to the guard.
            return (float)(floor + (guard.Height - floor) * toRoad / Math.Max(1e-6, toRoad + toKept));
        }
    }

    private float Bank(int edge, int x, int z)
    {
        ref var point = ref _edge[edge];
        return (float)(point.Floor + BankSlope * Distance(point.X, point.Z, x + 0.5, z + 0.5));
    }

    // ---- the portals' walls ----

    /// <summary>
    /// The face of the mountain beside a portal: on the portal's plane as far as the road's bed, and from there square to the road
    /// or on along the plane, whichever comes out of the mountain sooner. The plane follows the map grid, so on a slanted road it
    /// often runs on into the mountain. Banks go round the ends of the face and not through it, so the mountain stands behind the
    /// portal and nothing else has a cliff.
    /// </summary>
    internal sealed class Wall
    {
        private readonly (double X, double Z)[] _corners;
        private readonly bool _alongZ;
        private readonly double _low, _high;

        /// <param name="corners">One end, the two corners beside the road, and the other end.</param>
        internal Wall(bool alongZ, (double X, double Z)[] corners)
        {
            (_alongZ, _corners) = (alongZ, corners);
            (_low, _high) = (corners.Min(Depth), corners.Max(Depth));
        }

        /// <summary>Whether two places are on different sides of the face. A straight way that goes through it twice ends on the side it started on.</summary>
        internal bool IsBetween((double X, double Z) a, (double X, double Z) b)
        {
            var (da, db) = (Depth(a), Depth(b));
            if (da < _low && db < _low || da > _high && db > _high) return false;
            bool between = false;
            for (int i = 0; i + 1 < _corners.Length; i++) between ^= IsCrossed(a, b, _corners[i], _corners[i + 1]);
            return between;
        }

        /// <summary>The length of the shortest way round one of the ends.</summary>
        internal double Round((double X, double Z) a, (double X, double Z) b) =>
            Math.Min(ToEnd(a, 0, 1) + ToEnd(b, 0, 1), ToEnd(a, 3, 2) + ToEnd(b, 3, 2));

        // Where the middle of the face or its other side is in the way, it goes round a corner.
        private double ToEnd((double X, double Z) from, int end, int corner)
        {
            var (e, c, other, far) = (_corners[end], _corners[corner], _corners[3 - corner], _corners[3 - end]);
            if (!IsCrossed(from, e, c, other) && !IsCrossed(from, e, other, far)) return Length(from, e);
            double way = Length(from, other) + (IsBeforeCorner(from) == IsBeforeCorner(e) ? Length(other, e) : Length(other, c) + Length(c, e));
            return IsCrossed(from, c, other, far) ? way : Math.Min(way, Length(from, c) + Length(c, e));

            // The face splits the ground round the other corner in two. From one part the end is in sight there, from the other it isn't.
            bool IsBeforeCorner((double X, double Z) place) => IsLeft(other, c, far)
                ? IsLeft(other, c, place) && IsLeft(other, place, far)
                : !(IsLeft(other, far, place) && IsLeft(other, place, c));
        }

        private static bool IsCrossed((double X, double Z) a, (double X, double Z) b, (double X, double Z) c, (double X, double Z) d) =>
            IsLeft(a, b, c) != IsLeft(a, b, d) && IsLeft(c, d, a) != IsLeft(c, d, b);

        private double Depth((double X, double Z) place) => _alongZ ? place.Z : place.X;

        private static bool IsLeft((double X, double Z) from, (double X, double Z) to, (double X, double Z) place) =>
            (to.X - from.X) * (place.Z - from.Z) - (to.Z - from.Z) * (place.X - from.X) >= 0;
    }

    /// <summary>The face reaches as far to each side as the mountain is higher than the bank of a road straight up to the portal.</summary>
    private Wall WallAt(TunnelOpening opening)
    {
        var (x, z, floor) = _line.At(opening.Along);
        var (dx, dz) = _line.Direction(_line.SegmentAt(opening.Along));
        // The way in, along the road.
        if ((opening.AlongZ ? dz : dx) * opening.Inward < 0) (dx, dz) = (-dx, -dz);
        double near = TunnelLayout.NearReach(_half + TunnelLayout.Side);
        double beside = Math.Ceiling(_flat / Math.Abs(opening.AlongZ ? dz : dx)) + 1;
        var (first, last) = (Side(-1), Side(1));
        return new(opening.AlongZ, [first.End, first.Corner, last.Corner, last.End]);

        ((double X, double Z) Corner, (double X, double Z) End) Side(int sign)
        {
            (double X, double Z) corner = opening.AlongZ ? (x + sign * beside, opening.At) : (opening.At, z + sign * beside);
            // Square to the road, away from it.
            var (qx, qz) = (-dz, dx);
            if ((opening.AlongZ ? qx : qz) * sign < 0) (qx, qz) = (-qx, -qz);
            var (square, plane) = (Reach(qx, qz), opening.AlongZ ? Reach(sign, 0) : Reach(0, sign));
            return (corner, plane.Length < square.Length ? plane.End : square.End);

            (double Length, (double X, double Z) End) Reach(double wx, double wz)
            {
                double aside = (corner.X - x) * qx + (corner.Z - z) * qz, away = wx * qx + wz * qz;
                for (double reach = 0; ; reach++)
                {
                    (double X, double Z) end = (corner.X + wx * reach, corner.Z + wz * reach);
                    int inX = (int)Math.Floor(end.X + dx * 0.75), inZ = (int)Math.Floor(end.Z + dz * 0.75);
                    double beyond = 4 * _world.Size;
                    if (!InWorld(inX, inZ)) return (beyond + reach, (corner.X + wx * beyond, corner.Z + wz * beyond));
                    // A bent road can come back to the face.
                    if (_field.TryGet(inX, inZ, out var cell) && cell.Offset <= _flat && Math.Abs(cell.Along - opening.Along) > near)
                        return (reach, (end.X - wx * Math.Min(1, reach), end.Z - wz * Math.Min(1, reach)));
                    if (World.HeightToMetres(Ground(inX, inZ)) <= floor + FaceSlope * (aside + reach * away - _flat)) return (reach, end);
                }
            }
        }
    }

    /// <summary>Whether a portal's wall stands between two cells beside each other.</summary>
    private bool IsThroughWall(int x, int z, int nx, int nz) => _wall.IsBetween((x + 0.5, z + 0.5), (nx + 0.5, nz + 0.5));

    /// <summary>The shortest way between two places that doesn't go through a portal's wall.</summary>
    private double Distance(double ax, double az, double bx, double bz)
    {
        double distance = Length((ax, az), (bx, bz));
        return _wall.IsBetween((ax, az), (bx, bz)) ? Math.Max(distance, _wall.Round((ax, az), (bx, bz))) : distance;
    }

    private static double Length((double X, double Z) a, (double X, double Z) b) => Math.Sqrt(Square(a.X - b.X) + Square(a.Z - b.Z));

    // ---- cells ----

    private ushort Ground(int x, int z) =>
        _earlier is not null && _earlier.TryGetValue(x + z * _world.Size, out ushort height) ? height : _world.Height[x, z];

    /// <summary>The cells of the banks so far.</summary>
    private IEnumerable<(int X, int Z)> BankCells()
    {
        foreach (var (key, tile) in _tiles.Index())
            for (int i = 0; i < tile?.Cells.Length; i++)
                if (tile.Cells[i].State == State.Bank)
                    yield return ((key % _tilesAcross << Tile.Shift) + i % Tile.Size, (key / _tilesAcross << Tile.Shift) + i / Tile.Size);
    }

    /// <summary>Whether a cell stays as it is: under a prefab or a placed group, over a tunnel, or another road.</summary>
    private bool KeepsGround(int x, int z) => IsTunnel(x, z) || IsArea(x, z)
        || RoadPaint.IsRoad(_world.Roads?[x, z] ?? 0) && !IsOwnRoad(x, z);

    private bool IsArea(int x, int z)
    {
        foreach (var r in TileAt(x, z).Near)
            if (r.Contains(x, z)) return true;
        return !_sites.IsEmpty && _sites.Contains(x, z);
    }

    private bool IsTunnel(int x, int z)
    {
        foreach (var tunnel in TileAt(x, z).Tunnels)
            if (tunnel.KeepsGround(x, z)) return true;
        return false;
    }

    private bool IsOwnRoad(int x, int z)
    {
        if (_road.TryGet(x, z, out var cell) && cell.Offset <= _flat) return true;
        // The road can go on past the ends of the line. Farther out it is more likely another road that crosses there.
        var line = _road.Line;
        return IsPast(0, 0, -1) || IsPast(line.Length, line.Segments - 1, 1);

        bool IsPast(double along, int segment, int sign)
        {
            var (ex, ez, _) = line.At(along);
            var (dx, dz) = line.Direction(segment);
            double px = x + 0.5 - ex, pz = z + 0.5 - ez;
            double past = (px * dx + pz * dz) * sign;
            return past > 0 && past <= 2 * _flat && Math.Abs(px * dz - pz * dx) <= _flat;
        }
    }

    /// <summary>The road's height at a cell of its bed that this cutting doesn't lead over.</summary>
    private double? OtherPart(int x, int z) => _road.TryGet(x, z, out var cell) && cell.Offset <= _flat && cell.Beyond <= 0
        && (cell.Along < _from - 0.1 || cell.Along > _to + 0.1) ? cell.Floor : null;

    private Tile TileAt(int x, int z)
    {
        ref var tile = ref _tiles[(x >> Tile.Shift) + (z >> Tile.Shift) * _tilesAcross];
        if (tile is null)
        {
            int x0 = x >> Tile.Shift << Tile.Shift, z0 = z >> Tile.Shift << Tile.Shift;
            var area = new GridRect(x0, z0, x0 + Tile.Size, z0 + Tile.Size);
            tile = new([.. _keep.Where(r => GroupGroundEdit.Overlaps(r, area))],
                [.. _tunnels.Where(t => t.Boxes.Any(b => GroupGroundEdit.Overlaps(b.Cells, area)))]);
        }
        return tile;
    }

    private ref Cell At(int x, int z) => ref TileAt(x, z).Cells[(x & (Tile.Size - 1)) + (z & (Tile.Size - 1)) * Tile.Size];

    private static readonly (int X, int Z)[] Sides = [(-1, 0), (1, 0), (0, -1), (0, 1)];

    private bool InWorld(int x, int z) => (uint)x < (uint)_world.Size && (uint)z < (uint)_world.Size;

    private static double Square(double value) => value * value;
}
