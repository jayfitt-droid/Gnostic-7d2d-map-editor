using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>What RWG raises on a 256 m tile.</summary>
public enum TerrainType : byte
{
    None,
    Plains,
    Hills,
    Mountains,
}

/// <summary>RWG's five biomes, in its BiomeType order. Biomes it doesn't know (mods) count as forest, as RWG's none does.</summary>
public enum RwgBiome
{
    Forest,
    BurntForest,
    Desert,
    Snow,
    Wasteland,
}

/// <summary>How much of a biome's tiles get plains, hills and mountains; the weights are compared with each other.</summary>
public sealed record TerrainWeights(int Plains = 4, int Hills = 4, int Mountains = 2)
{
    /// <summary>RWG's defaults (WorldBuilder's Plains, Hills, Mountains).</summary>
    public static TerrainWeights Rwg { get; } = new();
}

public sealed record TerrainErosionOptions(bool Enabled = false, float Strength = 0.5f, int Seed = 1);

/// <summary>The terrain stage's settings.</summary>
public sealed class TerrainOptions
{
    /// <summary>Weights for every biome without its own.</summary>
    public TerrainWeights Weights { get; set; } = TerrainWeights.Rwg;

    /// <summary>
    /// A biome's own weights. Wasteland without its own gets no mountains: RWG turns its mountain tiles to plains
    /// after counting them.
    /// </summary>
    public Dictionary<RwgBiome, TerrainWeights> BiomeWeights { get; set; } = [];

    public int Seed { get; set; } = 1;

    /// <summary>Ground height before any stamp (RWG's 35 m).</summary>
    public float BaseHeight { get; set; } = 35;

    /// <summary>North, east, south, west: land or ocean borders, redrawn when the whole map is generated.</summary>
    public EdgeStyle[] Edges { get; set; } = [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land];

    /// <summary>The land's outline. An island, archipelago or peninsula is used instead of <see cref="Edges"/>.</summary>
    public LandShape Shape { get; set; } = new();

    public TerrainErosionOptions Erosion { get; set; } = new();

    public TerrainWeights WeightsFor(RwgBiome biome) =>
        BiomeWeights.TryGetValue(biome, out var own) ? own
        : biome == RwgBiome.Wasteland ? Weights with { Mountains = 0 }
        : Weights;

    public TerrainOptions Clone() => new()
    {
        Weights = Weights,
        BiomeWeights = new(BiomeWeights),
        Seed = Seed,
        BaseHeight = BaseHeight,
        Edges = [.. Edges],
        Shape = Shape.Clone(),
        Erosion = Erosion with { },
    };
}

/// <summary>Biome cells a terrain run painted with its mountains' biome mask, so a re-run can put them back.</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(BiomeMaskRecordJsonConverter))]
public sealed class BiomeMaskRecord
{
    private readonly Dictionary<int, (byte Old, byte Set)> _cells = [];

    public int Count => _cells.Count;
    internal int Width { get; private set; }
    internal int Height { get; private set; }

    public BiomeMaskRecord Clone()
    {
        var copy = new BiomeMaskRecord { Width = Width, Height = Height };
        foreach (var (cell, entry) in _cells) copy._cells[cell] = entry;
        return copy;
    }

    internal void Note(int cell, byte old, byte set)
    {
        if (_cells.TryGetValue(cell, out var had)) _cells[cell] = (had.Old, set);
        else if (old != set) _cells[cell] = (old, set);
    }

    /// <summary>
    /// Puts back the cells inside <paramref name="area"/> (biome cells; null for all) that still hold what the mask set,
    /// so paint added since is kept. Returns the cells put back.
    /// </summary>
    /// <param name="kept">The cells of the Keep areas. They stay, and so do their entries, for a later run without the areas.</param>
    internal List<int> Revert(Grid<byte> indices, GridRect? area, BitArray? kept = null)
    {
        var back = new List<int>();
        foreach (var (cell, (old, set)) in _cells)
        {
            int x = cell % indices.Width, z = cell / indices.Width;
            if (area is { } a && !a.Contains(x, z) || kept?[cell] == true) continue;
            if (indices.Data[cell] == set) indices.Data[cell] = old;
            back.Add(cell);
        }
        foreach (var cell in back) _cells.Remove(cell);
        return back;
    }

    internal void Forget(int cell) => _cells.Remove(cell);

    internal IEnumerable<int> Cells => _cells.Keys;

    internal void SetGridSize(int width, int height) => (Width, Height) = (width, height);

    internal IEnumerable<KeyValuePair<int, (byte Old, byte Set)>> Entries => _cells;

    internal void AddEntry(int cell, byte old, byte set) => _cells[cell] = (old, set);
}

/// <summary>What a terrain run did; <paramref name="BiomesPlanned"/> when it planned the biomes again for the land.</summary>
public sealed record TerrainResult(TerrainType[] Plan, int Stamps, BiomeMaskRecord Mask, bool BiomesPlanned = false);

/// <summary>
/// What a terrain run took down besides the Generate stages' items: prefabs, spawn points, whether any road pixels
/// (<see cref="TerrainStage.TakeDownBuilt"/>), and the Bridge tool's bridges.
/// </summary>
public sealed record BuiltTakenDown(int Prefabs, int Spawns, bool Roads, int Bridges = 0);

/// <summary>
/// RWG's terrain (WorldBuilder.GenerateTerrainTiles, GenerateBaseStamps and GenerateTerrainFromTiles): each 256 m tile
/// is given plains, hills or mountains by the weights, then clusters of the game's stamps raise them, plains in
/// 1024 m blocks, hills in 512 m blocks and mountains per tile. Mountains also spread their biome where their stamp
/// reaches. Not seed-exact with RWG; the same seed and settings give the same terrain here.
/// </summary>
public static class TerrainStage
{
    public const int TileSize = 256;

    /// <summary>Metres the selected area blends into the terrain around it.</summary>
    public const int Feather = 128;

    private static readonly (int X, int Z)[] Directions = [(0, 1), (1, 0), (0, -1), (-1, 0)];

    /// <summary>The selected area in metres, including its blend band and limited to the world.</summary>
    internal static GridRect BlendRegion(GridRect areaMetres, int worldSize) =>
        new GridRect(areaMetres.X0 - Feather, areaMetres.Z0 - Feather, areaMetres.X1 + Feather, areaMetres.Z1 + Feather)
            .Clamp(worldSize, worldSize);

    /// <summary>
    /// The cells a terrain run gives new ground: the whole world, or the selected <paramref name="area"/> (in 256 m
    /// tiles) with its blend band.
    /// </summary>
    public static GridRect RunRegion(GridRect? area, int worldSize)
    {
        if (area is not { } a) return new GridRect(0, 0, worldSize, worldSize);
        int tiles = worldSize / TileSize;
        return BlendRegion(a.Clamp(tiles, tiles).Scale(TileSize), worldSize);
    }

    /// <summary>
    /// Whether anything is built in <paramref name="region"/>: a prefab whose footprint overlaps it, a road pixel or a
    /// spawn point. <see cref="TakeDownBuilt"/> takes these down.
    /// </summary>
    public static bool HasBuilt(World world, PrefabLibrary library, GridRect region) =>
        OtherBuiltPrefabs(world, library).Any(p => Overlaps(PrefabPlacer.Footprint(world, p, library), region))
        || world.Spawns.Any(s => InRegion(world, s, region))
        || world.Roads is { } roads && RoadBlocks(roads, region).Any();

    /// <summary>The same without what stays because of the Keep areas.</summary>
    internal static bool HasBuilt(World world, PrefabLibrary library, GridRect region, KeptRegion? kept) => kept is null ? HasBuilt(world, library, region)
        : PrefabsOn(world, library, region, kept).Prefabs.Count > 0
        || world.Spawns.Any(s => InRegion(world, s, region) && !kept.Contains(world, s))
        || world.Roads is { } roads && RoadBlocks(roads, region).Any(block => Enumerable.Range(block.Z0, block.Z1 - block.Z0).Any(z =>
            kept.Runs(z, block.X0, block.X1).Any(run => !run.Kept && roads.Row(z)[run.X0..run.X1].ContainsAnyExcept((byte)0))));

    private static IEnumerable<PrefabInstance> OtherBuiltPrefabs(World world, PrefabLibrary library)
    {
        var riders = PlacedGroupSites.Riders(world, library);
        return world.Prefabs.Where(p => p.Group is null && !riders.Contains(p));
    }

    /// <summary>
    /// Takes down loose prefabs, roads and spawns in <paramref name="region"/> for new ground, as part of <paramref name="session"/>:
    /// every prefab whose footprint overlaps it with what lies on it (<see cref="PrefabPlacer.Contents"/>, also outside
    /// the region), every spawn point in it and every road pixel in it. Nothing built there
    /// would sit right on the new ground. The Generate stages and the Bridge tool's bridges are taken down first, so this
    /// takes what is left. Placed groups and the prefabs on their members stay.
    /// </summary>
    public static BuiltTakenDown TakeDownBuilt(World world, PrefabLibrary library, GridRect region, EditSession session) =>
        TakeDownBuilt(world, library, region, session, null);

    // kept: the Keep areas with what stands in them, which stay.
    internal static BuiltTakenDown TakeDownBuilt(World world, PrefabLibrary library, GridRect region, EditSession session, KeptRegion? kept)
    {
        region = region.Clamp(world.Size, world.Size);
        int prefabs = 0, spawns = 0;
        bool roads = false;
        var (doomed, bounds) = PrefabsOn(world, library, region, kept);
        if (doomed.Count > 0)
        {
            session.TouchList(world.Prefabs, p => p.Clone(), bounds.Clamp(world.Size, world.Size));
            prefabs = world.Prefabs.RemoveAll(doomed.Contains);
        }
        if (kept is not null)
            foreach (var p in PrefabsOn(world, library, region).Prefabs.Where(p => kept.Keeps(p) && !kept.Owns(p))) kept.Stay(GeneratorStage.Terrain, p);
        bool Goes(SpawnPoint s) => InRegion(world, s, region) && kept?.Contains(world, s) != true;
        if (kept is not null)
            foreach (var s in world.Spawns.Where(s => InRegion(world, s, region) && !Goes(s))) kept.Stay(GeneratorStage.Spawns, s);
        if (world.Spawns.Any(Goes))
        {
            session.TouchList(world.Spawns, s => s.Clone(), region);
            spawns = world.Spawns.RemoveAll(Goes);
        }
        if (world.Roads is { } grid)
        {
            // Only the blocks with road pixels are kept for undo (a 16k map's road layer is 256 MiB).
            foreach (var block in RoadBlocks(grid, region).ToList())
            {
                session.Touch(grid, block);
                for (int z = block.Z0; z < block.Z1; z++)
                {
                    if (kept is null)
                    {
                        grid.Row(z)[block.X0..block.X1].Clear();
                        continue;
                    }
                    foreach (var (x0, x1, stays) in kept.Runs(z, block.X0, block.X1))
                    {
                        if (stays || !grid.Row(z)[x0..x1].ContainsAnyExcept((byte)0)) continue;
                        grid.Row(z)[x0..x1].Clear();
                        roads = true;
                    }
                }
                roads |= kept is null;
            }
        }
        return new(prefabs, spawns, roads);
    }

    /// <summary>The prefabs that <see cref="TakeDownBuilt"/> takes down for <paramref name="region"/>, and the box round them.</summary>
    internal static (HashSet<PrefabInstance> Prefabs, GridRect Bounds) PrefabsOn(World world, PrefabLibrary library, GridRect region, KeptRegion? kept = null)
    {
        var doomed = new HashSet<PrefabInstance>(ReferenceEqualityComparer.Instance);
        var bounds = GridRect.Empty;
        var reaching = new List<PrefabInstance>();
        var loose = OtherBuiltPrefabs(world, library).ToHashSet();
        if (kept is not null) loose.RemoveWhere(kept.Keeps);
        foreach (var p in loose)
        {
            var r = PrefabPlacer.Footprint(world, p, library);
            if (!Overlaps(r, region)) continue;
            doomed.Add(p);
            bounds = bounds.Union(r);
            if (r.X0 < region.X0 || r.Z0 < region.Z0 || r.X1 > region.X1 || r.Z1 > region.Z1) reaching.Add(p);
        }
        // What lies on a prefab that reaches out of the region goes with it, as Delete takes it; what lies on one
        // wholly inside is inside too.
        foreach (var p in reaching)
            foreach (var on in PrefabPlacer.Contents(world, library, p))
                if (loose.Contains(on) && doomed.Add(on)) bounds = bounds.Union(PrefabPlacer.Footprint(world, on, library));
        return (doomed, bounds);
    }

    /// <summary>The parts of <paramref name="region"/>, in undo-sized blocks, that hold a road pixel.</summary>
    private static IEnumerable<GridRect> RoadBlocks(Grid<byte> roads, GridRect region)
    {
        region = region.Clamp(roads.Width, roads.Height);
        const int block = EditSession.TileSize;
        for (int z0 = region.Z0 / block * block; z0 < region.Z1; z0 += block)
            for (int x0 = region.X0 / block * block; x0 < region.X1; x0 += block)
            {
                var rect = new GridRect(Math.Max(x0, region.X0), Math.Max(z0, region.Z0),
                    Math.Min(x0 + block, region.X1), Math.Min(z0 + block, region.Z1));
                bool any = false;
                for (int z = rect.Z0; z < rect.Z1 && !any; z++)
                    any = roads.Row(z)[rect.X0..rect.X1].ContainsAnyExcept((byte)0);
                if (any) yield return rect;
            }
    }

    private static bool Overlaps(GridRect a, GridRect b) => a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;

    private static bool InRegion(World world, SpawnPoint s, GridRect region) =>
        region.Contains(world.WorldToGrid((int)MathF.Floor(s.X)), world.WorldToGrid((int)MathF.Floor(s.Z)));

    /// <summary>
    /// Generates the terrain into <paramref name="world"/> as part of <paramref name="session"/>.
    /// </summary>
    /// <param name="area">Tiles to generate (in 256 m tiles); null for the whole map, which also resets the ground and redraws the edges.</param>
    /// <param name="previousMask">The last run's mountain mask. Layout mode reverts it, and height mode drops its records in the run region.</param>
    /// <param name="replanBiomes">
    /// A biome layout to plan again, fitted to the land shape, before the terrain (whole-map runs only). It replaces the
    /// biome map, hand painting included.
    /// </param>
    /// <param name="biomesByHeight">Use one terrain mix and leave biome painting to the height bands.</param>
    /// <param name="oneBiome">Colour to fill the biome map with on a whole-map run.</param>
    public static TerrainResult Run(World world, TerrainOptions options, StampLibrary stamps, RwgMixer mixer,
        GridRect? area, BiomeMaskRecord? previousMask, EditSession session,
        IProgress<double>? progress = null, CancellationToken cancel = default, BiomeLayoutSettings? replanBiomes = null,
        bool biomesByHeight = false, uint? oneBiome = null, TerrainBiomeMode biomeMode = TerrainBiomeMode.CurrentLayout,
        byte seaLevel = StampOp.DefaultWaterLevel, int groundOffset = 0, PrefabLibrary? prefabs = null,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null) =>
        Run(world, options, stamps, mixer, area, previousMask, session, progress, cancel, replanBiomes,
            biomesByHeight, oneBiome, biomeMode, seaLevel, groundOffset, prefabs, storedPrefabs, null);

    internal static TerrainResult Run(World world, TerrainOptions options, StampLibrary stamps, RwgMixer mixer,
        GridRect? area, BiomeMaskRecord? previousMask, EditSession session,
        IProgress<double>? progress, CancellationToken cancel, BiomeLayoutSettings? replanBiomes,
        bool biomesByHeight, uint? oneBiome, TerrainBiomeMode biomeMode, byte seaLevel, int groundOffset, PrefabLibrary? prefabs,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs, GroupGroundEdit? alreadyLifted, Action? beforeGroups = null,
        KeptRegion? kept = null, LiftedTails? tails = null)
    {
        cancel.ThrowIfCancellationRequested();
        int tiles = world.Size / TileSize;
        var selected = (area ?? new GridRect(0, 0, tiles, tiles)).Clamp(tiles, tiles);
        if (selected.IsEmpty) throw new ArgumentException("The area holds no whole 256 m tile.", nameof(area));

        var biomes = world.Biomes ?? throw new EditRefusedException("The world has no biome map. Paint biomes first.");
        var biomeGrid = biomes.Indices;
        int cell = world.Size / biomeGrid.Width;
        var areaMetres = selected.Scale(TileSize);
        GridRect? biomeArea = area is null ? null
            : new GridRect(areaMetres.X0 / cell, areaMetres.Z0 / cell, areaMetres.X1 / cell, areaMetres.Z1 / cell);

        var region = area is null ? new GridRect(0, 0, world.Size, world.Size)
            : BlendRegion(areaMetres, world.Size);
        var library = prefabs ?? PrefabLibrary.Empty;
        var groupGround = alreadyLifted ?? GroupGroundEdit.Find(world, library, changed: [region]);
        if (alreadyLifted is null) groupGround.Lift(session, []);
        var land = LandShapes.Build(world.Size, options.Shape);
        bool biomesPlanned = false;
        // A copy, so a run that fails leaves the caller's record as it was.
        var mask = previousMask?.Clone() ?? new BiomeMaskRecord();
        mask.SetGridSize(biomeGrid.Width, biomeGrid.Height);
        var keptBiomes = kept?.BiomeCells(biomeGrid);
        if (biomesByHeight)
        {
            // Height bands replace mountain biome paint. Put back an older run's mountain paint first, so cells the
            // bands skip (under the sea, under towns, or outside the bands that are on) don't keep a stale colour.
            session.Touch(biomeGrid, new GridRect(0, 0, biomeGrid.Width, biomeGrid.Height), cell);
            mask.Revert(biomeGrid, area is null ? null : BiomeHeightStage.CellsIn(biomeGrid, cell, region), keptBiomes);
        }
        else
        {
            // Put back the last layout-mode run's mountain biome so reruns don't spread it.
            session.Touch(biomeGrid, new GridRect(0, 0, biomeGrid.Width, biomeGrid.Height), cell);
            mask.Revert(biomeGrid, biomeArea, keptBiomes);
            if (area is null && (replanBiomes is not null || oneBiome.HasValue))
            {
                var planToPaint = replanBiomes is null ? null : TerrainBiomeStage.PlanFor(replanBiomes, biomeMode, options.Shape.Kind);
                TerrainBiomeStage.Paint(world, session, planToPaint, oneBiome, replanBiomes?.Seed ?? 0,
                    stamps, land, keptBiomes, cancel: cancel);
                biomesPlanned = true;
            }
        }
        cancel.ThrowIfCancellationRequested();

        // Forest stamp rules with one shared mix. The default tuple has the forest biome.
        var tileBiome = biomesByHeight ? new (RwgBiome Biome, byte Index)[tiles * tiles] : TileBiomes(biomes, tiles);
        var rand = new Random(options.Seed);

        // Tiles that are mostly sea get no terrain, so nothing rises out of the water.
        bool[]? sea = null;
        if (land is not null)
        {
            var share = land.TileLand(TileSize);
            sea = new bool[tiles * tiles];
            for (int z = 0; z < tiles; z++)
                for (int x = 0; x < tiles; x++)
                    sea[x + z * tiles] = share[x, z] < 0.5f;
        }

        var plan = Plan(tiles, tileBiome, options, selected, rand, sea, biomesByHeight);
        cancel.ThrowIfCancellationRequested();

        // Every stamp, in RWG's order: all plains, then hills, then mountains.
        var draws = new List<(StampImage Stamp, StampPlacement At, TerrainRule Rule, byte BiomeIndex)>();
        foreach (var (type, block) in new[] { (TerrainType.Plains, 4), (TerrainType.Hills, 2), (TerrainType.Mountains, 1) })
            AddClusters(draws, type, block, tiles, plan, selected, tileBiome, stamps, mixer, rand);

        cancel.ThrowIfCancellationRequested();
        var edge = kept is null ? null : new KeptEdge(world, kept, region, session);
        session.Touch(world.Height, region);
        cancel.ThrowIfCancellationRequested();

        Grid<ushort> target;
        if (area is null)
        {
            target = world.Height;
            ushort baseRaw = TerrainBrush.ToRaw(options.BaseHeight + groundOffset);
            Array.Fill(target.Data, baseRaw);
            cancel.ThrowIfCancellationRequested();
            ClearWater(world.Water ??= new Grid<byte>(world.Size, world.Size), session);
            cancel.ThrowIfCancellationRequested();
            // A land shape decides the edges itself.
            if (land is null) NewWorldGenerator.AddBorders(world, options.Edges, stamps, new Random(options.Seed + 1), session, seaLevel, groundOffset);
        }
        else
        {
            target = new Grid<ushort>(region.X1 - region.X0, region.Z1 - region.Z0);
            Array.Fill(target.Data, TerrainBrush.ToRaw(options.BaseHeight + groundOffset));
        }

        cancel.ThrowIfCancellationRequested();
        // Bin stamps into cache-sized tiles so each tile is composited in exact order in one Parallel.For,
        // keeping pixels hot in L1/L2 cache instead of thrashing RAM across thousands of full-stamp passes.
        ushort floor = TerrainBrush.ToRaw(Math.Max(2, 2 + groundOffset));
        const int tileBlock = 128;
        int bxCount = (target.Width + tileBlock - 1) / tileBlock;
        int bzCount = (target.Height + tileBlock - 1) / tileBlock;
        int totalBlocks = bxCount * bzCount;
        var prepared = new StampOp.PreparedStamp[draws.Count];
        var reaches = new GridRect[draws.Count];
        var bins = new List<int>[totalBlocks];
        for (int i = 0; i < draws.Count; i++)
        {
            var (stamp, at, _, _) = draws[i];
            var local = area is null ? at : at with { X = at.X - region.X0, Z = at.Z - region.Z0 };
            // Only absolute stamps carry the ground offset. Additive stamps contribute a height difference.
            if (!local.Additive) local = local with { HeightOffset = local.HeightOffset + groundOffset };
            prepared[i] = new StampOp.PreparedStamp(stamp, local);
            var reach = StampOp.Reach(local, target.Width, target.Height);
            reaches[i] = reach;
            if (reach.IsEmpty) continue;
            int bz0 = reach.Z0 / tileBlock, bz1 = (reach.Z1 - 1) / tileBlock;
            int bx0 = reach.X0 / tileBlock, bx1 = (reach.X1 - 1) / tileBlock;
            for (int bz = bz0; bz <= bz1; bz++)
                for (int bx = bx0; bx <= bx1; bx++)
                    (bins[bx + bz * bxCount] ??= []).Add(i);
        }

        int doneBlocks = 0;
        double progressScale = options.Erosion.Enabled ? 0.5 : 1.0;
        Parallel.For(0, totalBlocks, new ParallelOptions { CancellationToken = cancel }, bi =>
        {
            int bx = bi % bxCount, bz = bi / bxCount;
            var tileRect = new GridRect(bx * tileBlock, bz * tileBlock,
                Math.Min((bx + 1) * tileBlock, target.Width), Math.Min((bz + 1) * tileBlock, target.Height));
            if (bins[bi] is { } list)
            {
                for (int k = 0; k < list.Count; k++)
                {
                    int idx = list[k];
                    var r = reaches[idx];
                    var clip = new GridRect(Math.Max(tileRect.X0, r.X0), Math.Max(tileRect.Z0, r.Z0),
                        Math.Min(tileRect.X1, r.X1), Math.Min(tileRect.Z1, r.Z1));
                    if (!clip.IsEmpty) StampOp.DrawClipped(target, null, in prepared[idx], clip);
                }
            }
            // RWG keeps the ground at least 2 m up (AdjustHeights).
            if (area is null)
            {
                for (int z = tileRect.Z0; z < tileRect.Z1; z++)
                {
                    var row = target.Row(z).Slice(tileRect.X0, tileRect.X1 - tileRect.X0);
                    for (int x = 0; x < row.Length; x++)
                        if (row[x] < floor) row[x] = floor;
                }
            }
            if (progress is not null)
            {
                int done = Interlocked.Increment(ref doneBlocks);
                if ((done & 63) == 0 || done == totalBlocks)
                    progress.Report((double)done / totalBlocks * progressScale);
            }
        });

        if (!biomesByHeight)
        {
            for (int i = 0; i < draws.Count; i++)
            {
                cancel.ThrowIfCancellationRequested();
                var (stamp, at, rule, biomeIndex) = draws[i];
                if (rule.UseBiomeMask)
                    PaintBiomeMask(biomeGrid, cell, stamp, at, rule.BiomeMaskMin, biomeIndex, biomeArea, mask, keptBiomes);
            }
        }

        cancel.ThrowIfCancellationRequested();
        if (area is null)
        {
            if (land is not null) LandShapes.Press(target, land, region, cancel: cancel, groundOffset: groundOffset);
            cancel.ThrowIfCancellationRequested();
            StampOp.FinalizeWater(world.Height, world.Water!, region, cancel);
            cancel.ThrowIfCancellationRequested();
            if (land is not null) LandShapes.FillSea(world.Height, world.Water!, land, region, session, cancel, seaLevel);
        }
        else
        {
            if (land is not null) LandShapes.Press(target, land, region, region.X0, region.Z0, cancel, groundOffset);
            cancel.ThrowIfCancellationRequested();
            Blend(world.Height, target, region, areaMetres, floor, cancel);
            cancel.ThrowIfCancellationRequested();
            if (world.Water is null && land is not null) world.Water = new Grid<byte>(world.Size, world.Size);
            if (world.Water is { } water)
            {
                session.Touch(water, region);
                cancel.ThrowIfCancellationRequested();
                StampOp.FinalizeWater(world.Height, water, region, cancel);
                cancel.ThrowIfCancellationRequested();
                if (land is not null) LandShapes.FillSea(world.Height, water, land, region, cancel, seaLevel);
            }
        }
        if (groundOffset != seaLevel - StampOp.DefaultWaterLevel && world.Water is { } seaWater
            && (land is not null || options.Edges.Contains(EdgeStyle.Water)))
            LandShapes.SpreadSea(world.Height, seaWater, region, seaLevel, session, cancel);
        edge?.Blend(keepsWater: area is not null, cancel);
        if (options.Erosion.Enabled)
        {
            var erosion = new ErosionSettings(Math.Max((float)ErosionSettings.MinimumPassStrength, options.Erosion.Strength),
                options.Erosion.Seed, SeaLevel: seaLevel);
            // The groups are lifted here, so the ground between their parts is not level yet. It must erode too:
            // it is the ground that comes back when the group is removed.
            Erosion.Run(world, prefabs ?? PrefabLibrary.Empty, erosion, session, -1, region,
                area is null ? 0 : Feather, progress is null ? null : new TerrainProgress(progress), cancel, storedPrefabs,
                groupSites: false, kept);
            progress?.Report(1);
        }
        cancel.ThrowIfCancellationRequested();
        edge?.JoinWater(seaLevel, tails, cancel);
        beforeGroups?.Invoke();
        groupGround.LevelAgain(session, terrain: region, cancel: cancel, stored: storedPrefabs);
        return new TerrainResult(plan, draws.Count, mask, biomesPlanned);
    }

    private sealed class TerrainProgress(IProgress<double> progress) : IProgress<double>
    {
        public void Report(double value) => progress.Report(0.5 + 0.5 * value);
    }

    /// <summary>Paints a generated biome layout onto the existing ground.</summary>
    public static bool PlanBiomes(World world, BiomeLayoutSettings layout, LandShape shape, StampLibrary stamps, EditSession session)
    {
        if (world.Biomes is null || layout.Shares.All(s => s.Weight <= 0)) return false;
        TerrainBiomeStage.Paint(world, session, layout.ToPlan(), null, layout.Seed, stamps, LandShapes.Build(world.Size, shape));
        return true;
    }

    /// <summary>Clears all water, keeping only the wet 64 m blocks for undo (a dry 16k map would otherwise keep 256 MiB).</summary>
    private static void ClearWater(Grid<byte> water, EditSession session)
    {
        if (!water.Data.AsSpan().ContainsAnyExcept((byte)0)) return;
        const int block = EditSession.TileSize;
        for (int z0 = 0; z0 < water.Height; z0 += block)
            for (int x0 = 0; x0 < water.Width; x0 += block)
            {
                var rect = new GridRect(x0, z0, Math.Min(x0 + block, water.Width), Math.Min(z0 + block, water.Height));
                bool wet = false;
                for (int z = rect.Z0; z < rect.Z1 && !wet; z++)
                    wet = water.Row(z)[rect.X0..rect.X1].ContainsAnyExcept((byte)0);
                if (!wet) continue;
                session.Touch(water, rect);
                for (int z = rect.Z0; z < rect.Z1; z++) water.Row(z)[rect.X0..rect.X1].Clear();
            }
    }

    /// <summary>The RWG biome and biome-map palette index of each 256 m tile: the colour most of its cells hold.</summary>
    internal static (RwgBiome Biome, byte Index)[] TileBiomes(World world, int tiles)
        => TileBiomes(world.Biomes!, tiles);

    private static (RwgBiome Biome, byte Index)[] TileBiomes(IndexedLayer biomes, int tiles)
    {
        var grid = biomes.Indices;
        var palette = biomes.Palette;
        int cellsPerTile = Math.Max(1, grid.Width / tiles);
        var result = new (RwgBiome, byte)[tiles * tiles];
        Parallel.For(0, tiles, tz =>
        {
            Span<int> counts = stackalloc int[256];
            int zStart = tz * cellsPerTile;
            int zEnd = Math.Min(grid.Height, (tz + 1) * cellsPerTile);
            for (int tx = 0; tx < tiles; tx++)
            {
                counts.Clear();
                int xStart = tx * cellsPerTile;
                int xEnd = Math.Min(grid.Width, (tx + 1) * cellsPerTile);
                for (int z = zStart; z < zEnd; z++)
                {
                    var row = grid.Row(z);
                    for (int x = xStart; x < xEnd; x++)
                        counts[row[x]]++;
                }
                int best = 0;
                for (int i = 1; i < 256; i++) if (counts[i] > counts[best]) best = i;
                uint colour = best < palette.Count ? palette[best] : BiomeLayout.ForestColor;
                result[tx + tz * tiles] = (ToRwg(colour), (byte)best);
            }
        });
        return result;
    }

    public static RwgBiome ToRwg(uint colour) => colour switch
    {
        BiomeLayout.BurntColor => RwgBiome.BurntForest,
        BiomeLayout.DesertColor => RwgBiome.Desert,
        BiomeLayout.SnowColor => RwgBiome.Snow,
        BiomeLayout.WastelandColor => RwgBiome.Wasteland,
        _ => RwgBiome.Forest,
    };

    /// <summary>RWG's name for a biome, as used in rwgmixer classes and stamp names.</summary>
    public static string RwgName(RwgBiome biome) => biome switch
    {
        RwgBiome.BurntForest => "burntForest",
        RwgBiome.Desert => "desert",
        RwgBiome.Snow => "snow",
        RwgBiome.Wasteland => "wasteland",
        _ => "forest",
    };

    private static string RwgName(TerrainType type) => type switch
    {
        TerrainType.Hills => "hills",
        TerrainType.Mountains => "mountains",
        _ => "plains",
    };

    /// <summary>
    /// Gives each selected tile a type (GenerateTerrainTiles): per biome, the tiles are split by the weights, then
    /// taken in random order; hills fill aligned 2×2 blocks, and a mountain carries on into a free neighbour 80% of the
    /// time.
    /// </summary>
    /// <param name="sea">Tiles left without terrain because they are sea (x + z * tiles); null for none.</param>
    internal static TerrainType[] Plan(int tiles, (RwgBiome Biome, byte Index)[] tileBiome, TerrainOptions options,
        GridRect selected, Random rand, bool[]? sea = null, bool useWholeMapWeights = false)
    {
        var plan = new TerrainType[tiles * tiles];
        bool Free(int x, int z) => selected.Contains(x, z) && (sea is null || !sea[x + z * tiles]);

        foreach (var biome in Enum.GetValues<RwgBiome>())
        {
            var positions = new List<(int X, int Z)>();
            for (int x = 0; x < tiles; x++)
                for (int z = 0; z < tiles; z++)
                    if (tileBiome[x + z * tiles].Biome == biome && Free(x, z)) positions.Add((x, z));
            if (positions.Count == 0) continue;

            var w = useWholeMapWeights ? options.Weights : options.WeightsFor(biome);
            int pw = Math.Max(0, w.Plains), hw = Math.Max(0, w.Hills), mw = Math.Max(0, w.Mountains);
            float total = pw + hw + mw;
            if (total == 0)
            {
                pw = 1;
                total = 1;
            }
            int plains = (int)MathF.Floor(pw / total * positions.Count);
            int hills = (int)MathF.Floor(hw / total * positions.Count);
            int mountains = (int)MathF.Floor(mw / total * positions.Count);
            while (positions.Count > plains + hills + mountains)
            {
                int pick = rand.Next(3);
                if (pick == 0) { if (pw > 0) plains++; else pick++; }
                if (pick == 1) { if (hw > 0) hills++; else pick++; }
                if (pick == 2 && mw > 0) mountains++;
            }

            int index = rand.Next(positions.Count);
            while (positions.Count > 0)
            {
                var (x, z) = positions[index];
                positions.RemoveAt(index);
                index = rand.Next(positions.Count);
                if (plan[x + z * tiles] != TerrainType.None) continue;

                if (hills > 0)
                {
                    // RWG sets the whole aligned block, even tiles of another biome; unselected tiles are kept.
                    if (hills >= 2)
                    {
                        int bx = x & ~1, bz = z & ~1;
                        for (int dz = 0; dz < 2; dz++)
                            for (int dx = 0; dx < 2; dx++)
                                if (bx + dx < tiles && bz + dz < tiles && Free(bx + dx, bz + dz))
                                    plan[bx + dx + (bz + dz) * tiles] = TerrainType.Hills;
                    }
                    else plan[x + z * tiles] = TerrainType.Plains; // RWG leaves a lone last hill tile bare; plains is closest.
                    hills -= 4;
                }
                else if (mountains > 0)
                {
                    mountains--;
                    plan[x + z * tiles] = TerrainType.Mountains;
                    if (mountains > 0 && rand.NextDouble() < 0.8)
                    {
                        int dir = rand.Next(4);
                        for (int i = 0; i < 4; i++)
                        {
                            dir = (dir + 1) & 3;
                            var next = (x + Directions[dir].X, z + Directions[dir].Z);
                            int found = positions.IndexOf(next);
                            if (found >= 0 && plan[next.Item1 + next.Item2 * tiles] == TerrainType.None)
                            {
                                index = found;
                                break;
                            }
                        }
                    }
                }
                else plan[x + z * tiles] = TerrainType.Plains;
            }
        }
        return plan;
    }

    /// <summary>
    /// One cluster of stamps per block of <paramref name="block"/>² tiles holding a tile of <paramref name="type"/>
    /// (GenerateTerrainFromTiles). The first stamp sits in the block's middle; the rest sit the cluster radius away in
    /// a random direction, at 45% strength and additive.
    /// </summary>
    private static void AddClusters(List<(StampImage, StampPlacement, TerrainRule, byte)> draws, TerrainType type, int block,
        int tiles, TerrainType[] plan, GridRect selected, (RwgBiome Biome, byte Index)[] tileBiome, StampLibrary stamps, RwgMixer mixer, Random rand)
    {
        string typeName = RwgName(type);
        for (int x = 0; x < tiles; x += block)
            for (int z = 0; z < tiles; z += block)
            {
                bool any = false;
                for (int dz = 0; dz < block && !any; dz++)
                    for (int dx = 0; dx < block && !any; dx++)
                        any = x + dx < tiles && z + dz < tiles && selected.Contains(x + dx, z + dz) && plan[x + dx + (z + dz) * tiles] == type;
                if (!any) continue;

                var (biome, biomeIndex) = tileBiome[x + z * tiles];
                string biomeName = RwgName(biome);
                var rule = mixer.TerrainRule(biomeName, typeName);
                var names = stamps.WithPrefix($"{biomeName}_{typeName}");
                if (names.Count == 0) names = stamps.WithPrefix(typeName);
                if (names.Count == 0) continue;

                float scaleMin = rule.Scale.Min * 0.5f * block, scaleMax = rule.Scale.Max * 0.5f * block;
                float radius = rule.ClusterRadius * TileSize * block;
                float cx = x * TileSize + block * TileSize / 2f, cz = z * TileSize + block * TileSize / 2f;
                float offset = 0, strength = rule.ClusterStrength;
                bool additive = false;
                for (int i = 0; i < rule.ClusterCount; i++)
                {
                    var stamp = stamps.Get(names[rand.Next(names.Count)]);
                    double a = rand.NextDouble() * Math.PI * 2;
                    float px = cx + MathF.Round((float)Math.Cos(a) * offset), pz = cz + MathF.Round((float)Math.Sin(a) * offset);
                    float scale = scaleMin + (float)rand.NextDouble() * (scaleMax - scaleMin);
                    draws.Add((stamp, new StampPlacement(px, pz, stamp.Size * scale, rand.Next(360), strength, additive), rule, biomeIndex));
                    offset = radius;
                    strength = rule.ClusterStrength * 0.45f;
                    additive = true;
                }
            }
    }

    /// <summary>Paints the stamp's tile biome where the stamp's alpha is above the cut-off (StampManager.DrawBiomeStamp).</summary>
    private static void PaintBiomeMask(Grid<byte> grid, int cell, StampImage stamp, StampPlacement p, float cutoff, byte index,
        GridRect? area, BiomeMaskRecord mask, BitArray? kept)
    {
        var reach = StampOp.Reach(p, grid.Width * cell, grid.Height * cell);
        var cells = new GridRect(reach.X0 / cell, reach.Z0 / cell, (reach.X1 + cell - 1) / cell, (reach.Z1 + cell - 1) / cell)
            .Clamp(grid.Width, grid.Height);
        if (area is { } a) cells = new GridRect(Math.Max(cells.X0, a.X0), Math.Max(cells.Z0, a.Z0), Math.Min(cells.X1, a.X1), Math.Min(cells.Z1, a.Z1));
        if (cells.IsEmpty) return;

        float scale = p.SizeMetres / stamp.Size;
        float angle = -p.RotationDegrees * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        float invScale = 1f / scale;
        float cosInv = cos * invScale, sinInv = sin * invScale;
        float centre = stamp.Size / 2f;
        int stampSize = stamp.Size, stampMax = stampSize - 1;
        float[]? alphaData = stamp.Alpha;
        float alphaConst = stamp.AlphaConst;
        for (int z = cells.Z0; z < cells.Z1; z++)
        {
            float dz = (z + 0.5f) * cell - p.Z;
            float dzSin = dz * sin, dzCos = dz * cos;
            int xStart = cells.X0, xEnd = cells.X1;
            StampOp.ClipLinear(cosInv * cell, dz * sinInv + centre, p.X / cell - 0.5f, stampSize, ref xStart, ref xEnd);
            StampOp.ClipLinear(-sinInv * cell, dz * cosInv + centre, p.X / cell - 0.5f, stampSize, ref xStart, ref xEnd);
            if (xStart >= xEnd) continue;
            int rowOffset = z * grid.Width;
            for (int x = xStart; x < xEnd; x++)
            {
                int i = x + rowOffset;
                if (grid.Data[i] == index) continue;
                float dx = (x + 0.5f) * cell - p.X;
                float sx = (dx * cos + dzSin) / scale + centre;
                float sy = (-dx * sin + dzCos) / scale + centre;
                if (!(sx >= 0 && sx < stampSize && sy >= 0 && sy < stampSize)) continue;
                float alpha;
                if (alphaData is null) alpha = alphaConst;
                else
                {
                    int x0 = (int)sx, y0 = (int)sy;
                    int x1 = x0 < stampMax ? x0 + 1 : stampMax;
                    int y1 = y0 < stampMax ? y0 + 1 : stampMax;
                    float fx = sx - x0, fy = sy - y0;
                    int r0 = y0 * stampSize, r1 = y1 * stampSize;
                    float a00 = alphaData[r0 + x0], a10 = alphaData[r0 + x1];
                    float a01 = alphaData[r1 + x0], a11 = alphaData[r1 + x1];
                    float top = a00 + (a10 - a00) * fx, bottom = a01 + (a11 - a01) * fx;
                    alpha = top + (bottom - top) * fy;
                }
                if (alpha <= cutoff || kept?[i] == true) continue;
                mask.Note(i, grid.Data[i], index);
                grid.Data[i] = index;
            }
        }
    }

    /// <summary>
    /// Writes an area's new terrain into the world: fully inside the area, fading to the old ground over
    /// <see cref="Feather"/> metres around it.
    /// </summary>
    private static void Blend(Grid<ushort> height, Grid<ushort> scratch, GridRect region, GridRect area, ushort floor,
        CancellationToken cancel = default)
    {
        Parallel.For(region.Z0, region.Z1, new ParallelOptions { CancellationToken = cancel }, z =>
        {
            var row = height.Row(z);
            var src = scratch.Row(z - region.Z0);
            int dz = z < area.Z0 ? area.Z0 - z : z >= area.Z1 ? z - area.Z1 + 1 : 0;
            for (int x = region.X0; x < region.X1; x++)
            {
                int dx = x < area.X0 ? area.X0 - x : x >= area.X1 ? x - area.X1 + 1 : 0;
                float d = MathF.Sqrt(dx * dx + dz * dz) / Feather;
                if (d >= 1) continue;
                float t = 1 - d;
                t = t * t * (3 - 2 * t);
                float h = Math.Max(src[x - region.X0], floor);
                row[x] = (ushort)MathF.Round(row[x] + (h - row[x]) * t);
            }
        });
    }
}
