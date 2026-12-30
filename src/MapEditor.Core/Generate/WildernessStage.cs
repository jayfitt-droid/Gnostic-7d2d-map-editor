using System.Numerics;
using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The wilderness stage's settings.</summary>
public sealed class WildernessOptions
{
    public int Seed { get; set; } = 1;

    /// <summary>rwgmixer's count to start from: 0 Few, 1 Default, 2 Many.</summary>
    public int Amount { get; set; } = 1;

    /// <summary>Multiplies rwgmixer's count (1 is RWG's).</summary>
    public float CountScale { get; set; } = 1;

    /// <summary>Pushes the mix toward easier (-1) or harder (+1) POIs; 0 is RWG's score.</summary>
    public float TierBias { get; set; }

    /// <summary>How far, in metres, a POI keeps from towns and roads.</summary>
    public int Gap { get; set; } = 20;

    /// <summary>Lay a gravel road from each POI with a road exit to the nearest road.</summary>
    public bool Roads { get; set; } = true;

    /// <summary>The longest gravel road, in metres; a POI farther from a road than this gets none.</summary>
    public int MaxRoad { get; set; } = 1000;

    public WildernessOptions Clone() => (WildernessOptions)MemberwiseClone();
}

/// <summary>A prefab the stage put in the world, to find it again when taking it out.</summary>
public sealed class PlacedPrefab
{
    public string Name { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    public int Rotation { get; set; }

    private readonly record struct MatchKey(Int3 Position, int Rotation, string Name)
    {
        public bool Equals(MatchKey other) => Position == other.Position && Rotation == other.Rotation
            && StringComparer.OrdinalIgnoreCase.Equals(Name, other.Name);

        public override int GetHashCode() => HashCode.Combine(Position, Rotation,
            Name is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(Name));
    }

    private MatchKey Key => new(new Int3(X, Y, Z), Rotation & 3, Name);

    private static MatchKey KeyOf(PrefabInstance p) => new(p.Position, p.Rotation & 3, p.Name);

    public bool Matches(PrefabInstance p) => p.Group is null && Key.Equals(KeyOf(p));

    /// <summary>Remove the first unused matching prefab for each record, in world list order.</summary>
    internal static void RemoveMatches(List<PrefabInstance> prefabs, IReadOnlyCollection<PlacedPrefab> wanted)
    {
        if (wanted.Count == 0) return;
        var gone = FindMatches(prefabs, wanted).Select(pair => pair.Prefab).ToHashSet();
        prefabs.RemoveAll(gone.Contains);
    }

    /// <summary>Matches records to instances in list order. Identical instances are matched only once each.</summary>
    internal static IEnumerable<(PlacedPrefab Record, PrefabInstance Prefab)> FindMatches(
        IReadOnlyList<PrefabInstance> prefabs, IEnumerable<PlacedPrefab> wanted)
    {
        var records = wanted.ToArray();
        var lookup = new Dictionary<MatchKey, Queue<PrefabInstance>>();
        foreach (var record in records)
            if (!lookup.ContainsKey(record.Key)) lookup.Add(record.Key, new());
        foreach (var p in prefabs)
            if (p.Group is null && lookup.TryGetValue(KeyOf(p), out var matches)) matches.Enqueue(p);

        var used = new HashSet<PrefabInstance>(ReferenceEqualityComparer.Instance);
        foreach (var record in records)
        {
            var matches = lookup[record.Key];
            while (matches.TryDequeue(out var hit))
                if (used.Add(hit))
                {
                    yield return (record, hit);
                    break;
                }
        }
    }

    public static PlacedPrefab Of(PrefabInstance p) => new() { Name = p.Name, X = p.Position.X, Y = p.Position.Y, Z = p.Position.Z, Rotation = p.Rotation };

    public PlacedPrefab Clone() => (PlacedPrefab)MemberwiseClone();
}

/// <summary>One wilderness POI the stage placed (with what its markers spawned) and its gravel road.</summary>
public sealed class WildernessPoi : IOrderedGround
{
    public string Name { get; set; } = "";

    /// <summary>The prefab's corner in world coords (centre of the map is 0, 0) and its rotation.</summary>
    public int X { get; set; }
    public int Z { get; set; }
    public int Rotation { get; set; }

    /// <summary>Seeds its marker prefabs and road exit so they can be drawn again the same way.</summary>
    public int Seed { get; set; }

    /// <summary>Marks a POI placed by hand in an older project. The stage keeps it on a rerun.</summary>
    [JsonPropertyName("Pinned")]
    public bool ByHand { get; set; }

    /// <summary>Whether it is in the world now. Kept POIs are drawn again after a takedown.</summary>
    public bool Drawn { get; set; }

    /// <summary>The POI and the prefabs its markers spawned, as placed.</summary>
    public List<PlacedPrefab> Prefabs { get; set; } = [];

    /// <summary>The ground its flattening changed (see <see cref="GroundRecord.Capture(World, IEnumerable{GridRect}, Action)"/>).</summary>
    public byte[] Ground { get; set; } = [];

    /// <summary>
    /// Where a Keep area cut its bank: the bank fades out here, outside the area. Also the ground beside its prefabs that slopes to what
    /// came back when something under it was taken down (<see cref="IOrderedGround.Tail"/>, #1006).
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Tail { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long GroundOrder { get; set; }

    /// <summary>When it was built among the roads, POIs and organic towns (<see cref="IOrderedGround"/>), or 0 in a project without Keep areas (#1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BuildOrder { get; set; }

    /// <summary>When it was drawn, among the stage's POIs and roads; taken out newest first.</summary>
    public int Order { get; set; }

    /// <summary>Its gravel road, or null.</summary>
    public HighwayRoad? Road { get; set; }
    public int RoadOrder { get; set; }

    public WildernessPoi Clone() => new()
    {
        Name = Name, X = X, Z = Z, Rotation = Rotation, Seed = Seed, ByHand = ByHand, Drawn = Drawn,
        Prefabs = [.. Prefabs.Select(p => p.Clone())], Ground = Ground, Tail = Tail, GroundOrder = GroundOrder, BuildOrder = BuildOrder, Order = Order, Road = Road?.Clone(), RoadOrder = RoadOrder,
    };
}

/// <summary>What a wilderness run did.</summary>
public sealed record WildernessResult(List<WildernessPoi> Added, List<string> Notes, int Removed)
{
    public int Roads => Added.Count(p => p.Road is not null);
    public float RoadKilometres => Added.Where(p => p.Road is not null).Sum(p => p.Road!.Length) / 1000;
    public int Prefabs => Added.Sum(p => p.Prefabs.Count);
}

/// <summary>
/// RWG's wilderness POIs (WildernessPlanner.Plan, StreetTile.spawnWildernessPrefab) and their gravel roads
/// (WildernessPathPlanner.Plan). Per biome, rwgmixer's count of free 150 m cells are picked, favouring those far from
/// towns; each gets the best scoring wilderness prefab (PrefabManager.GetWildernessPrefab), tried at 6 random spots and
/// turns, on dry ground of one biome that varies by no more than 11 m. It sits on the median ground, flattened and
/// blended over 18 m; its POI and part markers spawn more prefabs. A gravel road runs from one of its road exits to
/// the nearest road. Extras: a count multiplier, a tier slider, a gap from towns and roads, a longest-road limit,
/// and support for keeping hand-placed POIs from older projects. Runs after highways, so cells a highway crosses are skipped, as RWG does.
/// </summary>
public static class WildernessStage
{
    public const int Cell = TownSiteStage.Cell;

    /// <summary>RWG's biome order (BiomeType 0 to 4) as biome tags.</summary>
    public static readonly string[] Biomes = TownSiteStage.BiomeTags;

    /// <summary>RWG's count when rwgmixer has none for the world's size.</summary>
    private const int FallbackCount = 200;

    /// <summary>How far, in metres, a gravel road runs straight out of a POI before it may turn.</summary>
    private const float Lead = 15;

    /// <summary>rwgmixer's Few, Default and Many counts for a biome: its own class (forest_wilderness), else wilderness.</summary>
    public static (int Few, int Default, int Many) Counts(RwgMixer mixer, string biome)
    {
        var (_, own) = mixer.FeatureRule(biome + "_wilderness");
        if (own != (0, 0, 0)) return own;
        var (_, shared) = mixer.FeatureRule("wilderness");
        return shared != (0, 0, 0) ? shared : (FallbackCount, FallbackCount, FallbackCount);
    }

    /// <summary>How many POIs the options ask for in a biome.</summary>
    public static int CountFor(RwgMixer mixer, WildernessOptions options, string biome)
    {
        var c = Counts(mixer, biome);
        int n = options.Amount switch { 0 => c.Few, 2 => c.Many, _ => c.Default };
        return Math.Max(0, (int)MathF.Round(n * Math.Max(0, options.CountScale)));
    }

    // ---- choosing prefabs ----

    /// <summary>PrefabManager.GetWildernessPrefab and getScoreForPrefab over the game's wilderness prefabs.</summary>
    internal sealed class Picker
    {
        private readonly PoiScoring _scoring;
        private readonly List<PoiScoring.Candidate> _candidates;

        public Picker(World world, PrefabLibrary library, RwgMixer mixer, WildernessOptions options)
        {
            // RWG adds tier / 5; the slider turns that from favouring easy POIs (-1) to strongly favouring hard ones (+1).
            float tierWeight = 0.2f + 0.6f * Math.Clamp(options.TierBias, -1, 1);
            _scoring = new PoiScoring(world, library, mixer, tier => tier * tierWeight, static cap => cap);
            string[] skip = ["streettile", "part", "navonly", "devonly", "testonly", "biomeonly"];
            var list = library.All
                .Where(p => p.Tags.Count > 0 && !p.IsStreetTile && !p.IsPart && !p.IsInternal && !p.IsTrader && !skip.Any(p.HasTag) && p.HasTag("wilderness"))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(_scoring.MakeCandidate)
                .ToList();
            // RWG shuffles its prefab list with the seed, so ties go a different way each world.
            var rand = new Random(options.Seed ^ 0x2545f491);
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rand.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            _candidates = list;
            foreach (var p in world.Prefabs) Register(p);
        }

        public int Count => _candidates.Count;

        /// <summary>The best scoring prefab for a spot: matching the marker's tags, fitting the size, far enough from its repeats. Null if none.</summary>
        public PrefabInfo? Best(string[] markerTags, int minX, int minZ, int maxX, int maxZ, Vector2 centre, string? biome)
        {
            return Pick(markerTags, minX, minZ, maxX, maxZ, centre, biome, true) ?? Pick(markerTags, minX, minZ, maxX, maxZ, centre, biome, false);
        }

        private PrefabInfo? Pick(string[] markerTags, int minX, int minZ, int maxX, int maxZ, Vector2 centre, string? biome, bool nameCheck)
        {
            PoiScoring.Candidate? best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < _candidates.Count; i++)
            {
                var c = _candidates[i];
                if (!PoiScoring.SizeValid(c.Info, minX, minZ, maxX, maxZ)) continue;
                if (markerTags.Length > 0)
                {
                    bool matched = false;
                    for (int t = 0; t < markerTags.Length; t++)
                        if (c.Tags.Contains(markerTags[t]) || c.Themes.Contains(markerTags[t])) { matched = true; break; }
                    if (!matched) continue;
                }
                float score = _scoring.Score(c, biome);
                if (score <= bestScore) continue;
                if (!_scoring.ThemeValid(c, centre, c.Info.ThemeRepeatDistance)) continue;
                if (nameCheck && !_scoring.NameValid(c.Info, centre, c.Info.DuplicateRepeatDistance)) continue;
                (best, bestScore) = (c, score);
            }
            return best?.Info;
        }

        /// <summary>Notes a prefab for the repeat and theme checks of later picks.</summary>
        public void Register(PrefabInstance p) => _scoring.Register(p);
    }

    // ---- the cells ----

    /// <summary>The 150 m cells: which may take a POI, each one's biome, and how far it is from the nearest town.</summary>
    internal sealed class Cells
    {
        public int Width { get; }
        public bool[] Valid { get; }
        public bool[] Used { get; }
        public string?[] Biome { get; }
        public long[] TownDistance { get; }

        public Cells(World world, PrefabLibrary library, BiomeTable biomes, IEnumerable<TownSite> sites, IEnumerable<Vector2> towns)
        {
            int w = Width = world.Size / Cell;
            Valid = new bool[w * w];
            Used = new bool[w * w];
            Biome = new string?[w * w];
            TownDistance = new long[w * w];
            var townCells = new bool[w * w];
            foreach (var s in sites)
                foreach (var (cx, cz) in s.AllCells)
                    if ((uint)cx < (uint)w && (uint)cz < (uint)w) townCells[cx + cz * w] = true;
            foreach (var p in world.Prefabs)
            {
                if (library.Find(p.Name) is not { IsPart: false } info) continue;
                var f = PrefabPlacer.Footprint(world, p, library);
                for (int cz = Math.Max(0, f.Z0 / Cell); cz <= Math.Min(w - 1, (f.Z1 - 1) / Cell); cz++)
                    for (int cx = Math.Max(0, f.X0 / Cell); cx <= Math.Min(w - 1, (f.X1 - 1) / Cell); cx++)
                    {
                        Used[cx + cz * w] = true;
                        if (info.IsStreetTile) townCells[cx + cz * w] = true;
                    }
            }
            var centres = towns.ToList();
            Parallel.For(0, w, cz =>
            {
                for (int cx = 0; cx < w; cx++)
                {
                    int i = cx + cz * w, x0 = cx * Cell, z0 = cz * Cell, mx = x0 + 75, mz = z0 + 75;
                    Biome[i] = TownGenerator.BiomeTagAt(world, biomes, mx, mz);
                    long best = long.MaxValue;
                    foreach (var c in centres) best = Math.Min(best, (long)Vector2.DistanceSquared(c, new Vector2(mx, mz)));
                    TownDistance[i] = best;
                    // RWG: the edge row counts as radiation; town districts, wet cells and highways are out.
                    if (cx < 1 || cz < 1 || cx >= w - 1 || cz >= w - 1 || townCells[i]) continue;
                    if (Radiated(world, mx, mz) || MostlyWater(world, x0, z0) || HasHighway(world, x0, z0)) continue;
                    Valid[i] = true;
                }
            });
        }

        private static bool Radiated(World world, int mx, int mz)
        {
            if (world.Radiation is not { } rad) return false;
            int rs = Math.Max(1, world.Size / rad.Width);
            for (int dz = -75; dz <= 75; dz += 75)
                for (int dx = -75; dx <= 75; dx += 75)
                {
                    int x = Math.Clamp(mx + dx, 0, world.Size - 1) / rs, z = Math.Clamp(mz + dz, 0, world.Size - 1) / rs;
                    if (rad.Contains(x, z) && rad[x, z] > 0) return true;
                }
            return false;
        }

        private static bool MostlyWater(World world, int x0, int z0)
        {
            if (world.Water is not { } water) return false;
            int n = 0, wet = 0;
            for (int z = z0; z < z0 + Cell; z += 3)
                for (int x = x0; x < x0 + Cell; x += 3)
                {
                    n++;
                    if (water[x, z] > 0) wet++;
                }
            return wet > n * 0.9f;
        }

        private static bool HasHighway(World world, int x0, int z0)
        {
            if (world.Roads is not { } roads) return false;
            for (int z = z0; z < z0 + Cell; z += 2)
            {
                var row = roads.Row(z);
                for (int x = x0; x < x0 + Cell; x += 2)
                    if (row[x] == (byte)RoadType.Asphalt) return true;
            }
            return false;
        }
    }

    // ---- running ----

    private sealed class Context
    {
        public const int OccupiedBucket = 256;
        public required World World { get; init; }
        public required PrefabLibrary Library { get; init; }
        public required BiomeTable Biomes { get; init; }
        public required WildernessOptions Options { get; init; }
        public required Picker Picker { get; init; }
        public required EditSession Session { get; init; }
        public required PlacedGroupSites GroupSites { get; init; }
        public required PrefabPlacer.StreetTileIndex StreetTiles { get; init; }

        /// <summary>Spatial grid of non-part prefab footprints (grid metres) for fast overlap checks in <see cref="Fits"/>.</summary>
        public int OccupiedAcross { get; init; }
        public List<(GridRect Rect, bool Town, int Ground)>?[] OccupiedBuckets { get; init; } = [];
        public List<(GridRect Rect, int Ground)> TownOccupied { get; } = [];
        public int MinTownGround { get; set; } = int.MaxValue;
        public int MaxTownGround { get; set; } = int.MinValue;

        /// <summary>
        /// The bucket column or row of grid metre <paramref name="v"/>. Positions off the map go to the edge bucket,
        /// so a prefab beside the map (the editor allows it) still keeps its gap on the map.
        /// </summary>
        public int Bucket(int v) => Math.Clamp(v / OccupiedBucket, 0, OccupiedAcross - 1);

        public void AddOccupied(GridRect rect, bool town, int ground)
        {
            if (!rect.IsEmpty)
            {
                int bz0 = Bucket(rect.Z0), bz1 = Bucket(rect.Z1 - 1);
                int bx0 = Bucket(rect.X0), bx1 = Bucket(rect.X1 - 1);
                for (int bz = bz0; bz <= bz1; bz++)
                    for (int bx = bx0; bx <= bx1; bx++)
                        (OccupiedBuckets[bx + bz * OccupiedAcross] ??= []).Add((rect, town, ground));
            }
            if (town)
            {
                TownOccupied.Add((rect, ground));
                if (ground < MinTownGround) MinTownGround = ground;
                if (ground > MaxTownGround) MaxTownGround = ground;
            }
        }

        /// <summary>Areas (grid metres) kept free though nothing stands there now: see <see cref="Run"/>'s keepClear.</summary>
        public IReadOnlyList<GridRect> KeepClear { get; init; } = [];
        public required IReadOnlyList<PlacedTunnel> Tunnels { get; init; }
        public required IReadOnlyList<GridRect> TunnelAreas { get; init; }
        public required IReadOnlyList<GridRect> TunnelGround { get; init; }
        /// <summary>The Keep areas with what stands in them. Nothing is built there.</summary>
        public KeptRegion? Kept { get; init; }
        /// <summary>The same with the ground that only roads may cross.</summary>
        public KeptRegion? KeptForPois { get; init; }
        /// <summary>The kept roads that gravel roads can join at the edge of those areas (<see cref="HighwayStage.WithKeptRoads"/>).</summary>
        public IReadOnlyList<HighwayStage.Town> KeptRoads { get; set; } = [];
        public required GroundCaptures Captures { get; init; }
        public int NextOrder { get; set; }
        public required BuildCounter Orders { get; init; }
    }

    private static Context MakeContext(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, WildernessOptions options,
        List<WildernessPoi> pois, EditSession session, GroundCaptures captures, BuildCounter orders, IReadOnlyList<GridRect>? keepClear,
        IReadOnlyList<PlacedTunnel>? tunnels, KeptPlaces? kept)
    {
        int across = (world.Size + Context.OccupiedBucket - 1) / Context.OccupiedBucket;
        var ctx = new Context
        {
            World = world, Library = library, Biomes = biomes, Options = options, Session = session, Captures = captures,
            Picker = new Picker(world, library, mixer, options), KeepClear = keepClear ?? [],
            GroupSites = PlacedGroupSites.Read(world, library),
            Orders = orders,
            Tunnels = tunnels ?? [],
            TunnelAreas = TunnelBuffer.AreasOf(tunnels),
            TunnelGround = TunnelBuffer.GroundOf(tunnels),
            Kept = kept?.Region,
            KeptForPois = kept?.ForPois ?? kept?.Region,
            StreetTiles = new PrefabPlacer.StreetTileIndex(world, library),
            OccupiedAcross = across,
            OccupiedBuckets = new List<(GridRect, bool, int)>?[across * across],
        };
        foreach (var p in world.Prefabs)
            if (library.Find(p.Name) is { IsPart: false } info)
                ctx.AddOccupied(PrefabPlacer.Footprint(world, p, library), info.IsStreetTile, info.RoadLevelAbove(p.Position.Y));
        ctx.NextOrder = pois.Count == 0 ? 1 : pois.Max(p => Math.Max(p.Order, p.RoadOrder)) + 1;
        return ctx;
    }

    /// <summary>
    /// Takes down the previous POIs and roads, draws kept POIs again, then places new ones and lays their roads as
    /// part of <paramref name="session"/>. <paramref name="pois"/> is updated in place as part of the undo step.
    /// </summary>
    /// <param name="keepClear">
    /// Areas (grid metres) no new POI (with its <see cref="WildernessOptions.Gap"/>) or gravel road may cross, though nothing
    /// stands there now: the Bridge tool's bridges and their ramps (<see cref="BridgeTool.KeepClearArea"/>), which are taken
    /// down while the stage changes the ground and built again after it (#31).
    /// </param>
    /// <param name="alreadyDown">The caller has taken the last run's POIs down. Those still drawn stay: they are in a Keep area.</param>
    public static WildernessResult Run(World world, WildernessOptions options, List<WildernessPoi> pois, PrefabLibrary library, RwgMixer mixer,
        BiomeTable biomes, IEnumerable<TownSite> sites, EditSession session, IProgress<double>? progress = null, CancellationToken cancel = default,
        IReadOnlyList<GridRect>? keepClear = null, bool alreadyDown = false) =>
        Run(world, options, pois, library, mixer, biomes, sites, session, BuildCounter.None, progress, cancel, keepClear, alreadyDown);

    internal static WildernessResult Run(World world, WildernessOptions options, List<WildernessPoi> pois, PrefabLibrary library, RwgMixer mixer,
        BiomeTable biomes, IEnumerable<TownSite> sites, EditSession session, BuildCounter orders, IProgress<double>? progress, CancellationToken cancel,
        IReadOnlyList<GridRect>? keepClear, bool alreadyDown, IReadOnlyList<PlacedTunnel>? tunnels = null, KeptPlaces? kept = null) =>
        GroundCaptures.Run(captures => Run(world, options, pois, library, mixer, biomes, sites, session, orders, progress, cancel, keepClear, captures, alreadyDown, tunnels, kept));

    private static WildernessResult Run(World world, WildernessOptions options, List<WildernessPoi> pois, PrefabLibrary library, RwgMixer mixer,
        BiomeTable biomes, IEnumerable<TownSite> sites, EditSession session, BuildCounter orders, IProgress<double>? progress, CancellationToken cancel,
        IReadOnlyList<GridRect>? keepClear, GroundCaptures captures, bool alreadyDown, IReadOnlyList<PlacedTunnel>? tunnels, KeptPlaces? kept)
    {
        var region = kept?.Region;
        var all = new GridRect(0, 0, world.Size, world.Size);
        session.TouchList(pois, p => p.Clone(), all);
        session.TouchList(world.Prefabs, p => p.Clone(), all);
        int removed = alreadyDown ? 0 : pois.Count(p => !p.ByHand && p.Drawn);
        if (!alreadyDown) TakeDown(world, pois, session, library, null);
        var notes = new List<string>();
        var ctx = MakeContext(world, library, mixer, biomes, options, pois, session, captures, orders, keepClear, tunnels, kept);
        // Draw kept POIs even if no candidates remain for new placement.
        foreach (var p in pois.Where(p => !p.Drawn)) Redraw(ctx, p, notes);

        if (ctx.Picker.Count == 0)
        {
            notes.Add("The game folder has no wilderness prefabs.");
            return new WildernessResult([], notes, removed);
        }

        var siteList = sites.ToList();
        var roadTowns = HighwayStage.ReadTowns(world, library, mixer, siteList);
        var towns = roadTowns.Select(t => t.Centre).ToList();
        var cells = new Cells(world, library, biomes, siteList, towns);
        // Cells holding a POI already (including ones just drawn again) are used.
        foreach (var p in pois.Where(p => !IsLeftover(p))) MarkUsed(world, library, cells, p);
        if (region is not null)
            for (int i = 0; i < cells.Used.Length; i++)
                cells.Used[i] |= ctx.KeptForPois!.HoldsMostOf(new GridRect(i % cells.Width, i / cells.Width, i % cells.Width + 1, i / cells.Width + 1).Scale(Cell));

        var added = new List<WildernessPoi>();
        var rand = new Random(unchecked(options.Seed + 409651));
        int wanted = Biomes.Sum(b => CountFor(mixer, options, b));
        for (int bi = 0; bi < Biomes.Length; bi++)
        {
            string biome = Biomes[bi];
            int count = CountFor(mixer, options, biome);
            if (count == 0) continue;
            // Farthest from a town first; RWG's low-biased pick favours the start of the list.
            var list = Enumerable.Range(0, cells.Width * cells.Width)
                .Where(i => cells.Valid[i] && cells.Biome[i] == biome)
                .OrderByDescending(i => cells.TownDistance[i]).ThenBy(i => i)
                .ToList();
            // Those of the last run in the Keep areas count.
            int placed = region is null ? 0 : pois.Count(p => !p.ByHand && !IsLeftover(p) && region.Keeps(p) && BiomeOf(world, library, biomes, p) == biome);
            for (int n = placed; n < count; n++)
            {
                cancel.ThrowIfCancellationRequested();
                list.RemoveAll(i => cells.Used[i]);
                if (list.Count == 0) break;
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    double r = rand.NextDouble();
                    int i = list[(int)(r * r * list.Count)];
                    if (cells.Used[i]) continue;
                    if (SpawnInCell(ctx, cells, i, biome) is not { } poi) continue;
                    added.Add(poi);
                    pois.Add(poi);
                    placed++;
                    break;
                }
                progress?.Report((options.Roads ? 0.5 : 1.0) * (added.Count) / Math.Max(1, wanted));
            }
            if (placed < count) notes.Add($"Placed {placed} of {count} in {BiomeName(biome)}: no more room.");
        }

        if (options.Roads)
        {
            // A road from a POI in a Keep area would change the ground there.
            var needRoad = pois.Where(p => p.Drawn && p.Road is null && p.Prefabs.Count > 0 && region?.Keeps(p) != true).ToList();
            ctx.KeptRoads = HighwayStage.WithKeptRoads(world, library, roadTowns, kept).FindAll(t => t.KeptRoads is not null);
            pois.AddRange(LayRoads(ctx, needRoad, notes, progress, cancel));
        }
        return new WildernessResult(added, notes, removed);
    }

    public static string BiomeName(string biome) => biome switch
    {
        "forest" => "the forest",
        "burntforest" => "the burnt forest",
        "desert" => "the desert",
        "snow" => "the snow",
        "wasteland" => "the wasteland",
        _ => biome,
    };

    /// <summary>Whether this is only the ground and road that a Keep area left of a POI that went.</summary>
    internal static bool IsLeftover(WildernessPoi poi) => poi.Drawn && poi.Prefabs.Count == 0;

    private static string? BiomeOf(World world, PrefabLibrary library, BiomeTable biomes, WildernessPoi poi)
    {
        if (library.Find(poi.Name) is not { } info) return null;
        var f = PrefabPlacer.Footprint(world, info, poi.X, poi.Z, poi.Rotation);
        return TownGenerator.BiomeTagAt(world, biomes, (f.X0 + f.X1) / 2, (f.Z0 + f.Z1) / 2);
    }

    /// <summary>Whether a POI with this footprint, or its bank, would change ground in a Keep area.</summary>
    private static bool InKeepArea(Context ctx, GridRect rect) => ctx.KeptForPois?.Overlaps(TunnelBuffer.Expand(rect, PrefabPlacer.PoiBlend + 1)) == true;

    private static void MarkUsed(World world, PrefabLibrary library, Cells cells, WildernessPoi p)
    {
        if (library.Find(p.Name) is not { } info) return;
        var f = PrefabPlacer.Footprint(world, info, p.X, p.Z, p.Rotation);
        int w = cells.Width;
        for (int cz = Math.Max(0, f.Z0 / Cell); cz <= Math.Min(w - 1, (f.Z1 - 1) / Cell); cz++)
            for (int cx = Math.Max(0, f.X0 / Cell); cx <= Math.Min(w - 1, (f.X1 - 1) / Cell); cx++)
                cells.Used[cx + cz * w] = true;
    }

    /// <summary>StreetTile.spawnWildernessPrefab: the cell's best prefab at up to 6 random spots and turns. Null if none fits.</summary>
    private static WildernessPoi? SpawnInCell(Context ctx, Cells cells, int index, string biome)
    {
        var world = ctx.World;
        int cx = index % cells.Width, cz = index / cells.Width;
        int x0 = cx * Cell, z0 = cz * Cell;
        var centre = new Vector2(x0 + 75, z0 + 75);
        var info = ctx.Picker.Best([], 0, 0, 0, 0, centre, biome);
        if (info is null) return null;
        int seed = SeedHash.Mix(ctx.Options.Seed, cx, cz, 4096953);
        var rand = new Random(seed);
        for (int attempt = 0; attempt < 6; attempt++)
        {
            int rotation = (info.RotationToFaceNorth + rand.Next(4)) & 3;
            var (sx, sz) = info.Footprint(rotation);
            int gx, gz;
            if (sx >= 110 || sz >= 110)
            {
                gx = x0 + 75 - sx / 2;
                gz = z0 + 75 - sz / 2;
            }
            else
            {
                gx = x0 + 20 + rand.Next(110 - sx);
                gz = z0 + 20 + rand.Next(110 - sz);
            }
            if (gx < 0 || gz < 0 || gx + sx > world.Size || gz + sz > world.Size) continue;
            var rect = new GridRect(gx, gz, gx + sx, gz + sz);
            if (!Fits(ctx, rect, out int median) || median + info.YOffset < 2) continue;
            var poi = new WildernessPoi { Name = info.Name, X = world.GridToWorld(gx), Z = world.GridToWorld(gz), Rotation = rotation, Seed = seed };
            Draw(ctx, poi, info);
            MarkUsed(world, ctx.Library, cells, poi);
            return poi;
        }
        return null;
    }

    /// <summary>
    /// RWG's test of a footprint: dry, one biome, every cell within 11 m of the centre; with its median ground. The
    /// editor's: clear of other prefabs, <see cref="WildernessOptions.Gap"/> from towns and roads, and further from a
    /// town on other ground (<see cref="TownRoom"/>).
    /// </summary>
    private static bool Fits(Context ctx, GridRect rect, out int median)
    {
        median = 0;
        if (InKeepArea(ctx, rect) || ctx.GroupSites.Overlaps(rect) || TunnelBuffer.Overlaps(ctx.TunnelAreas, rect)
            || TunnelBuffer.MeetsBlend(ctx.TunnelGround, rect, PrefabPlacer.PoiBlend)) return false;
        var world = ctx.World;
        int gap = Math.Max(0, ctx.Options.Gap);
        int across = ctx.OccupiedAcross;
        int bx0 = ctx.Bucket(rect.X0 - gap);
        int bx1 = ctx.Bucket(rect.X1 + gap - 1);
        int bz0 = ctx.Bucket(rect.Z0 - gap);
        int bz1 = ctx.Bucket(rect.Z1 + gap - 1);
        for (int bz = bz0; bz <= bz1; bz++)
            for (int bx = bx0; bx <= bx1; bx++)
            {
                var list = ctx.OccupiedBuckets[bx + bz * across];
                if (list is null) continue;
                for (int k = 0; k < list.Count; k++)
                {
                    var (o, town, _) = list[k];
                    int g = town ? gap : 0;
                    if (o.X0 - g < rect.X1 && o.X1 + g > rect.X0 && o.Z0 - g < rect.Z1 && o.Z1 + g > rect.Z0) return false;
                }
            }
        // A drawn bridge and its ramps are a road, so the POI keeps the gap from them too.
        foreach (var o in ctx.KeepClear)
            if (o.X0 - gap < rect.X1 && o.X1 + gap > rect.X0 && o.Z0 - gap < rect.Z1 && o.Z1 + gap > rect.Z0) return false;
        if (RoadCells.AnyNear(world, rect, gap)) return false;

        int mx = (rect.X0 + rect.X1) / 2, mz = (rect.Z0 + rect.Z1) / 2;
        int mid = (int)MathF.Ceiling(World.HeightToMetres(world.Height[mx, mz]));
        var b = world.Biomes;
        int bs = b is null ? 1 : Math.Max(1, world.Size / b.Indices.Width);
        byte biome = b is null ? (byte)0 : b.Indices[Math.Min(mx / bs, b.Indices.Width - 1), Math.Min(mz / bs, b.Indices.Height - 1)];
        var water = world.Water;
        for (int z = rect.Z0; z < rect.Z1; z++)
        {
            var h = world.Height.Row(z);
            var wr = water is null ? default : water.Row(z);
            for (int x = rect.X0; x < rect.X1; x++)
            {
                if (water is not null && wr[x] > 0) return false;
                int ceil = (int)MathF.Ceiling(World.HeightToMetres(h[x]));
                if (Math.Abs(ceil - mid) > PrefabPlacer.MaxGroundVariation) return false;
            }
            if (b is not null)
                for (int x = rect.X0; x < rect.X1; x += bs)
                    if (b.Indices[Math.Min(x / bs, b.Indices.Width - 1), Math.Min(z / bs, b.Indices.Height - 1)] != biome) return false;
        }
        median = PrefabPlacer.MedianGround(world, rect);
        // A town on higher or lower ground needs room for a road to climb between them and meet both level (#33).
        if (ctx.TownOccupied.Count > 0)
        {
            int maxRise = Math.Max(Math.Abs(ctx.MaxTownGround - median), Math.Abs(ctx.MinTownGround - median));
            int maxGap = Math.Max(gap, TownRoom(maxRise));
            int tx0 = ctx.Bucket(rect.X0 - maxGap);
            int tx1 = ctx.Bucket(rect.X1 + maxGap - 1);
            int tz0 = ctx.Bucket(rect.Z0 - maxGap);
            int tz1 = ctx.Bucket(rect.Z1 + maxGap - 1);
            for (int bz = tz0; bz <= tz1; bz++)
                for (int bx = tx0; bx <= tx1; bx++)
                {
                    var list = ctx.OccupiedBuckets[bx + bz * across];
                    if (list is null) continue;
                    for (int k = 0; k < list.Count; k++)
                    {
                        var (o, town, ground) = list[k];
                        if (!town) continue;
                        int g = Math.Max(gap, TownRoom(Math.Abs(ground - median)));
                        if (o.X0 - g < rect.X1 && o.X1 + g > rect.X0 && o.Z0 - g < rect.Z1 && o.Z1 + g > rect.Z0) return false;
                    }
                }
        }
        return true;
    }

    /// <summary>
    /// The room, in metres, a POI keeps from a town whose ground is <paramref name="rise"/> metres from its own: a road's
    /// climb at 1 in <see cref="TownClimbRun"/>, with <see cref="PrefabPlacer.RoadTouch"/> metres level at each end.
    /// </summary>
    internal static int TownRoom(int rise) => rise * TownClimbRun + 2 * PrefabPlacer.RoadTouch;

    /// <summary>The run, in metres, a road between a POI and a town takes to climb each metre: 1 in 4.</summary>
    private const int TownClimbRun = 4;

    /// <summary>Draws a POI at its spot: flattens its ground, adds it and its marker prefabs, records what it changed.</summary>
    private static void Draw(Context ctx, WildernessPoi poi, PrefabInfo info)
    {
        var world = ctx.World;
        var rect = PrefabPlacer.Footprint(world, info, poi.X, poi.Z, poi.Rotation);
        int ground = PrefabPlacer.MedianGround(world, rect);
        var spot = new PrefabSpot(poi.X, PrefabPlacer.PrefabY(info, ground), poi.Z, poi.Rotation);
        int blend = PrefabPlacer.PoiBlend;
        var area = new GridRect(rect.X0 - blend - 1, rect.Z0 - blend - 1, rect.X1 + blend + 1, rect.Z1 + blend + 1);
        ctx.Captures.Add(world, [area],
            () => PrefabPlacer.Flatten(world, rect, ground, blend, ctx.Session, true, ctx.Library, null, ctx.StreetTiles),
            bytes => poi.Ground = bytes);
        poi.Order = ctx.NextOrder++;
        poi.GroundOrder = ctx.GroupSites.IsEmpty ? 0 : GroupGroundEdit.NextOrder(world);
        poi.BuildOrder = ctx.Orders.Next();

        var made = new List<PrefabInstance> { new() { Name = info.Name, Position = spot.Position, Rotation = spot.Rotation } };
        ctx.Picker.Register(made[0]);
        SpawnMarkers(ctx, info, spot, poi.Seed, 0, made);
        ctx.Session.TouchList(world.Prefabs, p => p.Clone(), rect.Clamp(world.Size, world.Size));
        world.Prefabs.AddRange(made);
        poi.Prefabs = [.. made.Select(PlacedPrefab.Of)];
        ctx.AddOccupied(rect, false, ground);
        poi.Drawn = true;
    }

    /// <summary>StreetTile.SpawnMarkerPartsAndPrefabsWilderness: every POI marker gets a wilderness prefab of its size, then the parts.</summary>
    private static void SpawnMarkers(Context ctx, PrefabInfo parent, PrefabSpot spot, int seed, int depth, List<PrefabInstance> made)
    {
        if (depth > 4) return;
        var world = ctx.World;
        foreach (var lot in parent.RotatedMarkers(spot.Rotation).Where(m => m.Type == MarkerType.POISpawn))
        {
            var tags = lot.Tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var centre = new Vector2(world.WorldToGrid(spot.X) + lot.Start.X + lot.Size.X / 2, world.WorldToGrid(spot.Z) + lot.Start.Z + lot.Size.Z / 2);
            string? biome = TownGenerator.BiomeTagAt(world, ctx.Biomes, (int)centre.X, (int)centre.Y);
            if (ctx.Picker.Best(tags, lot.Size.X, lot.Size.Z, lot.Size.X, lot.Size.Z, centre, biome) is not { } pick) continue;
            var child = PrefabPlacer.LotSpot(spot, lot, pick);
            var instance = new PrefabInstance { Name = pick.Name, Position = child.Position, Rotation = child.Rotation };
            made.Add(instance);
            ctx.Picker.Register(instance);
            SpawnMarkers(ctx, pick, child, SeedHash.Mix(seed, child.X, child.Z, depth + 1), depth + 1, made);
        }
        foreach (var part in PrefabPlacer.MarkerParts(ctx.Library, parent, spot, SeedHash.Mix(seed, spot.X, spot.Z, depth + 9), "wilderness", shuffle: false))
        {
            made.Add(part);
            ctx.Picker.Register(part);
        }
    }

    /// <summary>Draws a kept POI again after a takedown.</summary>
    private static void Redraw(Context ctx, WildernessPoi poi, List<string> notes)
    {
        if (ctx.Library.Find(poi.Name) is not { } info) return;
        poi.Road = null;
        var footprint = PrefabPlacer.Footprint(ctx.World, info, poi.X, poi.Z, poi.Rotation);
        if (TunnelBuffer.Overlaps(ctx.TunnelAreas, footprint) || TunnelBuffer.MeetsBlend(ctx.TunnelGround, footprint, PrefabPlacer.PoiBlend))
        {
            notes.Add(LocalizedText.Shared.Format("Tunnel_NearWildernessPoi", poi.Name));
            return;
        }
        if (InKeepArea(ctx, footprint))
        {
            notes.Add($"Could not put {poi.Name} back because it is too close to a Keep area.");
            return;
        }
        if (ctx.GroupSites.Overlaps(footprint)) return;
        Draw(ctx, poi, info);
    }

    /// <summary>Takes POIs (with their prefabs and roads) out of the world and the list.</summary>
    public static int Remove(World world, List<WildernessPoi> pois, IEnumerable<WildernessPoi> which, EditSession session,
        PrefabLibrary? library = null) => Remove(world, pois, which, session, library ?? PrefabLibrary.Empty, null);

    internal static int Remove(World world, List<WildernessPoi> pois, IEnumerable<WildernessPoi> which, EditSession session,
        PrefabLibrary library, PlacedGroupSites? sites, List<PlacedBridge>? standing = null, KeptRegion? region = null, StandingGround? over = null,
        List<PlacedTunnel>? tunnels = null)
    {
        var gone = which.Where(pois.Contains).ToList();
        if (gone.Count == 0) return 0;
        var all = new GridRect(0, 0, world.Size, world.Size);
        session.TouchList(pois, p => p.Clone(), all);
        if (sites is null) TakeOutWithGroups(world, library, pois, gone, session);
        // Not the POIs that stay, nor what an earlier take-down left of others.
        int count = region is null ? gone.Count : gone.Count(p => !region.Keeps(p) && !(p.Drawn && p.Prefabs.Count == 0));
        var stay = sites is null ? [] : TakeOut(world, library, gone, session, sites, standing, region: region, over: over, tunnels: tunnels);
        pois.RemoveAll(p => gone.Contains(p) && !stay.Contains(p));
        AddCut(pois, stay);
        return count;
    }

    /// <summary>
    /// Takes every drawn POI and road out, newest first, putting back the ground each changed, for a re-run or an
    /// earlier stage's run. Keeps hand-placed POIs from older projects in the list so they can be drawn again.
    /// Returns how many came out.
    /// </summary>
    public static int TakeDown(World world, List<WildernessPoi> pois, EditSession session) =>
        TakeDown(world, pois, session, PrefabLibrary.Empty, null);

    internal static int TakeDown(World world, List<WildernessPoi> pois, EditSession session, PrefabLibrary library, PlacedGroupSites? sites,
        List<PlacedBridge>? standing = null, IReadOnlySet<PrefabInstance>? leaving = null, KeptRegion? region = null, StandingGround? over = null,
        List<PlacedTunnel>? tunnels = null)
    {
        var drawn = pois.Where(p => p.Drawn).ToList();
        if (drawn.Count == 0 && pois.All(p => p.ByHand)) return 0;
        session.TouchList(pois, p => p.Clone(), new GridRect(0, 0, world.Size, world.Size));
        if (sites is null) TakeOutWithGroups(world, library, pois, drawn, session);
        int count = region is null ? drawn.Count : drawn.Count(p => p.Prefabs.Count > 0 && !region.Keeps(p));
        var stay = sites is null ? [] : TakeOut(world, library, drawn, session, sites, standing, leaving, region, over, tunnels);
        pois.RemoveAll(p => !p.ByHand && !stay.Contains(p));
        AddCut(pois, stay);
        return count;
    }

    /// <summary>Adds the entries that <see cref="TakeOut"/> made for what is left of POIs and roads outside a Keep area.</summary>
    private static void AddCut(List<WildernessPoi> pois, IEnumerable<WildernessPoi> stay) => pois.AddRange(stay.Where(p => !pois.Contains(p)).ToList());

    /// <summary>
    /// Detaches replaced prefabs from the stage, so a later take-down can't remove identical new instances.
    /// Their ground records remain available for take-down beneath a temporarily lifted group.
    /// </summary>
    internal static void ForgetReplacedPrefabs(World world, List<WildernessPoi> pois,
        IReadOnlyDictionary<PrefabInstance, GridRect> replaced, GridRect bounds, EditSession session)
    {
        if (replaced.Count == 0 || pois.Count == 0) return;
        var records = PlacedPrefab.FindMatches(world.Prefabs, pois.Where(p => p.Drawn).SelectMany(p => p.Prefabs))
            .Where(pair => replaced.ContainsKey(pair.Prefab)).Select(pair => pair.Record).ToHashSet();
        if (records.Count == 0) return;
        session.TouchList(pois, p => p.Clone(), bounds);
        foreach (var poi in pois.Where(p => p.Drawn))
            poi.Prefabs.RemoveAll(records.Contains);
    }

    private static void TakeOutWithGroups(World world, PrefabLibrary library, List<WildernessPoi> pois,
        List<WildernessPoi> which, EditSession session)
    {
        var drawn = which.Where(p => p.Drawn).ToArray();
        var leaving = PlacedPrefab.FindMatches(world.Prefabs, drawn.SelectMany(p => p.Prefabs))
            .Select(p => p.Prefab).ToHashSet();
        var records = GroupGroundEdit.WildernessLayers([.. drawn], world, library).SelectMany(l => l.Grounds);
        var groups = GroupGroundEdit.Find(world, library, leaving: leaving, records: records);
        groups.Lift(session, GroupGroundEdit.WildernessLayers(pois, world, library));
        TakeOut(world, library, which, session, groups.StandingSites);
        groups.LevelAgain(session);
    }

    // standing: the tool bridges, if they are not down for a stage. leaving: other prefabs that go later in the same edit.
    // region: the Keep areas with what stands in them. Gives what stays: the POIs in the region, whose roads are cut at its edge,
    // and an entry without prefabs for the ground and road inside of each POI that goes.
    private static List<WildernessPoi> TakeOut(World world, PrefabLibrary library, List<WildernessPoi> which, EditSession session, PlacedGroupSites sites,
        List<PlacedBridge>? standing = null, IReadOnlySet<PrefabInstance>? leaving = null, KeptRegion? region = null, StandingGround? over = null,
        List<PlacedTunnel>? tunnels = null)
    {
        var stay = new List<WildernessPoi>();
        if (which.Count == 0) return stay;
        bool Kept(WildernessPoi p) => region?.Keeps(p) == true;
        session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, world.Size, world.Size));
        var pieces = new List<(int Order, IOrderedGround Piece, WildernessPoi Poi)>();
        foreach (var p in which.Where(p => p.Drawn))
        {
            if (!Kept(p)) pieces.Add((p.Order, p, p));
            if (p.Road is { } r) pieces.Add((p.RoadOrder, r, p));
        }
        // Each placed prefab takes out one prefab that matches it exactly. The others stay, also one that was moved or turned.
        var wanted = which.Where(p => p.Drawn && !Kept(p)).SelectMany(p => p.Prefabs).ToList();
        var gone = PlacedPrefab.FindMatches(world.Prefabs, wanted).Select(m => m.Prefab).ToHashSet();
        if (leaving is not null) gone.UnionWith(leaving);
        var kept = KeptGround.Find(world, library, pieces.SelectMany(x => new[] { x.Piece.Ground, x.Piece.Tail ?? [] }), gone, region: region, sloped: over?.WithSlopes(library));
        var ground = new GroundTakeDown(world, library, session, sites, standing, kept, region: region, over: over, tunnels: tunnels);
        // The roads that had a record and now have a part of it at most.
        var cut = new HashSet<IOrderedGround>(ReferenceEqualityComparer.Instance);
        var how = pieces.GroupBy(x => x.Poi).ToDictionary(g => g.Key, g => ground.CutOf([.. g.Select(x => x.Piece)]));
        foreach (var (_, piece, poi) in pieces.OrderByDescending(x => x.Order))
        {
            if (how[poi] != GroundTakeDown.Cut.Stays && piece.Ground.Length > 0) cut.Add(piece);
            ground.TakeOut(piece, how[poi]);
        }
        ground.Level();
        if (region is not null)
            foreach (var p in which.Where(p => p.Drawn)) stay.AddRange(CutAt(region, p, cut));

        PlacedPrefab.RemoveMatches(world.Prefabs, wanted);
        foreach (var p in which)
        {
            if (stay.Contains(p)) continue;
            p.Drawn = false;
            p.Road = null;
            p.Ground = [];
            p.Tail = null;
            p.BuildOrder = 0;
            p.Prefabs = [];
        }
        return stay;
    }

    /// <summary>
    /// What stays of a POI and its road in <paramref name="region"/>, once the ground outside is back. <paramref name="cut"/> has
    /// the ones whose record was cut. A POI that stays keeps its own entry. For one that goes there is a new entry
    /// without prefabs, because one placed by hand keeps its old entry, to be drawn again. A road can stay in several stretches,
    /// each in its own entry.
    /// </summary>
    private static List<WildernessPoi> CutAt(KeptRegion region, WildernessPoi poi, HashSet<IOrderedGround> cut)
    {
        bool kept = region.Keeps(poi);
        var roads = new List<HighwayRoad>();
        if (poi.Road is { } road)
        {
            // Wholly inside: nothing was cut.
            roads = road.Ground.Length > 0 && !cut.Contains(road) ? [road] : HighwayStage.CutAt(region, road, cut.Contains(road));
        }
        if (!kept && poi.Ground.Length == 0 && poi.Tail is null && roads.Count == 0) return [];

        var first = kept ? poi : Entry(poi.Ground, poi.Tail);
        first.Road = roads.FirstOrDefault();
        List<WildernessPoi> stay = [first, .. roads.Skip(1).Select(stretch =>
        {
            var entry = Entry([], null);
            entry.Road = stretch;
            return entry;
        })];
        foreach (var p in stay.Where(p => p.Prefabs.Count > 0 || p.Road is { Points.Count: > 1 })) region.Stay(GeneratorStage.Wilderness, p);
        return stay;

        WildernessPoi Entry(byte[] ground, byte[]? tail) => new()
        {
            Name = poi.Name, X = poi.X, Z = poi.Z, Rotation = poi.Rotation, Seed = poi.Seed, Drawn = true,
            Ground = ground, Tail = tail, GroundOrder = poi.GroundOrder, BuildOrder = poi.BuildOrder, Order = poi.Order, RoadOrder = poi.RoadOrder,
        };
    }

    // ---- gravel roads ----

    /// <summary>A POI's road exit: the middle of one of its RoadExit markers (RWG picks one at random), and the road's half-width.</summary>
    internal static (Vector2 Point, float Radius, GridRect Footprint)? ExitOf(World world, PrefabLibrary library, WildernessPoi poi)
    {
        if (library.Find(poi.Name) is not { } info) return null;
        var exits = info.RotatedMarkers(poi.Rotation).Where(m => m.Type == MarkerType.RoadExit).ToList();
        if (exits.Count == 0) return null;
        var m = exits[new Random(SeedHash.Mix(poi.Seed, poi.X, poi.Z, 77)).Next(exits.Count)];
        var rect = PrefabPlacer.Footprint(world, info, poi.X, poi.Z, poi.Rotation);
        var point = new Vector2(rect.X0 + m.Start.X + m.Size.X / 2f, rect.Z0 + m.Start.Z + m.Size.Z / 2f);
        // RWG: half the exit's larger side (most are 3 m, a narrow track), at most its country road's.
        float radius = Math.Clamp(Math.Max(m.Size.X, m.Size.Z) * 0.5f, 1.5f, HighwayStage.CountryRadius);
        return (point, radius, rect);
    }

    /// <summary>Out of the footprint from the exit, straight across the nearest edge.</summary>
    private static Vector2 LeadFrom(Vector2 exit, GridRect f)
    {
        float west = exit.X - f.X0, east = f.X1 - exit.X, south = exit.Y - f.Z0, north = f.Z1 - exit.Y;
        float min = MathF.Min(MathF.Min(west, east), MathF.Min(south, north));
        if (min == west) return new(f.X0 - Lead, exit.Y);
        if (min == east) return new(f.X1 + Lead, exit.Y);
        if (min == south) return new(exit.X, f.Z0 - Lead);
        return new(exit.X, f.Z1 + Lead);
    }

    /// <summary>
    /// WildernessPathPlanner.Plan: wider roads first, then those nearest a road; each runs RWG's country-road A* to the
    /// nearest road (asphalt or gravel, the roads laid before it included), or with no roads at all to the nearest POI.
    /// Roads that would be longer than <see cref="WildernessOptions.MaxRoad"/> aren't laid.
    /// Gives an entry without prefabs for each new road from the end of a kept POI's road at the edge of a Keep area. As that is what a
    /// Keep area leaves of a POI too (<see cref="IsLeftover"/>), it comes down with the next run, and the POI keeps its own road.
    /// </summary>
    private static List<WildernessPoi> LayRoads(Context ctx, List<WildernessPoi> pois, List<string> notes, IProgress<double>? progress, CancellationToken cancel)
    {
        var world = ctx.World;
        var again = new List<WildernessPoi>();
        var grid = new HighwayStage.PathGrid(world, ctx.Library, new HighwayOptions { Seed = ctx.Options.Seed, Wiggle = 0.3f, CausewayMax = 0 }, shareRoads: false, kept: ctx.Kept);
        // The grid keeps clear of the tunnels in the Keep areas itself.
        var ofKeptTunnels = TunnelBuffer.AreasOf(ctx.Kept?.Tunnels).ToHashSet();
        foreach (var area in ctx.KeepClear.Where(a => !ofKeptTunnels.Contains(a))) grid.KeepClear(area);
        foreach (var area in ctx.TunnelAreas.Where(a => !ofKeptTunnels.Contains(a))) grid.KeepClear(TunnelBuffer.Expand(area, HighwayStage.Step * 2));
        int w = grid.Width;
        const int roadBlock = 16;
        int blocksAcross = (w + roadBlock - 1) / roadBlock;
        var hasRoadBlock = new bool[blocksAcross * blocksAcross];
        for (int cz = 0; cz < w; cz++)
        {
            int row = cz * w, bz = cz / roadBlock * blocksAcross;
            for (int cx = 0; cx < w; cx++)
                if ((grid.Flags[cx + row] & HighwayStage.PathGrid.Road) != 0)
                    hasRoadBlock[cx / roadBlock + bz] = true;
        }
        var exits = new List<(WildernessPoi Poi, Vector2 Exit, Vector2 Lead, float Radius, HighwayStage.Exit? From)>();
        int noExit = 0;
        foreach (var p in pois)
        {
            if (ExitOf(world, ctx.Library, p) is not { } e) { noExit++; continue; }
            exits.Add((p, e.Point, LeadFrom(e.Point, e.Footprint), e.Radius, null));
        }
        // By cell, the ends of kept roads that lead to a town or a highway.
        var keptEnds = new Dictionary<int, HighwayStage.Exit>();
        // All of those, also the ones with room for a road over a short gap only.
        var facing = new List<HighwayStage.Exit>();
        foreach (var roads in ctx.KeptRoads)
        {
            foreach (var end in roads.Exits) grid.FitLead(end);
            var open = roads.Exits.Where(e => e.IsClosed || !e.Used || roads.KeptRoads!.IsPoiRoad).ToList();
            if (roads.Touching.Count > 0 || roads.KeptRoads!.GoesOn || roads.SpawnGateway)
            {
                facing.AddRange(open);
                foreach (var end in open.Where(e => !e.IsClosed)) keptEnds.TryAdd(grid.CellOf(end.LeadPoint), end);
            }
            else if (roads.KeptRoads.Pois.FirstOrDefault() is { } poi)
                exits.AddRange(open.Select(e => (poi, e.Point, e.LeadPoint, poi.Road!.Radius, (HighwayStage.Exit?)e)));
        }
        if (exits.Count == 0) return again;

        bool anyRoad = keptEnds.Count > 0 || grid.Flags.Any(f => (f & HighwayStage.PathGrid.Road) != 0);
        var nearest = RoadDistance(grid);
        UpdateDistance(grid, nearest, [.. keptEnds.Keys]);
        exits = [.. exits
            .OrderByDescending(e => e.Radius < 2.4f ? e.Radius : 3f)
            .ThenBy(e => nearest[grid.CellOf(e.Lead)])];

        var roadLayer = new RoadLayer(world, ctx.Library, ctx.Session, ctx.Captures, ctx.Orders, ctx.TunnelGround, ctx.Kept);
        int tooFar = 0, noPath = 0;
        var otherLeads = new Dictionary<HighwayStage.Exit, Queue<float>>();
        float maxRoad = Math.Max(50, ctx.Options.MaxRoad);
        for (int i = 0; i < exits.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var (poi, exit, lead, radius, from) = exits[i];
            progress?.Report(0.5 + 0.5 * (i + 1) / exits.Count);
            // Its road needs to be joined at one end only.
            if (from is not null && again.Any(p => p.Name == poi.Name && p.X == poi.X && p.Z == poi.Z)) continue;
            int start = grid.CellOf(lead);
            List<int> goals;
            (List<Vector2> Points, RoadPath Path, List<Vector2> Line, float[] Profile, HighwayStage.Exit? To)? laid = from is null ? null : AcrossGap(from, radius);
            if (laid is not null) goals = [];
            else if (from is { IsClosed: true })
            {
                if (!TryAnotherLead(i)) noPath++;
                continue;
            }
            else if (anyRoad)
            {
                // Recomputed as roads are laid, so later roads can end on earlier ones.
                // The spread is 4-way, so it can run up to √2 over the straight distance.
                if (nearest[start] * HighwayStage.Step > maxRoad * 1.42f)
                {
                    if (!TryAnotherLead(i)) tooFar++;
                    continue;
                }
                goals = RoadGoals(grid, start, (int)(maxRoad / HighwayStage.Step), hasRoadBlock, blocksAcross, roadBlock);
                goals.AddRange(keptEnds.Where(e => !e.Value.Used && Vector2.Distance(e.Value.LeadPoint, lead) <= maxRoad).Select(e => e.Key).Except(goals).ToList());
            }
            else
            {
                goals = [.. exits.Where(o => o.Poi != poi && Vector2.Distance(o.Lead, lead) <= maxRoad)
                    .OrderBy(o => Vector2.DistanceSquared(o.Lead, lead)).Take(3).Select(o => grid.CellOf(o.Lead))];
            }
            if (laid is null && goals.Count == 0)
            {
                if (!TryAnotherLead(i)) tooFar++;
                continue;
            }
            // Where the ground a road must keep to (round a prefab, or the road it joins) is too steep on the way to one
            // goal, another may still have a drivable way.
            bool tooLong = false, tooSteep = false;
            while (laid is null && goals.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                if (HighwayStage.FindPath(grid, start, goals, country: true, climb: HighwayStage.GravelClimb) is not { } cells) break;
                var to = keptEnds.GetValueOrDefault(cells[^1]) is { Used: false } keptEnd ? keptEnd : null;
                // With no roads yet the goal is another POI's lead, so there is no paint to end on.
                var end = to?.LeadPoint ?? (anyRoad ? RoadPointIn(world, grid, cells[^1]) : grid.Centre(cells[^1]));
                List<Vector2> points = [exit, .. from is null ? [] : HighwayStage.OnLead(from), lead];
                points.AddRange(cells.Select(grid.Centre).Where(c => Vector2.Distance(c, lead) >= 20 && Vector2.Distance(c, end) >= 20));
                points.Add(end);
                if (to is not null) points.AddRange([.. HighwayStage.OnLead(to).Reverse(), to.Point]);
                float length = 0;
                for (int k = 1; k < points.Count; k++) length += Vector2.Distance(points[k - 1], points[k]);
                if (length > maxRoad * 1.25f) { tooLong = !tooSteep; break; }

                HighwayStage.RoundOffCorners(points, true);
                var path = new RoadPath(points, RoadType.Gravel, radius);
                var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(path.Type));
                var profile = HighwayStage.RwgProfile(world, line, true, grid, HighwayStage.GravelGrade, out bool drivable);
                if (drivable && grid.ClearsStreets(line, true, from, to) && !TunnelBuffer.CrossesRoad(ctx.Tunnels, line, radius, from is not null, to is not null)) laid = (points, path, line, profile, to);
                else
                {
                    tooSteep = true;
                    goals.RemoveAll(g => g == cells[^1]);
                }
            }
            if (laid is not { } way)
            {
                if (TryAnotherLead(i)) continue;
                if (tooLong) tooFar++;
                else noPath++;
                continue;
            }
            var road = new HighwayRoad { Kind = HighwayKind.Country, Type = RoadType.Gravel, Radius = radius, Points = [.. way.Points.Select(v => new[] { v.X, v.Y })] };
            var (drawn, heights) = from is null ? (way.Line, way.Profile) : HighwayStage.OntoKeptRoad(world, ctx.Kept, way.Line, way.Profile, radius, atStart: true);
            if (way.To is not null) (drawn, heights) = HighwayStage.OntoKeptRoad(world, ctx.Kept, drawn, heights, radius, atStart: false);
            roadLayer.Lay(road, way.Path, drawn, heights);
            if (way.To is not null)
            {
                way.To.Used = true;
                facing.Remove(way.To);
            }
            if (from is not null)
            {
                again.Add(new()
                {
                    Name = poi.Name, X = poi.X, Z = poi.Z, Rotation = poi.Rotation, Seed = poi.Seed, Drawn = true, Order = poi.Order, BuildOrder = road.BuildOrder,
                    Road = road, RoadOrder = ctx.NextOrder++,
                });
            }
            else
            {
                poi.Road = road;
                poi.RoadOrder = ctx.NextOrder++;
            }
            // The drawn line cuts corners, so it can miss cells of the route. Mark the cells it runs through: they hold paint.
            var painted = way.Line.Select(grid.CellOf).Distinct().ToList();
            grid.MarkLaidRoad(painted);
            foreach (int c in painted)
                hasRoadBlock[(c % w) / roadBlock + (c / w) / roadBlock * blocksAcross] = true;
            anyRoad = true;
            UpdateDistance(grid, nearest, painted);
        }
        if (noExit > 0) notes.Add($"{noExit} POI{(noExit == 1 ? " has" : "s have")} no road exit, so no road.");
        if (tooFar > 0) notes.Add($"{tooFar} POI{(tooFar == 1 ? " is" : "s are")} more than {maxRoad:0} m from a road, so no road.");
        if (noPath > 0) notes.Add($"{noPath} POI{(noPath == 1 ? " has" : "s have")} no way to a road that is not blocked or too steep, so no road.");
        return again;

        // The road from the end of a kept one can turn somewhere else than at first. Then that is the next to be laid.
        bool TryAnotherLead(int i)
        {
            if (exits[i].From is not { } from) return false;
            if (!otherLeads.TryGetValue(from, out var left))
                otherLeads[from] = left = new(new float[] { 30, 40, 20, 50, 60, 10 }.Where(l => from.IsClosed || l != from.LeadLength));
            while (left.TryDequeue(out float length))
            {
                // A corner of the area right at the end does no harm, as nothing is drawn there.
                bool free = true;
                for (float ahead = 10; ahead <= length; ahead += 2)
                    free &= from.Point + from.Direction * ahead is var p && !ctx.Kept!.Contains((int)p.X, (int)p.Y) && grid.IsFree(p);
                if (!free) continue;
                from.LeadLength = length;
                from.IsClosed = false;
                exits.Insert(i + 1, exits[i] with { Lead = from.LeadPoint });
                return true;
            }
            return false;
        }

        // Straight on to another kept road that starts close by.
        (List<Vector2>, RoadPath, List<Vector2>, float[], HighwayStage.Exit?)? AcrossGap(HighwayStage.Exit from, float radius)
        {
            foreach (var to in facing.Where(e => e.IsClosed || !e.Used).OrderBy(e => Vector2.DistanceSquared(e.Point, from.Point)))
                if (HighwayStage.AcrossGap(grid, ctx.Kept!, from, to, radius) is { } line && !TunnelBuffer.CrossesRoad(ctx.Tunnels, line, radius, fromKeptRoad: true, toKeptRoad: true))
                    return (line, new RoadPath(line, RoadType.Gravel, radius), line, HighwayStage.RwgProfile(world, line, true, grid, HighwayStage.GravelGrade, out _), to);
            return null;
        }
    }

    /// <summary>
    /// Where a gravel road ends in a road cell: its centre if that is on road paint, else the cell's road pixel nearest to
    /// it, since a road can touch only the cell's edge and a narrow track would stop short of it (#840).
    /// </summary>
    private static Vector2 RoadPointIn(World world, HighwayStage.PathGrid grid, int cell)
    {
        const int step = HighwayStage.Step;
        var centre = grid.Centre(cell);
        if (world.Roads is not { } roads || RoadPaint.IsRoad(roads[(int)centre.X, (int)centre.Y])) return centre;
        var nearest = centre;
        float best = float.MaxValue;
        int x0 = cell % grid.Width * step, z0 = cell / grid.Width * step;
        for (int z = z0; z < z0 + step; z++)
            for (int x = x0; x < x0 + step; x++)
            {
                if (!RoadPaint.IsRoad(roads[x, z])) continue;
                var pixel = new Vector2(x + 0.5f, z + 0.5f);
                float distance = Vector2.DistanceSquared(pixel, centre);
                if (distance >= best) continue;
                best = distance;
                nearest = pixel;
            }
        return nearest;
    }

    /// <summary>Each cell's distance, in cells, to the nearest road cell (a breadth-first spread, 4-way).</summary>
    private static int[] RoadDistance(HighwayStage.PathGrid grid)
    {
        int w = grid.Width;
        var dist = new int[w * w];
        Array.Fill(dist, int.MaxValue / 2);
        var queue = new Queue<int>();
        for (int i = 0; i < dist.Length; i++)
            if ((grid.Flags[i] & HighwayStage.PathGrid.Road) != 0) { dist[i] = 0; queue.Enqueue(i); }
        Spread(w, dist, queue);
        return dist;
    }

    private static void UpdateDistance(HighwayStage.PathGrid grid, int[] dist, List<int> cells)
    {
        var queue = new Queue<int>();
        foreach (int c in cells) { dist[c] = 0; queue.Enqueue(c); }
        Spread(grid.Width, dist, queue);
    }

    private static void Spread(int w, int[] dist, Queue<int> queue)
    {
        while (queue.TryDequeue(out int i))
        {
            int cx = i % w, cz = i / w, d = dist[i] + 1;
            if (cx > 0 && dist[i - 1] > d) { dist[i - 1] = d; queue.Enqueue(i - 1); }
            if (cx < w - 1 && dist[i + 1] > d) { dist[i + 1] = d; queue.Enqueue(i + 1); }
            if (cz > 0 && dist[i - w] > d) { dist[i - w] = d; queue.Enqueue(i - w); }
            if (cz < w - 1 && dist[i + w] > d) { dist[i + w] = d; queue.Enqueue(i + w); }
        }
    }

    /// <summary>The nearest road cells to <paramref name="start"/>, a few spread out, as the A*'s goals.</summary>
    private static List<int> RoadGoals(HighwayStage.PathGrid grid, int start, int reach, bool[] hasRoadBlock, int blocksAcross, int roadBlock)
    {
        int w = grid.Width, sx = start % w, sz = start / w;
        int zMin = Math.Max(0, sz - reach), zMax = Math.Min(w - 1, sz + reach);
        int xMin = Math.Max(0, sx - reach), xMax = Math.Min(w - 1, sx + reach);
        int reachSq = reach * reach;
        var flags = grid.Flags;
        var found = new List<(int Cell, int D2)>();
        int bz0 = zMin / roadBlock, bz1 = zMax / roadBlock;
        int bx0 = xMin / roadBlock, bx1 = xMax / roadBlock;
        for (int bz = bz0; bz <= bz1; bz++)
        {
            int blockRow = bz * blocksAcross;
            int cz0 = Math.Max(zMin, bz * roadBlock), cz1 = Math.Min(zMax, (bz + 1) * roadBlock - 1);
            for (int bx = bx0; bx <= bx1; bx++)
            {
                if (!hasRoadBlock[bx + blockRow]) continue;
                int cx0 = Math.Max(xMin, bx * roadBlock), cx1 = Math.Min(xMax, (bx + 1) * roadBlock - 1);
                for (int z = cz0; z <= cz1; z++)
                {
                    int dz = z - sz, dz2 = dz * dz, row = z * w;
                    for (int x = cx0; x <= cx1; x++)
                    {
                        int c = x + row;
                        byte f = flags[c];
                        if ((f & HighwayStage.PathGrid.Road) == 0
                            || (f & (HighwayStage.PathGrid.Blocked | HighwayStage.PathGrid.NoJoin)) != 0) continue;
                        int dx = x - sx;
                        int d2 = dx * dx + dz2;
                        if (d2 <= reachSq) found.Add((c, d2));
                    }
                }
            }
        }
        var goals = new List<int>();
        foreach (var (c, _) in found.OrderBy(f => f.D2).ThenBy(f => f.Cell))
        {
            if (goals.Any(g => Math.Abs(g % w - c % w) + Math.Abs(g / w - c / w) < 4)) continue;
            goals.Add(c);
            if (goals.Count >= 8) break;
        }
        return goals;
    }
}
