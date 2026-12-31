using System.Collections;
using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>
/// The cells that one stage edit leaves as they are (#1006): the Keep areas, and everything built that reaches into them, whole.
/// Find it before the first take-down. A road never makes it larger: roads, and the ground of wilderness POIs that stand outside,
/// are cut at the edge (<see cref="GroundTakeDown.TakeOut(IOrderedGround, GroundTakeDown.Cut)"/>). Everything else is either wholly in it or has changed
/// nothing in it, so no record outside it lies over or under one inside.
/// </summary>
internal sealed class KeptRegion
{
    private const int Block = GroundRecord.Block;

    private readonly int _size, _across;
    /// <summary>One bit per metre: 64 rows of 64 cells for each block.</summary>
    private ulong[]?[] _blocks;
    private readonly HashSet<object> _items = new(ReferenceEqualityComparer.Instance);
    /// <summary>The prefabs of the towns of the stage, POIs and bridges that stay.</summary>
    private readonly HashSet<PrefabInstance> _owned = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<GeneratorStage, HashSet<object>> _stayed = [];
    private readonly HashSet<object> _groupsStayed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _bridgesStayed = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _tunnelsStayed = new(ReferenceEqualityComparer.Instance);

    private KeptRegion(int size)
    {
        _size = size;
        _across = (size + Block - 1) / Block;
        _blocks = new ulong[]?[_across * _across];
    }

    /// <summary>
    /// Null without Keep areas. A terrain run on <paramref name="newGround"/> takes the tool bridges near it down for good, so one of
    /// those only stays if it stands in the region itself.
    /// </summary>
    /// <param name="rebuilds">The edit takes the tool bridges down and builds them again, so their new ramps count too.</param>
    /// <param name="forRoads">
    /// For an edit that lays roads. They go over rivers and other features and over the bank round a town, also the road that starts on its
    /// street. So the ones that stay keep that ground only in the Keep areas. A town or group keeps its streets, land and buildings too.
    /// What stands on that ground outside, such as a bridge over the river, doesn't stay for it, as the edit can build it again.
    /// </param>
    /// <param name="storedPrefabs">The facts saved with the project, for the size of prefabs that the library doesn't have.</param>
    internal static KeptRegion? Find(World world, GeneratorSettings settings, List<PlacedBridge>? bridges, PrefabLibrary library, StampLibrary stamps,
        bool rebuilds, GridRect? newGround = null, IReadOnlyList<PlacedTunnel>? tunnels = null, bool forRoads = false,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null)
    {
        if (settings.KeepAreas.Count == 0) return null;
        var region = new KeptRegion(world.Size);
        int cell = KeepArea.CellOf(world);
        var drawn = settings.KeepAreas.SelectMany(a => a.Spans(world.Size, cell)).Select(s => new GridRect(s.Start, s.Z, s.End, s.Z + 1).Scale(cell)).ToList();
        if (drawn.Count == 0) return null;
        foreach (var rect in drawn) region.Add(rect);

        // What joins can reach something else that has to join too.
        // The cells that also stay for an edit that lays roads.
        var forAll = forRoads ? new KeptRegion(world.Size) : region;
        if (forRoads)
        {
            foreach (var rect in drawn) forAll.Add(rect);
            region._standing = new(world.Size);
        }
        var open = ItemsIn(world, settings, bridges, tunnels ?? [], library, stamps, rebuilds, newGround, PoiCompatibility.Index(storedPrefabs ?? [])).ToList();
        for (bool grown = true; grown;)
        {
            grown = false;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var item = open[i];
                var near = item.IsGround ? region : forAll;
                if (!near.Overlaps(item.Bounds) || !item.Touching().Any(near.Overlaps)) continue;
                region._items.UnionWith(item.Keys);
                foreach (var rect in item.Area()) region.Add(rect);
                if (forRoads)
                {
                    foreach (var rect in item.Built ?? item.Area()) forAll.Add(rect);
                    // Of a town only the bank round it can have a road, but nothing goes over a river in an area.
                    foreach (var rect in item.Built is { Count: > 0 } built ? built : item.Area()) region._standing!.Add(rect);
                }
                open.RemoveAt(i);
                grown = true;
            }
        }
        if (forRoads)
        {
            forAll._blocks.CopyTo(region._blocks, 0);
            foreach (var spawn in world.Spawns.Where(p => region.Contains(world, p)))
            {
                int x = world.WorldToGrid((int)MathF.Floor(spawn.X)), z = world.WorldToGrid((int)MathF.Floor(spawn.Z));
                region._standing!.Add(new(x - 2, z - 2, x + 3, z + 3));
            }
        }
        region._owned.UnionWith(TownSiteStage.PrefabsOf(world, library, [.. settings.Sites.Where(s => s.Built && region.Keeps(s))]));
        var placed = settings.PlacedWilderness.Where(region.Keeps).SelectMany(p => p.Prefabs)
            .Concat(settings.PlacedRoads.Where(region.Keeps).SelectMany(r => r.Prefabs))
            .Concat((bridges ?? []).Where(region.Keeps).SelectMany(b => b.Prefabs));
        region._owned.UnionWith(PlacedPrefab.FindMatches(world.Prefabs, placed).Select(m => m.Prefab));
        return region;
    }

    /// <summary>
    /// Something built that stays whole if any of <see cref="Touching"/> is in the region. Then all of <see cref="Area"/> is.
    /// <see cref="Bounds"/> is the box round what it touches, so most items never have their records read.
    /// </summary>
    private sealed record Item(IReadOnlyList<object> Keys, GridRect Bounds, Func<IEnumerable<GridRect>> Touching, Func<IEnumerable<GridRect>> Area)
    {
        /// <summary>The part of its area that no road goes over, if that isn't all of it.</summary>
        internal IReadOnlyList<GridRect>? Built { get; init; }

        /// <summary>A town, group or feature, which also stays for the ground of another that no road edit keeps whole.</summary>
        internal bool IsGround { get; init; }

        /// <summary>An item that counts wherever it stands or has changed the ground: taking it down gives back all of that.</summary>
        internal static Item Of(object key, IReadOnlyList<GridRect> footprints, params IEnumerable<byte[]> grounds)
        {
            var records = grounds.ToList();
            var bounds = footprints.Concat(records.Select(GroundRecord.BoundsOf)).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
            var area = new Lazy<List<GridRect>>(() => [.. footprints, .. records.SelectMany(GroundRecord.ChangedCells)]);
            return new([key], bounds, () => area.Value, () => area.Value);
        }
    }

    private static IEnumerable<Item> ItemsIn(World world, GeneratorSettings settings, List<PlacedBridge>? bridges, IReadOnlyList<PlacedTunnel> tunnels,
        PrefabLibrary library, StampLibrary stamps, bool rebuilds, GridRect? newGround, Dictionary<string, StoredPrefabInfo> stored)
    {
        // Loose prefabs, also those of the items below, so that nothing in the region stands half in it.
        foreach (var prefab in world.Prefabs.Where(p => p.Group is null))
        {
            GridRect[] footprint = [PoiCompatibility.Footprint(world, prefab, library, stored)];
            yield return Item.Of(prefab, footprint);
        }

        var tiles = world.Prefabs.Where(p => p.Group is null).Select(p => TownGroups.StreetTileFootprint(world, p, library.Find(p.Name))).OfType<GridRect>().ToList();
        foreach (var town in TownGroups.Group(tiles)) yield return Item.Of(town, town) with { IsGround = true };
        foreach (var site in settings.Sites.Where(s => s.Built))
        {
            var cells = site.TileCells.ToHashSet();
            var own = tiles.Where(t => cells.Contains(((t.X0 + t.X1) / 2 / TownSiteStage.Cell, (t.Z0 + t.Z1) / 2 / TownSiteStage.Cell)));
            // Its land and not the box round that, as another town or a Keep area can lie in a corner of the box.
            var land = site.Outskirts is null ? [] : site.Land is { Count: > 0 } ? TownsDraft.LandOf(site) : [site.Outskirts.Area];
            yield return WithStreets(site, [.. own, .. land, .. Footprints(site.Outskirts?.Prefabs ?? [])],
                site.Outskirts is { } built ? [built.Ground, built.Tail ?? []] : []);
        }
        foreach (var town in OutskirtStage.Standing(world, library, settings.DrawnOutskirts))
            yield return WithStreets(town, [.. tiles.Where(town.Owns), town.Area, .. Footprints(town.Prefabs)], town.Ground, town.Tail ?? []);

        foreach (var group in world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!))
            yield return WithStreets(group.Key, [.. PlacedGroupSites.For(world, library, group).Rectangles()], group.Key.GroundRecord);

        // A long river as a whole, so none of it is left half drawn.
        foreach (var chain in settings.PlacedFeatures.Where(f => f.Drawn).GroupBy(f => f.Chain == 0 ? (object)f : f.Chain))
        {
            var features = chain.ToList();
            var bounds = features.Aggregate(GridRect.Empty, (a, f) => a.Union(f.Reach(world.Size)));
            var area = new Lazy<List<GridRect>>(() => [.. features.SelectMany(f => FeatureStage.AreaOf(world.Size, f, stamps))]);
            yield return new(features, bounds, () => area.Value, () => area.Value) { Built = [], IsGround = true };
        }
        // One that waits to be drawn again holds ground level for the prefabs that stood on it (#820).
        foreach (var f in settings.PlacedFeatures.Where(f => !f.Drawn && f.Held is not null))
            yield return Item.Of(f, [.. f.Held!.Select(c => new GridRect(c[0], c[1], c[0] + 1, c[1] + 1))]) with { IsGround = true };

        foreach (var bridge in bridges ?? [])
        {
            var item = Item.Of(bridge, [.. new BridgeOwners([bridge], null).Areas(world, library)], bridge.Grounds);
            // Built again after the stage, its ramps can be longer than they are now.
            if (rebuilds && (newGround is not { } ground || !BridgeTool.Near(bridge, ground, world.Size)))
            {
                GridRect[] reach = [BridgeTool.RebuildArea(bridge, world.Size)];
                item = item with { Bounds = item.Bounds.Union(reach[0]), Touching = () => reach.Concat(item.Area()) };
            }
            yield return item;
        }
        foreach (var road in settings.PlacedRoads.Where(r => r.Kind == HighwayKind.Bridge))
            yield return Item.Of(road, [.. new BridgeOwners([], [road]).Areas(world, library)], road.Ground);

        // A tunnel goes with its road or for new ground, as a whole. One that stays keeps its approaches, with the whole width of the road on them.
        foreach (var tunnel in tunnels) yield return Item.Of(tunnel, [.. TunnelCutting.WithRoadsOut(tunnel)], tunnel.Grounds);

        // A POI outside goes, and leaves its bank in the region. A POI in the region keeps the ground round it too.
        foreach (var poi in settings.PlacedWilderness.Where(p => p.Drawn && p.Prefabs.Count > 0))
        {
            var footprints = Footprints(poi.Prefabs);
            yield return Item.Of(poi, footprints, poi.Ground, poi.Tail ?? []) with { Touching = () => footprints };
        }

        static Item WithStreets(object key, GridRect[] built, params byte[][] grounds) => Item.Of(key, built, grounds) with { Built = built, IsGround = true };

        GridRect[] Footprints(List<PlacedPrefab> prefabs) =>
            [.. PlacedPrefab.FindMatches(world.Prefabs, prefabs).Select(m => PoiCompatibility.Footprint(world, m.Prefab, library, stored))];
    }

    /// <summary>Whether this town, group, feature, bridge, POI or loose prefab stays whole.</summary>
    internal bool Keeps(object item) => _items.Contains(item);

    /// <summary>The tunnels that stay whole.</summary>
    internal IReadOnlyList<PlacedTunnel> Tunnels => _tunnels ??= [.. _items.OfType<PlacedTunnel>()];
    private List<PlacedTunnel>? _tunnels;

    /// <summary>The ground of those tunnels, with the roads out of them (<see cref="TunnelCutting.WithRoadsOut"/>).</summary>
    internal IReadOnlyList<GridRect> TunnelGround => _tunnelGround ??= [.. Tunnels.SelectMany(TunnelCutting.WithRoadsOut)];
    private List<GridRect>? _tunnelGround;

    /// <summary>Whether a prefab belongs to a town of the stage, a POI or a bridge that stays, and not to the loose prefabs.</summary>
    internal bool Owns(PrefabInstance prefab) => _owned.Contains(prefab);

    internal bool Contains(int x, int z) => (uint)x < (uint)_size && (uint)z < (uint)_size
        && _blocks[x / Block + z / Block * _across] is { } rows && (rows[z % Block] >> x % Block & 1) != 0;

    internal bool Contains(World world, SpawnPoint spawn) =>
        Contains(world.WorldToGrid((int)MathF.Floor(spawn.X)), world.WorldToGrid((int)MathF.Floor(spawn.Z)));

    /// <summary>How far each cell near the areas is from them. Worked out once, when something first needs it.</summary>
    internal KeptDistance Distances => _distances ??= new(_blocks, _across);
    private KeptDistance? _distances;

    /// <summary>Metres to the nearest cell of the areas: 0 in them, and infinite from <see cref="KeptDistance.Reach"/> on.</summary>
    internal float DistanceTo(int x, int z)
    {
        if (Contains(x, z)) return 0;
        if ((uint)x >= (uint)_size || (uint)z >= (uint)_size || Distances.Nearest(x, z) is not var (nx, nz)) return float.PositiveInfinity;
        return MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z));
    }

    /// <summary>1 in the areas, easing to 0 at <paramref name="reach"/> metres outside them (at most <see cref="KeptDistance.Reach"/>).</summary>
    /// <param name="from">The metres outside them that it stays 1.</param>
    internal float ShareNear(int x, int z, int reach, int from = 0)
    {
        if (Contains(x, z)) return 1;
        if (Distances.Nearest(x, z) is not var (nx, nz)) return 0;
        float t = 1 - (MathF.Sqrt((nx - x) * (nx - x) + (nz - z) * (nz - z)) - from) / (reach - from);
        return t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t);
    }

    /// <summary>
    /// The cells of the biome map that stay: every one with a metre in the areas. The one source for all that paints biomes.
    /// </summary>
    internal BitArray BiomeCells(Grid<byte> biomes)
    {
        if (_biomeCells is { } found && found.Length == biomes.Data.Length) return found;
        var cells = new BitArray(biomes.Data.Length);
        int cell = Math.Max(1, _size / biomes.Width);
        for (int b = 0; b < _blocks.Length; b++)
        {
            if (_blocks[b] is not { } rows) continue;
            for (int i = 0; i < Block; i++)
            {
                int row = (b / _across * Block + i) / cell * biomes.Width;
                if (row >= cells.Length) break;
                for (ulong bits = rows[i]; bits != 0;)
                {
                    int x = (b % _across * Block + BitOperations.TrailingZeroCount(bits)) / cell;
                    if (x < biomes.Width) cells[x + row] = true;
                    // On to the first metre of the next biome cell.
                    int next = (x + 1) * cell - b % _across * Block;
                    bits = next >= Block ? 0 : bits & ulong.MaxValue << next;
                }
            }
        }
        return _biomeCells = cells;
    }
    private BitArray? _biomeCells;

    /// <summary><paramref name="cells"/> of the biome map, which the caller protects already, with <see cref="BiomeCells"/>.</summary>
    internal BitArray WithBiomeCells(BitArray? cells, Grid<byte> biomes)
    {
        var all = new BitArray(BiomeCells(biomes));
        return cells is null ? all : all.Or(cells);
    }

    /// <summary>Whether more than half of <paramref name="rect"/> lies in the areas.</summary>
    internal bool HoldsMostOf(GridRect rect)
    {
        long inside = 0;
        for (int bz = rect.Z0 / Block; bz <= (rect.Z1 - 1) / Block; bz++)
            for (int bx = rect.X0 / Block; bx <= (rect.X1 - 1) / Block; bx++)
                if (_blocks[bx + bz * _across] is { } rows)
                    for (int z = Math.Max(rect.Z0, bz * Block); z < Math.Min(rect.Z1, (bz + 1) * Block); z++)
                        inside += BitOperations.PopCount(rows[z % Block] & Bits(rect, bx));
        return inside * 2 > (long)(rect.X1 - rect.X0) * (rect.Z1 - rect.Z0);
    }

    /// <summary>The 64 m blocks with cells in the areas or in reach of <see cref="Distances"/>.</summary>
    internal IEnumerable<GridRect> BlocksNear()
    {
        for (int b = 0; b < _blocks.Length; b++)
            if (_blocks[b] is not null || Distances.Has(b))
                yield return new GridRect(b % _across, b / _across, b % _across + 1, b / _across + 1).Scale(Block).Clamp(_size, _size);
    }

    internal bool Overlaps(GridRect rect)
    {
        rect = rect.Clamp(_size, _size);
        if (rect.IsEmpty) return false;
        for (int bz = rect.Z0 / Block; bz <= (rect.Z1 - 1) / Block; bz++)
            for (int bx = rect.X0 / Block; bx <= (rect.X1 - 1) / Block; bx++)
            {
                if (_blocks[bx + bz * _across] is not { } rows) continue;
                ulong bits = Bits(rect, bx);
                for (int z = Math.Max(rect.Z0, bz * Block); z < Math.Min(rect.Z1, (bz + 1) * Block); z++)
                    if ((rows[z % Block] & bits) != 0) return true;
            }
        return false;
    }

    /// <summary>The region's cells in <paramref name="area"/>, as few rectangles.</summary>
    internal IEnumerable<GridRect> Rectangles(GridRect area)
    {
        area = area.Clamp(_size, _size);
        var open = new List<GridRect>();
        for (int z = area.Z0; z <= area.Z1; z++)
        {
            var runs = z < area.Z1 ? Runs(z, area.X0, area.X1).Where(r => r.Kept).ToList() : [];
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var rect = open[i];
                int same = runs.FindIndex(r => r.X0 == rect.X0 && r.X1 == rect.X1);
                if (same >= 0)
                {
                    open[i] = rect with { Z1 = z + 1 };
                    runs.RemoveAt(same);
                    continue;
                }
                yield return rect;
                open.RemoveAt(i);
            }
            open.AddRange(runs.Select(r => new GridRect(r.X0, z, r.X1, z + 1)));
        }
    }

    /// <summary>
    /// The region's cells near a road, as <see cref="Rectangles"/> of the 64 m blocks within <paramref name="reach"/> of its line. The
    /// ones <paramref name="had"/> has are left out, and those that come are added to it.
    /// </summary>
    internal IEnumerable<GridRect> RectanglesNear(IReadOnlyList<Vector2> line, float reach, HashSet<int>? had = null)
    {
        had ??= [];
        foreach (var p in line)
        {
            var near = new GridRect((int)(p.X - reach), (int)(p.Y - reach), (int)(p.X + reach) + 1, (int)(p.Y + reach) + 1).Clamp(_size, _size);
            for (int bz = near.Z0 / Block; bz <= (near.Z1 - 1) / Block; bz++)
                for (int bx = near.X0 / Block; bx <= (near.X1 - 1) / Block; bx++)
                    if (_blocks[bx + bz * _across] is not null && had.Add(bx + bz * _across))
                        foreach (var rect in Rectangles(new GridRect(bx, bz, bx + 1, bz + 1).Scale(Block))) yield return rect;
        }
    }

    /// <summary>The cells of the region with one beside them, along x or z, that is on the map and not in it.</summary>
    internal IEnumerable<(int X, int Z)> EdgeCells()
    {
        for (int b = 0; b < _blocks.Length; b++)
        {
            if (_blocks[b] is not { } rows) continue;
            int bx = b % _across, bz = b / _across;
            for (int i = 0; i < Block; i++)
            {
                ulong bits = rows[i];
                if (bits == 0) continue;
                ulong west = bits << 1 | Row(bx - 1, bz, i) >> Block - 1, east = bits >> 1 | Row(bx + 1, bz, i) << Block - 1;
                ulong south = i > 0 ? rows[i - 1] : Row(bx, bz - 1, Block - 1), north = i < Block - 1 ? rows[i + 1] : Row(bx, bz + 1, 0);
                for (ulong edge = bits & ~(west & east & south & north); edge != 0; edge &= edge - 1)
                    yield return (bx * Block + BitOperations.TrailingZeroCount(edge), bz * Block + i);
            }
        }

        // Beyond the map counts as in the region.
        ulong Row(int bx, int bz, int i) => bx < 0 || bz < 0 || bx >= _across || bz >= _across ? ulong.MaxValue : _blocks[bx + bz * _across]?[i] ?? 0;
    }

    /// <summary>
    /// Rectangles that hold all of the region in <paramref name="area"/>, made of 16 m squares, so there are few of them. What only has
    /// to stay well away uses these.
    /// </summary>
    internal List<GridRect> Squares(GridRect area)
    {
        const int square = 16, across = Block / square;
        area = area.Clamp(_size, _size);
        var done = new List<GridRect>();
        if (area.IsEmpty) return done;
        var above = new Dictionary<(int X0, int X1), int>();
        for (int z = area.Z0 / square; z <= (area.Z1 - 1) / square; z++)
        {
            var row = new Dictionary<(int X0, int X1), int>();
            int start = -1, end = (area.X1 - 1) / square + 1;
            for (int x = area.X0 / square; x <= end; x++)
            {
                bool kept = x < end && _blocks[x / across + z / across * _across] is not null
                    && Overlaps(new GridRect(x, z, x + 1, z + 1).Scale(square));
                if (kept && start < 0) start = x;
                if (kept || start < 0) continue;
                // The same run in the row before makes one rectangle with this one.
                if (above.Remove((start, x), out int at)) done[at] = done[at] with { Z1 = (z + 1) * square };
                else
                {
                    at = done.Count;
                    done.Add(new GridRect(start, z, x, z + 1).Scale(square));
                }
                row[(start, x)] = at;
                start = -1;
            }
            above = row;
        }
        return done;
    }

    /// <summary>A row from <paramref name="x0"/> to <paramref name="x1"/> in runs that lie in the region or outside it.</summary>
    internal IEnumerable<(int X0, int X1, bool Kept)> Runs(int z, int x0, int x1)
    {
        for (int x = x0; x < x1;)
        {
            int start = x;
            bool kept = Contains(x, z);
            while (x < x1 && Contains(x, z) == kept) x++;
            yield return (start, x, kept);
        }
    }

    /// <summary>What stands in the areas, whole. Only for an edit that lays roads.</summary>
    private KeptRegion? _standing;

    /// <summary>What stands in the areas, and their cells where <paramref name="also"/> is true: all that no new road may go through.</summary>
    internal KeptRegion Barred(Func<int, int, bool> also)
    {
        var barred = new KeptRegion(_size);
        Parallel.For(0, _blocks.Length, b =>
        {
            var rows = _standing?._blocks[b]?.ToArray();
            if (_blocks[b] is { } own)
                for (int i = 0; i < Block; i++)
                    for (ulong bits = own[i]; bits != 0; bits &= bits - 1)
                    {
                        int x = BitOperations.TrailingZeroCount(bits);
                        if (also(b % _across * Block + x, b / _across * Block + i)) (rows ??= new ulong[Block])[i] |= 1UL << x;
                    }
            barred._blocks[b] = rows;
        });
        return barred;
    }

    /// <summary>A region of only these cells, to measure how far they are.</summary>
    internal KeptRegion Only(IEnumerable<(int X, int Z)> cells)
    {
        var only = new KeptRegion(_size);
        foreach (var (x, z) in cells) only.Add(new(x, z, x + 1, z + 1));
        return only;
    }

    /// <summary>A road mask that can open strips without changing the take-down mask.</summary>
    internal KeptRegion ForStrips()
    {
        var opened = (KeptRegion)MemberwiseClone();
        opened.TownsWithStrips = [];
        opened.TownsWithoutStrips = [];
        return opened;
    }

    /// <summary>Takes the cells up to <paramref name="half"/> metres from these points out of the region, but not the <paramref name="barred"/> ones.</summary>
    internal void OpenStrip(Vector2 exit, IEnumerable<Vector2> points, float half, KeptRegion barred, bool country)
    {
        if (_beforeStrips is null)
        {
            _beforeStrips = (KeptRegion)MemberwiseClone();
            _blocks = (ulong[]?[])_blocks.Clone();
        }
        (_openedExits ??= [])[exit] = country;
        foreach (var p in points)
            for (int z = Math.Max(0, (int)(p.Y - half)); z <= Math.Min(_size - 1, (int)(p.Y + half)); z++)
                for (int x = Math.Max(0, (int)(p.X - half)); x <= Math.Min(_size - 1, (int)(p.X + half)); x++)
                {
                    int block = x / Block + z / Block * _across;
                    ulong bit = 1UL << x % Block;
                    if (_blocks[block] is not { } rows || (rows[z % Block] & bit) == 0
                        || Vector2.DistanceSquared(new(x + 0.5f, z + 0.5f), p) > half * half || barred.Contains(x, z)) continue;
                    if (ReferenceEquals(rows, _beforeStrips._blocks[block])) _blocks[block] = rows = (ulong[])rows.Clone();
                    rows[z % Block] &= ~bit;
                }
        (_distances, _biomeCells) = (null, null);
    }

    // Take-downs keep the original area. Only the new roads can change the ground in the strips.
    private KeptRegion? _beforeStrips;
    internal KeptRegion BeforeStrips => _beforeStrips ?? this;
    internal bool HasStrips => _beforeStrips is not null;

    private Dictionary<Vector2, bool>? _openedExits;
    internal bool OpenedExit(Vector2 point) => _openedExits?.ContainsKey(point) == true;
    internal bool CountryExit(Vector2 point) => _openedExits?.GetValueOrDefault(point) == true;

    internal HashSet<Vector2> TownsWithStrips { get; private set; } = [];
    internal HashSet<Vector2> TownsWithoutStrips { get; private set; } = [];
    internal bool TownBlocked(Vector2 centre) => TownsWithoutStrips.Contains(centre);

    private void Add(GridRect rect)
    {
        rect = rect.Clamp(_size, _size);
        if (rect.IsEmpty) return;
        for (int bz = rect.Z0 / Block; bz <= (rect.Z1 - 1) / Block; bz++)
            for (int bx = rect.X0 / Block; bx <= (rect.X1 - 1) / Block; bx++)
            {
                var rows = _blocks[bx + bz * _across] ??= new ulong[Block];
                ulong bits = Bits(rect, bx);
                for (int z = Math.Max(rect.Z0, bz * Block); z < Math.Min(rect.Z1, (bz + 1) * Block); z++) rows[z % Block] |= bits;
            }
    }

    private static ulong Bits(GridRect rect, int bx)
    {
        int from = Math.Max(0, rect.X0 - bx * Block), to = Math.Min(Block, rect.X1 - bx * Block);
        return ulong.MaxValue >> Block - (to - from) << from;
    }

    /// <summary>The parts of a road's points that lie in the region. Each part ends at the edge.</summary>
    internal List<List<float[]>> Clip(IReadOnlyList<float[]> points)
    {
        const float step = 0.25f;
        var parts = new List<List<float[]>>();
        List<float[]>? part = null;
        for (int i = 0; i < points.Count; i++)
        {
            var to = new Vector2(points[i][0], points[i][1]);
            var from = i == 0 ? to : new Vector2(points[i - 1][0], points[i - 1][1]);
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(from, to) / step));
            var last = from;
            for (int k = i == 0 ? steps : 1; k <= steps; k++)
            {
                var at = k == steps ? to : Vector2.Lerp(from, to, (float)k / steps);
                bool inside = Contains((int)MathF.Floor(at.X), (int)MathF.Floor(at.Y));
                if (inside && part is null) parts.Add(part = [[at.X, at.Y]]);
                else if (inside && k == steps) part!.Add([at.X, at.Y]);
                else if (!inside && part is not null)
                {
                    if (part[^1][0] != last.X || part[^1][1] != last.Y) part.Add([last.X, last.Y]);
                    part = null;
                }
                last = at;
            }
        }
        return parts;
    }

    /// <summary>Whether all of a road's line lies in the region, so nothing of it is cut off.</summary>
    internal bool HoldsLine(IReadOnlyList<float[]> points) => points.Count == 0 || Clip(points) is [var part]
        && part[0][0] == points[0][0] && part[0][1] == points[0][1] && part[^1][0] == points[^1][0] && part[^1][1] == points[^1][1];

    /// <summary>Notes something the stage would have taken down, for <see cref="Stayed"/>.</summary>
    internal void Stay(GeneratorStage stage, object item)
    {
        if (!_stayed.TryGetValue(stage, out var items)) _stayed[stage] = items = new(ReferenceEqualityComparer.Instance);
        items.Add(item);
    }

    internal void Stay(PlacedPoiGroup group) => _groupsStayed.Add(group);

    internal void Stay(PlacedBridge bridge) => _bridgesStayed.Add(bridge);

    internal void Stay(PlacedTunnel tunnel) => _tunnelsStayed.Add(tunnel);

    /// <summary>What <paramref name="stage"/> noted, or nothing.</summary>
    internal int StayedOf(GeneratorStage stage) => _stayed.GetValueOrDefault(stage)?.Count ?? 0;

    private int RoadsOfPois => _stayed.GetValueOrDefault(GeneratorStage.Wilderness)?.OfType<WildernessPoi>().Count(p => p.Prefabs.Count == 0) ?? 0;

    // Terrain takes down what the other stages did not place, so its own items are the loose prefabs.
    // The road that stays of a POI that went is a road, not a POI.
    internal KeptItems Stayed => new(StayedOf(GeneratorStage.TownSites), _groupsStayed.Count, StayedOf(GeneratorStage.Features),
        StayedOf(GeneratorStage.Highways) + RoadsOfPois, StayedOf(GeneratorStage.Wilderness) - RoadsOfPois, StayedOf(GeneratorStage.Spawns), _bridgesStayed.Count,
        StayedOf(GeneratorStage.Terrain), _tunnelsStayed.Count);
}
