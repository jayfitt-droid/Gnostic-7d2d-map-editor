using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Ops;

/// <summary>What stops a tunnel from becoming an open cutting: something on the ground that would get lower.</summary>
public enum TunnelOpenRefusal
{
    /// <summary>A POI, a part or any other prefab: see <see cref="TunnelOpenProblem.Prefab"/>.</summary>
    Prefab,
    PoiGroup,
    /// <summary>A street tile or an organic town.</summary>
    Town,
    Bridge,
    Road,
    Tunnel,
    /// <summary>Water would run into the cutting.</summary>
    Water,
}

/// <summary>Why a tunnel can't become an open cutting. <paramref name="Prefab"/> is the name of the one in the way, if it is a prefab.</summary>
public sealed record TunnelOpenProblem(TunnelOpenRefusal Reason, string? Prefab = null);

/// <summary>
/// The valley that a tunnel's road runs through once the mountain over it is gone (#1049). The road's bed lies as deep as the tunnel's
/// saved line, and the banks rise from its edges at <see cref="Slope"/> until they meet the ground. The banks go round
/// nothing: when something is in the way, there is no cutting. The ground of the valley only ever gets lower. The road in front of the
/// openings goes up or down some centimetres, to the height that it had before the tunnel (<see cref="RoadHeights"/>).
/// </summary>
internal sealed class OpenCutting
{
    /// <summary>
    /// How much the banks rise per metre: 55 degrees. At the slope of the approaches (<see cref="TunnelCutting.BankSlope"/>) a high mountain
    /// would lose most of itself.
    /// </summary>
    internal const double Slope = 1.43;

    /// <summary>The bed is a row of strips across the road, this far apart in metres.</summary>
    private const double Step = 0.5;

    /// <summary>Ground that is higher by less than this stays, in metres.</summary>
    private const double Noise = 0.05;

    /// <summary>
    /// A generated road's recorded height counts up to this far from the line's, in metres. That is less than the banks rise from one
    /// cell to the next, so that an old record makes no wall.
    /// </summary>
    private const double NearFloor = 0.5;

    private readonly record struct Strip(double X, double Z, double DirX, double DirZ, double Floor);

    private readonly World _world;
    private readonly TunnelLayout _layout;
    private readonly double _flat;

    /// <summary>The heights that the generated roads left near the tunnel's line, those of the newest road first.</summary>
    private readonly Dictionary<int, int> _left;

    /// <summary>The new heights of the cells that get lower, by x + z * the world's size.</summary>
    internal Dictionary<int, ushort> Heights { get; } = [];

    /// <summary>The same cells as rows.</summary>
    internal IReadOnlyList<GridRect> Rows { get; }

    /// <param name="others">The other tunnels in the world. The cutting ends halfway to the next one on the same road.</param>
    /// <param name="roads">The generated roads, the newest first.</param>
    internal OpenCutting(World world, TunnelLayout layout, IEnumerable<PlacedTunnel> others, IEnumerable<HighwayRoad> roads)
    {
        (_world, _layout, _flat) = (world, layout, layout.Half + TunnelCutting.Verge);
        var (from, to) = Ends(others);
        var bed = new TunnelField(layout.Field.Line.Part(from, to), _flat + 2);
        Spread(bed, from);
        MeetApproaches();
        _left = LeftBy(roads);
        FollowRoads(bed);
        Rows = [.. RowsOf(Heights.Keys)];
    }

    /// <summary>Where the bed starts and ends: well past the openings, so that the banks take the walls beside the portals away too.</summary>
    private (double From, double To) Ends(IEnumerable<PlacedTunnel> others)
    {
        double past = 2 * TunnelLayout.NearReach(_layout.Half + TunnelLayout.Side);
        double start = _layout.Tunnel.Start.Along, end = _layout.Tunnel.End.Along, from = start - past, to = end + past;
        foreach (var other in others)
        {
            var line = new TunnelLine(other.Line);
            foreach (var opening in new[] { other.Start, other.End })
            {
                var (x, z, _) = line.At(opening.Along);
                if (!_layout.Field.TryGet((int)Math.Floor(x), (int)Math.Floor(z), out var cell) || cell.Offset > _layout.Half) continue;
                if (cell.Along < start) from = Math.Max(from, (cell.Along + start) / 2);
                if (cell.Along > end) to = Math.Min(to, (cell.Along + end) / 2);
            }
        }
        return (Math.Max(0, from), Math.Min(_layout.Field.Line.Length, to));
    }

    /// <summary>
    /// Finds the cells that get lower, from the road between the openings outward. Each gets the lowest bank of all strips, so neighbours
    /// never differ by more than the slope. Past the openings only what hangs together with the mountain goes: the approaches are open
    /// already, and a side road that joins there stays as it is.
    /// </summary>
    /// <param name="from">Where the bed starts on the tunnel's line.</param>
    private void Spread(TunnelField bed, double from)
    {
        var strips = StripsOf(bed.Line);
        var found = new Dictionary<int, (double Height, int Strip)>();
        var queue = new Queue<int>();
        foreach (var (x, z, cell) in bed.Cells())
            if (InWorld(x, z) && from + cell.Along >= _layout.Tunnel.Start.Along && from + cell.Along <= _layout.Tunnel.End.Along) Reach(x, z, Math.Min(strips.Length - 1, (int)Math.Round(cell.Along / Step)));
        while (queue.TryDequeue(out int key))
        {
            var (x, z) = (key % _world.Size, key / _world.Size);
            int strip = found[key].Strip;
            foreach (var (nx, nz) in new[] { (x - 1, z), (x + 1, z), (x, z - 1), (x, z + 1) })
                if (InWorld(nx, nz)) Reach(nx, nz, strip);
        }
        foreach (var (key, (height, _)) in found)
        {
            double bank = bed.TryGet(key % _world.Size, key / _world.Size, out var cell) && IsBed(cell) ? cell.Floor : height;
            if (IsHigher(key, bank)) Heights[key] = TerrainBrush.ToRaw((float)bank);
        }

        void Reach(int x, int z, int strip)
        {
            double best = Bank(strips[strip], x, z);
            foreach (int step in new[] { -1, 1 })
                for (int next = strip + step; next >= 0 && next < strips.Length && Bank(strips[next], x, z) is var height && height < best; next += step)
                    (best, strip) = (height, next);
            int key = x + z * _world.Size;
            if (found.TryGetValue(key, out var had) && best >= had.Height - 1e-3) return;
            found[key] = (best, strip);
            // The bank ends where it comes out of the ground.
            if (IsHigher(key, best)) queue.Enqueue(key);
        }
    }

    /// <summary>
    /// The approaches have gentler banks than the valley, and end in a wall at the openings. The ground over that wall, which can be a bank of
    /// the other approach, goes down to a bank at the valley's slope. A cliff that was there before the tunnel starts no bank.
    /// </summary>
    private void MeetApproaches()
    {
        var approaches = new Dictionary<int, int>();
        foreach (var record in _layout.Tunnel.Grounds.Take(2).Where(g => g.Length > 0))
            foreach (var (key, height) in GroundRecord.HeightsIn(record, [GroundRecord.BoundsOf(record)], _world.Size)) approaches.TryAdd(key, height.Before);
        var found = new Dictionary<int, (double Height, int Foot)>();
        var queue = new Queue<int>();
        foreach (var (key, before) in approaches)
            foreach (int next in Beside(key))
            {
                double was = (approaches.GetValueOrDefault(next, _world.Height.Data[next]) - before) / 257.0;
                if (NewHeight(next) - NewHeight(key) > Math.Max(Slope, was) + Noise) Reach(next, key);
            }
        while (queue.TryDequeue(out int key))
        {
            int foot = found[key].Foot;
            foreach (int next in Beside(key)) Reach(next, foot);
        }
        foreach (var (key, (height, _)) in found) Heights[key] = TerrainBrush.ToRaw((float)height);

        void Reach(int key, int foot)
        {
            double dx = key % _world.Size - foot % _world.Size, dz = key / _world.Size - foot / _world.Size;
            double height = NewHeight(foot) + Slope * Math.Sqrt(dx * dx + dz * dz);
            if (height >= (found.TryGetValue(key, out var had) ? had.Height - 1e-3 : NewHeight(key) - Noise)) return;
            found[key] = (height, foot);
            queue.Enqueue(key);
        }
    }

    private double NewHeight(int key) => World.HeightToMetres(Heights.GetValueOrDefault(key, _world.Height.Data[key]));

    private IEnumerable<int> Beside(int key)
    {
        var (x, z) = (key % _world.Size, key / _world.Size);
        foreach (var (nx, nz) in new[] { (x - 1, z), (x + 1, z), (x, z - 1), (x, z + 1) })
            if (InWorld(nx, nz)) yield return nx + nz * _world.Size;
    }

    private bool IsHigher(int key, double bank) => World.HeightToMetres(_world.Height.Data[key]) > bank + Noise;

    private bool IsBed(TunnelCell cell) => cell.Offset <= _flat && cell.Beyond <= 0;

    private double Bank(Strip strip, int x, int z)
    {
        double px = x + 0.5 - strip.X, pz = z + 0.5 - strip.Z;
        double along = Math.Max(0, Math.Abs(px * strip.DirX + pz * strip.DirZ) - Step / 2);
        double across = Math.Max(0, Math.Abs(px * strip.DirZ - pz * strip.DirX) - _flat);
        return strip.Floor + Slope * Math.Sqrt(along * along + across * across);
    }

    private static Strip[] StripsOf(TunnelLine line)
    {
        // The strips turn over this far before and after a corner, so that they leave no gap on its outer side.
        const double turn = 2;
        var strips = new Strip[(int)Math.Ceiling(line.Length / Step) + 1];
        for (int i = 0; i < strips.Length; i++)
        {
            double along = Math.Min(i * Step, line.Length);
            var (x, z, floor) = line.At(along);
            var (a, b) = (line.At(Math.Max(0, along - turn)), line.At(Math.Min(line.Length, along + turn)));
            double dx = b.X - a.X, dz = b.Z - a.Z, length = Math.Sqrt(dx * dx + dz * dz);
            strips[i] = length > 1e-6 ? new(x, z, dx / length, dz / length, floor) : new(x, z, 0, 1, floor);
        }
        return strips;
    }

    /// <summary>
    /// Gives the bed the height that the generated road left there. Its record then still knows the ground, and takes the road's paint
    /// away when the road goes.
    /// </summary>
    private void FollowRoads(TunnelField bed)
    {
        foreach (var (x, z, cell) in bed.Cells())
        {
            int key = x + z * _world.Size;
            if (IsBed(cell) && InWorld(x, z) && Heights.ContainsKey(key) && _left.TryGetValue(key, out int height) && height < _world.Height.Data[key]
                && Math.Abs(World.HeightToMetres((ushort)height) - cell.Floor) <= NearFloor) Heights[key] = (ushort)height;
        }
    }

    private Dictionary<int, int> LeftBy(IEnumerable<HighwayRoad> roads)
    {
        var area = _layout.Field.Cells().Where(c => IsBed(c.Cell)).Aggregate(GridRect.Empty, (all, c) => all.Union(new(c.X, c.Z, c.X + 1, c.Z + 1)));
        var left = new Dictionary<int, int>();
        foreach (var road in roads)
            if (road.Kind != HighwayKind.Bridge && road.Ground.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(road.Ground), area))
                foreach (var (key, height) in GroundRecord.HeightsIn(road.Ground, [area], _world.Size)) left.TryAdd(key, height.After);
        return left;
    }

    /// <summary>
    /// The heights that the generated road left under its paint on the approaches and at their foot, where the tunnel's line lies a little
    /// higher or lower. As in the valley, the road's record then takes its paint away later. They are not in <see cref="Heights"/>, because
    /// these cells are open already: what is built beside the road there stops no cutting. Cells that changed after the tunnel was built stay,
    /// and so does the level strip beside the paint, where the road can have left a slope.
    /// </summary>
    /// <param name="others">The other tunnels, which keep their approaches.</param>
    internal Dictionary<int, ushort> RoadHeights(IReadOnlyList<PlacedTunnel> others)
    {
        var heights = new Dictionary<int, ushort>();
        var approaches = new HashSet<int>();
        foreach (var record in _layout.Tunnel.Grounds.Take(2).Where(g => g.Length > 0))
            foreach (var (key, height) in GroundRecord.HeightsIn(record, [GroundRecord.BoundsOf(record)], _world.Size))
            {
                approaches.Add(key);
                if (_world.Roads is { } roads && RoadPaint.IsRoad(roads.Data[key]) && _world.Height.Data[key] == height.After
                    && !Heights.ContainsKey(key) && _left.TryGetValue(key, out int road)
                    && _layout.Field.TryGet(key % _world.Size, key / _world.Size, out var cell) && IsBed(cell)
                    && Math.Abs(road - height.After) <= NearFloor * 257) heights[key] = (ushort)road;
            }
        foreach (int key in TunnelTakeDown.FootOf(_world, _layout, approaches, _left, others))
            if (!Heights.ContainsKey(key)) heights[key] = (ushort)_left[key];
        return heights;
    }

    private IEnumerable<GridRect> RowsOf(IEnumerable<int> keys)
    {
        int first = -1, last = -2;
        foreach (int key in keys.Order().Append(-1))
        {
            if (key == last + 1 && key % _world.Size != 0)
            {
                last = key;
                continue;
            }
            if (first >= 0) yield return new(first % _world.Size, first / _world.Size, last % _world.Size + 1, last / _world.Size + 1);
            (first, last) = (key, key);
        }
    }

    private bool InWorld(int x, int z) => (uint)x < (uint)_world.Size && (uint)z < (uint)_world.Size;

    // ---- what is in the way ----

    /// <summary>
    /// What stands on the ground that would get lower, or null. A POI placed by hand has no record of its ground, so its footprint counts:
    /// the banks can come up to it, but never steeper than their slope.
    /// </summary>
    internal TunnelOpenProblem? Problem(PrefabLibrary library, IReadOnlyCollection<PlacedTunnel> others, IReadOnlyList<PlacedBridge>? bridges,
        GeneratorSettings? generator, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null)
    {
        // The approaches stay as they are, but the other tunnel's record can hold their ground.
        if (others.Any(t => TunnelBuffer.GroundOf(t) is var ground
            && (TunnelBuffer.Overlaps(ground, Rows) || TunnelBuffer.Overlaps(ground, TunnelBuffer.GroundOf(_layout.Tunnel))))) return new(TunnelOpenRefusal.Tunnel);
        if (Rows.Count == 0) return null;
        if (MeetsBridge(library, bridges ?? [], generator)) return new(TunnelOpenRefusal.Bridge);
        if (generator is not null && MeetsOrganicTown(library, generator)) return new(TunnelOpenRefusal.Town);
        foreach (var (site, blend, _) in TunnelTool.ReadGroupBlends(_world, library))
            if (TunnelBuffer.Overlaps(Rows, site, blend)) return new(TunnelOpenRefusal.PoiGroup);

        var own = PlacedPrefab.FindMatches(_world.Prefabs, _layout.Tunnel.Prefabs).Select(m => m.Prefab).ToHashSet();
        var stored = PoiCompatibility.Index(storedPrefabs ?? []);
        foreach (var prefab in _world.Prefabs)
            if (prefab.Group is null && !own.Contains(prefab) && TunnelBuffer.Overlaps(Rows, PoiCompatibility.Footprint(_world, prefab, library, stored)))
                return library.Find(prefab.Name)?.IsStreetTile ?? (stored.GetValueOrDefault(prefab.Name) is { } saved && PoiCompatibility.IsStreetTile(saved))
                    ? new(TunnelOpenRefusal.Town) : new(TunnelOpenRefusal.Prefab, prefab.Name);
        foreach (var poi in generator?.PlacedWilderness ?? [])
            if (poi.Drawn && Meets(poi) && Stands(poi.Prefabs)) return new(TunnelOpenRefusal.Prefab, poi.Name);

        foreach (var (key, height) in Heights)
        {
            if (_world.Roads is { } roads && RoadPaint.IsRoad(roads.Data[key]) && !IsOwnRoad(key)) return new(TunnelOpenRefusal.Road);
            if (_world.Water is { } water && water.Data[key] is > 0 and var level && WetGround.IsWet(height, level)) return new(TunnelOpenRefusal.Water);
        }
        return null;
    }

    private bool IsOwnRoad(int key) => _layout.Field.TryGet(key % _world.Size, key / _world.Size, out var cell) && cell.Offset <= _flat;

    private bool MeetsBridge(PrefabLibrary library, IReadOnlyList<PlacedBridge> bridges, GeneratorSettings? generator)
    {
        var roads = generator is null ? [] : GeneratorStages.RoadsOf(generator, highways: true);
        var owners = new BridgeOwners(bridges, roads);
        return owners.Areas(_world, library).Any(a => TunnelBuffer.Overlaps(Rows, a))
            || bridges.SelectMany(b => b.Grounds).Any(Meets) || roads.Any(r => r.Kind == HighwayKind.Bridge && Meets(r))
            || owners.BanksReach(_world, library, Rows, Heights);
    }

    private bool MeetsOrganicTown(PrefabLibrary library, GeneratorSettings generator) =>
        OutskirtStage.Standing(_world, library, generator.DrawnOutskirts).Any(Meets)
        || generator.Sites.Select(s => s.Outskirts).OfType<TownOutskirts>().Any(t => Meets(t) && Stands(t.Prefabs));

    /// <summary>Whether any of a piece's prefabs is still there. One deleted by hand leaves its record behind.</summary>
    private bool Stands(IEnumerable<PlacedPrefab> prefabs) => PlacedPrefab.FindMatches(_world.Prefabs, prefabs).Any();

    private bool Meets(IOrderedGround built) => Meets(built.Ground) || built.Tail is { } tail && Meets(tail);

    private bool Meets(byte[] record) => record.Length > 0 && GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(record), TunnelBuffer.BoundsOf(Rows))
        && GroundRecord.ChangedCells(record).Any(r => TunnelBuffer.Overlaps(Rows, r));
}
