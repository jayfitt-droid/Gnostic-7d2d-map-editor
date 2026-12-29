using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Generate;

/// <summary>
/// Joins new ground to the Keep areas (#1006). Make it before the ground changes, with the tails of the cut roads lifted. The areas
/// keep their ground and water, the old ground beside them fades into the new ground over <see cref="TerrainStage.Feather"/> metres,
/// and no water ends in an open wall at the edge: it joins water at the same level, or the ground rises above it.
/// </summary>
internal sealed class KeptEdge
{
    private const int Block = GroundRecord.Block;

    /// <summary>Metres the ground rises above the water where it has to hold it.</summary>
    private const float Above = 1;

    /// <summary>How steep it goes up from the areas, in metres for each metre, unless the water is too deep for that.</summary>
    private const float Slope = 0.5f;

    /// <summary>The same for the ground that its far side fades into, and the metres on each side that this ground is smoothed over.</summary>
    private const float FarSlope = 0.1f;
    private const int Smoothing = 6;

    /// <summary>How far a rise stays level round the cells it protects, in metres, and how wide its far side is.</summary>
    private const int Width = 64, Side = 56;

    /// <summary>Water of the areas that comes this far from them has got away: a rise is not that wide.</summary>
    private const int Limit = Width + Side;

    private static readonly (int X, int Z)[] Beside = [(1, 0), (-1, 0), (0, 1), (0, -1)];

    /// <summary>A cell beside the areas with one in the areas that it touches. <c>Open</c>: water
    /// stood in an open wall there before, so there is nothing to join.</summary>
    private readonly record struct EdgeCell(int X, int Z, int InX, int InZ, bool Open);

    private readonly World _world;
    private readonly KeptRegion _region;
    private readonly GridRect _run;
    private readonly EditSession _session;
    private readonly (GridRect Rect, ushort[] Height, byte[]? Water)[] _old;
    private readonly List<EdgeCell> _edge = [];
    private LiftedTails? _tails;

    /// <param name="run">The cells that get new ground.</param>
    internal KeptEdge(World world, KeptRegion region, GridRect run, EditSession session)
    {
        (_world, _region, _run, _session) = (world, region, run, session);
        _old = [.. region.BlocksNear().Select(r => Intersect(r, run)).Where(r => !r.IsEmpty).AsParallel().AsOrdered().Select(rect =>
        {
            int width = rect.X1 - rect.X0;
            var height = new ushort[width * (rect.Z1 - rect.Z0)];
            var water = world.Water is null ? null : new byte[height.Length];
            for (int z = rect.Z0; z < rect.Z1; z++)
            {
                world.Height.Row(z)[rect.X0..rect.X1].CopyTo(height.AsSpan((z - rect.Z0) * width));
                world.Water?.Row(z)[rect.X0..rect.X1].CopyTo(water.AsSpan((z - rect.Z0) * width));
            }
            return (rect, height, water);
        })];
        if (world.Water is null) return;
        foreach (var (rect, _, _) in _old)
            for (int z = rect.Z0; z < rect.Z1; z++)
                for (int x = rect.X0; x < rect.X1; x++)
                {
                    if (region.Distances.Nearest(x, z) is not var (nx, nz) || Math.Abs(nx - x) + Math.Abs(nz - z) != 1) continue;
                    foreach (var (dx, dz) in Beside)
                    {
                        int inX = x + dx, inZ = z + dz;
                        if (region.Contains(inX, inZ)) _edge.Add(new(x, z, inX, inZ, IsOpen(inX, inZ, x, z)
                            || Beside.Any(d => region.Contains(inX + d.X, inZ + d.Z) && IsOpen(inX, inZ, inX + d.X, inZ + d.Z))));
                    }
                }
    }

    /// <summary>The share of new ground in a cell: 0 in the areas and 1 from <see cref="TerrainStage.Feather"/> metres on.</summary>
    private float ShareNew(int x, int z) => 1 - _region.ShareNear(x, z, TerrainStage.Feather);

    /// <summary>
    /// Mixes the old ground into new ground that was made as if there were no areas, with its water, and puts the areas back. So
    /// everything past the blend is as it is without them.
    /// </summary>
    /// <param name="keepsWater">New ground keeps the water that was there, where it is still low enough.</param>
    internal void Blend(bool keepsWater, CancellationToken cancel)
    {
        var wet = new bool[_old.Length];
        Parallel.For(0, _old.Length, new ParallelOptions { CancellationToken = cancel }, n =>
        {
            var (rect, height, water) = _old[n];
            int i = 0;
            for (int z = rect.Z0; z < rect.Z1; z++)
            {
                var row = _world.Height.Row(z);
                for (int x = rect.X0; x < rect.X1; x++, i++)
                {
                    float share = ShareNew(x, z);
                    row[x] = share == 0 ? height[i] : (ushort)MathF.Round(height[i] + (row[x] - height[i]) * share);
                    wet[n] |= _world.Water is { } now && now[x, z] != WaterAt(x, z, water?[i] ?? 0);
                }
            }
        });
        for (int n = 0; n < _old.Length; n++)
        {
            if (!wet[n]) continue;
            var (rect, _, water) = _old[n];
            _session.Touch(_world.Water!, rect);
            int i = 0;
            for (int z = rect.Z0; z < rect.Z1; z++)
                for (int x = rect.X0; x < rect.X1; x++, i++) _world.Water![x, z] = WaterAt(x, z, water?[i] ?? 0);
        }

        byte WaterAt(int x, int z, byte old)
        {
            if (_region.Contains(x, z)) return old;
            byte level = _world.Water![x, z];
            if (level == 0 && keepsWater) level = old;
            return IsUnder(x, z, level) ? level : (byte)0;
        }
    }

    /// <summary>
    /// Lets the water of the areas and the new water meet, and puts the <paramref name="tails"/> on the ground. Call it once all the
    /// new ground is there. The sea goes as far as the ground near the areas is low, but not past it over ground that has no sea:
    /// there the ground rises. Water also goes under the bank of a road, so that it is right once the road is gone.
    /// </summary>
    internal void JoinWater(byte seaLevel, LiftedTails? tails, CancellationToken cancel)
    {
        if (_world.Water is { } water) JoinWater(water, seaLevel, tails, cancel);
        else tails?.Lay();
        tails?.Save();
    }

    private void JoinWater(Grid<byte> water, byte seaLevel, LiftedTails? tails, CancellationToken cancel)
    {
        // The last cells near the areas that are dry now, beside low dry ground that stays so.
        var rim = new List<(int X, int Z)>();
        foreach (var (rect, _, _) in _old)
            for (int z = rect.Z0; z < rect.Z1; z++)
                for (int x = rect.X0; x < rect.X1; x++)
                    if (seaLevel > 0 && water[x, z] == 0 && IsUnder(x, z, seaLevel) && IsNear(x, z) && Beside.Any(d => IsLowPast(x + d.X, z + d.Z, seaLevel))) rim.Add((x, z));
        // It asks for each cell once it is about to fill it.
        var spread = new BitArray(water.Data.Length);
        SpreadSea();
        if (tails is not null)
        {
            tails.Lay();
            _tails = tails;
            SpreadSea();
        }

        // One time nearly always does it. Water that finds another way out gets a rise along its whole edge.
        for (int round = 0; round < 5; round++)
        {
            cancel.ThrowIfCancellationRequested();
            var escapes = LetOut(all: round > 0).Concat(KeepOut(BesideLowGround())).ToLookup(e => e.Level, e => (e.X, e.Z));
            var leaks = KeepOut(rim.Where(c => water[c.X, c.Z] == seaLevel)).ConvertAll(e => (e.X, e.Z));
            if (escapes.Count + leaks.Count == 0) return;
            bool raised = false;
            foreach (var level in escapes) raised |= Raise([.. level.Distinct()], level.Key, atRim: false, cancel);
            if (leaks.Count > 0) raised |= Raise(leaks, seaLevel, atRim: true, cancel);
            if (!raised) break;
        }
        // What no rise holds: the water leaves the strip between the raised ground and the low dry ground of the areas.
        foreach (var level in KeepOut(BesideLowGround()).ToLookup(e => e.Level, e => (e.X, e.Z)))
            foreach (int cell in Spread(level, (x, z) => water[x, z] == level.Key && IsInStrip(x, z, level.Key))) Set(cell, 0);
        // The same beside the ground past the blend, but not where there is sea without the areas too.
        var strip = KeepOut(rim.Where(c => water[c.X, c.Z] == seaLevel)).ConvertAll(e => (e.X, e.Z));
        float width = strip.Count == 0 ? 0 : 2 * strip.Max(c => StripWidth(c.X, c.Z, seaLevel));
        for (int i = 0; i < width; i++)
        {
            foreach (var (x, z) in strip) Set(x + z * _world.Size, 0);
            strip = [.. strip.SelectMany(c => Beside.Select(d => (X: c.X + d.X, Z: c.Z + d.Z))).Distinct()
                .Where(c => IsNear(c.X, c.Z) && spread[c.X + c.Z * _world.Size] && water[c.X, c.Z] == seaLevel)];
        }
        // Where dry ground of the areas is as low as their water, one of them ends in a wall. The low ground is the shorter one.
        LetOut(all: false);

        void SpreadSea() => Ops.LandShapes.SpreadSea(_world.Height, water, _run, seaLevel, _session, cancel,
            open: (x, z) => IsNear(x, z) && (spread[x + z * _world.Size] = true), from: (x, z) => !_region.Contains(x, z));

        bool IsInStrip(int x, int z, byte level) => _region.Distances.Nearest(x, z) is var (nx, nz) && water[nx, nz] < level && IsUnder(nx, nz, level)
            && MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)) <= StripWidth(nx, nz, level);

        // How far a rise that starts here needs to get above the water.
        float StripWidth(int x, int z, byte level) => (level + 1 + Above - _world.Height[x, z] / 257f) / Slope + 1;
    }

    /// <summary>Whether the ground of a cell can still change here: it is new, and the areas are near.</summary>
    private bool IsNear(int x, int z) => _run.Contains(x, z) && _region.ShareNear(x, z, TerrainStage.Feather) is > 0 and < 1;

    /// <summary>Low dry ground outside the areas that stays as it is.</summary>
    private bool IsLowPast(int x, int z, byte level) => IsPast(x, z) && _world.Water![x, z] == 0 && IsUnder(x, z, level);

    /// <summary>Whether it is ground that nothing here can change, outside the areas.</summary>
    private bool IsPast(int x, int z) => x >= 0 && z >= 0 && x < _world.Size && z < _world.Size && !_region.Contains(x, z) && !IsNear(x, z);

    /// <summary>The new water beside lower dry ground or lower water of the areas.</summary>
    private IEnumerable<(int X, int Z)> BesideLowGround() => _edge.Where(e => !e.Open && _world.Water![e.X, e.Z] is > 0 and var w
        && _world.Water[e.InX, e.InZ] < w && IsUnder(e.InX, e.InZ, w)).Select(e => (e.X, e.Z));

    /// <summary>
    /// Lets the water of the areas run out over the lower ground beside them, and over lower water. Where it would get away, or
    /// meets higher water, nothing runs out, and the cells beside the areas that it came from are the result, with the level to hold.
    /// </summary>
    /// <param name="all">The result is every cell beside the areas that such water comes to. It also runs along low dry ground of the
    /// areas, past the end of a rise that only goes round the cells it came from.</param>
    private List<(int X, int Z, byte Level)> LetOut(bool all)
    {
        var water = _world.Water!;
        var escapes = new List<(int X, int Z, byte Level)>();
        var from = _edge.Where(e => !e.Open && water[e.InX, e.InZ] is > 0 and var w && IsUnder(e.InX, e.InZ, w));
        foreach (var level in from.GroupBy(e => water[e.InX, e.InZ]).OrderByDescending(g => g.Key))
        {
            byte w = level.Key;
            var away = new Dictionary<int, byte>();
            var wet = Spread(level.Select(e => (e.X, e.Z)), (x, z) => IsUnder(x, z, w), (x, z) => water[x, z] == w, (x, z, first) =>
            {
                byte other = water[x, z];
                if (other < w && _region.ShareNear(x, z, Limit) > 0) return;
                away[first] = Math.Max(away.GetValueOrDefault(first, w), other);
            });
            // Each pool for itself: one that gets away doesn't keep the others dry.
            var done = new HashSet<int>();
            foreach (var (x, z, _, _, _) in level)
            {
                if (!wet.Contains(x + z * _world.Size) || done.Contains(x + z * _world.Size)) continue;
                var pool = Spread([(x, z)], (px, pz) => IsUnder(px, pz, w), (px, pz) => water[px, pz] == w);
                done.UnionWith(pool);
                var gone = away.Where(a => pool.Contains(a.Key)).ToList();
                if (gone.Count == 0) foreach (int cell in pool) Set(cell, w);
                else if (all) escapes.AddRange(_edge.Where(e => pool.Contains(e.X + e.Z * _world.Size)).Select(e => (e.X, e.Z, gone.Max(a => a.Value))));
                else escapes.AddRange(gone.Select(a => (a.Key % _world.Size, a.Key / _world.Size, a.Value)));
            }
        }
        return escapes;
    }

    /// <summary>
    /// Dries the water in <paramref name="cells"/> and what is one with it, if it is only a pool near the areas. Where it is part of
    /// more water, the cells of it are the result, with the level to keep out.
    /// </summary>
    private List<(int X, int Z, byte Level)> KeepOut(IEnumerable<(int X, int Z)> cells)
    {
        var water = _world.Water!;
        var escapes = new List<(int X, int Z, byte Level)>();
        var beside = cells.Distinct().ToList();
        var done = new HashSet<int>();
        foreach (var (atX, atZ) in beside)
        {
            if (done.Contains(atX + atZ * _world.Size)) continue;
            byte w = water[atX, atZ];
            bool more = false;
            var pool = Spread([(atX, atZ)], (x, z) => water[x, z] == w, visit: (x, z, _) =>
                more |= Beside.Any(d => (_region.Contains(x + d.X, z + d.Z) || IsPast(x + d.X, z + d.Z)) && water[x + d.X, z + d.Z] == w));
            done.UnionWith(pool);
            if (!more) foreach (int cell in pool) Set(cell, 0);
            else escapes.AddRange(beside.Where(c => pool.Contains(c.X + c.Z * _world.Size)).Select(c => (c.X, c.Z, w)));
        }
        return escapes;
    }

    /// <summary>
    /// The cells (x + z * the world's size) that can be reached from <paramref name="from"/> side by side outside the areas and
    /// inside the run. <paramref name="visit"/> gets each one with the first cell it was reached from. The search does not go on past
    /// <paramref name="end"/> or the ground near the areas.
    /// </summary>
    private HashSet<int> Spread(IEnumerable<(int X, int Z)> from, Func<int, int, bool> open, Func<int, int, bool>? end = null,
        Action<int, int, int>? visit = null)
    {
        int size = _world.Size;
        var seen = new HashSet<int>();
        var next = new Queue<(int Cell, int From)>();
        foreach (var (x, z) in from) Add(x, z, x + z * size);
        while (next.TryDequeue(out var at))
        {
            int x = at.Cell % size, z = at.Cell / size;
            if (end?.Invoke(x, z) == true) continue;
            visit?.Invoke(x, z, at.From);
            if (!IsNear(x, z)) continue;
            foreach (var (dx, dz) in Beside) Add(x + dx, z + dz, at.From);
        }
        return seen;

        void Add(int x, int z, int origin)
        {
            if (_run.Contains(x, z) && !_region.Contains(x, z) && open(x, z) && seen.Add(x + z * size)) next.Enqueue((x + z * size, origin));
        }
    }

    /// <summary>
    /// Raises the ground round <paramref name="cells"/> above the water at <paramref name="level"/>. It starts at the height of the
    /// ground beside the areas and has no steep side: it fades out, also in the water on the far side.
    /// </summary>
    /// <param name="atRim">The cells are the last ones near the areas, so the rise also ends level with the ground past them.</param>
    /// <returns>Whether any ground went up.</returns>
    private bool Raise(List<(int X, int Z)> cells, byte level, bool atRim, CancellationToken cancel)
    {
        float top = World.MetresToHeight(level + 0.5f + Above);
        const int tile = 512, reach = KeptDistance.Reach;
        var tiles = cells.SelectMany(c => new[] { (c.X - reach, c.Z - reach), (c.X + reach, c.Z - reach), (c.X - reach, c.Z + reach), (c.X + reach, c.Z + reach) })
            .Select(c => (X: Math.Clamp(c.Item1, 0, _world.Size - 1) / tile, Z: Math.Clamp(c.Item2, 0, _world.Size - 1) / tile)).ToHashSet();
        var parts = new List<(GridRect Tile, GridRect Area, NearestCells Nearest)>();
        float lowest = float.MaxValue;
        foreach (var (tx, tz) in tiles)
        {
            var part = Intersect(new(tx * tile, tz * tile, (tx + 1) * tile, (tz + 1) * tile), _run);
            var area = new GridRect(part.X0 - reach, part.Z0 - reach, part.X1 + reach, part.Z1 + reach).Clamp(_world.Size, _world.Size);
            if (part.IsEmpty || NearestCells.Find(area, cells) is not { } nearest) continue;
            parts.Add((part, area, nearest));
            foreach (var e in _edge)
                if (part.Contains(e.X, e.Z) && Past(nearest, e.X, e.Z) < Side) lowest = Math.Min(lowest, HeightAt(e.X, e.Z));
        }
        if (atRim)
            foreach (var (x, z) in cells)
                foreach (var (dx, dz) in Beside)
                    if (IsPast(x + dx, z + dz)) lowest = Math.Min(lowest, HeightAt(x + dx, z + dz));
        // Deep water needs steeper sides, or the ground beside the areas would not get above it in time.
        float slope = Math.Max(Slope * World.MetresToHeight(1), (top - lowest) / Side);
        // A tile only knows the ground in reach, so the far side has to be at the top within that, or it would not fit the next tile.
        float farthest = parts.AsParallel().WithCancellation(cancel).Min(p =>
        {
            float low = top;
            for (int z = p.Area.Z0; z < p.Area.Z1; z++)
                for (int x = p.Area.X0; x < p.Area.X1; x++)
                    if (HeightAt(x, z) < low && !_region.Contains(x, z) && Past(p.Nearest, x, z) >= Side) low = HeightAt(x, z);
            return low;
        });
        float farSlope = Math.Max(FarSlope * World.MetresToHeight(1), (top - farthest) / (reach - 2 * Smoothing));
        // Written once all the tiles have read the ground.
        var raised = new float[parts.Count][];
        Parallel.For(0, parts.Count, new ParallelOptions { CancellationToken = cancel }, n =>
        {
            var (part, area, nearest) = parts[n];
            int width = area.X1 - area.X0;
            float[] near = new float[width * (area.Z1 - area.Z0)], far = new float[near.Length];
            Array.Fill(near, float.MaxValue);
            Array.Fill(far, float.MaxValue);
            foreach (var e in _edge)
                if (area.Contains(e.X, e.Z)) near[(e.Z - area.Z0) * width + e.X - area.X0] = HeightAt(e.X, e.Z);
            for (int z = area.Z0, i = 0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++, i++)
                {
                    // It also ends level with the ground that this run leaves as it is.
                    if (atRim ? IsPast(x, z) : !_run.Contains(x, z)) near[i] = HeightAt(x, z);
                    if (!_region.Contains(x, z) && Past(nearest, x, z) >= Side) far[i] = HeightAt(x, z);
                }
            Climb(near, width, slope);
            Climb(far, width, farSlope);
            for (int i = 0; i < far.Length; i++) far[i] = Math.Min(far[i], top);
            // The far ground is taken cell by cell along a curve, which would show as fine stripes.
            float[] smooth = Smooth(Smooth(far, width), width);

            var heights = raised[n] = new float[(part.X1 - part.X0) * (part.Z1 - part.Z0)];
            for (int z = part.Z0, i = 0; z < part.Z1; z++)
                for (int x = part.X0; x < part.X1; x++, i++)
                {
                    float past = Math.Max(0, Past(nearest, x, z) / Side);
                    if (past >= 1 || !IsNear(x, z)) continue;
                    int at = (z - area.Z0) * width + x - area.X0;
                    float end = far[at] + (smooth[at] - far[at]) * Math.Min(1, 4 * (1 - past));
                    heights[i] = Math.Min(near[at], top - past * past * (3 - 2 * past) * (top - end));
                }
        });
        bool any = false;
        for (int n = 0; n < parts.Count; n++)
        {
            var part = parts[n].Tile;
            _session.Touch(_world.Height, part);
            for (int z = part.Z0, i = 0; z < part.Z1; z++)
                for (int x = part.X0; x < part.X1; x++, i++)
                {
                    ushort height = (ushort)MathF.Round(raised[n][i]);
                    if (height == 0) continue;
                    bool up = _tails?.Raise(x, z, height) == true;
                    if (_world.Height[x, z] >= height && !up) continue;
                    _world.Height[x, z] = Math.Max(_world.Height[x, z], height);
                    any = true;
                    if (_world.Water![x, z] is > 0 and var w && !IsUnder(x, z, w)) Set(x + z * _world.Size, 0);
                }
        }
        return any;

        static float Past(NearestCells nearest, int x, int z)
        {
            var (nx, nz) = nearest.At(x, z);
            return MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)) - Width;
        }
    }

    /// <summary>Lowers each value to that of a neighbour plus <paramref name="slope"/> for each metre between them.</summary>
    private static void Climb(float[] values, int width, float slope)
    {
        int depth = values.Length / width;
        float across = slope * MathF.Sqrt(2);
        for (int z = 0; z < depth; z++) Row(z, -1);
        for (int z = depth - 1; z >= 0; z--) Row(z, 1);

        void Row(int z, int back)
        {
            var row = values.AsSpan(z * width, width);
            if (z + back >= 0 && z + back < depth)
            {
                var other = values.AsSpan((z + back) * width, width);
                for (int x = 0; x < width; x++)
                {
                    row[x] = Math.Min(row[x], other[x] + slope);
                    if (x > 0) row[x] = Math.Min(row[x], other[x - 1] + across);
                    if (x < width - 1) row[x] = Math.Min(row[x], other[x + 1] + across);
                }
            }
            for (int x = 1; x < width; x++) row[x] = Math.Min(row[x], row[x - 1] + slope);
            for (int x = width - 2; x >= 0; x--) row[x] = Math.Min(row[x], row[x + 1] + slope);
        }
    }

    /// <summary>The mean of the values up to <see cref="Smoothing"/> metres away along each axis.</summary>
    private static float[] Smooth(float[] values, int width)
    {
        int depth = values.Length / width;
        float[] across = new float[values.Length], result = new float[values.Length];
        for (int z = 0; z < depth; z++) Line(values, across, z * width, 1, width);
        for (int x = 0; x < width; x++) Line(across, result, x, width, depth);
        return result;

        static void Line(float[] from, float[] to, int start, int step, int count)
        {
            double sum = 0;
            for (int i = 0; i < Math.Min(Smoothing, count); i++) sum += from[start + i * step];
            for (int i = 0; i < count; i++)
            {
                if (i + Smoothing < count) sum += from[start + (i + Smoothing) * step];
                if (i - Smoothing - 1 >= 0) sum -= from[start + (i - Smoothing - 1) * step];
                to[start + i * step] = (float)(sum / (Math.Min(count - 1, i + Smoothing) - Math.Max(0, i - Smoothing) + 1));
            }
        }
    }

    private static GridRect Intersect(GridRect a, GridRect b) =>
        new(Math.Max(a.X0, b.X0), Math.Max(a.Z0, b.Z0), Math.Min(a.X1, b.X1), Math.Min(a.Z1, b.Z1));

    /// <summary>Whether the water of one of these two cells, which lie side by side, ends in an open wall between them.</summary>
    private bool IsOpen(int x, int z, int otherX, int otherZ) => (_world.Water![x, z], _world.Water[otherX, otherZ]) is var (own, other) && own != other
        && (own > other ? IsUnder(otherX, otherZ, own) : IsUnder(x, z, other));

    /// <summary>Under the bank of a cut road, the ground without it.</summary>
    private ushort HeightAt(int x, int z) => Math.Min(_world.Height[x, z], _tails?.BareAt(x, z) ?? ushort.MaxValue);

    private bool IsUnder(int x, int z, byte level) => IsUnder(HeightAt(x, z), level);
    private static bool IsUnder(ushort height, byte level) => height / 257f - 0.5f <= level;

    private void Set(int cell, byte level)
    {
        int x = cell % _world.Size, z = cell / _world.Size;
        if (_world.Water![x, z] == level) return;
        const int tile = EditSession.TileSize;
        if (_touched.Add((x / tile, z / tile)))
            _session.Touch(_world.Water, Intersect(new GridRect(x / tile, z / tile, x / tile + 1, z / tile + 1).Scale(tile), _run));
        _world.Water[x, z] = level;
    }
    private readonly HashSet<(int X, int Z)> _touched = [];
}
