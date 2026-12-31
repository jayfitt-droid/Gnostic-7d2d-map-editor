using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>RWG's terrain features, in the order it places them.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<FeatureKind>))]
public enum FeatureKind
{
    Lake,
    River,
    Canyon,
    Crater,
}

/// <summary>How many of one feature to place, and the scale range of its stamps (rwgmixer's, before RWG's 1.4×).</summary>
public sealed class FeatureRow
{
    public FeatureKind Kind { get; set; }
    public int Count { get; set; }
    public float ScaleMin { get; set; } = 0.5f;
    public float ScaleMax { get; set; } = 1.5f;

    public FeatureRow Clone() => (FeatureRow)MemberwiseClone();
}

/// <summary>The features stage's settings.</summary>
public sealed class FeatureOptions
{
    public int Seed { get; set; } = 1;

    /// <summary>One row per kind; empty means rwgmixer's defaults for the world's size.</summary>
    public List<FeatureRow> Rows { get; set; } = [];

    /// <summary>Lakes hold water according to their rim height, so they may sit on mountain tiles too.</summary>
    public bool MountainLakes { get; set; }

    /// <summary>Each river is a chain of river stamps running downhill until it reaches water or the map edge, or ends in a lake.</summary>
    public bool LongRivers { get; set; }

    /// <summary>The most river stamps in one long river.</summary>
    public int RiverSegments { get; set; } = 8;

    public FeatureOptions Clone() => new()
    {
        Seed = Seed,
        Rows = [.. Rows.Select(r => r.Clone())],
        MountainLakes = MountainLakes,
        LongRivers = LongRivers,
        RiverSegments = RiverSegments,
    };
}

/// <summary>
/// One feature stamp pressed into the world: enough to take it out again exactly. Its record lists can be long, and clones
/// share them (the undo history, a save in the background). So a change replaces a list, and never edits it or its rows in place.
/// </summary>
public sealed class Feature
{
    public FeatureKind Kind { get; set; }
    public string Stamp { get; set; } = "";
    public float X { get; set; }
    public float Z { get; set; }
    public float Size { get; set; }
    public float Rotation { get; set; }

    /// <summary>The ground the stamp is pressed relative to: it lowers the ground as RWG's would lower this height.</summary>
    public float BaseHeight { get; set; } = 35;

    /// <summary>The water surface it fills to; 0 for a dry feature.</summary>
    public byte WaterLevel { get; set; }

    /// <summary>Placed by hand: running the stage again keeps it.</summary>
    [JsonPropertyName("Pinned")]
    public bool ByHand { get; set; }

    /// <summary>Whether it is in the world now (a terrain re-run takes features out; features placed by hand come back on the next run).</summary>
    public bool Drawn { get; set; }

    /// <summary>The long river this stamp belongs to (its segments and end lake share the number); 0 for none.</summary>
    public int Chain { get; set; }

    /// <summary>The 150 m cells it holds, as [cx, cz].</summary>
    public IReadOnlyList<int[]> Cells { get; set; } = [];

    /// <summary>The water cells it filled, as runs [z, x0, x1) of one row each.</summary>
    public IReadOnlyList<int[]> Water { get; set; } = [];

    /// <summary>
    /// Height adjustments as [x, z, raw amount]: clipping at the terrain floor, ground kept up under a road or POI, and negative
    /// long-river channel cuts. A cell can have several.
    /// </summary>
    public IReadOnlyList<int[]> Clipped { get; set; } = [];

    /// <summary>Placed group cells spared when this stamp was drawn, as row runs [z, x0, x1).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int[]>? SparedGround { get; set; }

    /// <summary>
    /// Set while a feature placed by hand is out of the world: what keeps the prefabs on it level, as [x, z, raw amount] added
    /// to the ground without the feature. It goes back before the feature is drawn again (#820).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<int[]>? Held { get; set; }

    /// <summary>A copy that shares the record lists.</summary>
    public Feature Clone() => new()
    {
        Kind = Kind,
        Stamp = Stamp,
        X = X,
        Z = Z,
        Size = Size,
        Rotation = Rotation,
        BaseHeight = BaseHeight,
        WaterLevel = WaterLevel,
        ByHand = ByHand,
        Drawn = Drawn,
        Chain = Chain,
        Cells = Cells,
        Water = Water,
        Clipped = Clipped,
        SparedGround = SparedGround,
        Held = Held,
    };

    public StampPlacement Placement => new(X, Z, Size, Rotation, 1, Additive: true, HeightOffset: -BaseHeight);

    internal bool Holds(IReadOnlySet<(int Cx, int Cz)> cells) => Cells.Any(c => cells.Contains((c[0], c[1])));

    /// <summary>Where the stamp can reach, in world metres.</summary>
    public GridRect Reach(int worldSize) => StampOp.Reach(Placement, worldSize, worldSize);
}

/// <summary>What a features run did.</summary>
public sealed record FeatureResult(List<Feature> Added, List<string> Shortfalls, int Removed)
{
    /// <summary>The features placed by hand that go on waiting because a tunnel is in their place. A long river counts as one.</summary>
    public int WaitingForTunnels { get; init; }
}

/// <summary>Which 150 m cells a feature may use, RWG's StreetTile flags for generateTerrainFeature.</summary>
internal sealed class FeatureCells
{
    private readonly byte[] _flags;
    private const byte Blocked = 1, Taken = 2, Mountain = 4, Sea = 8;

    public int Width { get; }

    private FeatureCells(int width, byte[] flags)
    {
        Width = width;
        _flags = flags;
    }

    public bool Inside(int cx, int cz) => (uint)cx < (uint)Width && (uint)cz < (uint)Width;

    /// <summary>
    /// Towns (planned or built) and cells holding prefabs are blocked, as RWG's township, district and Used flags; the
    /// terrain plan's mountain tiles can't start a feature; cells of features already there are taken.
    /// </summary>
    /// <param name="kept">The Keep areas. The cells they reach into are blocked.</param>
    /// <param name="tunnels">The tunnels. The cells that their buffers reach into are blocked.</param>
    public static FeatureCells Build(World world, PrefabLibrary library, IEnumerable<TownSite> sites, TerrainType[]? terrainPlan,
        IEnumerable<Feature> standing, KeptRegion? kept = null, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        int width = world.Size / FeatureStage.Cell;
        var flags = new byte[width * width];
        void Set(int cx, int cz, byte flag)
        {
            if ((uint)cx < (uint)width && (uint)cz < (uint)width) flags[cx + cz * width] |= flag;
        }

        foreach (var site in sites)
            foreach (var (cx, cz) in site.AllCells) Set(cx, cz, Blocked);
        foreach (var p in world.Prefabs)
        {
            var f = PrefabPlacer.Footprint(world, p, library);
            for (int cz = Math.Max(0, f.Z0 / FeatureStage.Cell); cz <= Math.Min(width - 1, (f.Z1 - 1) / FeatureStage.Cell); cz++)
                for (int cx = Math.Max(0, f.X0 / FeatureStage.Cell); cx <= Math.Min(width - 1, (f.X1 - 1) / FeatureStage.Cell); cx++)
                    Set(cx, cz, Blocked);
        }
        foreach (var area in PlacedGroupSites.Read(world, library).Areas)
            for (int cx = area.X0 / FeatureStage.Cell; cx <= (area.X1 - 1) / FeatureStage.Cell; cx++)
                Set(cx, area.Z0 / FeatureStage.Cell, Blocked);
        foreach (var (cx, cz) in TownCells.Touched(TunnelBuffer.AreasOf(tunnels))) Set(cx, cz, Blocked);
        foreach (var feature in standing)
            foreach (var c in feature.Cells) Set(c[0], c[1], Taken);
        if (kept is not null)
            for (int i = 0; i < flags.Length; i++)
                if (kept.Overlaps(new GridRect(i % width, i / width, i % width + 1, i / width + 1).Scale(FeatureStage.Cell))) flags[i] |= Blocked;

        int tiles = world.Size / TerrainStage.TileSize;
        if (terrainPlan is not null && terrainPlan.Length == tiles * tiles)
            for (int cz = 0; cz < width; cz++)
                for (int cx = 0; cx < width; cx++)
                {
                    // A street tile's terrain type is the 256 m tile under its centre (StreetTile.TerrainType).
                    int tx = Math.Min((cx * FeatureStage.Cell + FeatureStage.Cell / 2) / TerrainStage.TileSize, tiles - 1);
                    int tz = Math.Min((cz * FeatureStage.Cell + FeatureStage.Cell / 2) / TerrainStage.TileSize, tiles - 1);
                    var type = terrainPlan[tx + tz * tiles];
                    if (type == TerrainType.Mountains) flags[cx + cz * width] |= Mountain;
                    // A land shape's sea tiles get no terrain; no feature starts out in that sea.
                    else if (type == TerrainType.None && IsWet(world, cx, cz)) flags[cx + cz * width] |= Sea;
                }
        return new FeatureCells(width, flags);
    }

    private static bool IsWet(World world, int cx, int cz)
    {
        int x = Math.Min(cx * FeatureStage.Cell + FeatureStage.Cell / 2, world.Size - 1);
        int z = Math.Min(cz * FeatureStage.Cell + FeatureStage.Cell / 2, world.Size - 1);
        return WetGround.At(world, x, z);
    }

    /// <summary>
    /// A cell a feature may be centred on: free, not out at sea, not a mountain (unless allowed), and with all four neighbours
    /// (RWG's GetNeighborCount() &gt; 3 keeps features off the edge row).
    /// </summary>
    public bool CanStart(int cx, int cz, bool allowMountain) =>
        cx > 0 && cz > 0 && cx < Width - 1 && cz < Width - 1
        && (_flags[cx + cz * Width] & (Blocked | Taken | Sea)) == 0
        && (allowMountain || (_flags[cx + cz * Width] & Mountain) == 0);

    /// <summary>The cells a footprint covers, or null if any is off the map, blocked or taken (other than by <paramref name="own"/>).</summary>
    public List<int[]>? Footprint(float x, float z, float half, HashSet<int>? own = null)
    {
        int cx0 = (int)MathF.Floor((x - half) / FeatureStage.Cell), cx1 = (int)MathF.Floor((x + half - 1) / FeatureStage.Cell);
        int cz0 = (int)MathF.Floor((z - half) / FeatureStage.Cell), cz1 = (int)MathF.Floor((z + half - 1) / FeatureStage.Cell);
        if (cx0 < 0 || cz0 < 0 || cx1 >= Width || cz1 >= Width) return null;
        var cells = new List<int[]>((cx1 - cx0 + 1) * (cz1 - cz0 + 1));
        for (int cz = cz0; cz <= cz1; cz++)
            for (int cx = cx0; cx <= cx1; cx++)
            {
                int i = cx + cz * Width;
                byte f = _flags[i];
                if ((f & Blocked) != 0) return null;
                if ((f & Taken) != 0 && own?.Contains(i) != true) return null;
                cells.Add([cx, cz]);
            }
        return cells;
    }

    /// <summary>The given cells, or null if any is off the map, blocked or taken (other than by <paramref name="own"/>).</summary>
    public List<int[]>? Free(IEnumerable<(int Cx, int Cz)> wanted, HashSet<int>? own = null)
    {
        var cells = new List<int[]>();
        foreach (var (cx, cz) in wanted)
        {
            if (!Inside(cx, cz)) return null;
            byte f = _flags[cx + cz * Width];
            if ((f & Blocked) != 0 || (f & Taken) != 0 && own?.Contains(cx + cz * Width) != true) return null;
            cells.Add([cx, cz]);
        }
        return cells;
    }

    public void Take(IEnumerable<int[]> cells, HashSet<int>? own = null)
    {
        foreach (var c in cells)
        {
            if (!Inside(c[0], c[1])) continue;
            _flags[c[0] + c[1] * Width] |= Taken;
            own?.Add(c[0] + c[1] * Width);
        }
    }
}

/// <summary>
/// RWG's terrain features (WorldBuilder.GenerateTerrainLast and generateTerrainFeature): lakes, rivers, canyons and
/// craters on random free 150 m cells. Unlike RWG, which draws them under the terrain stamps, they are pressed into the
/// finished ground: each lowers the ground by what its stamp would take off RWG's flat base, so hand edits stay and it
/// works on any world. Lakes and rivers fill with water; a canyon or crater that touches water fills too.
/// </summary>
public static class FeatureStage
{
    public const int Cell = TownSiteStage.Cell;

    /// <summary>RWG multiplies every feature's scale by this (generateTerrainFeature).</summary>
    public const float ScaleFactor = 1.4f;

    public static readonly FeatureKind[] Order = [FeatureKind.Lake, FeatureKind.River, FeatureKind.Canyon, FeatureKind.Crater];

    /// <summary>The stamp names RWG picks from (any stamp starting with this).</summary>
    public static string StampPrefix(FeatureKind kind) => kind switch
    {
        FeatureKind.River => "river",
        FeatureKind.Canyon => "canyon",
        FeatureKind.Crater => "crater",
        _ => "lake",
    };

    public static string Plural(FeatureKind kind) => StampPrefix(kind) + "s";

    /// <summary>rwgmixer's count and scale for each kind at the world's size.</summary>
    public static List<FeatureRow> DefaultRows(RwgMixer mixer) =>
    [
        .. Order.Select(kind =>
        {
            var (scale, counts) = mixer.FeatureRule(Plural(kind));
            return new FeatureRow { Kind = kind, Count = counts.Default, ScaleMin = scale.Min, ScaleMax = scale.Max };
        }),
    ];

    /// <summary>The rows to use: the options' own, with any kind they leave out taken from rwgmixer.</summary>
    public static List<FeatureRow> RowsFor(FeatureOptions options, RwgMixer mixer)
    {
        var defaults = DefaultRows(mixer);
        return [.. defaults.Select(d => options.Rows.FirstOrDefault(r => r.Kind == d.Kind) ?? d)];
    }

    /// <summary>
    /// Takes out the features the last run placed (features placed by hand stay), then places and presses in new ones as part of
    /// <paramref name="session"/>. <paramref name="features"/> is updated in place, and is part of the undo step.
    /// </summary>
    public static FeatureResult Run(World world, FeatureOptions options, List<Feature> features, StampLibrary stamps, RwgMixer mixer,
        PrefabLibrary library, IEnumerable<TownSite> sites, TerrainType[]? terrainPlan, float baseHeight, EditSession session,
        IProgress<double>? progress = null, CancellationToken cancel = default,
        int groundOffset = 0) =>
        Run(world, options, features, stamps, mixer, library, sites, terrainPlan, baseHeight, session, progress, cancel, groundOffset, null);

    internal static FeatureResult Run(World world, FeatureOptions options, List<Feature> features, StampLibrary stamps, RwgMixer mixer,
        PrefabLibrary library, IEnumerable<TownSite> sites, TerrainType[]? terrainPlan, float baseHeight, EditSession session,
        IProgress<double>? progress, CancellationToken cancel, int groundOffset, GroupGroundEdit? alreadyLifted, GeneratorSettings? stages = null,
        KeptRegion? region = null, TunnelHold? hold = null, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        bool Kept(Feature f) => region?.Keeps(f) == true || hold?.Holds(f) == true;
        foreach (var f in features.Where(f => f.Drawn && !f.ByHand && Kept(f)))
            if (region?.Keeps(f) == true) region.Stay(GeneratorStage.Features, f);
            else hold!.Stay(f);
        var all = new GridRect(0, 0, world.Size, world.Size);
        session.TouchList(features, f => f.Clone(), all);

        // Out with the last run's features; features placed by hand stay where they are.
        var gone = features.Where(f => !f.ByHand && f.Drawn && !Kept(f)).ToList();
        var groups = alreadyLifted ?? GroupGroundEdit.Find(world, library, changed: gone.Select(f => f.Reach(world.Size)));
        if (alreadyLifted is null) groups.Lift(session, []);
        // The organic towns stand during this stage: their ground records follow (#952).
        TakeOut(world, gone, stamps, session, groups.StandingSites, library, stages);
        int removed = gone.Count;
        features.RemoveAll(f => !f.ByHand && !Kept(f));

        // Features placed by hand that a terrain run took out come back too. The ground held level for prefabs on them goes back
        // first: placing features and their water levels depend on the ground. One that would reach a group, a Keep area or a tunnel goes on waiting.
        var sitesOnGround = PlacedGroupSites.Read(world, library);
        var chains = features.Where(f => !f.Drawn).GroupBy(f => f.Chain == 0 ? -features.IndexOf(f) - 1 : f.Chain)
            .Where(chain => !chain.Any(f => sitesOnGround.Overlaps(f.Reach(world.Size)) || Kept(f) || !IsClear(region, world.Size, f, stamps, 0)))
            .ToList();
        int waiting = chains.RemoveAll(chain => chain.Any(f => ReachesTunnel(tunnels, world.Size, f, stamps)));
        var back = chains.SelectMany(chain => chain).ToList();
        if (back.Any(f => f.Held is not null)) groups = groups.LiftMore(session, back.Select(f => f.Reach(world.Size)));
        GridRect[] backReaches = [.. back.Select(f => f.Reach(world.Size))];
        Action holdAgain = () => { };
        FeatureGround.Follow(world, stages, backReaches, session, () => holdAgain = FeatureGround.GiveBack(world, library, back, session));

        var cells = FeatureCells.Build(world, library, sites, terrainPlan, features, region, tunnels);
        var added = new List<Feature>();
        var shortfalls = new List<string>();
        int nextChain = features.Count == 0 ? 1 : features.Max(f => f.Chain) + 1;

        foreach (var row in RowsFor(options, mixer))
        {
            cancel.ThrowIfCancellationRequested();
            var names = stamps.WithPrefix(StampPrefix(row.Kind));
            if (row.Count <= 0) continue;
            if (names.Count == 0)
            {
                shortfalls.Add($"No {StampPrefix(row.Kind)} stamps in the game's Data/Stamps.");
                continue;
            }
            // Each kind has its own random stream, as RWG seeds each feature by its name, so changing one count leaves
            // the other kinds where they were.
            var rand = new Random(unchecked(options.Seed * 397 ^ ((int)row.Kind + 1) * 7919));
            // Those of the last run that stay count, a long river with its end lake as one river.
            int placed = features.Where(f => f.Drawn && !f.ByHand && Kept(f) && (f.Chain == 0 ? f.Kind : FeatureKind.River) == row.Kind)
                .DistinctBy(TunnelHold.KeyOf).Count();
            for (int i = placed; i < row.Count; i++)
            {
                List<Feature>? made = row.Kind == FeatureKind.River && options.LongRivers
                    ? PlaceRiver(world, cells, stamps, names, row, options, baseHeight, rand, nextChain, null, region, tunnels)
                    : PlaceOne(world, cells, stamps, names, row, options, baseHeight, rand, added, LakeLevel(groundOffset), region) is { } one ? [one] : null;
                if (made is null) continue;
                if (made.Any(f => f.Chain != 0)) nextChain++;
                added.AddRange(made);
                placed++;
            }
            if (placed < row.Count) shortfalls.Add($"Placed {placed} of {row.Count} {Plural(row.Kind)}.");
        }

        // The features that come back fill to the new ground's level.
        foreach (var f in back.Where(f => f.Chain == 0))
            f.WaterLevel = WaterLevelFor(world, f, stamps.Get(f.Stamp), options, f.BaseHeight, features.Where(e => e.Drawn), LakeLevel(groundOffset));
        foreach (var chain in back.Where(f => f.Chain != 0).GroupBy(f => f.Chain))
            ChainLevels(world, chain, stamps);
        var toDraw = back.Concat(added).ToList();
        groups = groups.LiftMore(session, toDraw.Select(f => f.Reach(world.Size)));
        FeatureGround.PressIn(world, stages, null, toDraw, FloorFor(groundOffset), session,
            () => Draw(world, toDraw, stamps, session, progress, cancel, groundOffset, library));
        FeatureGround.Follow(world, stages, backReaches, session, holdAgain);
        groups.LevelAgain(session, cancel: cancel);
        features.AddRange(added);
        return new FeatureResult(added, shortfalls, removed) { WaitingForTunnels = waiting };
    }

    /// <summary>
    /// Places one feature by hand at (<paramref name="x"/>, <paramref name="z"/>) and presses it in. With long
    /// rivers on, a river runs downhill from there. It is refused on a placed POI group and at one of the
    /// <paramref name="tunnels"/> (#1102); apart from that, hand placement may go anywhere.
    /// <paramref name="stages"/> and <paramref name="bridges"/> hold what may stand on the feature's ground or on the
    /// ground of a placed POI group: their ground records follow the ground.
    /// </summary>
    public static List<Feature> PlaceByHand(World world, FeatureKind kind, float x, float z, FeatureOptions options, List<Feature> features,
        StampLibrary stamps, RwgMixer mixer, PrefabLibrary library, IEnumerable<TownSite> sites, TerrainType[]? terrainPlan, float baseHeight,
        int seed, EditSession session, int groundOffset = 0, GeneratorSettings? stages = null, List<PlacedBridge>? bridges = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        var names = stamps.WithPrefix(StampPrefix(kind));
        if (names.Count == 0) throw new EditRefusedException($"No {StampPrefix(kind)} stamps in the game's Data/Stamps. Check the game folder.");
        var row = RowsFor(options, mixer).First(r => r.Kind == kind);
        var rand = new Random(seed);

        List<Feature> made;
        if (kind == FeatureKind.River && options.LongRivers)
        {
            var cells = FeatureCells.Build(world, library, sites, terrainPlan, features);
            int chain = features.Count == 0 ? 1 : features.Max(f => f.Chain) + 1;
            made = PlaceRiver(world, cells, stamps, names, row, options, baseHeight, rand, chain, (x, z)) ?? [];
        }
        else
        {
            var stamp = stamps.Get(names[rand.Next(names.Count)]);
            var f = Make(kind, stamp, x, z, RandomScale(row, rand), rand.Next(360), baseHeight);
            f.Cells = CoveredCells(world.Size, x, z, Half(f));
            f.WaterLevel = WaterLevelFor(world, f, stamp, options, baseHeight, [], LakeLevel(groundOffset));
            made = [f];
        }
        // A tunnel's pieces take their cells, so a long river that starts on one comes back empty.
        if (made.Any(f => ReachesTunnel(tunnels, world.Size, f, stamps))
            || made.Count == 0 && TunnelBuffer.Contains(TunnelBuffer.AreasOf(tunnels), (int)x, (int)z))
            throw new EditRefusedException(LocalizedText.Shared.Get("Tunnel_NearFeature"));
        var groupSites = PlacedGroupSites.Read(world, library);
        if (made.Count == 0) return made;
        if (made.Any(f => groupSites.Overlaps(f.Reach(world.Size))))
            throw new EditRefusedException("The feature would overlap a placed POI group. Place it somewhere else, or move the group.");

        session.TouchList(features, f => f.Clone(), new GridRect(0, 0, world.Size, world.Size));
        foreach (var f in made) f.ByHand = true;
        var groups = GroupGroundEdit.Find(world, library, changed: made.Select(f => f.Reach(world.Size)));
        groups.Lift(session, GroupGroundEdit.AllLayers(world, library, stages, bridges));
        FeatureGround.PressIn(world, stages, bridges, made, FloorFor(groundOffset), session,
            () => Draw(world, made, stamps, session, null, default, groundOffset, library));
        groups.LevelAgain(session);
        features.AddRange(made);
        return made;
    }

    /// <summary>Takes features out of the world and the list; a long river goes as a whole.</summary>
    public static void Remove(World world, List<Feature> features, IEnumerable<Feature> which, StampLibrary stamps, EditSession session,
        PrefabLibrary? library = null) => Remove(world, features, WithChains(features, which), stamps, session, library ?? PrefabLibrary.Empty, null);

    internal static List<Feature> WithChains(List<Feature> features, IEnumerable<Feature> which)
    {
        var selected = which.ToHashSet();
        var chains = selected.Where(f => f.Chain != 0).Select(f => f.Chain).ToHashSet();
        return features.Where(f => selected.Contains(f) || f.Chain != 0 && chains.Contains(f.Chain)).ToList();
    }

    /// <param name="stages">The generated roads and POIs that stay in the world: their ground records follow the ground.</param>
    /// <param name="bridges">The tool bridges that stay in the world, for the same reason.</param>
    internal static void Remove(World world, List<Feature> features, List<Feature> gone, StampLibrary stamps,
        EditSession session, PrefabLibrary library, PlacedGroupSites? sites,
        GeneratorSettings? stages = null, List<PlacedBridge>? bridges = null)
    {
        if (gone.Count == 0) return;
        session.TouchList(features, f => f.Clone(), new GridRect(0, 0, world.Size, world.Size));
        var drawn = gone.Where(f => f.Drawn).ToList();
        if (sites is null) TakeOut(world, drawn, stamps, session, library);
        else TakeOut(world, drawn, stamps, session, sites, library, stages, bridges);
        features.RemoveAll(gone.Contains);
    }

    /// <summary>
    /// Drops the features placed by hand that wait to be drawn again and hold one of <paramref name="cells"/>, where a town
    /// was built: drawn again, they would dig up its ground (#953). A long river goes as a whole. The ground stays as it is,
    /// also what they hold level for prefabs. Returns how many stamps were in the way.
    /// </summary>
    internal static int DropWaiting(List<Feature> features, IReadOnlySet<(int Cx, int Cz)> cells, EditSession session)
    {
        var inTheWay = features.Where(f => !f.Drawn && f.Holds(cells)).ToList();
        if (inTheWay.Count == 0) return 0;
        session.TouchList(features, f => f.Clone(), GridRect.Empty);
        var gone = WithChains(features, inTheWay);
        features.RemoveAll(gone.Contains);
        return inTheWay.Count;
    }

    /// <summary>
    /// The same for a town drawn with the Town tool in <paramref name="box"/>. Its outskirts have the whole box, as later
    /// stages see it. Features that are drawn stay: the town was planned on their ground.
    /// </summary>
    public static int DropWaiting(List<Feature> features, TownPlan town, GridRect box, EditSession session) =>
        DropWaiting(features, TownCells.Touched(town.Tiles.Select(t => t.Cells).Concat(town.Outskirts is null ? [] : [box])), session);

    /// <summary>
    /// Takes out every drawn feature reaching <paramref name="area"/> (world metres; null for all), for a terrain run.
    /// Features placed by hand stay in the list, ready to draw again; the rest are dropped. The prefabs on them keep their level
    /// ground. Returns how many came out.
    /// </summary>
    public static int TakeDown(World world, List<Feature> features, GridRect? area, StampLibrary stamps, EditSession session, PrefabLibrary? library = null)
    {
        library ??= PrefabLibrary.Empty;
        var hit = UnderArea(world, features, area);
        var heldOut = HeldUnderArea(world, features, area, hit);
        var groups = GroupGroundEdit.Find(world, library, changed: hit.Concat(heldOut).Select(f => f.Reach(world.Size)));
        groups.Lift(session, []);
        int count = TakeDown(world, features, hit, heldOut, stamps, session, library, groups.StandingSites, out var hold);
        hold();
        groups.LevelAgain(session);
        return count;
    }

    internal static List<Feature> UnderArea(World world, List<Feature> features, GridRect? area)
    {
        var hit = features.Where(f => f.Drawn && (area is not { } a || Overlaps(f.Reach(world.Size), a))).ToHashSet();
        // A long river comes out whole, so none of it is left half drawn.
        var chains = hit.Where(f => f.Chain != 0).Select(f => f.Chain).ToHashSet();
        return features.Where(f => f.Drawn && (hit.Contains(f) || f.Chain != 0 && chains.Contains(f.Chain))).ToList();
    }

    /// <summary>
    /// The features that are out already, with ground held level for prefabs, and reach <paramref name="area"/>. Overlapping
    /// features share what is held, so those that overlap one of these or of <paramref name="hit"/> come along.
    /// </summary>
    internal static List<Feature> HeldUnderArea(World world, List<Feature> features, GridRect? area, List<Feature> hit)
    {
        var left = features.Where(f => !f.Drawn && f.Held is not null).ToList();
        List<GridRect> reaches = [.. hit.Select(f => f.Reach(world.Size)), area ?? new GridRect(0, 0, world.Size, world.Size)];
        var found = new HashSet<Feature>();
        for (int i = 0; i < reaches.Count; i++)
            foreach (var f in left.Where(f => !found.Contains(f) && Overlaps(f.Reach(world.Size), reaches[i])).ToList())
            {
                found.Add(f);
                reaches.Add(f.Reach(world.Size));
            }
        return left.Where(found.Contains).ToList();
    }

    /// <summary>
    /// Takes out <paramref name="hit"/>, and puts back the ground that <paramref name="heldOut"/>, out already, hold for prefabs.
    /// All the ground comes back, so new terrain can go on it. After that, <paramref name="hold"/> must run: it gives the
    /// prefabs that still stand on the features their level ground again. The ground records of the organic towns in
    /// <paramref name="stages"/> follow both.
    /// </summary>
    internal static int TakeDown(World world, List<Feature> features, List<Feature> hit, List<Feature> heldOut, StampLibrary stamps,
        EditSession session, PrefabLibrary library, PlacedGroupSites sites, out Action hold, GeneratorSettings? stages = null)
    {
        hold = () => { };
        if (hit.Count == 0 && heldOut.Count == 0) return 0;
        session.TouchList(features, f => f.Clone(), new GridRect(0, 0, world.Size, world.Size));
        foreach (var f in hit.Concat(heldOut)) session.Touch(world.Height, f.Reach(world.Size));
        var parts = hit
            .Select(f => (f, (Action)(() => Uncarve(world.Height, f, stamps.Get(f.Stamp), sites))))
            .Concat(heldOut.Select(f => (f, (Action)(() => FeatureGround.GiveBack(world, f, sites)))));
        GridRect[] reaches = [.. hit.Concat(heldOut).Select(f => f.Reach(world.Size))];
        Action holdPrefabs = () => { };
        FeatureGround.Follow(world, stages, reaches, session, () => holdPrefabs = FeatureGround.TakeOut(world, library, [.. parts]));
        hold = () => FeatureGround.Follow(world, stages, reaches, session, holdPrefabs);
        foreach (var f in hit)
        {
            ClearWater(world, f, session, sites);
            f.Drawn = false;
        }
        features.RemoveAll(f => !f.ByHand && !f.Drawn);
        return hit.Count;
    }

    /// <summary>Clears drawn feature records and water after the ground has been replaced, keeping hand placements.</summary>
    public static void Forget(World world, List<Feature> features, EditSession session)
    {
        if (!features.Any(f => f.Drawn || !f.ByHand || f.Held is not null)) return;
        session.TouchList(features, f => f.Clone(), new GridRect(0, 0, world.Size, world.Size));
        foreach (var f in features) f.Held = null;
        foreach (var f in features.Where(f => f.Drawn))
        {
            ClearWater(world, f, session);
            f.Clipped = [];
            f.SparedGround = null;
            f.Drawn = false;
        }
        features.RemoveAll(f => !f.ByHand);
    }

    private static bool Overlaps(GridRect a, GridRect b) => a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;

    private static float RandomScale(FeatureRow row, Random rand)
    {
        float min = Math.Min(row.ScaleMin, row.ScaleMax), max = Math.Max(row.ScaleMin, row.ScaleMax);
        return (min + (float)rand.NextDouble() * (max - min)) * ScaleFactor;
    }

    private static Feature Make(FeatureKind kind, StampImage stamp, float x, float z, float scale, float rotation, float baseHeight) => new()
    {
        Kind = kind,
        Stamp = stamp.Name,
        X = x,
        Z = z,
        Size = stamp.Size * scale,
        Rotation = rotation,
        BaseHeight = baseHeight,
    };

    /// <summary>Half the width of the rotated stamp's bounding box.</summary>
    private static float Half(Feature f)
    {
        float a = f.Rotation * MathF.PI / 180f;
        return f.Size / 2 * (MathF.Abs(MathF.Cos(a)) + MathF.Abs(MathF.Sin(a)));
    }

    private static List<int[]> CoveredCells(int worldSize, float x, float z, float half)
    {
        int width = worldSize / Cell;
        var cells = new List<int[]>();
        for (int cz = Math.Max(0, (int)MathF.Floor((z - half) / Cell)); cz <= Math.Min(width - 1, (int)MathF.Floor((z + half - 1) / Cell)); cz++)
            for (int cx = Math.Max(0, (int)MathF.Floor((x - half) / Cell)); cx <= Math.Min(width - 1, (int)MathF.Floor((x + half - 1) / Cell)); cx++)
                cells.Add([cx, cz]);
        return cells;
    }

    /// <summary>
    /// RWG's placement: a random stamp, scale and turn, then the free cells in random order until one has its whole
    /// footprint free. Null if none has.
    /// </summary>
    private static Feature? PlaceOne(World world, FeatureCells cells, StampLibrary stamps, IReadOnlyList<string> names, FeatureRow row,
        FeatureOptions options, float baseHeight, Random rand, IEnumerable<Feature> earlier, byte lakeLevel, KeptRegion? region)
    {
        var stamp = stamps.Get(names[rand.Next(names.Count)]);
        float scale = RandomScale(row, rand);
        int rotation = rand.Next(360);
        bool mountains = row.Kind == FeatureKind.Lake && options.MountainLakes;

        foreach (var (cx, cz) in Shuffled(cells, rand, mountains))
        {
            float x = cx * Cell + Cell / 2f, z = cz * Cell + Cell / 2f;
            var f = Make(row.Kind, stamp, x, z, scale, rotation, baseHeight);
            if (cells.Footprint(x, z, Half(f)) is not { } covered || !IsClear(region, world.Size, f, stamps, StandingGround.TailLength)) continue;
            cells.Take(covered);
            f.Cells = covered;
            f.WaterLevel = WaterLevelFor(world, f, stamp, options, baseHeight, earlier, lakeLevel);
            return f;
        }
        return null;
    }

    /// <summary>
    /// Whether nothing of a feature that isn't drawn yet, with the water it can have and the bank of its channel, comes within
    /// <paramref name="margin"/> metres of the Keep areas.
    /// </summary>
    private static bool IsClear(KeptRegion? region, int worldSize, Feature f, StampLibrary stamps, int margin)
    {
        margin += ChannelBank;
        return region is null || !region.Overlaps(TunnelBuffer.Expand(f.Reach(worldSize), margin))
            || !AreaOf(worldSize, f, stamps, anyWater: true).Any(r => region.Overlaps(TunnelBuffer.Expand(r, margin)));
    }

    /// <summary>Whether a feature that isn't drawn yet would come into the buffer of a tunnel, which is as wide as the bank of its channel.</summary>
    private static bool ReachesTunnel(IReadOnlyList<PlacedTunnel>? tunnels, int worldSize, Feature f, StampLibrary stamps) =>
        tunnels is { Count: > 0 } && TunnelHold.Meets(worldSize, f, stamps, tunnels.Select(TunnelBuffer.Of), anyWater: true);

    private static List<(int, int)> Shuffled(FeatureCells cells, Random rand, bool allowMountain)
    {
        var list = new List<(int, int)>();
        for (int cz = 0; cz < cells.Width; cz++)
            for (int cx = 0; cx < cells.Width; cx++)
                if (cells.CanStart(cx, cz, allowMountain)) list.Add((cx, cz));
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rand.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list;
    }

    /// <summary>
    /// The level lakes and rivers fill to: RWG's 30 m moved by the ground offset. With the ground following the sea
    /// this is the sea level; with the ground kept where it is, lakes stay at the level their ground was made for.
    /// </summary>
    private static byte LakeLevel(int groundOffset) => (byte)Math.Clamp(StampOp.DefaultWaterLevel + groundOffset, 1, 255);

    /// <summary>The lowest ground a feature digs down to.</summary>
    private static ushort FloorFor(int groundOffset) => TerrainBrush.ToRaw(Math.Max(2, 2 + groundOffset));

    /// <summary>
    /// The water a feature fills to. Lakes and rivers: <see cref="LakeLevel"/>, or for mountain lakes as far under their own rim
    /// as RWG's lakes sit under its base. Canyons and craters: only if they touch water already there or placed
    /// earlier in the run, at that water's level.
    /// </summary>
    private static byte WaterLevelFor(World world, Feature f, StampImage stamp, FeatureOptions options, float baseHeight,
        IEnumerable<Feature> earlier, byte lakeLevel)
    {
        switch (f.Kind)
        {
            case FeatureKind.Lake when options.MountainLakes:
                return Level(RimGround(world, f, stamp) - (baseHeight - StampOp.DefaultWaterLevel));
            case FeatureKind.Lake:
            case FeatureKind.River:
                return lakeLevel;
        }

        // RWG checks the stamp's area against the water stamps' areas; here, against water in the world or placed
        // earlier in this run.
        float half = Half(f);
        var box = new GridRect((int)(f.X - half), (int)(f.Z - half), (int)(f.X + half), (int)(f.Z + half)).Clamp(world.Size, world.Size);
        byte level = 0;
        foreach (var e in earlier)
        {
            if (e.WaterLevel == 0) continue;
            float eh = Half(e);
            var eb = new GridRect((int)(e.X - eh), (int)(e.Z - eh), (int)(e.X + eh), (int)(e.Z + eh));
            if (Overlaps(box, eb)) level = Math.Max(level, e.WaterLevel);
        }
        if (world.Water is { } water)
            for (int z = box.Z0; z < box.Z1; z += 4)
            {
                var w = water.Row(z);
                var h = world.Height.Row(z);
                for (int x = box.X0; x < box.X1; x += 4)
                    if (w[x] > level && h[x] / 257f - 0.5f <= w[x]) level = w[x];
            }
        return level;
    }

    private static byte Level(float metres) => (byte)Math.Clamp((int)MathF.Round(metres), 1, 250);

    /// <summary>The lowest ground along the stamp's faint edge, before it is pressed in.</summary>
    private static float RimGround(World world, Feature f, StampImage stamp)
    {
        float min = float.MaxValue;
        ForEachSample(world.Size, f, stamp, 8, (x, z, alpha) =>
        {
            if (alpha is > 0.01f and < 0.1f) min = Math.Min(min, world.Height[x, z] / 257f);
        });
        return min == float.MaxValue ? world.Height[(int)Math.Clamp(f.X, 0, world.Size - 1), (int)Math.Clamp(f.Z, 0, world.Size - 1)] / 257f : min;
    }

    /// <summary>The 150 m cells where the stamp's alpha shows (sampled every 25 m); off-map cells are included, to be refused.</summary>
    private static HashSet<(int, int)> ShapeCells(int worldSize, Feature f, StampImage stamp)
    {
        var cells = new HashSet<(int, int)>();
        var rect = GridRect.AroundCircle(f.X, f.Z, f.Size / 2 * 1.4143f);
        float scale = f.Size / stamp.Size;
        float angle = -f.Rotation * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle), centre = stamp.Size / 2f;
        for (int z = rect.Z0; z < rect.Z1; z += 25)
            for (int x = rect.X0; x < rect.X1; x += 25)
            {
                float dx = x - f.X, dz = z - f.Z;
                if (stamp.SampleAlpha((dx * cos + dz * sin) / scale + centre, (-dx * sin + dz * cos) / scale + centre) <= 0.02f) continue;
                cells.Add(((int)MathF.Floor(x / (float)Cell), (int)MathF.Floor(z / (float)Cell)));
            }
        return cells;
    }

    /// <summary>Calls <paramref name="visit"/> with the stamp's alpha at every <paramref name="step"/>-th cell it reaches.</summary>
    private static void ForEachSample(int worldSize, Feature f, StampImage stamp, int step, Action<int, int, float> visit)
    {
        var rect = f.Reach(worldSize);
        float scale = f.Size / stamp.Size;
        float angle = -f.Rotation * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle), centre = stamp.Size / 2f;
        for (int z = rect.Z0; z < rect.Z1; z += step)
            for (int x = rect.X0; x < rect.X1; x += step)
            {
                float dx = x - f.X, dz = z - f.Z;
                visit(x, z, stamp.SampleAlpha((dx * cos + dz * sin) / scale + centre, (-dx * sin + dz * cos) / scale + centre));
            }
    }

    /// <summary>
    /// Presses features into the world, all the ground first and then all the water, as RWG draws its lower layer
    /// before its water layer, so one feature's ground can't strand another's water.
    /// </summary>
    private static void Draw(World world, List<Feature> features, StampLibrary stamps, EditSession session, IProgress<double>? progress,
        CancellationToken cancel, int groundOffset, PrefabLibrary library)
    {
        var sites = PlacedGroupSites.Read(world, library);
        ushort floor = FloorFor(groundOffset);
        for (int i = 0; i < features.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var f = features[i];
            var stamp = stamps.Get(f.Stamp);
            var reach = f.Reach(world.Size);
            if (sites.Overlaps(reach))
                f.SparedGround = sites.Areas.Where(r => GroupGroundEdit.Overlaps(r, reach))
                    .Select(r => new[] { r.Z0, Math.Max(r.X0, reach.X0), Math.Min(r.X1, reach.X1) }).ToList();
            session.Touch(world.Height, reach);
            f.Clipped = Carve(world.Height, f, stamp, floor, sites);
            progress?.Report((i + 1) / (2.0 * Math.Max(1, features.Count)));
        }
        foreach (var f in features)
        {
            cancel.ThrowIfCancellationRequested();
            if (f.Kind == FeatureKind.River && f.Chain != 0 && f.WaterLevel > 0)
                f.Clipped = [.. f.Clipped, .. CutChannel(world.Height, f, stamps.Get(f.Stamp), floor, sites)];
        }
        for (int i = 0; i < features.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var f = features[i];
            f.Water = f.WaterLevel > 0 ? Fill(world, f, stamps.Get(f.Stamp), session, sites) : [];
            f.Drawn = true;
            progress?.Report(0.5 + (i + 1) / (2.0 * Math.Max(1, features.Count)));
        }
    }

    /// <summary>
    /// Fills the feature's water mask (its alpha for stamps without one, as RWG's DrawWaterStamp) wherever the ground
    /// is at or under its surface and no water is there yet. Returns the cells it filled.
    /// </summary>
    private static List<int[]> Fill(World world, Feature f, StampImage stamp, EditSession session, PlacedGroupSites sites)
    {
        var rect = f.Reach(world.Size);
        if (rect.IsEmpty) return [];
        var water = world.Water ??= new Grid<byte>(world.Size, world.Size);
        session.Touch(water, rect);
        var runs = DryRuns(world, water, f, stamp, sites, above: false);
        foreach (var run in runs) water.Row(run[0])[run[1]..run[2]].Fill(f.WaterLevel);
        return runs;
    }

    /// <summary>
    /// The cells of the feature's water mask that have no water, with the ground <paramref name="above"/> its surface or not,
    /// as runs [z, x0, x1).
    /// </summary>
    private static List<int[]> DryRuns(World world, Grid<byte> water, Feature f, StampImage stamp, PlacedGroupSites sites, bool above)
    {
        var rect = f.Reach(world.Size);
        if (rect.IsEmpty) return [];
        var coordinates = new StampCoordinates(f, stamp);
        byte level = f.WaterLevel;
        var rows = new List<int[]>[rect.Z1 - rect.Z0];

        Parallel.For(rect.Z0, rect.Z1, z =>
        {
            var runs = new List<int[]>();
            var w = water.Row(z);
            var h = world.Height.Row(z);
            float dz = z - f.Z;
            int start = -1;
            for (int x = rect.X0; x <= rect.X1; x++)
            {
                if (x < rect.X1 && (sites.IsEmpty || !sites.Contains(x, z)) && w[x] == 0 && IsAbove(h[x], level) == above
                    && InWaterMask(stamp, coordinates.At(x - f.X, dz)))
                {
                    if (start < 0) start = x;
                }
                else if (start >= 0)
                {
                    runs.Add([z, start, x]);
                    start = -1;
                }
            }
            rows[z - rect.Z0] = runs;
        });
        return [.. rows.SelectMany(r => r)];
    }

    private static bool IsAbove(ushort height, byte level) => height / 257f - 0.5f > level;

    /// <summary>
    /// Call before roads, POIs, tool bridges or organic towns come down, and run the result when all of them are down: it fills the water of
    /// <paramref name="features"/> where a bank stood above it (#825, #952), and takes the water away where it had filled a cut
    /// in ground that is above it again. <paramref name="stages"/> and <paramref name="bridges"/>
    /// hold what may come down. Ground that is under the surface and dry already, or that the feature filled once, was dried by
    /// hand and stays dry, and so does a strip in a lake that was drained. A feature whose stamp isn't in the game folder is left as it is.
    /// </summary>
    internal static Action FillAfterTakeDown(World world, List<Feature> features, GeneratorSettings? stages, List<PlacedBridge>? bridges,
        StampLibrary stamps, EditSession session, PlacedGroupSites sites)
    {
        var banks = BanksIn(world, features, () => FeatureGround.RecordsOf(stages, bridges), stamps, sites);
        if (world.Water is not { } water || banks.Count == 0) return () => { };
        var wet = banks.Select(b => (b.Feature, Runs: WetRuns(b.Feature))).ToList();

        return () =>
        {
            foreach (var (f, runs) in wet)
            {
                var dry = runs.SelectMany(r => Enumerable.Range(r[1], r[2] - r[1]).Where(x => IsAbove(world.Height[x, r[0]], f.WaterLevel)).Select(x => (r[0], x))).ToHashSet();
                if (dry.Count == 0) continue;
                session.TouchList(features, x => x.Clone(), GridRect.Empty);
                session.Touch(water, f.Reach(world.Size));
                foreach (var (z, x) in dry) water[x, z] = 0;
                f.Water = [.. f.Water.SelectMany(r => Split(r, x => !dry.Contains((r[0], x))))];
            }
            // In list order, as they were drawn, so where features overlap the first one fills the cell.
            foreach (var (f, runs) in banks)
            {
                var filled = UnderWaterNow(world, water, features, f, runs);
                if (filled.Count == 0) continue;
                session.TouchList(features, x => x.Clone(), GridRect.Empty);
                session.Touch(water, f.Reach(world.Size));
                foreach (var run in filled) water.Row(run[0])[run[1]..run[2]].Fill(f.WaterLevel);
                f.Water = [.. f.Water, .. filled];
            }
        };

        // The cells the feature filled that are still under its water.
        List<int[]> WetRuns(Feature f) => [.. f.Water.SelectMany(r => Split(r, x =>
            water[x, r[0]] == f.WaterLevel && !IsAbove(world.Height[x, r[0]], f.WaterLevel) && (sites.IsEmpty || !sites.Contains(x, r[0]))))];
    }

    /// <summary>The parts of a run [z, x0, x1) whose cells <paramref name="keep"/> picks.</summary>
    private static IEnumerable<int[]> Split(int[] run, Func<int, bool> keep)
    {
        int start = -1;
        for (int x = run[1]; x <= run[2]; x++)
            if (x < run[2] && keep(x)) start = start < 0 ? x : start;
            else if (start >= 0)
            {
                yield return [run[0], start, x];
                start = -1;
            }
    }

    /// <summary>The features that <paramref name="recordsOf"/> has ground on, with where ground above the surface keeps their water out.</summary>
    private static List<(Feature Feature, List<int[]> Runs)> BanksIn(World world, List<Feature> features, Func<IReadOnlyList<byte[]>> recordsOf,
        StampLibrary stamps, PlacedGroupSites sites)
    {
        var banks = new List<(Feature Feature, List<int[]> Runs)>();
        if (world.Water is not { } water || !features.Any(f => f.Drawn && f.WaterLevel > 0)) return banks;
        var records = recordsOf();
        foreach (var f in features.Where(f => f.Drawn && f.WaterLevel > 0))
        {
            GridRect[] reach = [f.Reach(world.Size)];
            if (!records.Any(r => FeatureGround.IsOn(r, reach)) || stamps.Find(f.Stamp) is not { } stamp) continue;
            var runs = DryRuns(world, water, f, stamp, sites, above: true);
            banks.Add((f, runs));
        }
        return banks;
    }

    /// <summary>The cells of <paramref name="runs"/> that <paramref name="f"/> fills on the ground as it is now, as runs [z, x0, x1).</summary>
    private static List<int[]> UnderWaterNow(World world, Grid<byte> water, List<Feature> features, Feature f, List<int[]> runs)
    {
        var cells = new HashSet<(int Z, int X)>();
        foreach (var run in runs)
        {
            var w = water.Row(run[0]);
            for (int x = run[1]; x < run[2]; x++)
                if (w[x] == 0 && !IsAbove(world.Height[x, run[0]], f.WaterLevel)) cells.Add((run[0], x));
        }
        if (cells.Count == 0) return [];

        // What each feature filled, by row. It has other water now, or none, where it was changed by hand.
        var records = features.Where(x => x.Drawn).SelectMany(x => x.Water.Select(run => (Run: run, x.WaterLevel))).ToLookup(r => r.Run[0]);
        cells.RemoveWhere(c => RecordedAt(c.Z, c.X) is not null);
        DropDrained(cells);

        var filled = new List<int[]>();
        foreach (var (z, x) in cells.Order())
            if (filled.Count > 0 && filled[^1] is var last && last[0] == z && last[2] == x) last[2]++;
            else filled.Add([z, x, x + 1]);
        return filled;

        byte? RecordedAt(int z, int x)
        {
            foreach (var (run, level) in records[z])
                if (x >= run[1] && x < run[2]) return level;
            return null;
        }

        // A strip stays dry when all the features' water around it was drained or set to another level by hand.
        void DropDrained(HashSet<(int Z, int X)> strips)
        {
            var left = new HashSet<(int Z, int X)>(strips);
            foreach (var start in strips.ToArray())
            {
                if (!left.Remove(start)) continue;
                var strip = new List<(int Z, int X)> { start };
                bool changed = false, full = false;
                for (int i = 0; i < strip.Count; i++)
                {
                    var (z, x) = strip[i];
                    foreach (var next in new[] { (Z: z, X: x - 1), (Z: z, X: x + 1), (Z: z - 1, X: x), (Z: z + 1, X: x) })
                        if (left.Remove(next)) strip.Add(next);
                        else if (!strips.Contains(next) && RecordedAt(next.Z, next.X) is { } level)
                        {
                            if (water[next.X, next.Z] == level) full = true;
                            else changed = true;
                        }
                }
                if (changed && !full) strips.ExceptWith(strip);
            }
        }
    }

    /// <summary>Depth of a long river's channel below the water level, in metres.</summary>
    private const int ChannelDepth = 2;

    /// <summary>Distance over which a channel bank blends back to the ground, in metres.</summary>
    private const int ChannelBank = 10;

    /// <summary>Lowers exposed ground in a river's water mask and blends the banks. Records the cuts in raw height units.</summary>
    private static List<int[]> CutChannel(Grid<ushort> height, Feature f, StampImage stamp, ushort floor, PlacedGroupSites sites)
    {
        var rect = f.Reach(height.Width);
        if (rect.IsEmpty) return [];

        int width = rect.X1 - rect.X0, rows = rect.Z1 - rect.Z0;
        var inMask = new bool[width * rows];
        var distances = new float[inMask.Length];
        var coordinates = new StampCoordinates(f, stamp);
        float surface = (f.WaterLevel + 0.5f) * 257f;
        int bed = Math.Max(floor, (int)MathF.Round((f.WaterLevel - ChannelDepth) * 257f));
        bool hasSource = false;
        for (int z = 0; z < rows; z++)
        {
            int worldZ = rect.Z0 + z;
            float dz = worldZ - f.Z;
            var row = height.Row(worldZ);
            for (int x = 0; x < width; x++)
            {
                int i = z * width + x, worldX = rect.X0 + x;
                inMask[i] = InWaterMask(stamp, coordinates.At(worldX - f.X, dz));
                bool source = inMask[i] && row[worldX] > surface;
                distances[i] = source ? 0 : ChannelBank + 1;
                hasSource |= source;
            }
        }
        if (!hasSource) return [];

        // Scan both ways, using the four neighbours already visited in each pass.
        float diagonal = MathF.Sqrt(2);
        Spread(0, 0, rows, width, 1);
        Spread(rows - 1, width - 1, -1, -1, -1);

        var cuts = new List<int[]>();
        for (int z = 0; z < rows; z++)
        {
            int worldZ = rect.Z0 + z;
            var row = height.Row(worldZ);
            for (int x = 0; x < width; x++)
            {
                int i = z * width + x, worldX = rect.X0 + x;
                float d = distances[i];
                if (d > ChannelBank || !sites.IsEmpty && sites.Contains(worldX, worldZ)) continue;

                int h = row[worldX];
                float limit = bed + d / ChannelBank * (h - bed);
                if (!inMask[i]) limit = Math.Max(limit, Math.Min(h, surface));
                // The ground past the stamp's area isn't the stamp's to change, so the cut fades out towards its edge
                // instead of ending in a wall.
                int edge = Math.Min(Math.Min(x, width - 1 - x), Math.Min(z, rows - 1 - z));
                if (edge < ChannelBank && limit < h) limit += (1 - edge / (float)ChannelBank) * (h - limit);
                int newH = Math.Min(h, (int)MathF.Round(limit));
                if (newH == h) continue;
                row[worldX] = (ushort)newH;
                cuts.Add([worldX, worldZ, newH - h]);
            }
        }
        return cuts;

        void Spread(int firstZ, int firstX, int endZ, int endX, int step)
        {
            for (int z = firstZ; z != endZ; z += step)
                for (int x = firstX; x != endX; x += step)
                {
                    int i = z * width + x, previousRow = i - step * width;
                    bool hasPreviousX = x != firstX;
                    float d = distances[i];
                    if (hasPreviousX) d = Math.Min(d, distances[i - step] + 1);
                    if (z != firstZ)
                    {
                        d = Math.Min(d, distances[previousRow] + 1);
                        if (hasPreviousX) d = Math.Min(d, distances[previousRow - step] + diagonal);
                        if (x + step != endX) d = Math.Min(d, distances[previousRow + step] + diagonal);
                    }
                    distances[i] = d;
                }
        }
    }

    private static bool InWaterMask(StampImage stamp, (float X, float Y) p) =>
        (stamp.HasWater ? stamp.SampleWater(p.X, p.Y) : stamp.SampleAlpha(p.X, p.Y)) >= 1e-5f;

    /// <summary>
    /// Lowers the ground by what the stamp takes off RWG's base (its height minus the base, times its alpha), keeping
    /// it above the terrain floor. Returns the cells the floor held up and by how much, so it can be taken out exactly.
    /// </summary>
    private static List<int[]> Carve(Grid<ushort> height, Feature f, StampImage stamp, ushort minHeight, PlacedGroupSites sites)
    {
        var rect = f.Reach(height.Width);
        var clipped = new List<int[]>[Math.Max(0, rect.Z1 - rect.Z0)];
        Walk(height, f, stamp, (z, row, x, delta) =>
        {
            if (!sites.IsEmpty && sites.Contains(x, z)) return;
            int now = row[x], want = now + delta;
            int floor = Math.Min(now, minHeight);
            int set = Math.Clamp(want, floor, ushort.MaxValue);
            row[x] = (ushort)set;
            if (set != want) (clipped[z - rect.Z0] ??= []).Add([x, z, set - want]);
        });
        return [.. clipped.Where(c => c is not null).SelectMany(c => c)];
    }

    /// <summary>Puts back what the stamp and any channel cut took off.</summary>
    private static void Uncarve(Grid<ushort> height, Feature f, StampImage stamp, PlacedGroupSites sites)
    {
        // In the reverse order of the draw, so no step goes under 0: the channel cut first, then the stamp, then the floor.
        foreach (var c in f.Clipped.Where(c => c[2] < 0 && (sites.IsEmpty || !sites.Contains(c[0], c[1])))) height[c[0], c[1]] = (ushort)Math.Clamp(height[c[0], c[1]] - c[2], 0, ushort.MaxValue);
        var spared = f.SparedGround?.ToLookup(r => r[0]);
        Walk(height, f, stamp, (z, row, x, delta) =>
        {
            if (!sites.Contains(x, z) && spared?[z].Any(r => x >= r[1] && x < r[2]) != true)
                row[x] = (ushort)Math.Clamp(row[x] - delta, 0, ushort.MaxValue);
        });
        f.SparedGround = null;
        foreach (var c in f.Clipped.Where(c => c[2] > 0 && (sites.IsEmpty || !sites.Contains(c[0], c[1])))) height[c[0], c[1]] = (ushort)Math.Clamp(height[c[0], c[1]] - c[2], 0, ushort.MaxValue);
        f.Clipped = [];
    }

    private delegate void CellChange(int z, Span<ushort> row, int x, int delta);

    private readonly struct StampCoordinates
    {
        private readonly float _scale, _cos, _sin, _centre;

        public StampCoordinates(Feature f, StampImage stamp)
        {
            _scale = f.Size / stamp.Size;
            float angle = -f.Rotation * MathF.PI / 180f;
            _cos = MathF.Cos(angle);
            _sin = MathF.Sin(angle);
            _centre = stamp.Size / 2f;
        }

        public (float X, float Y) At(float dx, float dz) =>
            ((dx * _cos + dz * _sin) / _scale + _centre, (-dx * _sin + dz * _cos) / _scale + _centre);
    }

    /// <summary>The stamp's ground change at every cell it reaches, in raw height units, row by row on every core.</summary>
    private static void Walk(Grid<ushort> height, Feature f, StampImage stamp, CellChange change)
    {
        var rect = f.Reach(height.Width);
        if (rect.IsEmpty) return;
        var coordinates = new StampCoordinates(f, stamp);
        Parallel.For(rect.Z0, rect.Z1, z =>
        {
            var row = height.Row(z);
            float dz = z - f.Z;
            for (int x = rect.X0; x < rect.X1; x++)
            {
                var (sx, sy) = coordinates.At(x - f.X, dz);
                float alpha = stamp.SampleAlpha(sx, sy);
                if (alpha < 1e-5f) continue;
                int delta = (int)MathF.Round((stamp.SampleHeight(sx, sy) - f.BaseHeight) * alpha * 257f);
                if (delta != 0) change(z, row, x, delta);
            }
        });
    }

    /// <summary>
    /// The ground a drawn feature has, as runs in one row: every cell the stamp or its channel changed, and its water with the
    /// banks in it. Without its stamp in the game folder, everything it can reach.
    /// </summary>
    /// <param name="anyWater">Also the cells that can get water, for a feature that has no water level yet.</param>
    internal static List<GridRect> AreaOf(int worldSize, Feature f, StampLibrary stamps, bool anyWater = false)
    {
        var reach = f.Reach(worldSize);
        if (reach.IsEmpty) return [];
        if (stamps.Find(f.Stamp) is not { } stamp) return [reach];
        var coordinates = new StampCoordinates(f, stamp);
        var rows = new List<GridRect>[reach.Z1 - reach.Z0];
        Parallel.For(reach.Z0, reach.Z1, z =>
        {
            var runs = new List<GridRect>();
            int start = -1;
            for (int x = reach.X0; x <= reach.X1; x++)
                if (x < reach.X1 && Has(coordinates.At(x - f.X, z - f.Z))) start = start < 0 ? x : start;
                else if (start >= 0)
                {
                    runs.Add(new(start, z, x, z + 1));
                    start = -1;
                }
            rows[z - reach.Z0] = runs;
        });
        return [.. rows.SelectMany(r => r), .. f.Clipped.Select(c => new GridRect(c[0], c[1], c[0] + 1, c[1] + 1)),
            .. f.Water.Select(r => new GridRect(r[1], r[0], r[2], r[0] + 1))];

        bool Has((float X, float Y) p)
        {
            float alpha = stamp.SampleAlpha(p.X, p.Y);
            return alpha >= 1e-5f && (int)MathF.Round((stamp.SampleHeight(p.X, p.Y) - f.BaseHeight) * alpha * 257f) != 0
                || (f.WaterLevel > 0 || anyWater) && InWaterMask(stamp, p);
        }
    }

    /// <summary>Takes a drawn feature out: puts back the ground it lowered and clears the water it filled, if still its.</summary>
    private static void TakeOut(World world, List<Feature> features, StampLibrary stamps, EditSession session, PrefabLibrary library)
    {
        if (features.Count == 0) return;
        var groups = GroupGroundEdit.Find(world, library, changed: features.Select(f => f.Reach(world.Size)));
        groups.Lift(session, []);
        TakeOut(world, features, stamps, session, groups.StandingSites, library);
        groups.LevelAgain(session);
    }

    // Loose prefabs that stay keep their level ground, so take out the ones that go before this.
    private static void TakeOut(World world, List<Feature> features, StampLibrary stamps, EditSession session, PlacedGroupSites sites,
        PrefabLibrary library, GeneratorSettings? stages = null, List<PlacedBridge>? bridges = null)
    {
        if (features.Count == 0) return;
        foreach (var f in features) session.Touch(world.Height, f.Reach(world.Size));
        FeatureGround.PutBack(world, library, stages, bridges, [.. features.Select(f => f.Reach(world.Size))], session, () =>
        {
            foreach (var f in features) Uncarve(world.Height, f, stamps.Get(f.Stamp), sites);
        });
        foreach (var f in features) ClearWater(world, f, session, sites);
    }

    private static void ClearWater(World world, Feature f, EditSession session, PlacedGroupSites? sites = null)
    {
        if (world.Water is { } water && f.Water.Count > 0)
        {
            session.Touch(water, f.Reach(world.Size));
            sites ??= PlacedGroupSites.Read(world);
            foreach (var run in f.Water)
            {
                var row = water.Row(run[0]);
                for (int x = run[1]; x < run[2]; x++)
                    if (row[x] == f.WaterLevel && (sites.IsEmpty || !sites.Contains(x, run[0]))) row[x] = 0;
            }
        }
        f.Water = [];
    }

    // ---- Long rivers ----

    private sealed record CachedRiverEnds(((float X, float Y) A, (float X, float Y) B)? Value);

    private static readonly ConditionalWeakTable<StampImage, CachedRiverEnds> Ends = new();

    /// <summary>
    /// Where the river in a stamp leaves its edges, in stamp pixels: the two biggest stretches of the border its
    /// water (or alpha) touches, each moved 32 px in so joined stamps overlap. Null if it doesn't cross the stamp.
    /// </summary>
    internal static ((float X, float Y) A, (float X, float Y) B)? RiverEnds(StampImage stamp) =>
        Ends.GetValue(stamp, static image => new(FindRiverEnds(image))).Value;

    private static ((float X, float Y) A, (float X, float Y) B)? FindRiverEnds(StampImage stamp)
    {
        int s = stamp.Size, band = Math.Max(2, s / 64);
        // Border pixels as a position along the perimeter, so a run round a corner stays one stretch.
        var points = new List<(int T, int X, int Y)>();
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                if (x >= band && y >= band && x < s - band && y < s - band) continue;
                float m = stamp.HasWater ? stamp.SampleWater(x, y) : 0;
                if (m <= 0 && stamp.SampleAlpha(x, y) <= 0.02f) continue;
                int t = y < band ? x : x >= s - band ? s + y : y >= s - band ? 3 * s - x : 4 * s - y;
                points.Add((t, x, y));
            }
        ((float, float), (float, float))? result = null;
        if (points.Count > 0)
        {
            points.Sort((a, b) => a.T.CompareTo(b.T));
            var groups = new List<List<(int T, int X, int Y)>> { new() { points[0] } };
            for (int i = 1; i < points.Count; i++)
            {
                if (points[i].T - points[i - 1].T > 24) groups.Add([]);
                groups[^1].Add(points[i]);
            }
            // The perimeter wraps: a stretch over the start joins the last one.
            if (groups.Count > 1 && points[0].T + 4 * s - points[^1].T <= 24)
            {
                groups[0].AddRange(groups[^1]);
                groups.RemoveAt(groups.Count - 1);
            }
            var two = groups.OrderByDescending(g => g.Count).Take(2).ToList();
            if (two.Count == 2)
            {
                (float, float) End(List<(int T, int X, int Y)> g)
                {
                    float cx = (float)g.Average(p => p.X), cy = (float)g.Average(p => p.Y);
                    float dx = s / 2f - cx, dy = s / 2f - cy, len = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
                    return (cx + dx / len * 32, cy + dy / len * 32);
                }
                result = (End(two[0]), End(two[1]));
            }
        }
        return result;
    }

    /// <summary>How far, in metres, a long river may climb above the lowest ground it has reached.</summary>
    private const float ClimbAllowed = 6;

    /// <summary>Stamp pixel to world metres for a stamp of <paramref name="size"/> metres centred at (x, z), turned clockwise.</summary>
    private static (float X, float Z) ToWorld(StampImage stamp, float x, float z, float size, float rotation, (float X, float Y) px)
    {
        float scale = size / stamp.Size;
        float angle = -rotation * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        float u = (px.X - stamp.Size / 2f) * scale, v = (px.Y - stamp.Size / 2f) * scale;
        return (x + u * cos - v * sin, z + u * sin + v * cos);
    }

    private static float GroundAt(World world, float x, float z)
    {
        int ix = (int)Math.Clamp(x, 0, world.Size - 1), iz = (int)Math.Clamp(z, 0, world.Size - 1);
        float sum = 0;
        int n = 0;
        for (int dz = -30; dz <= 30; dz += 30)
            for (int dx = -30; dx <= 30; dx += 30)
            {
                sum += world.Height[Math.Clamp(ix + dx, 0, world.Size - 1), Math.Clamp(iz + dz, 0, world.Size - 1)] / 257f;
                n++;
            }
        return sum / n;
    }

    private static bool IsWet(World world, float x, float z)
    {
        int ix = (int)Math.Clamp(x, 0, world.Size - 1), iz = (int)Math.Clamp(z, 0, world.Size - 1);
        return WetGround.At(world, ix, iz);
    }

    /// <summary>Sets the water levels from the ground at each river stamp's ends and at the final lake's rim.</summary>
    private static void ChainLevels(World world, IEnumerable<Feature> chain, StampLibrary stamps)
    {
        // Until a stamp gives a level (one whose ends can't be found doesn't), a stamp keeps its saved level.
        byte? level = null;
        foreach (var f in chain)
        {
            var stamp = stamps.Get(f.Stamp);
            float offset = f.BaseHeight - StampOp.DefaultWaterLevel;
            if (f.Kind == FeatureKind.Lake)
                level = Math.Min(level ?? byte.MaxValue, Level(RimGround(world, f, stamp) - offset));
            else if (RiverEnds(stamp) is { } ends)
            {
                var a = ToWorld(stamp, f.X, f.Z, f.Size, f.Rotation, ends.A);
                var b = ToWorld(stamp, f.X, f.Z, f.Size, f.Rotation, ends.B);
                float ground = Math.Min(GroundAt(world, a.X, a.Z), GroundAt(world, b.X, b.Z));
                level = Math.Min(level ?? byte.MaxValue, Level(ground - offset));
            }
            f.WaterLevel = level ?? f.WaterLevel;
        }
    }

    /// <summary>
    /// A long river: river stamps joined end to end, each turned to run as far downhill as it can (and never turning
    /// back more than 75°), until one reaches water or the map's edge row, it can't go down any more, or it has
    /// <see cref="FeatureOptions.RiverSegments"/> stamps. One that ends dry ends in a lake. The water steps down with
    /// the ground, each stamp's at most as high as the one above it. Null if not even one stamp fits.
    /// </summary>
    private static List<Feature>? PlaceRiver(World world, FeatureCells cells, StampLibrary stamps, IReadOnlyList<string> names, FeatureRow row,
        FeatureOptions options, float baseHeight, Random rand, int chain, (float X, float Z)? from, KeptRegion? region = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        float offset = baseHeight - StampOp.DefaultWaterLevel;
        // Rivers start on high ground: random free cells from the highest quarter.
        List<(int, int)> starts;
        if (from is { } f0) starts = [((int)(f0.X / Cell), (int)(f0.Z / Cell))];
        else
        {
            var free = Shuffled(cells, rand, false);
            var heights = free.Select(c => GroundAt(world, c.Item1 * Cell + Cell / 2f, c.Item2 * Cell + Cell / 2f)).ToList();
            float high = heights.Count == 0 ? 0 : heights.Order().ElementAt(heights.Count * 3 / 4);
            starts = [.. free.Where((c, i) => heights[i] >= high).Take(40)];
        }
        foreach (var (scx, scz) in starts)
        {
            var own = new HashSet<int>();
            var segments = new List<Feature>();
            float px = from?.X ?? scx * Cell + Cell / 2f, pz = from?.Z ?? scz * Cell + Cell / 2f;
            float? heading = null;
            byte level = Level(GroundAt(world, px, pz) - offset);
            float lowest = GroundAt(world, px, pz);
            bool reached = false;

            for (int k = 0; k < Math.Max(1, options.RiverSegments) && !reached; k++)
            {
                var stamp = stamps.Get(names[rand.Next(names.Count)]);
                if (RiverEnds(stamp) is not { } ends) break;
                float scale = RandomScale(row, rand), size = stamp.Size * scale;
                float hereGround = GroundAt(world, px, pz);

                (Feature F, float Dx, float Dz, float Score, List<int[]> Cells)? best = null;
                int turn0 = rand.Next(24);
                for (int flip = 0; flip < 2; flip++)
                {
                    var up = flip == 0 ? ends.A : ends.B;
                    var down = flip == 0 ? ends.B : ends.A;
                    for (int t = 0; t < 24; t++)
                    {
                        float rotation = (turn0 + t) * 15 % 360;
                        // Where the centre goes so the upstream end lands on the current point.
                        var u = ToWorld(stamp, 0, 0, size, rotation, up);
                        float cx = px - u.X, cz = pz - u.Z;
                        var d = ToWorld(stamp, cx, cz, size, rotation, down);
                        float dirX = d.X - px, dirZ = d.Z - pz;
                        float dir = MathF.Atan2(dirZ, dirX) * 180 / MathF.PI;
                        if (heading is { } hd && MathF.Abs(((dir - hd) % 360 + 540) % 360 - 180) > 75) continue;
                        if (d.X < 0 || d.Z < 0 || d.X >= world.Size || d.Z >= world.Size) continue;
                        float ground = GroundAt(world, d.X, d.Z);
                        // Stamp terrain is bumpy at this scale, so a river may climb a little; its bed is cut deep
                        // enough to hold the water, which only steps down.
                        if (ground > lowest + ClimbAllowed) continue;
                        var f = Make(FeatureKind.River, stamp, cx, cz, scale, rotation, baseHeight);
                        if (best is { } b && ground >= b.Score) continue;
                        // A long river needs only the cells its stamp really covers, not its whole square: it
                        // winds between towns.
                        if (cells.Free(ShapeCells(world.Size, f, stamp), own) is not { } covered
                            || !IsClear(region, world.Size, f, stamps, StandingGround.TailLength) || ReachesTunnel(tunnels, world.Size, f, stamps)) continue;
                        best = (f, d.X, d.Z, ground, covered);
                    }
                }
                if (best is not { } pick) break;

                cells.Take(pick.Cells, own);
                pick.F.Cells = pick.Cells;
                pick.F.Chain = chain;
                level = Math.Min(level, Level(Math.Min(hereGround, pick.Score) - offset));
                lowest = Math.Min(lowest, pick.Score);
                pick.F.WaterLevel = level;
                segments.Add(pick.F);
                heading = MathF.Atan2(pick.Dz - pz, pick.Dx - px) * 180 / MathF.PI;
                px = pick.Dx;
                pz = pick.Dz;
                int ecx = (int)(px / Cell), ecz = (int)(pz / Cell);
                reached = IsWet(world, px, pz) || ecx <= 0 || ecz <= 0 || ecx >= cells.Width - 1 || ecz >= cells.Width - 1;
            }
            if (segments.Count == 0) continue;

            // Ends dry: the river runs into a lake.
            if (!reached && stamps.WithPrefix(StampPrefix(FeatureKind.Lake)) is { Count: > 0 } lakes)
            {
                var stamp = stamps.Get(lakes[rand.Next(lakes.Count)]);
                var lakeRow = new FeatureRow { ScaleMin = row.ScaleMin, ScaleMax = row.ScaleMax };
                // Centred past the mouth along the river's heading, so the two overlap little and don't dig twice as deep.
                float lakeScale = RandomScale(lakeRow, rand) * 0.7f;
                float ahead = stamp.Size * lakeScale * 0.35f, hr = (heading ?? 0) * MathF.PI / 180;
                float lx = px + MathF.Cos(hr) * ahead, lz = pz + MathF.Sin(hr) * ahead;
                var lake = Make(FeatureKind.Lake, stamp, lx, lz, lakeScale, rand.Next(360), baseHeight);
                if (cells.Free(ShapeCells(world.Size, lake, stamp), own) is { } covered && IsClear(region, world.Size, lake, stamps, StandingGround.TailLength)
                    && !ReachesTunnel(tunnels, world.Size, lake, stamps))
                {
                    cells.Take(covered, own);
                    lake.Cells = covered;
                    lake.Chain = chain;
                    lake.WaterLevel = Math.Min(level, Level(RimGround(world, lake, stamp) - offset));
                    segments.Add(lake);
                }
            }
            return segments;
        }
        return null;
    }
}
