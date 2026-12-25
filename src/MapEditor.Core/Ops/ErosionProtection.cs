using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Finds prefab footprints and the level sites of placed groups near an edit, keeping resolved footprints for the length of a brush stroke.</summary>
internal sealed class ErosionFootprints
{
    private const int BucketShift = 7;
    private readonly record struct Anchor(PrefabInstance Prefab, int X, int Z);
    private readonly Dictionary<(int X, int Z), List<Anchor>> _anchors = [];
    private readonly Dictionary<PrefabInstance, GridRect> _footprints = new(ReferenceEqualityComparer.Instance);
    private readonly PrefabLibrary _library;
    private readonly Dictionary<string, StoredPrefabInfo>? _stored;
    private readonly int _reach;
    private readonly List<(GridRect Bounds, GridRect[] Areas)> _sites = [];

    /// <param name="prefabs">All prefabs of the world, or copies of them: the site of a group is cached from its members here.</param>
    /// <param name="groupSites">Also gives the ground between the parts of a placed group. Off while the groups are lifted.</param>
    public ErosionFootprints(World world, PrefabLibrary library, IReadOnlyList<PrefabInstance> prefabs,
        IReadOnlyList<StoredPrefabInfo>? stored, CancellationToken cancel = default, bool groupSites = true)
    {
        _library = library;
        _stored = stored is { Count: > 0 } ? PoiCompatibility.Index(stored) : null;
        _reach = BridgeOp.Width;
        foreach (var info in library.AllKnown)
            _reach = Math.Max(_reach, Math.Max(info.Size.X, info.Size.Z));
        if (_stored is not null)
            foreach (var info in _stored.Values)
                _reach = Math.Max(_reach, Math.Max(info.Size.X, info.Size.Z));
        foreach (var prefab in prefabs)
        {
            cancel.ThrowIfCancellationRequested();
            int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
            var key = (Bucket(x), Bucket(z));
            if (!_anchors.TryGetValue(key, out var list)) _anchors[key] = list = [];
            list.Add(new(prefab, x, z));
        }
        if (!groupSites) return;
        foreach (var group in prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!))
        {
            cancel.ThrowIfCancellationRequested();
            var site = PlacedGroupSites.For(world, library, group);
            _sites.Add((site.Bounds, [.. site.Rectangles()]));
        }
    }

    private static int Bucket(int coordinate) => coordinate >> BucketShift;

    public IEnumerable<GridRect> In(GridRect area)
    {
        int left = area.X0 - _reach + 1, bottom = area.Z0 - _reach + 1;
        for (int z = Bucket(bottom); z <= Bucket(area.Z1 - 1); z++)
        for (int x = Bucket(left); x <= Bucket(area.X1 - 1); x++)
        {
            if (!_anchors.TryGetValue((x, z), out var list)) continue;
            foreach (var anchor in list)
            {
                if (anchor.X < left || anchor.X >= area.X1 || anchor.Z < bottom || anchor.Z >= area.Z1) continue;
                if (!_footprints.TryGetValue(anchor.Prefab, out var footprint))
                    _footprints[anchor.Prefab] = footprint = Resolve(anchor);
                if (GroupGroundEdit.Overlaps(footprint, area)) yield return footprint;
            }
        }
        foreach (var (bounds, areas) in _sites)
        {
            if (!GroupGroundEdit.Overlaps(bounds, area)) continue;
            foreach (var rect in areas)
                if (GroupGroundEdit.Overlaps(rect, area)) yield return rect;
        }
    }

    private GridRect Resolve(Anchor anchor)
    {
        var prefab = anchor.Prefab;
        var dimensions = _library.Find(prefab.Name)?.Footprint(prefab.Rotation);
        if (dimensions is null && _stored?.TryGetValue(prefab.Name, out var saved) == true)
            dimensions = saved.Footprint(prefab.Rotation);
        var (width, height) = dimensions ?? (1, 1);
        if (prefab.Name.Equals(BridgeOp.Tile, StringComparison.OrdinalIgnoreCase)
            || prefab.Name.Equals(BridgeOp.End, StringComparison.OrdinalIgnoreCase))
        {
            var (deckWidth, deckHeight) = (prefab.Rotation & 1) == 0
                ? (BridgeOp.Width, BridgeOp.Piece) : (BridgeOp.Piece, BridgeOp.Width);
            width = Math.Max(width, deckWidth);
            height = Math.Max(height, deckHeight);
        }
        return new(anchor.X, anchor.Z, anchor.X + width, anchor.Z + height);
    }
}

/// <summary>Full-resolution protection and a six-metre blend band. Only mixed tiles store individual cells.</summary>
internal sealed class ErosionProtection
{
    internal const int Tile = EditSession.TileSize;
    private const byte Reach = 6;
    private const int ScratchStride = Tile + 2 * Reach;
    private static readonly byte[] FullyProtected = Enumerable.Repeat(Reach, Tile * Tile).ToArray();
    private static readonly float[] Weights = Enumerable.Range(0, Reach + 1)
        .Select(distance => TerrainBrush.Falloff(distance / (float)Reach)).ToArray();
    private readonly byte[]?[] _tiles;
    private readonly int _left, _bottom, _columns;

    private ErosionProtection(GridRect area)
    {
        _left = area.X0 / Tile;
        _bottom = area.Z0 / Tile;
        _columns = (area.X1 - 1) / Tile - _left + 1;
        _tiles = new byte[_columns * ((area.Z1 - 1) / Tile - _bottom + 1)][];
    }

    internal byte[]? TileAt(int x, int z) => _tiles[(z / Tile - _bottom) * _columns + x / Tile - _left];
    internal bool IsProtected(int x, int z) => TileAt(x, z)?[(z % Tile) * Tile + x % Tile] == Reach;
    internal static float Weight(byte protection) => Weights[protection];

    internal static ErosionProtection? Build(World world, ErosionFootprints footprints, GridRect region,
        CancellationToken cancel, bool parallel, int maxWorkers = -1)
    {
        var area = Expand(region, Reach, world.Size);
        var nearby = footprints.In(area).ToArray();
        if (nearby.Length == 0 && world.Roads is null && world.Water is null) return null;

        var result = new ErosionProtection(region);
        var candidates = new List<GridRect>?[result._tiles.Length];
        foreach (var footprint in nearby)
        {
            var coverage = Expand(footprint, Reach, world.Size);
            int x0 = Math.Max(region.X0, coverage.X0), x1 = Math.Min(region.X1, coverage.X1);
            int z0 = Math.Max(region.Z0, coverage.Z0), z1 = Math.Min(region.Z1, coverage.Z1);
            if (x0 >= x1 || z0 >= z1) continue;
            for (int z = z0 / Tile; z <= (z1 - 1) / Tile; z++)
                for (int x = x0 / Tile; x <= (x1 - 1) / Tile; x++)
                    (candidates[(z - result._bottom) * result._columns + x - result._left] ??= []).Add(footprint);
        }

        var roads = world.Roads;
        var water = world.Water;
        if (parallel)
            Parallel.For(0, result._tiles.Length, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = maxWorkers },
                () => new byte[ScratchStride * ScratchStride],
                (i, _, scratch) => { FillTile(i, scratch); return scratch; }, _ => { });
        else
        {
            Span<byte> scratch = stackalloc byte[ScratchStride * ScratchStride];
            for (int i = 0; i < result._tiles.Length; i++) FillTile(i, scratch);
        }
        return Array.Exists(result._tiles, static tile => tile is not null) ? result : null;

        void FillTile(int i, Span<byte> scratch)
        {
            int x0 = (result._left + i % result._columns) * Tile;
            int z0 = (result._bottom + i / result._columns) * Tile;
            result._tiles[i] = BuildTile(world, TileArea(x0, z0, world.Size), candidates[i], roads, water, scratch);
        }
    }

    private static GridRect TileArea(int x, int z, int size)
    {
        int x0 = x / Tile * Tile, z0 = z / Tile * Tile;
        return new(x0, z0, Math.Min(size, x0 + Tile), Math.Min(size, z0 + Tile));
    }

    private static byte[]? BuildTile(World world, GridRect tile, IReadOnlyList<GridRect>? candidates,
        Grid<byte>? roads, Grid<byte>? water, Span<byte> scratch)
    {
        int x0 = tile.X0, z0 = tile.Z0;
        var halo = Expand(tile, Reach, world.Size);
        int width = halo.X1 - halo.X0, rows = halo.Z1 - halo.Z0;
        if (!MarkProtectedCells(world.Height, roads, water, halo, candidates, scratch)) return null;

        // Separable distance sweeps give Manhattan distance to the closest protected cell.
        for (int z = 0; z < rows; z++)
        {
            var row = scratch.Slice(z * width, width);
            for (int x = 1; x < width; x++) row[x] = (byte)Math.Max(row[x], row[x - 1] - 1);
            for (int x = width - 2; x >= 0; x--) row[x] = (byte)Math.Max(row[x], row[x + 1] - 1);
        }
        for (int z = 1; z < rows; z++)
            Blend(scratch.Slice(z * width, width), scratch.Slice((z - 1) * width, width));
        for (int z = rows - 2; z >= 0; z--)
            Blend(scratch.Slice(z * width, width), scratch.Slice((z + 1) * width, width));

        int tileWidth = tile.X1 - tile.X0, tileRows = tile.Z1 - tile.Z0;
        int start = (z0 - halo.Z0) * width + x0 - halo.X0;
        bool some = false, all = true;
        for (int z = 0; z < tileRows; z++)
        {
            var row = scratch.Slice(start + z * width, tileWidth);
            some |= row.ContainsAnyExcept((byte)0);
            all &= !row.ContainsAnyExcept(Reach);
        }
        if (!some) return null;
        var cells = all ? FullyProtected : new byte[Tile * Tile];
        if (!all)
            for (int z = 0; z < tileRows; z++)
                scratch.Slice(start + z * width, tileWidth).CopyTo(cells.AsSpan(z * Tile, tileWidth));
        return cells;
    }

    internal static bool MarkProtectedCells(Grid<ushort> height, Grid<byte>? roads, Grid<byte>? water,
        GridRect area, IReadOnlyList<GridRect>? candidates, Span<byte> scratch)
    {
        int width = area.X1 - area.X0, rows = area.Z1 - area.Z0;
        bool covered = candidates is { Count: > 0 };
        bool initialized = covered;
        if (initialized) scratch.Clear();
        if (candidates is { } local)
            foreach (var footprint in local)
            {
                int left = Math.Max(footprint.X0, area.X0), right = Math.Min(footprint.X1, area.X1);
                for (int z = Math.Max(footprint.Z0, area.Z0); z < Math.Min(footprint.Z1, area.Z1); z++)
                    scratch.Slice((z - area.Z0) * width + left - area.X0, right - left).Fill(Reach);
            }
        if (roads is not null || water is not null)
            for (int z = 0; z < rows; z++)
            {
                Span<byte> road = roads is null ? default : roads.Row(z + area.Z0).Slice(area.X0, width);
                Span<byte> wet = water is null ? default : water.Row(z + area.Z0).Slice(area.X0, width);
                if (!road.ContainsAny((byte)RoadType.Asphalt, (byte)RoadType.Gravel) && !wet.ContainsAnyExcept((byte)0))
                    continue;
                if (!initialized)
                {
                    scratch.Clear();
                    initialized = true;
                }
                var mask = scratch.Slice(z * width, width);
                var heights = height.Row(z + area.Z0).Slice(area.X0, width);
                for (int x = 0; x < width; x++)
                    if ((!road.IsEmpty && RoadPaint.IsRoad(road[x]))
                        || (!wet.IsEmpty && wet[x] > 0 && WetGround.IsWet(heights[x], wet[x])))
                    {
                        mask[x] = Reach;
                        covered = true;
                    }
            }
        return covered;
    }

    private static GridRect Expand(GridRect rect, int reach, int size) =>
        new GridRect(rect.X0 - reach, rect.Z0 - reach, rect.X1 + reach, rect.Z1 + reach).Clamp(size, size);

    private static void Blend(Span<byte> row, ReadOnlySpan<byte> adjacent)
    {
        for (int x = 0; x < row.Length; x++) row[x] = (byte)Math.Max(row[x], adjacent[x] - 1);
    }
}
