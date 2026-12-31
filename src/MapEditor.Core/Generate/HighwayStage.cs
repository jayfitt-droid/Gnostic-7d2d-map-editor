using System.Collections;
using System.Numerics;
using System.Text.Json.Serialization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Generate;

/// <summary>The highways stage's settings.</summary>
public sealed class HighwayOptions : IJsonOnDeserializing
{
    public int Seed { get; set; } = 1;

    /// <summary>How much the seed bends routes (0 for no seeded bends): route cost varies by up to this share across the map.</summary>
    public float Wiggle { get; set; } = 0.15f;

    /// <summary>The longest stretch of water, in metres, a highway may cross on a causeway; wider water is gone round.</summary>
    public int CausewayMax { get; set; } = 120;

    /// <summary>After RWG's rules, join any group of towns cut off from the rest to its nearest neighbours.</summary>
    public bool JoinUp { get; set; } = true;

    /// <summary>
    /// RWG lets two towns be joined by two highways, which leave by different exits and run side by side. Off (the
    /// default): one highway per pair, and a gateway with no other town to reach runs a country road to a highway.
    /// </summary>
    public bool SecondRoad { get; set; }

    /// <summary>
    /// Join groups of towns on separate islands with bridges: the game's rwg_bridge pieces in a straight line
    /// north-south or east-west, with the water left open under them. Used by the join-up pass.
    /// On for new settings. Older saves without the setting load with it off.
    /// </summary>
    public bool Bridges { get; set; } = true;

    /// <summary>The longest stretch of water, in metres, a bridge may cross.</summary>
    public int BridgeMax { get; set; } = 1500;

    /// <summary>
    /// After every island is joined, bridge islands straight across too when the way round over the bridges takes
    /// <see cref="HighwayStage.ShortcutHops"/> or more of them.
    /// </summary>
    public bool BridgeShortcuts { get; set; }

    /// <summary>Put car wrecks on bridge decks, about one per 100-150 m (chosen from <see cref="Seed"/>). On by default; saves from before it was added load with it on.</summary>
    public bool DeckWrecks { get; set; } = true;

    /// <summary>Keep bridges off in saves and presets from before the field was added.</summary>
    void IJsonOnDeserializing.OnDeserializing() => Bridges = false;

    public HighwayOptions Clone() => (HighwayOptions)MemberwiseClone();
}

[JsonConverter(typeof(JsonStringEnumConverter<HighwayKind>))]
public enum HighwayKind
{
    /// <summary>RWG's: a gateway to a nearby town.</summary>
    Highway,
    /// <summary>RWG's: between neighbouring gateways of a big city.</summary>
    Ring,
    /// <summary>RWG's: a gravel road from a town without gateways (or a gateway left unjoined) to the nearest highway.</summary>
    Country,
    /// <summary>Extra: joins a group of towns cut off from the rest.</summary>
    JoinUp,
    /// <summary>Extra: a bridge between islands (prefabs, not road paint), which two join-up roads lead to.</summary>
    Bridge,
}

/// <summary>One road the stage drew, with the ground and road pixels it replaced, so it can be taken out exactly.</summary>
public sealed class HighwayRoad : IOrderedGround
{
    public HighwayKind Kind { get; set; }
    public RoadType Type { get; set; }
    public float Radius { get; set; }

    /// <summary>Control points in grid metres, [x, z].</summary>
    public List<float[]> Points { get; set; } = [];

    /// <summary>The cells it changed and what they held before, compressed (see <see cref="GroundRecord"/>).</summary>
    public byte[] Ground { get; set; } = [];

    /// <summary>Where a Keep area cut it: its bank or cutting fades out here, outside the area (#1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? Tail { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long GroundOrder { get; set; }

    /// <summary>When it was built among the roads, POIs and organic towns (<see cref="IOrderedGround"/>), or 0 in a project without Keep areas (#1006).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int BuildOrder { get; set; }

    /// <summary>A bridge's pieces, taken out with it.</summary>
    public List<PlacedPrefab> Prefabs { get; set; } = [];

    public HighwayRoad Clone() => new()
    {
        Kind = Kind,
        Type = Type,
        Radius = Radius,
        Points = [.. Points.Select(p => (float[])p.Clone())],
        Ground = Ground, Tail = Tail, GroundOrder = GroundOrder, BuildOrder = BuildOrder,
        Prefabs = [.. Prefabs.Select(p => p.Clone())],
    };

    public float Length
    {
        get
        {
            float l = 0;
            for (int i = 1; i < Points.Count; i++) l += MathF.Sqrt(MathF.Pow(Points[i][0] - Points[i - 1][0], 2) + MathF.Pow(Points[i][1] - Points[i - 1][1], 2));
            return l;
        }
    }
}

/// <summary>What a highways run did.</summary>
public sealed record HighwayResult(List<HighwayRoad> Added, List<string> Notes, int Removed)
{
    public float Kilometres => StagePlacementCounts.RoadKilometres(Added);
}

/// <summary>
/// RWG's highways (HighwayPlanner.Plan): gateway towns, largest first, join the cheapest of their three nearest
/// towns; big cities get a ring between their gateways; towns without gateways get a gravel road to the nearest
/// highway. Routes come from RWG's A* on a 10 m grid (PathingUtils.FindDetailedPath) and its height smoothing
/// (Path.ProcessPath). Extras: a join-up so every town can be reached, short causeways over water, and a seeded
/// wiggle so re-rolls give other routes. Works from the street tiles in the world, so RWG worlds' towns count too.
/// </summary>
public static partial class HighwayStage
{
    /// <summary>RWG's pathing grid (PATHING_GRID_TILE_SIZE).</summary>
    public const int Step = 10;

    /// <summary>RWG's highway: 4 lanes, half-width 9 m; country road: 2 lanes, 4.5 m.</summary>
    public const float HighwayRadius = 9, CountryRadius = 4.5f;

    private static float RoadReach(bool country) => country
        ? CountryRadius + RoadPath.BlendFor(RoadType.Gravel)
        : HighwayRadius + RoadPath.BlendFor(RoadType.Asphalt);

    /// <summary>Straight run out of a town exit before the route may turn, so the road meets the street square.</summary>
    private const float Lead = 30;
    private const int EdgeCells = 3;

    private static bool InsideRoadGrid(int x, int z, int width) =>
        x >= EdgeCells && z >= EdgeCells && x < width - EdgeCells && z < width - EdgeCells;

    private static float MaxRoadStep(bool country) => country ? 12 : 11;

    private static float RoadHeightCost(float rise, bool country) =>
        (country ? rise : MathF.Max(0, rise - 0.5f) * 3) * 0.2f;

    // ---- the towns, read from the street tiles in the world ----

    public sealed class Tile(GridRect rect, int exits, bool gateway)
    {
        public GridRect Rect { get; } = rect;
        public int Exits { get; } = exits;
        public bool Gateway { get; } = gateway;
        /// <summary>The town it is in. Not set in a placed group that no road can leave, nor on a loose tile without a street.</summary>
        public Town Town { get; set; } = null!;

        /// <summary>The placed group the tile is part of, and the group's closed site.</summary>
        internal PlacedPoiGroup? Group { get; init; }
        internal PlacedGroupSites.Site? Site { get; init; }

        /// <summary>
        /// Whether a road can leave the tile's group on this side: the straight lead stays outside the group's site.
        /// Always true for a tile without a group.
        /// </summary>
        internal bool LeavesGroup(int dir)
        {
            if (Site is null) return true;
            for (int ahead = 1; ahead <= Lead; ahead++)
            {
                var p = ExitPoint(dir) + Outward(dir) * ahead;
                if (Site.Contains((int)p.X, (int)p.Y)) return false;
            }
            return true;
        }

        public Vector2 ExitPoint(int dir) => dir switch
        {
            0 => new(Rect.X0 + 75, Rect.Z1 - 1),
            1 => new(Rect.X1 - 1, Rect.Z0 + 75),
            2 => new(Rect.X0 + 75, Rect.Z0),
            _ => new(Rect.X0, Rect.Z0 + 75),
        };
    }

    public sealed class Exit(Tile tile, int dir)
    {
        public Tile Tile { get; } = tile;
        public int Dir { get; } = dir;
        public Vector2 Point => End ?? Tile.ExitPoint(Dir);

        /// <summary>Where an organic town's main street from this exit ends, at the edge of its outskirts (#699). Roads start there.</summary>
        internal Vector2? End { get; init; }

        /// <summary>The way a road goes on: 0 north, 1 east, 2 south, 3 west. A main street that bends can end another way than <see cref="Dir"/>.</summary>
        internal int Heading { get; init; } = dir;

        public Vector2 LeadPoint => Point + Direction * LeadLength;
        public bool Used { get; set; }

        /// <summary>Set for the end of a kept road at the edge of a Keep area (#1006), whose way out can have any angle.</summary>
        internal Vector2? Way { get; init; }
        internal bool EndsKeptRoad => Way is not null;

        /// <summary>That end is the deck of a bridge of the stage.</summary>
        internal bool IsBridge { get; init; }

        internal Vector2 Direction => Way ?? Outward(Heading);
        internal float LeadLength { get; set; } = Lead;

        /// <summary>That end is where the gravel road of a wilderness POI was cut, so it can be only a stub.</summary>
        internal bool EndsPoiRoad { get; init; }

        /// <summary>No road can leave here: there is no room for a straight lead beside a Keep area.</summary>
        internal bool IsClosed { get; set; }

        internal bool CountryOnly { get; set; }

        /// <summary>How far ahead a road from here has its paint. An organic town's own street ends at the exit.</summary>
        internal float RoadAhead => End is null ? 1 : Lead / 2;

        /// <summary>That is in a Keep area, so what lies there tells nothing of a road outside.</summary>
        internal bool LeadsIntoArea { get; set; }

        /// <summary>Whether a point lies on the straight way out, at most this far ahead and to the side.</summary>
        internal bool IsOnWayOut(Vector2 p, float length, float side)
        {
            p -= Point;
            float ahead = Vector2.Dot(p, Direction);
            return ahead >= -1 && ahead <= length && MathF.Abs(Vector2.Dot(p, new(-Direction.Y, Direction.X))) <= side;
        }
    }

    public sealed class Town
    {
        public int Id { get; init; }
        public List<Tile> Tiles { get; } = [];
        public List<Exit> Exits { get; } = [];
        public bool SpawnGateway { get; set; }
        public bool Big { get; set; }
        public Vector2 Centre { get; set; }

        /// <summary>The land of an organic town's outskirts, which roads go round; empty for other towns.</summary>
        internal GridRect Outskirts { get; set; } = GridRect.Empty;
        public Dictionary<Town, int> Links { get; } = [];

        /// <summary>The towns its streets run straight into: a placed group and what stands against it.</summary>
        internal HashSet<Town> Touching { get; } = [];

        /// <summary>Set when this is no town, but the roads that a Keep area kept (#1006). They come after the real towns in a list.</summary>
        internal KeptRoadFacts? KeptRoads { get; init; }
        public IEnumerable<Tile> Gateways => Tiles.Where(t => t.Gateway);
    }

    internal static Vector2 Outward(int dir) => dir switch { 0 => new(0, 1), 1 => new(1, 0), 2 => new(0, -1), _ => new(-1, 0) };

    /// <summary>The grid position of an edge neighbour, allowing the generator's one-metre tolerance.</summary>
    internal static (int X, int Z)? AdjacentStreetTile(GridRect tile, int dir, Func<(int, int), bool> hasTile)
    {
        var o = Outward(dir);
        int x = tile.X0 + (int)o.X * (tile.X1 - tile.X0), z = tile.Z0 + (int)o.Y * (tile.Z1 - tile.Z0);
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (hasTile((x + dx, z + dz))) return (x + dx, z + dz);
        return null;
    }

    /// <summary>
    /// Returns the index of the last shape word after rwg_tile, ignoring case and stripping each word from its
    /// first digit onward. Returns -1 if no word matches.
    /// </summary>
    public static int ShapeOf(string name)
    {
        var parts = name.Split('_');
        for (int i = parts.Length - 1; i >= 2; i--)
        {
            string token = parts[i].ToLowerInvariant();
            int digit = token.AsSpan().IndexOfAny("0123456789");
            if (digit >= 0) token = token[..digit];
            int shape = Array.IndexOf(TownGenerator.ShapeNames, token);
            if (shape >= 0) return shape;
        }
        return -1;
    }

    /// <summary>
    /// The street shape roads can use, or -1. Airport tiles, runways and taxiways have a shape word in their name,
    /// but no street (#813).
    /// </summary>
    internal static int StreetShapeOf(PrefabInfo tile)
    {
        if (string.Equals(tile.District, "airport", StringComparison.OrdinalIgnoreCase)) return -1;
        foreach (string part in tile.Name.Split('_'))
            if (part.TrimEnd("0123456789".ToCharArray()).ToLowerInvariant() is "runway" or "taxiway") return -1;
        return ShapeOf(tile.Name);
    }

    /// <summary>
    /// The exits (N, E, S, W = 1, 2, 4, 8) of a street tile placed with <paramref name="rotation"/>, or 0 if it has no
    /// known street. The map draws the same streets that roads can use (#1000).
    /// </summary>
    public static int StreetExits(PrefabInfo tile, int rotation)
    {
        int shape = StreetShapeOf(tile);
        if (shape < 0) return 0;
        int turns = 0;
        for (int r = 0; r < 4; r++)
            if (TownGenerator.TileRotation(tile, r) == (rotation & 3)) { turns = r; break; }
        return TownGenerator.ShapeExitsAt(shape, turns);
    }

    /// <summary>
    /// Reads the street tiles and their real exits, keyed by the corner of each footprint. A tile whose street shape
    /// isn't known has no exits.
    /// </summary>
    internal static Dictionary<(int X, int Z), (PrefabInstance Prefab, Tile Tile)> ReadStreetTiles(World world, PrefabLibrary library)
    {
        var tiles = new Dictionary<(int, int), (PrefabInstance, Tile)>();
        var sites = world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!)
            .ToDictionary(g => g.Key, g => PlacedGroupSites.For(world, library, g));
        foreach (var p in world.Prefabs)
        {
            if (library.Find(p.Name) is not { IsStreetTile: true } info) continue;
            int exits = StreetExits(info, p.Rotation);
            var rect = PrefabPlacer.Footprint(world, p, library);
            var tile = new Tile(rect, exits, info.District == "gateway")
            {
                Group = p.Group,
                Site = p.Group is { } group ? sites[group] : null,
            };
            if (exits == 0) tiles.TryAdd((rect.X0, rect.Z0), (p, tile));
            else tiles[(rect.X0, rect.Z0)] = (p, tile);
        }
        return tiles;
    }

    /// <summary>
    /// Groups the world's street tiles into towns (tiles touching edge to edge) and finds their open exits. Each placed
    /// group is one town of its own (#801), or none if no road can leave it. Other tiles of unknown shape belong to no town.
    /// </summary>
    public static List<Town> ReadTowns(World world, PrefabLibrary library, RwgMixer mixer, IEnumerable<TownSite> sites)
    {
        sites = [.. sites];
        var tiles = ReadStreetTiles(world, library);
        Func<(int, int), bool> hasTile = tiles.ContainsKey;
        Tile? Neighbour(Tile t, int dir) => AdjacentStreetTile(t.Rect, dir, hasTile) is { } pos ? tiles[pos].Tile : null;

        var siteOf = new Dictionary<(int, int), TownSite>();
        foreach (var s in sites)
            foreach (var c in s.AllCells) siteOf[c] = s;
        var types = mixer.Townships.ToDictionary(t => t.Name, StringComparer.OrdinalIgnoreCase);

        var towns = new List<Town>();
        var seen = new HashSet<Tile>();
        var groupTiles = tiles.Values.Select(entry => entry.Tile).Where(t => t.Group is not null).ToLookup(t => t.Group!);
        foreach (var start in tiles.Values.Select(entry => entry.Tile).OrderBy(t => t.Rect.Z0).ThenBy(t => t.Rect.X0))
        {
            if (start.Exits == 0 && start.Group is null || !seen.Add(start)) continue;
            var town = new Town { Id = towns.Count };
            if (start.Group is { } group)
            {
                AddGroup(town, groupTiles[group]);
                continue;
            }
            var queue = new Queue<Tile>([start]);
            while (queue.TryDequeue(out var t))
            {
                t.Town = town;
                town.Tiles.Add(t);
                for (int dir = 0; dir < 4; dir++)
                    if (Neighbour(t, dir) is { Group: null, Exits: not 0 } n && seen.Add(n)) queue.Enqueue(n);
            }
            foreach (var t in town.Tiles)
                for (int dir = 0; dir < 4; dir++)
                    if ((t.Exits & (1 << dir)) != 0 && Neighbour(t, dir) is null) town.Exits.Add(new Exit(t, dir));
            town.Centre = CentreOf(town.Tiles);

            // The township it was planned as, if the town sites stage made it; otherwise read it from the tiles.
            var site = town.Tiles.Select(t => ((t.Rect.X0 + 75) / TownSiteStage.Cell, (t.Rect.Z0 + 75) / TownSiteStage.Cell))
                .Select(c => siteOf.GetValueOrDefault(c)).FirstOrDefault(s => s is not null);
            if (site is not null && types.TryGetValue(site.Township, out var type))
            {
                town.SpawnGateway = type.SpawnGateway && town.Gateways.Any();
                town.Big = type.IsBig;
            }
            else
            {
                town.SpawnGateway = town.Gateways.Any();
                town.Big = town.Tiles.Count >= BigTown;
            }
            towns.Add(town);
        }

        // A town whose streets all stay inside it (a small Old West town) gets the outer edge facing the nearest
        // other town as its exit, so a road can still reach it.
        foreach (var town in towns.Where(t => t.Exits.Count == 0))
        {
            var near = towns.Where(o => o != town).OrderBy(o => Vector2.DistanceSquared(o.Centre, town.Centre)).FirstOrDefault()?.Centre
                       ?? new Vector2(world.Size / 2f, world.Size / 2f);
            (Tile Tile, int Dir)? best = null;
            foreach (var t in town.Tiles)
                for (int dir = 0; dir < 4; dir++)
                    if (Neighbour(t, dir) is null && (best is null || Vector2.DistanceSquared(t.ExitPoint(dir), near) < Vector2.DistanceSquared(best.Value.Tile.ExitPoint(best.Value.Dir), near)))
                        best = (t, dir);
            if (best is { } b) town.Exits.Add(new Exit(b.Tile, b.Dir));
        }

        foreach (var outskirts in sites.Select(s => s.Outskirts).OfType<TownOutskirts>())
            LeaveFromMainStreets(towns, outskirts);

        foreach (var town in towns.Where(t => t.Tiles[0].Group is not null))
            foreach (var t in town.Tiles)
                foreach (var n in StreetsMetOutside(t, tiles))
                {
                    // A group left out above has no town.
                    if (n.Town is null) continue;
                    town.Touching.Add(n.Town);
                    n.Town.Touching.Add(town);
                }
        return towns;

        // Roads join a group at the gateways on its outer edge, or at its other streets there if it has no such gateway.
        void AddGroup(Town town, IEnumerable<Tile> members)
        {
            town.Tiles.AddRange(members);
            seen.UnionWith(town.Tiles);
            var open = (from t in town.Tiles
                        from dir in Enumerable.Range(0, 4)
                        where (t.Exits & (1 << dir)) != 0 && Neighbour(t, dir) is null && t.LeavesGroup(dir)
                        select new Exit(t, dir)).ToList();
            if (open.Count == 0) return;
            foreach (var t in town.Tiles) t.Town = town;
            town.SpawnGateway = open.Any(e => e.Tile.Gateway);
            town.Exits.AddRange(open.Where(e => e.Tile.Gateway == town.SpawnGateway));
            town.Big = town.Tiles.Count >= BigTown;
            town.Centre = CentreOf(town.Tiles);
            towns.Add(town);
        }
    }

    /// <summary>
    /// Makes the roads of an organic town leave from the ends of its main streets, as its POIs and streets are in the way
    /// nearer the tiles. Its other exits belong to the outskirts.
    /// </summary>
    private static void LeaveFromMainStreets(List<Town> towns, TownOutskirts outskirts)
    {
        foreach (var town in towns)
        {
            var ends = (from e in town.Exits
                        from g in outskirts.Gates
                        where g.X == e.Tile.Rect.X0 && g.Z == e.Tile.Rect.Z0 && g.Dir == e.Dir
                        select new Exit(e.Tile, e.Dir) { End = new Vector2(g.EndX, g.EndZ), Heading = g.Heading }).ToList();
            if (ends.Count == 0) continue;
            town.Outskirts = outskirts.Area;
            town.Exits.Clear();
            town.Exits.AddRange(ends);
            return;
        }
    }

    /// <summary><paramref name="keepClear"/> with the land of the organic towns: roads go round it, not through its streets.</summary>
    private static IReadOnlyList<GridRect> RoundOutskirts(List<Town> towns, IReadOnlyList<GridRect>? keepClear) =>
        [.. keepClear ?? [], .. towns.Select(t => t.Outskirts).Where(r => !r.IsEmpty)];

    /// <summary>The tiles outside a group's tile's own group whose street meets its street.</summary>
    private static IEnumerable<Tile> StreetsMetOutside(Tile tile, Dictionary<(int X, int Z), (PrefabInstance Prefab, Tile Tile)> tiles)
    {
        for (int dir = 0; dir < 4; dir++)
            if ((tile.Exits & (1 << dir)) != 0 && AdjacentStreetTile(tile.Rect, dir, tiles.ContainsKey) is { } pos
                && tiles[pos].Tile is var n && n.Group != tile.Group && (n.Exits & (1 << ((dir + 2) & 3))) != 0)
                yield return n;
    }

    /// <summary>How many tiles make a town big, when no town site gives its type.</summary>
    private const int BigTown = 60;

    private static Vector2 CentreOf(List<Tile> tiles) => new((float)tiles.Average(t => (t.Rect.X0 + t.Rect.X1) / 2.0),
        (float)tiles.Average(t => (t.Rect.Z0 + t.Rect.Z1) / 2.0));

    /// <summary>
    /// Notes the placed groups with street tiles that <see cref="ReadTowns"/> left out, but not one whose street runs
    /// into a town beside it.
    /// </summary>
    private static void NoteGroupsWithoutExit(World world, PrefabLibrary library, List<Town> towns, List<string> notes)
    {
        if (!world.Prefabs.Any(p => p.Group is not null)) return;
        var joined = towns.Select(t => t.Tiles[0].Group).OfType<PlacedPoiGroup>().ToHashSet();
        var tiles = ReadStreetTiles(world, library);
        int left = tiles.Values.Select(entry => entry.Tile).Where(t => t.Group is { } g && !joined.Contains(g))
            .GroupBy(t => t.Group).Count(g => !g.Any(t => StreetsMetOutside(t, tiles).Any(n => n.Group is null || joined.Contains(n.Group))));
        if (left > 0)
            notes.Add($"{left} placed POI group{(left == 1 ? " has" : "s have")} no street exit on the outer edge, so no road goes there.");
    }

    // ---- the pathing grid and RWG's A* ----

    internal sealed partial class PathGrid : IDisposable
    {
        /// <summary>How far round a prefab, in metres, a road keeps to its ground.</summary>
        public const int HoldReach = 20;

        /// <summary><see cref="NoJoin"/>: a bridge's ramps, where no other road may join a highway.</summary>
        public const byte Blocked = 1, Water = 2, Road = 4, Prefab = 8, NoJoin = 16;
        public const byte HighwayClearance = 32, CountryClearance = 64;

        /// <summary>
        /// Road paint on a <see cref="Water"/> or <see cref="NoJoin"/> cell (a causeway, a bridge's ramps). It isn't
        /// <see cref="Road"/>, so routes don't share it, but no bridge is planned beside it.
        /// </summary>
        public const byte UnsharedRoad = 128;

        /// <summary>How far round a bridge no road may join a highway, so none drops off its ramps.</summary>
        public const int BridgeRamp = 80;
        public int Width { get; }
        public float[] Height { get; }
        public byte[] Flags { get; }
        public float[] Wiggle { get; }

        /// <summary>
        /// The ground a road must keep to in each cell, or NaN: a prefab's own ground (towns included) inside it and
        /// for <see cref="HoldReach"/> around it, so a road meets a street tile or POI level, as RWG's poiHeightMask
        /// holds its roads to the flattened ground.
        /// </summary>
        public float[] Hold { get; }

        private readonly int _size;
        private readonly Grid<ushort>? _ground;
        private readonly Grid<byte>? _water;
        private FrozenGrid<ushort>? _frozenGround;
        private FrozenGrid<byte>? _frozenWater;
        private const int StreetBucket = PrefabPlacer.StreetTileSize;
        private readonly Dictionary<(int X, int Z), List<GridRect>> _streets = [];
        /// <summary>The Keep areas with what stands in them. No road may go there (<see cref="KeepsOut"/>).</summary>
        private readonly KeptRegion? _kept;
        /// <summary>
        /// The cells that are blocked only because a tunnel in the Keep areas is near. The road out of that tunnel goes over them.
        /// </summary>
        private readonly HashSet<int> _nearTunnels = [];

        public byte HighestWaterOnLine(bool alongZ, int line, int start, int end, byte minimum)
        {
            if (_water is null && _frozenWater is null) return minimum;
            byte highest = minimum;
            for (int along = Math.Max(0, start); along < Math.Min(_size, end); along++)
            {
                int x = alongZ ? line : along, z = alongZ ? along : line;
                byte level = ReadWater(x, z);
                if (level > highest && ReadGround(x, z) <= level + 0.5f)
                    highest = level;
            }
            return highest;
        }

        public PathGrid(World world, PrefabLibrary library, HighwayOptions options, bool detach = false, bool shareRoads = true, KeptRegion? kept = null)
        {
            _size = world.Size;
            _kept = kept;
            _ground = detach ? null : world.Height;
            _water = detach ? null : world.Water;
            int w = Width = world.Size / Step;
            Height = new float[w * w];
            Flags = new byte[w * w];
            Wiggle = new float[w * w];
            Hold = new float[w * w];
            if (shareRoads)
            {
                _roadPoints = new Vector2[w * w];
                _roadEdges = new byte[w * w];
                _nearRoad = new int[w * w];
                _roadDistance = new byte[w * w];
            }
            else
            {
                _roadPoints = [];
                _roadEdges = [];
                _nearRoad = [];
                _roadDistance = [];
            }
            LegacyRoad = new bool[w * w];
            Array.Fill(Hold, float.NaN);
            var noise = new Noise(options.Seed);
            float wiggle = Math.Clamp(options.Wiggle, 0, 2);
            var water = world.Water;
            var roads = world.Roads;
            Parallel.For(0, w, cz =>
            {
                for (int cx = 0; cx < w; cx++)
                {
                    int i = cx + cz * w, x = cx * Step + Step / 2, z = cz * Step + Step / 2;
                    float h = World.HeightToMetres(world.Height[x, z]);
                    Height[i] = h;
                    byte wl = water?[x, z] ?? 0;
                    if (wl > 0 && h <= wl + 0.5f)
                    {
                        Flags[i] |= Water;
                        // Over water a road rides a causeway 1 m up, so that is the height its steps climb to.
                        Height[i] = wl + 1;
                    }
                    // Keep clear of the map's very edge, as RWG does.
                    if (!InsideRoadGrid(cx, cz, w)) Flags[i] |= Blocked;
                    // Low-frequency noise, so a re-roll bends whole stretches of road rather than making them weave.
                    float n = noise.Fbm(x / 900f, z / 900f, 3);
                    Wiggle[i] = 1 + wiggle * (n + 1) / 2;
                }
            });

            // Prefabs, town tiles among them, are in the way; roads near them keep to their ground. Round a prefab
            // the ground held is a blend by distance of every prefab within reach, so where two prefabs' reaches
            // overlap a road meets each at its own ground and slopes evenly between them (#32).
            var weightSum = new float[w * w];
            var weightedGround = new float[w * w];
            var insideAny = new bool[w * w];
            foreach (var p in world.Prefabs)
            {
                var f = PrefabPlacer.Footprint(world, p, library);
                if (library.Find(p.Name) is not { } info || info.IsPart) continue;
                // Roads meet a bridge at its deck, not the foot of its pillars.
                float ground = info.RoadLevelAbove(p.Position.Y);
                if (info.IsBridge) MarkNoJoin(f);
                int r = HoldReach / Step;
                for (int cz = Math.Max(0, f.Z0 / Step - r); cz <= Math.Min(w - 1, (f.Z1 - 1) / Step + r); cz++)
                    for (int cx = Math.Max(0, f.X0 / Step - r); cx <= Math.Min(w - 1, (f.X1 - 1) / Step + r); cx++)
                    {
                        int i = cx + cz * w;
                        bool inside = cx >= f.X0 / Step && cx <= (f.X1 - 1) / Step && cz >= f.Z0 / Step && cz <= (f.Z1 - 1) / Step;
                        if (inside)
                        {
                            Flags[i] |= Blocked | Prefab;
                            Hold[i] = ground;
                            insideAny[i] = true;
                            continue;
                        }
                        float x = cx * Step + Step / 2f, z = cz * Step + Step / 2f;
                        float dx = Math.Max(0, Math.Max(f.X0 - x, x - f.X1)), dz = Math.Max(0, Math.Max(f.Z0 - z, z - f.Z1));
                        float weight = 1 / Math.Max(1, MathF.Sqrt(dx * dx + dz * dz));
                        weightSum[i] += weight;
                        weightedGround[i] += weight * ground;
                    }
            }
            foreach (var area in PlacedGroupSites.Read(world, library).Areas)
                for (int cz = Math.Max(0, area.Z0 / Step); cz <= Math.Min(w - 1, (area.Z1 - 1) / Step); cz++)
                    for (int cx = Math.Max(0, area.X0 / Step); cx <= Math.Min(w - 1, (area.X1 - 1) / Step); cx++)
                        Flags[cx + cz * w] |= Blocked | Prefab;
            for (int i = 0; i < weightSum.Length; i++)
                if (weightSum[i] > 0 && !insideAny[i]) Hold[i] = weightedGround[i] / weightSum[i];

            // Water wider than a causeway is gone round: a wet cell further than half of it from dry land blocks.
            int reach = Math.Max(0, options.CausewayMax / 2 / Step);
            if (reach == 0)
            {
                for (int i = 0; i < w * w; i++)
                    if ((Flags[i] & Water) != 0) Flags[i] |= Blocked;
            }
            else
            {
                // Only enqueue shore water cells (distance 1 from dry land) and stop once distance exceeds reach.
                var dist = new int[w * w];
                var queue = new Queue<int>();
                for (int cz = 0; cz < w; cz++)
                {
                    int row = cz * w;
                    for (int cx = 0; cx < w; cx++)
                    {
                        int i = cx + row;
                        if ((Flags[i] & Water) == 0) continue;
                        if ((cx > 0 && (Flags[i - 1] & Water) == 0)
                            || (cx + 1 < w && (Flags[i + 1] & Water) == 0)
                            || (cz > 0 && (Flags[i - w] & Water) == 0)
                            || (cz + 1 < w && (Flags[i + w] & Water) == 0))
                        {
                            dist[i] = 1;
                            queue.Enqueue(i);
                        }
                        else
                        {
                            dist[i] = int.MaxValue;
                        }
                    }
                }
                while (queue.TryDequeue(out int i))
                {
                    int next = dist[i] + 1;
                    if (next > reach) continue;
                    int cx = i % w, cz = i / w;
                    if (cx > 0 && dist[i - 1] > next) { dist[i - 1] = next; queue.Enqueue(i - 1); }
                    if (cx + 1 < w && dist[i + 1] > next) { dist[i + 1] = next; queue.Enqueue(i + 1); }
                    if (cz > 0 && dist[i - w] > next) { dist[i - w] = next; queue.Enqueue(i - w); }
                    if (cz + 1 < w && dist[i + w] > next) { dist[i + w] = next; queue.Enqueue(i + w); }
                }
                for (int i = 0; i < w * w; i++)
                    if ((Flags[i] & Water) != 0 && dist[i] > reach) Flags[i] |= Blocked;
            }
            if (kept is not null)
            {
                foreach (var area in TunnelBuffer.AreasOf(kept.Tunnels)) KeepClear(TunnelBuffer.Expand(area, Step * 2), ofKeptTunnel: true);
                KeepOut(kept);
            }
            if (roads is not null) IndexExistingRoads(roads, shareRoads);
        }

        /// <summary>Marks the Keep areas and the normal reach of a road round them. The roads in them are not there to be shared.</summary>
        private void KeepOut(KeptRegion kept)
        {
            float highway = RoadReach(false), country = RoadReach(true);
            // Work it out before several threads ask for it.
            _ = kept.Distances;
            Parallel.For(0, Flags.Length, i =>
            {
                float distance = kept.DistanceTo(i % Width * Step + Step / 2, i / Width * Step + Step / 2);
                if (distance < highway) Flags[i] |= HighwayClearance;
                if (distance < country) Flags[i] |= CountryClearance | Blocked | Prefab;
            });
        }

        /// <summary>
        /// Whether a road along this line goes into a Keep area or too near one. It may on the straight lead of its exits. The bank
        /// becomes narrower there, and a line that is smoothed can be a little nearer than the route it was made from.
        /// </summary>
        private bool KeepsOut(List<Vector2> line, bool country, Exit? from, Exit? to)
        {
            if (_kept is null) return true;
            float radius = country ? CountryRadius : HighwayRadius, reach = Math.Max(RoadReach(country) - 3, radius + 1);
            for (int i = 0; i < line.Count; i++)
                for (int half = 0; half < (i + 1 < line.Count ? 2 : 1); half++)
                {
                    var p = half == 0 ? line[i] : (line[i] + line[i + 1]) / 2;
                    if (_kept.DistanceTo((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y)) < reach && !OnLead(from, p) && !OnLead(to, p)) return false;
                }
            return true;

            bool OnLead(Exit? exit, Vector2 p) => exit?.IsOnWayOut(p, exit.LeadLength, radius) == true;
        }

        /// <summary>
        /// Sets how far a road runs straight out of an exit near a Keep area before it may turn: to a free cell where there is room for it.
        /// The end of a kept road has a long lead, so that the new road goes on from it without a bend.
        /// </summary>
        internal void FitLead(Exit exit)
        {
            if (_kept is null || !exit.EndsKeptRoad && _kept.DistanceTo((int)exit.LeadPoint.X, (int)exit.LeadPoint.Y) > RoadReach(false) + Step) return;
            float[] lengths = !exit.EndsKeptRoad ? [Lead, 40, 50, 60] : exit.IsBridge ? [ApproachRun, 70, 50]
                : exit.Tile.Gateway ? [60, 50, 40, 30, 70, 80, LongestLead] : [30, 40, 20, 50, 60, 80];
            byte taken = (byte)(Blocked | (exit.CountryOnly || exit.EndsKeptRoad && !exit.Tile.Gateway ? CountryClearance : HighwayClearance));
            if (Fits()) return;
            // A highway that leads nowhere else can start closer to a street or an area than new ones do.
            if (exit.Tile is { Gateway: true, Town: { KeptRoads.GoesOn: false, Touching.Count: 0 } })
            {
                taken = Blocked;
                if (Fits()) return;
            }
            exit.LeadLength = Lead;
            if (exit.EndsKeptRoad) exit.IsClosed = exit.Used = true;

            bool Fits()
            {
                foreach (float length in lengths)
                {
                    exit.LeadLength = length;
                    if (IsFree(length)) return true;
                }
                return false;
            }

            bool IsFree(float length)
            {
                if ((Flags[CellOf(exit.LeadPoint)] & taken) != 0) return false;
                for (float ahead = 2; ahead <= length; ahead += 2)
                    if (exit.Point + exit.Direction * ahead is var p && (_kept.Contains((int)p.X, (int)p.Y) || !this.IsFree(p))) return false;
                return true;
            }
        }

        /// <summary>Whether a road beside a Keep area can go here: on the map, and nothing else than the area is in the way.</summary>
        internal bool IsFree(Vector2 p) => p.X >= 0 && p.Y >= 0 && p.X < _size && p.Y < _size
            && ((Flags[CellOf(p)] & Blocked) == 0 || _kept!.DistanceTo((int)p.X, (int)p.Y) <= RoadReach(true) + Step || _nearTunnels.Contains(CellOf(p)));

        // Capture the bare ground last, before the scratch edit rolls back and restores tool bridges.
        internal void FreezeBridgeGround(World world)
        {
            if (world.Water is not { } water) return;
            _frozenGround = new FrozenGrid<ushort>(world.Height);
            try
            {
                _frozenWater = new FrozenGrid<byte>(water);
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            _frozenGround?.Dispose();
            _frozenWater?.Dispose();
            _frozenGround = null;
            _frozenWater = null;
            lock (_spareBuffers)
            {
                _disposed = true;
                _spareBuffers.Clear();
            }
        }

        // Kept by the grid, not by the thread, so they go when the grid does (#715).
        private readonly Stack<SearchBuffers> _spareBuffers = [];
        private bool _disposed;

        /// <summary>The buffers no search is using now, for tests.</summary>
        internal IReadOnlyCollection<SearchBuffers> SpareBuffers => _spareBuffers;

        internal SearchBuffers RentBuffers()
        {
            lock (_spareBuffers)
                if (_spareBuffers.TryPop(out var spare)) return spare;
            return new SearchBuffers(Width * Width);
        }

        /// <summary>Keeps the buffers for the next search. A disposed grid drops them, so a search may end after it.</summary>
        internal void ReturnBuffers(SearchBuffers buffers)
        {
            lock (_spareBuffers)
                if (!_disposed) _spareBuffers.Push(buffers);
        }

        private float ReadGround(int x, int z) =>
            World.HeightToMetres(_frozenGround?.ReadCell(x, z) ?? _ground![x, z]);

        private byte ReadWater(int x, int z) => _frozenWater?.ReadCell(x, z) ?? _water?[x, z] ?? 0;

        public int CellOf(Vector2 p) =>
            Math.Clamp((int)(p.X / Step), 0, Width - 1) + Math.Clamp((int)(p.Y / Step), 0, Width - 1) * Width;

        /// <summary>Indexes street tiles for the final centreline check and marks cells too close to route through.</summary>
        public void ProtectStreet(GridRect rect)
        {
            if (rect.IsEmpty) return;
            for (int z = rect.Z0 / StreetBucket; z <= (rect.Z1 - 1) / StreetBucket; z++)
                for (int x = rect.X0 / StreetBucket; x <= (rect.X1 - 1) / StreetBucket; x++)
                {
                    if (!_streets.TryGetValue((x, z), out var tiles)) _streets[(x, z)] = tiles = [];
                    tiles.Add(rect);
                }

            float highway = RoadReach(false), country = RoadReach(true);
            int pad = (int)MathF.Ceiling(highway);
            for (int cz = Math.Max(0, (rect.Z0 - pad) / Step); cz <= Math.Min(Width - 1, (rect.Z1 + pad) / Step); cz++)
                for (int cx = Math.Max(0, (rect.X0 - pad) / Step); cx <= Math.Min(Width - 1, (rect.X1 + pad) / Step); cx++)
                {
                    int cell = cx + cz * Width;
                    var p = Centre(cell);
                    float distance = Math.Max(Math.Max(rect.X0 - p.X, p.X - rect.X1), Math.Max(rect.Z0 - p.Y, p.Y - rect.Z1));
                    if (distance < highway) Flags[cell] |= HighwayClearance;
                    if (distance < country) Flags[cell] |= CountryClearance;
                }
        }

        /// <summary>
        /// Whether a new road can go into a plan: <see cref="ClearsStreets"/>, and the check that <see cref="KeepRoadsOffAreas"/> does before the
        /// plan is built.
        /// </summary>
        internal bool IsClear(List<Vector2> line, bool country, Exit? from, Exit? to) => ClearsStreets(line, country, from, to)
            && (_kept is null || !CrossesArea(line, country ? CountryRadius : HighwayRadius, from, to, _kept));

        /// <summary>Checks the drawn segments, since smoothing can move a route inside the clearance of its path cells.</summary>
        /// <param name="acrossGap">For <see cref="AcrossGap"/>, which stays out of the Keep areas itself.</param>
        public bool ClearsStreets(List<Vector2> line, bool country, Exit? from, Exit? to, bool acrossGap = false)
        {
            if (!acrossGap && !KeepsOut(line, country, from, to)) return false;
            float reach = RoadReach(country);
            float radius = country ? CountryRadius : HighwayRadius;
            for (int i = 1; i < line.Count; i++)
            {
                var a = line[i - 1];
                var b = line[i];
                var lo = Vector2.Min(a, b) - new Vector2(reach);
                var hi = Vector2.Max(a, b) + new Vector2(reach);
                for (int z = Math.Max(0, (int)lo.Y / StreetBucket); z <= (int)hi.Y / StreetBucket; z++)
                    for (int x = Math.Max(0, (int)lo.X / StreetBucket); x <= (int)hi.X / StreetBucket; x++)
                    {
                        if (!_streets.TryGetValue((x, z), out var tiles)) continue;
                        foreach (var tile in tiles)
                        {
                            if (lo.X >= tile.X1 || hi.X <= tile.X0 || lo.Y >= tile.Z1 || hi.Y <= tile.Z0) continue;
                            if (OnKeptRoadsWay(from, a, b) || OnKeptRoadsWay(to, a, b)) continue;
                            if ((from is null || !AtExit(from, tile, a, b)) && (to is null || !AtExit(to, tile, a, b))) return false;
                        }
                    }
            }
            return true;

            // A kept road can end right before the street it comes from, and the new one goes straight on there.
            bool OnKeptRoadsWay(Exit? exit, Vector2 a, Vector2 b) => exit is { EndsKeptRoad: true }
                && exit.IsOnWayOut(a, exit.LeadLength, radius) && exit.IsOnWayOut(b, exit.LeadLength, radius);

            bool AtExit(Exit exit, GridRect tile, Vector2 a, Vector2 b)
            {
                // The index holds the tile cut to the map, so a tile across the map's edge still matches its exits (#252).
                if (exit.Tile.Rect.Clamp(_size, _size) != tile) return false;
                var outward = Outward(exit.Dir);
                var across = new Vector2(-outward.Y, outward.X);
                a -= exit.Point;
                b -= exit.Point;
                return Vector2.Dot(a, outward) >= 0 && Vector2.Dot(b, outward) >= 0
                    && MathF.Abs(Vector2.Dot(a, across)) <= radius && MathF.Abs(Vector2.Dot(b, across)) <= radius;
            }
        }

        /// <summary>
        /// The ground held at a point (grid metres), or NaN: between the centres of four held cells, blended
        /// bilinearly, so a road climbs evenly between two prefabs' grounds rather than a step per cell (#32);
        /// else its own cell's.
        /// </summary>
        public float HoldAt(Vector2 p)
        {
            float fx = p.X / Step - 0.5f, fz = p.Y / Step - 0.5f;
            int x0 = (int)MathF.Floor(fx), z0 = (int)MathF.Floor(fz);
            if (x0 >= 0 && z0 >= 0 && x0 + 1 < Width && z0 + 1 < Width)
            {
                float a = Hold[x0 + z0 * Width], b = Hold[x0 + 1 + z0 * Width], c = Hold[x0 + (z0 + 1) * Width], d = Hold[x0 + 1 + (z0 + 1) * Width];
                if (!float.IsNaN(a) && !float.IsNaN(b) && !float.IsNaN(c) && !float.IsNaN(d))
                {
                    float tx = fx - x0, tz = fz - z0;
                    return (a * (1 - tx) + b * tx) * (1 - tz) + (c * (1 - tx) + d * tx) * tz;
                }
            }
            return Hold[CellOf(p)];
        }

        /// <summary>
        /// The bare ground's height in metres at a point (grid metres), to the metre rather than the cell's one sample,
        /// or null over water or off the map.
        /// </summary>
        public float? GroundAt(Vector2 p)
        {
            int x = (int)p.X, z = (int)p.Y;
            if (p.X < 0 || p.Y < 0 || x >= _size || z >= _size) return null;
            if (_ground is null && _frozenGround is null) return null;
            float h = ReadGround(x, z);
            return ReadWater(x, z) is var wl and > 0 && h <= wl + 0.5f ? null : h;
        }

        /// <summary>
        /// Marks an area (grid metres) as taken, as a prefab's footprint is, so no road is routed through it and no bridge is
        /// planned across it; with its approaches, as a bridge's are, kept out of joins.
        /// </summary>
        /// <param name="ofKeptTunnel">For a tunnel in the Keep areas: a road can still go straight out from the end of the one through it.</param>
        public void KeepClear(GridRect area, bool ofKeptTunnel = false)
        {
            // Widened by half a deck and a metre: a new bridge is checked along its centre line.
            int pad = BridgeOp.Width / 2 + 1;
            area = new GridRect(area.X0 - pad, area.Z0 - pad, area.X1 + pad, area.Z1 + pad);
            int w = Width;
            for (int cz = Math.Max(0, area.Z0 / Step); cz <= Math.Min(w - 1, (area.Z1 - 1) / Step); cz++)
                for (int cx = Math.Max(0, area.X0 / Step); cx <= Math.Min(w - 1, (area.X1 - 1) / Step); cx++)
                {
                    int cell = cx + cz * w;
                    if (!ofKeptTunnel) _nearTunnels.Remove(cell);
                    else if ((Flags[cell] & Blocked) == 0) _nearTunnels.Add(cell);
                    Flags[cell] |= Blocked | Prefab;
                }
            MarkNoJoin(area);
        }

        /// <summary>Marks the cells within <see cref="BridgeRamp"/> of a bridge (grid metres) as no place to join a highway.</summary>
        public void MarkNoJoin(GridRect bridge)
        {
            int w = Width;
            for (int cz = Math.Max(0, (bridge.Z0 - BridgeRamp) / Step); cz <= Math.Min(w - 1, (bridge.Z1 + BridgeRamp) / Step); cz++)
                for (int cx = Math.Max(0, (bridge.X0 - BridgeRamp) / Step); cx <= Math.Min(w - 1, (bridge.X1 + BridgeRamp) / Step); cx++)
                    Flags[cx + cz * w] |= NoJoin;
        }

        private int[]? _land;

        /// <summary>Each dry cell's land mass (cells joined edge to edge), or -1 for water.</summary>
        public int[] Land()
        {
            if (_land is not null) return _land;
            int w = Width;
            var land = new int[w * w];
            Array.Fill(land, -1);
            var stack = new Stack<int>();
            int next = 0;
            for (int start = 0; start < land.Length; start++)
            {
                if (land[start] >= 0 || (Flags[start] & Water) != 0) continue;
                land[start] = next;
                stack.Push(start);
                while (stack.TryPop(out int i))
                {
                    int x = i % w, z = i / w;
                    if (x > 0 && land[i - 1] < 0 && (Flags[i - 1] & Water) == 0) { land[i - 1] = next; stack.Push(i - 1); }
                    if (x < w - 1 && land[i + 1] < 0 && (Flags[i + 1] & Water) == 0) { land[i + 1] = next; stack.Push(i + 1); }
                    if (z > 0 && land[i - w] < 0 && (Flags[i - w] & Water) == 0) { land[i - w] = next; stack.Push(i - w); }
                    if (z < w - 1 && land[i + w] < 0 && (Flags[i + w] & Water) == 0) { land[i + w] = next; stack.Push(i + w); }
                }
                next++;
            }
            return _land = land;
        }

        public Vector2 Centre(int cell) => new(cell % Width * Step + Step / 2f, cell / Width * Step + Step / 2f);
    }

    private static readonly (int X, int Z)[] Neighbours8 = [(0, 1), (1, 1), (1, 0), (1, -1), (0, -1), (-1, -1), (-1, 0), (-1, 1)];

    /// <summary>
    /// A route search's working memory. Cells whose <see cref="Seen"/> or <see cref="Closed"/> isn't the current
    /// <see cref="Stamp"/> are left from an earlier search, so nothing is cleared between searches.
    /// </summary>
    internal sealed class SearchBuffers(int cells)
    {
        public readonly float[] G = new float[cells];
        public readonly int[] Parent = new int[cells];
        public readonly int[] Seen = new int[cells];
        public readonly int[] Closed = new int[cells];
        public readonly PriorityQueue<int, float> Open = new();
        public int Stamp;
    }

    /// <summary>
    /// RWG's A* from <paramref name="start"/> to any of <paramref name="goals"/>: 8-way on the 10 m grid, no step
    /// rising more than 11 m (country roads 12 m), height costing extra (highways more), no cutting a blocked corner,
    /// within 2 km of the ends. Extras: the seeded wiggle, cheaper along roads, costlier beside them and over water.
    /// With <paramref name="climb"/>, its limits replace the step limit and height cost. Returns the cells, start first, or null.
    /// </summary>
    internal static List<int>? FindPath(PathGrid grid, int start, IReadOnlyList<int> goals, bool country, bool clearStreets = false,
        Climb? climb = null) =>
        Search(grid, start, goals, country, clearStreets, !country && grid.HasRoads, climb, out bool exhausted)
        // Keep the original search available for a route whose road-sharing search spends its node budget.
        ?? (exhausted && !country && grid.HasRoads ? Search(grid, start, goals, country, clearStreets, false, climb, out _) : null);

    /// <summary>
    /// A route search's limits on climbing, for a road that must stay drivable up a hill (the gravel roads of stage 4,
    /// #336, and stage 5, #332). Grades are metres of rise per metre, between the centres of neighbouring 10 m cells.
    /// </summary>
    /// <param name="MaxGrade">The steepest step the route may take.</param>
    /// <param name="FreeGrade">The grade a step climbs at no extra cost.</param>
    /// <param name="RiseCost">The extra cost of each metre a step climbs over <paramref name="FreeGrade"/>, in cells of travel.</param>
    internal sealed record Climb(float MaxGrade, float FreeGrade, float RiseCost);

    /// <summary>
    /// The steepest grade, in metres of rise per metre, of a gravel road: stage 4's country roads (#336) and stage 5's roads
    /// from POIs (#332). Where its route is steeper, the road cuts into the hill and fills the dip. Most of RWG's own gravel
    /// roads on hilly maps keep under it too. Asphalt highways have no cap.
    /// </summary>
    internal const float GravelGrade = 0.25f;

    /// <summary>
    /// The route search's limits for a gravel road (#332, #336), so it goes round a steep hill rather than over it.
    /// A step between 10 m cells may be up to twice <see cref="GravelGrade"/>, as one cell's sample can be a bump that the
    /// grade cap spreads over the cells round it. Each metre a step climbs over half the cap costs as much as 80 m of travel,
    /// so a long climb steeper than the cap, which the cap can't grade between the road's held ends, is gone round.
    /// </summary>
    internal static readonly Climb GravelClimb = new(MaxGrade: 2 * GravelGrade, FreeGrade: GravelGrade / 2, RiseCost: 8);

    private static List<int>? Search(PathGrid grid, int start, IReadOnlyList<int> goals, bool country, bool clearStreets,
        bool shareRoads, Climb? climb, out bool exhausted)
    {
        exhausted = false;
        if (goals.Count == 0) return null;
        byte clearance = !clearStreets ? (byte)0 : country ? PathGrid.CountryClearance : PathGrid.HighwayClearance;
        if ((grid.Flags[start] & clearance) != 0) return null;
        var buffers = grid.RentBuffers();
        try
        {
            return Search(grid, buffers, start, goals, country, clearance, shareRoads, climb, out exhausted);
        }
        finally
        {
            grid.ReturnBuffers(buffers);
        }
    }

    private static List<int>? Search(PathGrid grid, SearchBuffers s, int start, IReadOnlyList<int> goals, bool country, byte clearance,
        bool shareRoads, Climb? climb, out bool exhausted)
    {
        exhausted = false;
        int goalCount = goals.Count;
        var flags = grid.Flags;
        int w = grid.Width;
        int stamp = ++s.Stamp;

        Span<int> goalCells = goalCount <= 16 ? stackalloc int[goalCount] : new int[goalCount];
        Span<int> goalX = goalCount <= 16 ? stackalloc int[goalCount] : new int[goalCount];
        Span<int> goalZ = goalCount <= 16 ? stackalloc int[goalCount] : new int[goalCount];
        int minX = start % w, maxX = minX, minZ = start / w, maxZ = minZ;
        for (int i = 0; i < goalCount; i++)
        {
            int g = goals[i];
            int gx = g % w, gz = g / w;
            goalCells[i] = g;
            goalX[i] = gx;
            goalZ[i] = gz;
            if (gx < minX) minX = gx;
            if (gx > maxX) maxX = gx;
            if (gz < minZ) minZ = gz;
            if (gz > maxZ) maxZ = gz;
        }
        HashSet<int>? goalSet = goalCount > 8 ? [.. goals] : null;
        minX = Math.Max(0, minX - 200); minZ = Math.Max(0, minZ - 200);
        maxX = Math.Min(w - 1, maxX + 200); maxZ = Math.Min(w - 1, maxZ + 200);

        float maxStep = MaxRoadStep(country);
        float hWeight = shareRoads ? SharingHeuristic : 1.4f;
        byte blockMask = (byte)(PathGrid.Blocked | clearance);
        var height = grid.Height;
        var hold = grid.Hold;
        var wiggle = grid.Wiggle;
        var legacyRoad = grid.LegacyRoad;
        var gArr = s.G;
        var seen = s.Seen;
        var closed = s.Closed;
        var parent = s.Parent;
        bool hasClimb = climb is not null;
        float climbMaxStraight = hasClimb ? climb!.MaxGrade * Step : 0;
        float climbMaxDiag = hasClimb ? climb!.MaxGrade * 1.414214f * Step : 0;
        float climbFreeStraight = hasClimb ? climb!.FreeGrade * Step : 0;
        float climbFreeDiag = hasClimb ? climb!.FreeGrade * 1.414214f * Step : 0;
        float climbRise = hasClimb ? climb!.RiseCost : 0;

        float H(int cx, int cz, ReadOnlySpan<int> gxArr, ReadOnlySpan<int> gzArr)
        {
            float best = float.MaxValue;
            for (int i = 0; i < gxArr.Length; i++)
            {
                float dx = Math.Abs(cx - gxArr[i]);
                float dz = Math.Abs(cz - gzArr[i]);
                float d = dx + dz - 0.585786f * MathF.Min(dx, dz);
                if (d < best) best = d;
            }
            return best * hWeight;
        }

        bool IsGoal(int c, ReadOnlySpan<int> gCells)
        {
            if (goalSet is not null) return goalSet.Contains(c);
            for (int i = 0; i < gCells.Length; i++)
                if (gCells[i] == c) return true;
            return false;
        }

        var open = s.Open;
        open.Clear();
        gArr[start] = 0;
        seen[start] = stamp;
        parent[start] = -1;
        open.Enqueue(start, H(start % w, start / w, goalX, goalZ));
        int budget = 400_000;
        while (open.TryDequeue(out int node, out _))
        {
            if (closed[node] == stamp) continue;
            closed[node] = stamp;
            if (IsGoal(node, goalCells))
            {
                var path = new List<int>();
                for (int c = node; c >= 0; c = parent[c]) path.Add(c);
                path.Reverse();
                return path;
            }
            if (--budget < 0)
            {
                exhausted = true;
                return null;
            }
            int nx0 = node % w, nz0 = node / w;
            float hNode = hasClimb && !float.IsNaN(hold[node]) ? hold[node] : height[node];
            float gNode = gArr[node];
            for (int k = 0; k < 8; k++)
            {
                var (dx, dz) = Neighbours8[k];
                int nx = nx0 + dx, nz = nz0 + dz;
                if (nx < minX || nz < minZ || nx > maxX || nz > maxZ) continue;
                int nb = nx + nz * w;
                if (closed[nb] == stamp) continue;
                bool goal = IsGoal(nb, goalCells);
                byte f = flags[nb];
                if (goal)
                {
                    if ((f & clearance) != 0) continue;
                }
                else if ((f & blockMask) != 0) continue;
                bool diagonal = (k & 1) != 0;
                // A diagonal step may not cut past a blocked cell.
                if (diagonal && !goal && ((flags[nx0 + dx + nz0 * w] & blockMask) != 0 || (flags[nx0 + (nz0 + dz) * w] & blockMask) != 0)) continue;
                float hNb = hasClimb && !float.IsNaN(hold[nb]) ? hold[nb] : height[nb];
                float dh = MathF.Abs(hNb - hNode);
                float run = diagonal ? 1.414214f : 1f;
                float heightCost;
                if (hasClimb)
                {
                    float maxClimb = diagonal ? climbMaxDiag : climbMaxStraight;
                    if (dh > maxClimb) continue;
                    float freeClimb = diagonal ? climbFreeDiag : climbFreeStraight;
                    heightCost = dh > freeClimb ? (dh - freeClimb) * climbRise : 0;
                }
                else
                {
                    if (dh > maxStep) continue;
                    heightCost = RoadHeightCost(dh, country);
                }
                float move = run * wiggle[nb];
                if (shareRoads) move *= grid.RoadCost(node, nb, k);
                else if (legacyRoad[nb]) move *= 0.5f;
                if ((f & PathGrid.Water) != 0) move *= 4;
                float g = gNode + move + heightCost;
                if (seen[nb] == stamp && g >= gArr[nb]) continue;
                seen[nb] = stamp;
                gArr[nb] = g;
                parent[nb] = node;
                open.Enqueue(nb, g + H(nx, nz, goalX, goalZ));
            }
        }
        return null;
    }

    // ---- the network ----

    private sealed class Planned(HighwayKind kind, List<Vector2> points, Town? from, Town? to)
    {
        public Planned(HighwayKind kind, RoadRoute road, Town? from, Town? to) : this(kind, road.Points, from, to)
        {
            Line = road.Line;
            Cells = road.Cells;
            FromExit = road.From;
            ToExit = road.To;
        }

        public HighwayKind Kind { get; } = kind;
        public List<Vector2> Points { get; } = points;
        public List<Vector2> Line { get; init; } = [];
        public Town? From { get; } = from;
        public Town? To { get; } = to;
        public List<int> Cells { get; init; } = [];
        public Exit? FromExit { get; }
        public Exit? ToExit { get; }
        public bool Country => Kind == HighwayKind.Country;
        public BridgePlan? Bridge { get; init; }
        public bool JoinsRoad { get; init; }
    }

    private sealed record RoadRoute(List<Vector2> Points, List<Vector2> Line, List<int> Cells, float Length, Exit From, Exit? To);

    private static (RoadRoute Road, Exit From, Exit To, bool Country)? FindTownJoin(PathGrid grid, Town a, Town b,
        bool unusedExitsOnly, CancellationToken cancel)
    {
        var fromExits = WaysOut(a).Where(e => !unusedExitsOnly || !e.Used)
            .OrderBy(e => e.Used).ThenBy(e => Vector2.DistanceSquared(e.Point, b.Centre)).Take(2).ToList();
        return Join(country: false) ?? Join(country: true);

        (RoadRoute Road, Exit From, Exit To, bool Country)? Join(bool country)
        {
            (RoadRoute Road, Exit From, Exit To, bool Country)? best = null;
            foreach (var from in fromExits)
            {
                cancel.ThrowIfCancellationRequested();
                var targets = WaysOut(b).Where(e => (!unusedExitsOnly || !e.Used) && (!country || from.CountryOnly || e.CountryOnly))
                    .OrderBy(e => e.Used).ThenBy(e => Vector2.DistanceSquared(e.Point, from.Point)).Take(3).ToList();
                if (Route(grid, from, targets, country, out var reached) is { } route && reached is not null
                    && (best is null || route.Length < best.Value.Road.Length))
                    best = (route, from, reached, country);
            }
            return best;
        }
    }

    /// <summary>A route between two town exits.</summary>
    private static RoadRoute? Route(PathGrid grid, Exit from, IReadOnlyList<Exit> to, bool country, out Exit? reached)
    {
        if (!country && to.Any(e => e.CountryOnly)) to = to.Where(e => !e.CountryOnly).ToList();
        var goals = to.Select(e => grid.CellOf(e.LeadPoint)).ToList();
        var route = FindRoad(grid, from, goals, country, cell =>
        {
            var exit = to[goals.IndexOf(cell)];
            return (exit.LeadPoint, exit.Point, exit);
        });
        reached = route is null ? null : to[goals.IndexOf(route.Cells[^1])];
        return route;
    }

    /// <summary>
    /// Keeps the usual route if it clears the tiles. Otherwise reroutes with room for its paint and grading. With
    /// <paramref name="climb"/>, both searches keep to its limits (<see cref="FindPath"/>).
    /// </summary>
    private static RoadRoute? FindRoad(PathGrid grid, Exit from, IReadOnlyList<int> goals, bool country,
        Func<int, (Vector2 Lead, Vector2 End, Exit? Exit)> finish, Climb? climb = null)
    {
        int start = grid.CellOf(from.LeadPoint);
        if (!country && from.CountryOnly) return null;
        if (FindPath(grid, start, goals, country, climb: climb) is not { } cells) return null;
        if (BuildRoute(cells, round: true) is { } usual) return usual;

        var remaining = goals.Distinct().ToList();
        while (FindPath(grid, start, remaining, country, clearStreets: true, climb: climb) is { } clearCells)
        {
            // Keep the path cells near the ends if a wider curve would cut back toward a tile.
            if ((BuildRoute(clearCells, round: true) ?? BuildRoute(clearCells, round: false)) is { } clear) return clear;
            remaining.Remove(clearCells[^1]);
        }
        return null;

        RoadRoute? BuildRoute(List<int> route, bool round)
        {
            var (lead, end, exit) = finish(route[^1]);
            List<Vector2> points = [from.Point, .. OnLead(from), from.LeadPoint];
            points.AddRange(round ? Inner(grid, route, from.LeadPoint, lead) : route.Select(grid.Centre));
            points.Add(lead);
            if (exit is not null) points.AddRange(OnLead(exit).Reverse());
            if (lead != end) points.Add(end);
            float length = Length(points);
            var type = country ? RoadType.Gravel : RoadType.Asphalt;
            if (round) RoundOffCorners(points, country);
            var line = RoadOp.Centreline(points, round ? RoadOp.CornerRounding(type) : Step);
            if (grid.IsClear(line, country, from, exit)) return new RoadRoute(points, line, route, length, from, exit);
            if (round) return null;
            line = RoadOp.Centreline(points, 0);
            return grid.IsClear(line, country, from, exit) ? new RoadRoute(points, line, route, length, from, exit) : null;
        }
    }

    /// <summary>Points on the lead from the end of a kept road, so that a rounded corner beyond it doesn't bend the joint.</summary>
    internal static IEnumerable<Vector2> OnLead(Exit exit)
    {
        for (int ahead = Step; exit.EndsKeptRoad && ahead < exit.LeadLength; ahead += Step) yield return exit.Point + exit.Direction * ahead;
    }

    /// <summary>The route's cell centres, leaving out those within 40 m of its ends (Path.CreatePath).</summary>
    private static IEnumerable<Vector2> Inner(PathGrid grid, List<int> cells, Vector2 a, Vector2 b) =>
        cells.Select(grid.Centre).Where(p => Vector2.Distance(p, a) >= 40 && Vector2.Distance(p, b) >= 40);

    private static float Length(List<Vector2> points)
    {
        float l = 0;
        for (int i = 1; i < points.Count; i++) l += Vector2.Distance(points[i - 1], points[i]);
        return l;
    }

    private sealed class Groups(int count)
    {
        private readonly int[] _parent = [.. Enumerable.Range(0, count)];
        public int Find(int i) => _parent[i] == i ? i : _parent[i] = Find(_parent[i]);
        public void Join(int a, int b) => _parent[Find(a)] = Find(b);
    }

    private const int NearestTowns = 4;

    /// <summary>Plans every road: RWG's highways, rings and country roads, then the join-up (with bridges, given <paramref name="kit"/>).</summary>
    /// <param name="all">The towns, and after them the kept roads (<see cref="WithKeptRoads"/>).</param>
    private static List<Planned> PlanNetwork(PathGrid grid, List<Town> all, HighwayOptions options, List<string> notes,
        IProgress<double>? progress, CancellationToken cancel, BridgeKit? kit, byte seaLevel, IReadOnlyList<Planned> fixedRoads, KeptRegion? region)
    {
        var planned = new List<Planned>();
        var groups = new Groups(all.Count);
        var towns = all.FindAll(t => t.KeptRoads is null);
        var keptRoads = all.FindAll(t => t.KeptRoads is not null);
        var highwayCells = new Dictionary<int, Town?>();
        // By kept roads, the cells of the highways from their ends.
        var cellsFromKept = new Dictionary<Town, HashSet<int>>();
        void Commit(Planned p, bool fixedRoute = false, bool countryTrunk = false)
        {
            var pieces = fixedRoute ? [p] : JoinExistingRoads(grid, p);
            planned.AddRange(pieces);
            foreach (int cell in p.Cells) grid.LegacyRoad[cell] = true;
            if ((!p.Country || countryTrunk) && p.Bridge is null)
                foreach (var piece in pieces)
                    foreach (int cell in grid.IndexRoad(piece.Line))
                    {
                        highwayCells.TryAdd(cell, p.From);
                        foreach (var kept in new[] { p.From, p.To })
                            if (kept?.KeptRoads is not null) (cellsFromKept.TryGetValue(kept, out var own) ? own : cellsFromKept[kept] = []).Add(cell);
                    }
            if (fixedRoute && p.Country) grid.IndexRoad(p.Line);
            if (p.From is { } a && p.To is { } b && a != b)
            {
                groups.Join(a.Id, b.Id);
                // Kept roads link everything that is linked to them.
                Town[] fromA = a.KeptRoads is null ? [] : [.. a.Links.Keys.Where(t => t != b)], fromB = b.KeptRoads is null ? [] : [.. b.Links.Keys.Where(t => t != a)];
                Link(a, b);
                foreach (var t in fromA) Link(t, b);
                foreach (var t in fromB) Link(a, t);
                foreach (var t in fromA)
                    foreach (var o in fromB.Where(o => o != t)) Link(t, o);
            }

            static void Link(Town a, Town b)
            {
                a.Links[b] = a.Links.GetValueOrDefault(b) + 1;
                b.Links[a] = b.Links.GetValueOrDefault(a) + 1;
            }
        }
        // Towns whose streets already meet need no road between them.
        foreach (var town in all)
            foreach (var other in town.Touching)
            {
                groups.Join(town.Id, other.Id);
                town.Links[other] = 1;
            }
        foreach (var kept in keptRoads)
            foreach (var town in kept.Touching)
                foreach (var other in kept.Touching)
                    if (other != town) town.Links[other] = 1;
        foreach (var road in fixedRoads) Commit(road, fixedRoute: true);

        // Ends that face each other over a short gap: a road that two areas cut, or a street with a kept road close by.
        if (region is not null)
        {
            var kept = keptRoads.Where(k => !k.KeptRoads!.IsPoiRoad).SelectMany(k => k.Exits).Where(e => !e.IsBridge && !e.EndsPoiRoad).ToList();
            var gaps = kept.SelectMany((a, i) => kept.Skip(i + 1).Concat(towns.SelectMany(t => t.Exits)).Select(b => (From: a, To: b)))
                .Where(g => Vector2.Distance(g.From.Point, g.To.Point) <= (g.From.Tile.Town.Touching.Contains(g.To.Tile.Town) ? Lead : WidestGap)).OrderBy(g => Vector2.DistanceSquared(g.From.Point, g.To.Point)).ToList();
            foreach (var (from, to) in gaps)
            {
                if (new[] { from, to }.Any(e => e.Used && !e.IsClosed)) continue;
                bool asphalt = from.Tile.Gateway && (to.Tile.Gateway || !to.EndsKeptRoad);
                if (AcrossGap(grid, region, from, to, asphalt ? HighwayRadius : CountryRadius) is not { } line) continue;
                var road = new RoadRoute(line, line, [.. line.Select(grid.CellOf).Distinct()], Length(line), from, to);
                from.Used = to.Used = true;
                from.IsClosed = to.IsClosed = false;
                Commit(new Planned(asphalt ? HighwayKind.Highway : HighwayKind.Country, road, from.Tile.Town, to.Tile.Town), fixedRoute: true);
            }
        }

        // The ends of kept highways first, or a new highway would run beside the area between two towns that one of them can join. An end
        // goes to a town of any kind or to other kept roads.
        foreach (var kept in keptRoads)
            foreach (var end in kept.Exits.Where(e => e.Tile.Gateway))
            {
                cancel.ThrowIfCancellationRequested();
                if (end.Used) continue;
                var nearest = all.Where(t => t != kept && kept.Links.GetValueOrDefault(t) == 0 && t.Exits.Any(IsOpen))
                    .OrderBy(t => t.Exits.Where(IsOpen).Min(e => Vector2.DistanceSquared(e.Point, end.Point))).Take(12).ToList();
                if (Cheapest(kept, [end], nearest) is not { } road) continue;
                road.From.Used = true;
                road.To.Used = true;
                Commit(road.P);
            }

        // RWG: gateway towns, largest first.
        var gatewayTowns = towns.Where(t => t.SpawnGateway).OrderByDescending(t => t.Tiles.Count).ToList();
        for (int ti = 0; ti < gatewayTowns.Count; ti++)
        {
            cancel.ThrowIfCancellationRequested();
            var town = gatewayTowns[ti];
            foreach (var gateway in town.Gateways.ToList())
            {
                var exits = town.Exits.Where(e => e.Tile == gateway && !e.IsClosed).ToList();
                if (exits.Count == 0 || exits.Any(e => e.Used)) continue;
                // The nearest towns it has at most one link to; the cheapest of the first three reachable wins.
                var nearest = gatewayTowns.Where(t => t != town).OrderBy(t => Vector2.DistanceSquared(gateway.ExitPoint(0), t.Centre)).ToList();
                // With one road per pair, only the nearest few towns count: a gateway whose neighbours are all joined
                // already runs a country road instead of a long highway to a far town.
                if (!options.SecondRoad) nearest = nearest.Take(NearestTowns).ToList();
                var candidates = nearest.Where(t => town.Links.GetValueOrDefault(t) <= (options.SecondRoad ? 1 : 0) && t.Exits.Any(e => !e.Used)).ToList();
                if (Cheapest(town, exits, candidates) is { } b)
                {
                    b.From.Used = true;
                    b.To.Used = true;
                    Commit(b.P);
                }
            }

            // RWG: a big city's gateways joined in a ring, each to the next clockwise.
            if (town.Big)
            {
                // A gateway inside a placed group has no exit for the ring.
                var ring = town.Gateways.Where(g => g.Group is null || town.Exits.Any(e => e.Tile == g))
                    .OrderBy(g => -MathF.Atan2(g.Rect.Z0 + 75 - town.Centre.Y, g.Rect.X0 + 75 - town.Centre.X)).ToList();
                for (int i = 0; i < ring.Count && ring.Count > 2; i++)
                {
                    var a = town.Exits.Where(e => e.Tile == ring[i] && !e.IsClosed).ToList();
                    var b2 = town.Exits.Where(e => e.Tile == ring[(i + 1) % ring.Count] && !e.IsClosed).ToList();
                    if (fixedRoads.Any(r => r.Kind == HighwayKind.Ring
                        && a.Any(e => e.Point == r.Line[0]) && b2.Any(e => e.Point == r.Line[^1]))) continue;
                    RoadRoute? bestRing = null;
                    foreach (var from in a)
                        if (Route(grid, from, b2, false, out _) is { } r && (bestRing is null || r.Length < bestRing.Length)) bestRing = r;
                    if (bestRing is { } br) Commit(new Planned(HighwayKind.Ring, br, null, null));
                }
            }
            progress?.Report(0.6 * (ti + 1) / Math.Max(1, gatewayTowns.Count));
        }

        // RWG: towns without gateways run a country road from each exit to the nearest highway. A gateway left
        // unjoined does too (RWG removes it instead, which would mean taking down built tiles).
        var joinedToRoad = fixedRoads.Where(r => r.JoinsRoad).Select(r => r.From).ToHashSet();
        var dirt = towns.Where(t => !t.SpawnGateway && !joinedToRoad.Contains(t)).SelectMany(t => t.Exits.Where(e => !e.Used))
            .Concat(towns.Where(t => t.SpawnGateway).SelectMany(t => t.Gateways.Where(g => !t.Exits.Any(e => e.Tile == g && e.Used && !e.IsClosed))
                .Select(g => t.Exits.FirstOrDefault(e => e.Tile == g && !e.IsClosed)).OfType<Exit>()))
            .ToList();
        dirt.AddRange(keptRoads.Where(k => !joinedToRoad.Contains(k)).SelectMany(k => k.Exits));
        int unjoined = 0, overHills = 0, keptUnjoined = 0, shortcuts = 0;
        var throughArea = region?.HasStrips == true ? towns.SelectMany(t => t.Exits)
            .Where(e => !e.IsClosed && region.OpenedExit(e.Point)).ToList() : null;
        AddCountryRoads(throughArea is null ? dirt : dirt.Except(throughArea));
        progress?.Report(0.75);

        // Extra: join every group of towns to the rest, closest towns first.
        if (options.JoinUp && towns.Count > 1)
        {
            var failed = new HashSet<(int, int)>();
            for (int guard = 0; guard < towns.Count * 2; guard++)
            {
                cancel.ThrowIfCancellationRequested();
                var pairs = (from a in towns
                             from b in towns
                             where a.Id < b.Id && groups.Find(a.Id) != groups.Find(b.Id) && !failed.Contains((a.Id, b.Id))
                                 && region?.TownBlocked(a.Centre) != true && region?.TownBlocked(b.Centre) != true
                             orderby Vector2.DistanceSquared(a.Centre, b.Centre)
                             select (a, b)).Take(1).ToList();
                if (pairs.Count == 0) break;
                var (ta, tb) = pairs[0];
                var bestJoin = FindTownJoin(grid, ta, tb, unusedExitsOnly: false, cancel);
                if (bestJoin is not { } j)
                {
                    // Towns on separate islands: a bridge, and a road from each town to its end.
                    if (kit is not null && PlanBridge(grid, kit, ta, tb, options, seaLevel) is { } bridged)
                    {
                        foreach (var p in bridged) Commit(p);
                        continue;
                    }
                    failed.Add((ta.Id, tb.Id));
                    continue;
                }
                j.From.Used = true;
                j.To.Used = true;
                Commit(new Planned(j.Country ? HighwayKind.Country : HighwayKind.JoinUp, j.Road, ta, tb), countryTrunk: j.Country);
            }
            if (kit is not null && options.BridgeShortcuts)
            {
                shortcuts = AddShortcuts(grid, kit, towns, planned, options, road => Commit(road), cancel, seaLevel);
            }
        }
        // The join-up can lay the first highway. Use it from the other exits opened through a Keep area.
        if (throughArea is not null) AddCountryRoads(throughArea.Where(e => !e.Used));
        if (unjoined > 0) notes.Add($"{unjoined} town exit{(unjoined == 1 ? "" : "s")} found no way to a highway.");
        if (keptUnjoined > 0) notes.Add(GenerateSettingsText.KeptRoadsNotJoined(keptUnjoined));
        if (overHills > 0)
            notes.Add($"{overHills} country road{(overHills == 1 ? "" : "s")} found no way round steep hills, so "
                      + $"{(overHills == 1 ? "it goes" : "they go")} over them, cut and filled to 1 in 4 where the ground allows.");
        if (shortcuts > 0)
            notes.Add($"Added {shortcuts} shortcut bridge{(shortcuts == 1 ? "" : "s")} where the way round took {ShortcutHops} or more bridges.");
        if (options.JoinUp)
        {
            int cut = towns.Where(t => region?.TownBlocked(t.Centre) != true).Select(t => groups.Find(t.Id)).Distinct().Count();
            if (cut > 1)
            {
                string reason = throughArea?.Any(e => e.Tile.Town.Links.Count == 0) == true
                    ? LocalizedText.Shared.Format("KeepArea_TownGroups", cut)
                    : $"The towns are still in {cut} groups no road could join (water, mountains or the edge in the way).";
                notes.Add(reason + (kit is not null ? $" Bridges run straight north-south or east-west, up to {options.BridgeMax} m over water." : ""));
            }
        }
        progress?.Report(0.8);
        return planned;

        void AddCountryRoads(IEnumerable<Exit> exits)
        {
            foreach (var exit in exits)
            {
                cancel.ThrowIfCancellationRequested();
                // A town in the area can have no other way out than along the road to a POI. Else that end is a stub.
                if (exit.EndsPoiRoad && HasOtherWay(exit)) continue;
                // One that a road came to since.
                if (exit.EndsKeptRoad && exit.Used)
                {
                    if (exit.IsClosed && exit.Tile.Town.KeptRoads is { GoesOn: false, IsPoiRoad: false }) keptUnjoined++;
                    continue;
                }
                var keptEnds = keptRoads.Where(k => k != exit.Tile.Town).SelectMany(k => k.Exits).Where(e => e.Tile.Gateway && IsOpen(e)).ToList();
                if (highwayCells.Count == 0 && keptEnds.Count == 0)
                {
                    if (keptRoads.Count == 0) break;
                    if (exit.EndsKeptRoad) keptUnjoined++;
                    continue;
                }
                var start = exit.LeadPoint;
                // Not a road along the area to the highway from another end of the same kept roads.
                var own = cellsFromKept.GetValueOrDefault(exit.Tile.Town);
                // The nearest highway points, a few spread out, as targets.
                var goals = new List<int>();
                foreach (int c in highwayCells.Keys.OrderBy(c => Vector2.DistanceSquared(grid.RoadPoint(c), start)))
                {
                    if (own?.Contains(c) == true) continue;
                    if ((grid.Flags[c] & (PathGrid.NoJoin | PathGrid.Blocked | PathGrid.CountryClearance)) != 0) continue;
                    if (goals.Any(g => Vector2.Distance(grid.Centre(g), grid.Centre(c)) < 60)) continue;
                    goals.Add(c);
                    if (goals.Count >= 6) break;
                }
                var endAt = new Dictionary<int, Exit>();
                foreach (var end in keptEnds.OrderBy(e => Vector2.DistanceSquared(e.LeadPoint, start)).Take(3)) endAt.TryAdd(grid.CellOf(end.LeadPoint), end);
                goals.AddRange(endAt.Keys.Except(goals).ToList());
                if (goals.Count == 0 && own is not null) continue;
                (Vector2, Vector2, Exit?) OnHighway(int cell)
                {
                    if (endAt.TryGetValue(cell, out var end)) return (end.LeadPoint, end.Point, end);
                    var point = grid.RoadPoint(cell);
                    return (point, point, null);
                }
                // A gravel road goes round steep hills (#336). With no such way, it takes RWG's route, so the town keeps its
                // link, and its profile is still capped where the cap can grade it.
                bool steep = false;
                var route = FindRoad(grid, exit, goals, true, OnHighway, GravelClimb);
                if (route is null && (route = FindRoad(grid, exit, goals, true, OnHighway)) is not null) steep = true;
                if (route is null)
                {
                    if (exit.EndsKeptRoad) keptUnjoined++;
                    else unjoined++;
                    continue;
                }
                exit.Used = true;
                if (route.To is { } joined) joined.Used = true;
                var p = new Planned(HighwayKind.Country, route, exit.Tile.Town, route.To is null ? highwayCells[route.Cells[^1]] : route.To.Tile.Town);
                int laid = planned.Count;
                Commit(p);
                // A road dropped because its town already meets connected pavement nearby lays nothing.
                if (steep && planned.Count > laid) overHills++;
            }
        }

        static bool IsOpen(Exit exit) => !exit.Used;

        bool HasOtherWay(Exit end) => end.Tile.Town is var kept && (kept.KeptRoads!.GoesOn || kept.Touching.Any(t => t.Exits.Any(e => !e.IsClosed))
            || kept.Exits.Any(e => e.EndsPoiRoad ? e != end && e.Used && !e.IsClosed : !e.IsClosed));

        // The cheapest of the first three towns that a highway can reach.
        (Planned P, Exit From, Exit To, float Cost)? Cheapest(Town town, List<Exit> exits, List<Town> candidates)
        {
            (Planned P, Exit From, Exit To, float Cost)? best = null;
            int found = 0;
            for (int start = 0; start < candidates.Count && found < 3 && start < 12; start += 3)
            {
                var batch = candidates.Skip(start).Take(3).ToList();
                var results = new (Planned, Exit, Exit, float)?[batch.Count];
                Parallel.For(0, batch.Count, bi =>
                {
                    var other = batch[bi];
                    foreach (var from in exits)
                    {
                        var targets = other.Exits.Where(e => !e.Used).OrderBy(e => Vector2.DistanceSquared(e.Point, from.Point)).Take(3).ToList();
                        if (Route(grid, from, targets, false, out var reached) is not { } r || reached is null) continue;
                        float cost = r.Length;
                        if (town.Links.GetValueOrDefault(other) > 0) cost *= town.Tiles.Count <= 1 || other.Tiles.Count <= 1 ? 4 : 1.6f;
                        if (results[bi] is not { } had || cost < had.Item4)
                            results[bi] = (new Planned(HighwayKind.Highway, r, town, other), from, reached, cost);
                    }
                });
                foreach (var r in results)
                {
                    if (r is not { } got) continue;
                    found++;
                    if (best is null || got.Item4 < best.Value.Cost) best = got;
                    if (found >= 3) break;
                }
            }
            return best;
        }
    }

    // ---- drawing, with RWG's height profile ----

    /// <summary>
    /// RWG's road heights (Path.ProcessPath) on the editor's centreline: the ground, points over the route's average
    /// + 8 m pulled 30% toward it (highways), then smoothed (50 passes at RWG's 10 m spacing for highways, 4 for
    /// country roads), keeping to a prefab's ground in and within 20 m of it. Plus the editor's: at least 1 m over water on a
    /// causeway, whole-metre flats beside prefabs, and the height of any earlier pavement the road joins, crosses or runs on.
    /// </summary>
    internal static float[] RwgProfile(World world, List<Vector2> line, bool country, PathGrid grid) =>
        RwgProfile(world, line, country, grid, null, out _);

    /// <summary>
    /// <see cref="RwgProfile(World, List{Vector2}, bool, PathGrid)"/>, then with <paramref name="maxGrade"/> the grade capped
    /// (<see cref="CapGrade"/>), keeping the held ground and pavement. <paramref name="kept"/> is false where two of those
    /// are too steep for the cap between them.
    /// </summary>
    internal static float[] RwgProfile(World world, List<Vector2> line, bool country, PathGrid grid, float? maxGrade, out bool kept)
    {
        kept = true;
        var (heights, floor) = RoadOp.GroundWithCauseways(world, line);
        var held = line.Select(grid.HoldAt).ToArray();
        // Use the existing pavement's height where a road joins, crosses or shares it (#34), also where a highway shares
        // a stretch too short to be split into join pieces (#313).
        var pavement = new bool[line.Count];
        if (world.Roads is { } roads)
            for (int i = 0; i < line.Count; i++)
            {
                int x = Math.Clamp((int)line[i].X, 0, world.Size - 1), z = Math.Clamp((int)line[i].Y, 0, world.Size - 1);
                if (!IsRoad(roads[x, z])) continue;
                held[i] = World.HeightToMetres(world.Height[x, z]);
                pavement[i] = true;
            }
        var hold = held.Select(h => !float.IsNaN(h)).ToArray();
        for (int i = 0; i < heights.Length; i++)
            if (hold[i]) heights[i] = Math.Max(held[i], floor[i]);
        if (!country && heights.Length > 0)
        {
            float cap = heights.Average() + 8;
            for (int i = 0; i < heights.Length; i++)
                if (heights[i] > cap && !hold[i]) heights[i] = cap * 0.3f + heights[i] * 0.7f;
        }
        // RWG smooths path points 10 m apart; the centreline's are 4 m apart, so the same spread takes (10/4)² as many passes.
        float ratio = Step / RoadOp.SampleSpacing;
        int passes = (int)MathF.Round((country ? 4 : 50) * ratio * ratio);
        var copy = new float[heights.Length];
        for (int pass = 0; pass < passes; pass++)
        {
            heights.CopyTo(copy, 0);
            for (int i = 1; i < heights.Length - 1; i++)
                if (!hold[i]) heights[i] = Math.Max((copy[i - 1] + copy[i] + copy[i + 1]) / 3f, floor[i]);
        }
        RoadOp.LevelFlats(heights, line, floor);
        for (int i = 0; i < heights.Length; i++)
            if (pavement[i]) heights[i] = held[i];
        if (maxGrade is { } grade) kept = CapGrade(heights, line, hold, floor, grade);
        return heights;
    }

    /// <summary>
    /// Caps a road profile's grade at <paramref name="grade"/> metres of rise per metre (#332). Points marked in
    /// <paramref name="fixedAt"/> keep their height. Between them, the road cuts into a crest and fills a dip by the same
    /// amount, which keeps the deepest cut or fill as small as it can be: each point goes halfway between the highest profile
    /// that keeps to the grade without rising over the old one and the lowest that keeps to it without dipping under the old
    /// one. Where two fixed points are too steep for the cap, the road between them climbs evenly from one to the other,
    /// and the result is false. No point goes below its <paramref name="floor"/>.
    /// </summary>
    internal static bool CapGrade(float[] heights, IReadOnlyList<Vector2> line, bool[] fixedAt, float[] floor, float grade)
    {
        int n = heights.Length;
        bool kept = true;
        if (n < 2) return kept;
        var along = new float[n];
        for (int i = 1; i < n; i++) along[i] = along[i - 1] + Vector2.Distance(line[i - 1], line[i]);
        var under = new float[n];
        var over = new float[n];
        for (int s = 0; s < n; s++)
        {
            if (fixedAt[s]) continue;
            int e = s;
            while (e + 1 < n && !fixedAt[e + 1]) e++;
            int a = s - 1, b = e + 1;
            if (a >= 0 && b < n && MathF.Abs(heights[b] - heights[a]) > grade * (along[b] - along[a]))
            {
                kept = false;
                float run = Math.Max(along[b] - along[a], 1e-3f);
                for (int i = s; i <= e; i++)
                    heights[i] = heights[a] + (heights[b] - heights[a]) * (along[i] - along[a]) / run;
            }
            else
            {
                // The highest profile that keeps to the grade and never rises over the old one, and the lowest that never
                // dips under it, over the stretch and its fixed ends.
                int lo = Math.Max(a, 0), hi = Math.Min(b, n - 1);
                for (int i = lo; i <= hi; i++)
                {
                    under[i] = over[i] = heights[i];
                    if (i == lo) continue;
                    float d = grade * (along[i] - along[i - 1]);
                    under[i] = Math.Min(under[i], under[i - 1] + d);
                    over[i] = Math.Max(over[i], over[i - 1] - d);
                }
                for (int i = hi - 1; i >= lo; i--)
                {
                    float d = grade * (along[i + 1] - along[i]);
                    under[i] = Math.Min(under[i], under[i + 1] + d);
                    over[i] = Math.Max(over[i], over[i + 1] - d);
                }
                for (int i = s; i <= e; i++)
                {
                    // Keep to the grade from each fixed end.
                    float low = float.NegativeInfinity, high = float.PositiveInfinity;
                    if (a >= 0)
                    {
                        low = heights[a] - grade * (along[i] - along[a]);
                        high = heights[a] + grade * (along[i] - along[a]);
                    }
                    if (b < n)
                    {
                        low = Math.Max(low, heights[b] - grade * (along[b] - along[i]));
                        high = Math.Min(high, heights[b] + grade * (along[b] - along[i]));
                    }
                    heights[i] = Math.Min(Math.Max((under[i] + over[i]) / 2, low), high);
                }
            }
            for (int i = s; i <= e; i++) heights[i] = Math.Max(heights[i], floor[i]);
            s = e;
        }
        return kept;
    }

    /// <summary>RWG's Path.RoundOffCorners, four times, on the route's control points.</summary>
    internal static void RoundOffCorners(List<Vector2> points, bool country)
    {
        float weight = country ? 0.3f : 0.4f;
        int skip = (country ? 0 : 2) + 1;
        for (int pass = 0; pass < 4; pass++)
            for (int i = skip; i < points.Count - skip; i++)
                points[i] = points[i] * (1 - weight) + (points[i - 1] + points[i + 1]) * (weight / 2);
    }

    /// <summary>
    /// Plans and draws every highway as part of <paramref name="session"/>, after taking out the last run's.
    /// <paramref name="roads"/> is updated in place and is part of the undo step.
    /// </summary>
    /// <param name="keepClear">
    /// Areas (grid metres) no new road or bridge may cross, though nothing stands there now: the Bridge tool's bridges and
    /// their ramps (<see cref="BridgeTool.KeepClearArea"/>), which are taken down while the stage changes the ground and built
    /// again after it.
    /// </param>
    /// <param name="alreadyDown">The caller has taken the last run's roads down. Those still in the list stay: they are in a Keep area.</param>
    public static HighwayResult Run(World world, HighwayOptions options, List<HighwayRoad> roads, PrefabLibrary library, RwgMixer mixer,
        IEnumerable<TownSite> sites, EditSession session, IProgress<double>? progress = null, CancellationToken cancel = default,
        IReadOnlyList<GridRect>? keepClear = null, byte seaLevel = StampOp.DefaultWaterLevel, bool alreadyDown = false) =>
        Run(world, options, roads, library, mixer, sites, session, BuildCounter.None, progress, cancel, keepClear, seaLevel, alreadyDown);

    internal static HighwayResult Run(World world, HighwayOptions options, List<HighwayRoad> roads, PrefabLibrary library, RwgMixer mixer,
        IEnumerable<TownSite> sites, EditSession session, BuildCounter orders, IProgress<double>? progress, CancellationToken cancel,
        IReadOnlyList<GridRect>? keepClear, byte seaLevel, bool alreadyDown, IReadOnlyList<PlacedTunnel>? tunnels = null, KeptPlaces? kept = null)
    {
        session.TouchList(roads, r => r.Clone(), new GridRect(0, 0, world.Size, world.Size));
        int removed = alreadyDown ? 0 : TakeDown(world, roads, session, library);
        var plan = Plan(world, options, library, mixer, sites, progress, cancel, keepClear, seaLevel, null, kept, out var grid);
        return Build(world, plan, roads, library, mixer, sites, session, orders, progress, cancel, grid, tunnels, kept) with { Removed = removed };
    }

    public static RoadPlan Plan(World world, HighwayOptions options, PrefabLibrary library, RwgMixer mixer,
        IEnumerable<TownSite> sites, IProgress<double>? progress = null, CancellationToken cancel = default,
        IReadOnlyList<GridRect>? keepClear = null, byte seaLevel = StampOp.DefaultWaterLevel, RoadPlan? previous = null) =>
        Plan(world, options, library, mixer, sites, progress, cancel, keepClear, seaLevel, previous, null, out _);

    internal static RoadPlan Plan(World world, HighwayOptions options, PrefabLibrary library, RwgMixer mixer,
        IEnumerable<TownSite> sites, IProgress<double>? progress, CancellationToken cancel,
        IReadOnlyList<GridRect>? keepClear, byte seaLevel, RoadPlan? previous, KeptPlaces? kept, out PathGrid? grid)
    {
        grid = null;
        var notes = new List<string>();
        var towns = ReadTowns(world, library, mixer, sites);
        NoteGroupsWithoutExit(world, library, towns, notes);
        bool anyTown = towns.Count > 0;
        towns = WithKeptRoads(world, library, towns, kept);
        var exits = ExitsByPoint(towns);
        var pinned = KeepPinnedRoads(previous, exits, notes);
        if (!anyTown)
        {
            notes.Add("There are no towns to join: build towns first.");
            return new(options.Seed, options.DeckWrecks, [], [], [.. notes]);
        }
        grid = CreatePlanGrid(world, library, options, RoundOutskirts(towns, keepClear), kept: kept?.Region, towns: towns);
        // After the grid, which closes the ends of kept roads that have no room for a straight lead.
        if (kept is not null) OpenExitsAtGaps(pinned, exits, kept.Region);
        var kit = options.Bridges ? BridgeKit.From(library) : null;
        if (options.Bridges && kit is null)
            notes.Add($"No bridges: the game's {BridgeTile} and {BridgeEnd} prefabs weren't found. Check the game folder.");
        var fixedRoads = RestorePinnedRoads(grid, exits, pinned, kit ?? (pinned.Count > 0 ? BridgeKit.From(library) : null));
        var planned = PlanNetwork(grid, towns, options, notes, progress, cancel, kit, seaLevel, fixedRoads, kept?.Region);
        var routes = SaveRoutes(planned.Skip(fixedRoads.Count), towns, LastCrossing(pinned));
        var plan = new RoadPlan(options.Seed, options.DeckWrecks, [.. pinned, .. routes], [], [.. notes]);
        return UpdateRoadWarnings(world, plan, towns);
    }

    public static HighwayResult Build(World world, RoadPlan plan, List<HighwayRoad> roads, PrefabLibrary library,
        RwgMixer mixer, IEnumerable<TownSite> sites, EditSession session, IProgress<double>? progress = null,
        CancellationToken cancel = default, IReadOnlyList<PlacedTunnel>? tunnels = null) =>
        Build(world, plan, roads, library, mixer, sites, session, BuildCounter.None, progress, cancel, tunnels: tunnels);

    internal static HighwayResult Build(World world, RoadPlan plan, List<HighwayRoad> roads, PrefabLibrary library,
        RwgMixer mixer, IEnumerable<TownSite> sites, EditSession session, BuildCounter orders, IProgress<double>? progress,
        CancellationToken cancel, PathGrid? plannedGrid = null, IReadOnlyList<PlacedTunnel>? tunnels = null, KeptPlaces? kept = null)
    {
        var result = GroundCaptures.Run(captures =>
            BuildRoads(world, plan, roads, library, mixer, sites, session, orders, progress, cancel, plannedGrid, captures, tunnels, kept));
        roads.AddRange(result.Added);
        return result;
    }

    private static HighwayResult BuildRoads(World world, RoadPlan plan, List<HighwayRoad> roads, PrefabLibrary library,
        RwgMixer mixer, IEnumerable<TownSite> sites, EditSession session, BuildCounter orders, IProgress<double>? progress,
        CancellationToken cancel, PathGrid? plannedGrid, GroundCaptures captures, IReadOnlyList<PlacedTunnel>? tunnels, KeptPlaces? kept)
    {
        plan = KeepRoadsOffTunnels(plan, tunnels);
        // A plan made just now fits already.
        if (plannedGrid is null)
            plan = KeepRoadsOffAreas(world, plan, () => WithKeptRoads(world, library, ReadTowns(world, library, mixer, sites), kept), kept?.Region);
        var towns = ReadTowns(world, library, mixer, sites);
        if (kept is not null)
            plan = UpdateRoadWarnings(world, plan, WithKeptRoads(world, library, ReadTowns(world, library, mixer, sites), kept), kept.Region, building: plannedGrid is null);
        else if (plannedGrid is null && plan.Notes.Any(IsWayOutNote))
            plan = plan with { Notes = [.. plan.Notes.Where(n => !IsWayOutNote(n))] };
        var planned = plan.Roads.Where(p => !p.Removed).ToList();
        if (planned.Count == 0) return new([], [.. plan.Notes], 0);
        session.TouchList(roads, r => r.Clone(), new GridRect(0, 0, world.Size, world.Size));
        var grid = plannedGrid ?? new PathGrid(world, library, new HighwayOptions { Seed = plan.Seed });
        int size = world.Size;
        var streetCells = new BitArray(world.Height.Data.Length);
        foreach (var prefab in world.Prefabs)
        {
            if (library.Find(prefab.Name) is not { IsStreetTile: true } info) continue;
            var rect = PrefabPlacer.Footprint(world, info, prefab.Position.X, prefab.Position.Z, prefab.Rotation).Clamp(size, size);
            for (int z = rect.Z0; z < rect.Z1; z++)
                for (int x = rect.X0; x < rect.X1; x++)
                    streetCells[x + z * size] = true;
        }
        var added = new List<HighwayRoad>();
        var groupSites = PlacedGroupSites.Read(world, library);
        RefuseRoadsCutByGroups(planned, groupSites);
        // Bridges first, so the roads to them are drawn up to their decks.
        var bridges = planned.Where(p => p.Bridge is not null).ToList();
        if (bridges.Count > 0)
        {
            var blocked = bridges.Where(p => p.Bridge is { } b && groupSites.Overlaps(BridgePlan.Footprint(b.AlongZ, b.Line, b.Start, b.Pieces))).ToList();
            if (blocked.Count > 0)
                throw new EditRefusedException(blocked.Any(p => p.Pinned)
                    ? "A bridge that you added or changed crosses a placed POI group. Move the group, or select the bridge and move or remove it."
                    : "A bridge in this road plan crosses a placed POI group. Make a new road plan, or move the group.");
            var kit = BridgeKit.From(library) ?? throw new EditRefusedException("The game's bridge prefabs are needed to build this plan. Check the game folder.");
            foreach (var p in bridges)
            {
                cancel.ThrowIfCancellationRequested();
                var bridge = p.Bridge!.WithKit(kit);
                if (plannedGrid is null) HoldBridge(grid, bridge);
                var built = BridgeOp.Build(world, bridge with { WreckSeed = plan.DeckWrecks ? plan.Seed : null }, session);
                built.BuildOrder = orders.Next();
                added.Add(built);
            }
        }
        // Highways first, then country roads, so asphalt is down where gravel meets it.
        var order = planned.Where(p => p.Bridge is null).OrderBy(p => p.Kind == HighwayKind.Country).ToList();
        var exits = towns.SelectMany(t => t.Exits).ToLookup(e => e.Point, e => e.Tile.Rect);
        var roadLayer = new RoadLayer(world, library, session, captures, orders, TunnelBuffer.GroundOf(tunnels), kept?.Region);
        for (int i = 0; i < order.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var p = order[i];
            bool country = p.Kind == HighwayKind.Country;
            var type = country ? RoadType.Gravel : RoadType.Asphalt;
            float radius = country ? CountryRadius : HighwayRadius;
            var path = new RoadPath([.. p.Points.Select(v => v.ToVector())], type, radius);
            var road = new HighwayRoad { Kind = p.Kind, Type = type, Radius = radius, Points = [.. p.Points.Select(v => new[] { v.X, v.Z })] };
            var line = p.Line.Select(v => v.ToVector()).ToList();
            // A gravel road keeps to a drivable grade (#336); asphalt keeps RWG's profile.
            var profile = RwgProfile(world, line, country, grid, country ? GravelGrade : null, out _);
            var previousPaint = world.Roads;
            var start = line[0];
            var end = line[^1];
            var startTiles = p.StartsAtTown ? exits[start] : [];
            var endTiles = p.EndsAtTown ? exits[end] : [];
            // Keep the tile's ground and only paint the road's end cap at its street opening.
            (bool Paint, bool Grade) CellEdits(int index)
            {
                if (!streetCells[index])
                {
                    byte existing = previousPaint?.Data[index] ?? 0;
                    // Keep the existing road's grade wherever the new road meets it (#313). New asphalt covers its
                    // gravel shoulder at the join, and gravel leaves asphalt alone.
                    return (true, !IsRoad(existing));
                }
                int x = index % size, z = index / size;
                var centre = new Vector2(x + 0.5f, z + 0.5f);
                bool paint = (Vector2.DistanceSquared(centre, start) <= radius * radius && startTiles.Any(r => r.Contains(x, z)))
                    || (Vector2.DistanceSquared(centre, end) <= radius * radius && endTiles.Any(r => r.Contains(x, z)));
                return (paint, false);
            }
            if (p.StartsAtKeptRoad) (line, profile) = OntoKeptRoad(world, kept?.Region, line, profile, radius, atStart: true);
            if (p.EndsAtKeptRoad) (line, profile) = OntoKeptRoad(world, kept?.Region, line, profile, radius, atStart: false);
            roadLayer.Lay(road, path, line, profile, CellEdits);
            added.Add(road);
            double fraction = (double)(i + 1) / order.Count;
            progress?.Report(plannedGrid is null ? fraction : 0.8 + 0.2 * fraction);
        }
        return new HighwayResult(added, [.. plan.Notes], 0);
    }

    /// <summary>
    /// Takes out every road in <paramref name="roads"/>, newest first, putting back the ground and road pixels each
    /// replaced. Returns how many came out.
    /// </summary>
    public static int TakeDown(World world, List<HighwayRoad> roads, EditSession session, PrefabLibrary? library = null)
    {
        if (roads.Count == 0) return 0;
        var layers = GroupGroundEdit.RoadLayers(roads, world, library ?? PrefabLibrary.Empty);
        var leaving = PlacedPrefab.FindMatches(world.Prefabs, roads.SelectMany(r => r.Prefabs)).Select(p => p.Prefab).ToHashSet();
        var groups = GroupGroundEdit.Find(world, library ?? PrefabLibrary.Empty, leaving: leaving, records: layers.SelectMany(l => l.Grounds));
        groups.Lift(session, layers);
        int count = TakeDown(world, roads, session, library ?? PrefabLibrary.Empty, groups.StandingSites);
        groups.LevelAgain(session);
        return count;
    }

    // standing: the tool bridges, if they are not down for a stage. region: the Keep areas with what stands in them. A road that
    // crosses the edge keeps its part inside, so the count has it too.
    internal static int TakeDown(World world, List<HighwayRoad> roads, EditSession session, PrefabLibrary library, PlacedGroupSites sites,
        List<PlacedBridge>? standing = null, KeptRegion? region = null, StandingGround? over = null, List<PlacedTunnel>? tunnels = null,
        IReadOnlySet<PrefabInstance>? leaving = null, IEnumerable<byte[]>? others = null)
    {
        if (roads.Count == 0) return 0;
        session.TouchList(roads, r => r.Clone(), new GridRect(0, 0, world.Size, world.Size));
        int n = roads.Count;
        List<HighwayRoad> gone = [.. roads];
        // By road, what stays of it.
        var stay = new Dictionary<HighwayRoad, List<HighwayRoad>>(ReferenceEqualityComparer.Instance);
        var cut = new List<(HighwayRoad Road, bool HadGround)>();
        var grounds = roads.SelectMany(r => new[] { r.Ground, r.Tail ?? [] }).ToList();
        var going = PlacedPrefab.FindMatches(world.Prefabs, roads.SelectMany(r => r.Prefabs)).Select(m => m.Prefab).Concat(leaving ?? new HashSet<PrefabInstance>()).ToHashSet();
        var kept = KeptGround.Find(world, library, grounds, going, region, over?.WithSlopes(library), (others ?? []).Except(grounds));
        var ground = new GroundTakeDown(world, library, session, sites, standing, kept, region: region, over: over, tunnels: tunnels);
        for (int i = roads.Count - 1; i >= 0; i--)
        {
            var road = roads[i];
            bool hadGround = road.Ground.Length > 0;
            var how = region?.Keeps(road) == true ? GroundTakeDown.Cut.Stays : ground.CutOf(road);
            ground.TakeOut(road, how);
            if (how != GroundTakeDown.Cut.Stays)
            {
                if (region is not null) cut.Add((road, hadGround));
                continue;
            }
            n--;
            gone.Remove(road);
            stay[road] = [road];
            region!.Stay(GeneratorStage.Highways, road);
        }
        ground.Level();
        // Once all are down: the tail of a road moves when an older one goes.
        foreach (var (road, hadGround) in cut)
        {
            var parts = CutAt(region!, road, hadGround);
            foreach (var part in parts.Where(p => p.Points.Count > 1)) region!.Stay(GeneratorStage.Highways, part);
            // Only its bank came down.
            if (parts.Count > 0 && road.Points.All(p => region!.Contains((int)MathF.Floor(p[0]), (int)MathF.Floor(p[1])))) n--;
            stay[road] = parts;
        }

        // A bridge's pieces: each takes out one prefab that matches it exactly.
        var wanted = gone.SelectMany(r => r.Prefabs).ToList();
        if (wanted.Count > 0)
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, world.Size, world.Size));
            PlacedPrefab.RemoveMatches(world.Prefabs, wanted);
        }
        // In the order built.
        var left = roads.SelectMany(r => stay.GetValueOrDefault(r) ?? []).ToList();
        roads.Clear();
        roads.AddRange(left);
        return n;
    }

    /// <summary>
    /// What stays of a road that was cut at the edge of <paramref name="region"/>: one entry for each stretch inside. The first has
    /// the record of what is inside and the tail, also when only its bank or its POI reaches in and it has no points left. Empty when
    /// nothing stays.
    /// </summary>
    internal static List<HighwayRoad> CutAt(KeptRegion region, HighwayRoad road, bool hadGround)
    {
        // A stretch without a record is one that an earlier take-down cut off another.
        if (road.Ground.Length == 0 && road.Tail is null && hadGround) return [];
        var stretches = region.Clip(road.Points);
        if (road.Ground.Length == 0 && road.Tail is null && stretches.Count == 0) return [];
        if (stretches.Count == 0) stretches.Add([]);
        return [.. stretches.Select((points, i) => new HighwayRoad
        {
            Kind = road.Kind, Type = road.Type, Radius = road.Radius, Points = points, GroundOrder = road.GroundOrder, BuildOrder = road.BuildOrder,
            Ground = i == 0 ? road.Ground : [], Tail = i == 0 ? road.Tail : null,
        })];
    }

    // ---- bridges between islands ----

    /// <summary>The game's modular bridge pieces and sizes; the bridge itself is built by <see cref="BridgeOp"/>.</summary>
    public const string BridgeTile = BridgeOp.Tile, BridgeEnd = BridgeOp.End;

    /// <summary>A bridge section's length and width, in metres.</summary>
    public const int BridgePiece = BridgeOp.Piece, BridgeWidth = BridgeOp.Width;

    /// <summary>Heights in a bridge section, from its bottom (see <see cref="BridgeOp"/>).</summary>
    public const int BridgeBeams = BridgeOp.Beams, BridgeDeck = BridgeOp.Deck;

    /// <summary>Room between the water and the underside of a bridge's beams, for boats.</summary>
    public const int BridgeClearance = BridgeOp.Clearance;

    /// <summary>How far each end reaches past the water onto land, and the straight run a road makes onto it.</summary>
    private const int BridgeOverlap = 12, BridgeLead = 40;

    /// <summary>
    /// How far out from a bridge end, in metres, an approach road runs dead straight: the route is found to this point and
    /// only turns there. The drawn road rounds each corner over about 60 m (<see cref="RoadOp.CornerRounding"/>), and a
    /// corner at <see cref="BridgeLead"/> pulled the road off the centre line by 8 m or more inside the lead, onto
    /// whatever hillside lay beside it. At 50 m past the lead the rounding is down to a metre.
    /// </summary>
    private const int ApproachRun = BridgeLead + 50;

    /// <summary>
    /// The best straight crossing between the land masses of <paramref name="ta"/> and <paramref name="tb"/>, with a
    /// road from each town to its end: short over water first, then close to the towns. Null if none is in reach.
    /// </summary>
    private static List<Planned>? PlanBridge(PathGrid grid, BridgeKit kit, Town ta, Town tb, HighwayOptions options, byte seaLevel,
        Vector2? waypoint = null, bool unusedExitsOnly = false, bool reserve = true)
    {
        if (unusedExitsOnly && (!WaysOut(ta).Any(e => !e.Used) || !WaysOut(tb).Any(e => !e.Used))) return null;
        var land = grid.Land();
        int la = land[grid.CellOf(ta.Centre)], lb = land[grid.CellOf(tb.Centre)];
        if (la < 0 || lb < 0 || la == lb) return null;
        int w = grid.Width, maxCells = Math.Max(1, options.BridgeMax / Step);
        int margin = 6;

        // Every straight run of water from one land mass to the other, along both axes, scored.
        var found = new List<(float Score, bool AlongZ, int Line, int Lo, int Hi, bool LoIsA)>();
        foreach (bool alongZ in new[] { true, false })
            for (int line = margin; line < w - margin; line++)
            {
                int Cell(int along, int across) => alongZ ? across + along * w : along + across * w;
                int lastDry = -1, lastLand = -1;
                for (int t = 0; t < w; t++)
                {
                    int c = Cell(t, line);
                    if ((grid.Flags[c] & PathGrid.Water) != 0) continue;
                    int here = land[c];
                    int span = t - lastDry - 1;
                    if (lastDry >= margin && t < w - margin && span >= 1 && span <= maxCells
                        && (lastLand == la && here == lb || lastLand == lb && here == la)
                        && Open(lastDry, t))
                    {
                        bool loIsA = lastLand == la;
                        var lo = grid.Centre(Cell(lastDry, line));
                        var hi = grid.Centre(Cell(t, line));
                        float score = span * Step * 3 + Vector2.Distance(loIsA ? lo : hi, ta.Centre) + Vector2.Distance(loIsA ? hi : lo, tb.Centre);
                        if (waypoint is not { } point || DistanceToSegment(point, lo, hi) <= Step)
                            found.Add((score, alongZ, line, lastDry, t, loIsA));
                    }
                    lastDry = t;
                    lastLand = here;
                }

                // The bridge's full width stays over water between its ends, and its ends are clear of prefabs.
                bool Open(int lo, int hi)
                {
                    for (int t = lo; t <= hi; t++)
                        for (int d = -1; d <= 1; d++)
                        {
                            int c = Cell(t, line + d);
                            if ((grid.Flags[c] & PathGrid.Prefab) != 0) return false;
                            if (t > lo + 1 && t < hi - 1 && (grid.Flags[c] & PathGrid.Water) == 0) return false;
                        }
                    return true;
                }
            }

        // The roads to a crossing are slow to find, so only six crossings with room to ramp onto get that far.
        int tries = 0;
        foreach (var (_, alongZ, line, lo, hi, loIsA) in found.OrderBy(f => f.Score))
        {
            if (tries == 6) break;
            int centre = line * Step + Step / 2;
            // The water's edges at the bridge's middle line, to the metre; the ends reach onto land past them.
            int shoreLo = (lo + 1) * Step, shoreHi = hi * Step;
            int length = shoreHi - shoreLo + 2 * BridgeOverlap;
            int pieces = Math.Max(2, (length + BridgePiece - 1) / BridgePiece);
            int start = (shoreLo + shoreHi) / 2 - pieces * BridgePiece / 2;
            int waterLevel = grid.HighestWaterOnLine(alongZ, centre, start, start + pieces * BridgePiece, seaLevel);
            var plan = new BridgePlan(kit, alongZ, centre, start, pieces, waterLevel + BridgeClearance - BridgeBeams);

            Vector2 Outward(bool low) => alongZ ? new(0, low ? -1 : 1) : new(low ? -1 : 1, 0);
            Vector2 EndPoint(bool low) => plan.At(low ? plan.Start : plan.End);
            if (OnRoad(grid, plan)) continue;
            if (!RampRoom(grid, plan, EndPoint(true), Outward(true)) || !RampRoom(grid, plan, EndPoint(false), Outward(false))) continue;
            tries++;
            var approachA = Approach(grid, ta, EndPoint(loIsA), EndPoint(loIsA) + Outward(loIsA) * ApproachRun, unusedExitsOnly, reserve);
            if (approachA is null) continue;
            var approachB = Approach(grid, tb, EndPoint(!loIsA), EndPoint(!loIsA) + Outward(!loIsA) * ApproachRun, unusedExitsOnly, reserve);
            if (approachB is null)
            {
                if (reserve) approachA.Value.Exit.Used = false;
                continue;
            }

            // Roads meet the deck: the bridge and a little past its ends keep them at its height. Other roads keep off
            // it, and none joins the highway on its ramps.
            if (reserve) HoldBridge(grid, plan);
            return
            [
                new Planned(HighwayKind.Bridge, [EndPoint(true), EndPoint(false)], ta, tb) { Bridge = plan },
                new Planned(HighwayKind.JoinUp, approachA.Value.Road, null, null),
                new Planned(HighwayKind.JoinUp, approachB.Value.Road, null, null),
            ];
        }
        return null;
    }

    private static void HoldBridge(PathGrid grid, BridgePlan plan)
    {
        var rect = plan.Rect;
        grid.MarkNoJoin(rect);
        var held = plan.AlongZ
            ? new GridRect(rect.X0, rect.Z0 - DeckHold, rect.X1, rect.Z1 + DeckHold)
            : new GridRect(rect.X0 - DeckHold, rect.Z0, rect.X1 + DeckHold, rect.Z1);
        int w = grid.Width;
        for (int cz = Math.Max(0, held.Z0 / Step); cz <= Math.Min(w - 1, (held.Z1 - 1) / Step); cz++)
            for (int cx = Math.Max(0, held.X0 / Step); cx <= Math.Min(w - 1, (held.X1 - 1) / Step); cx++)
            {
                int c = cx + cz * w;
                grid.Hold[c] = plan.DeckTop;
                // Its cells count as a prefab, so no later bridge crosses it.
                if (cx * Step >= rect.X0 - Step && cx * Step < rect.X1 && cz * Step >= rect.Z0 - Step && cz * Step < rect.Z1)
                    grid.Flags[c] |= PathGrid.Blocked | PathGrid.Prefab;
            }
    }

    /// <summary>
    /// Whether a road planned before the bridge (a highway between towns, a country road) runs within a cell of its deck
    /// or the stretch past its ends that roads keep to its height. Highways are planned before bridges, so a bridge
    /// landing on one would lift it to the deck and run it through the bridge's sides.
    /// </summary>
    private static bool OnRoad(PathGrid grid, BridgePlan plan)
    {
        var rect = plan.Rect;
        var near = plan.AlongZ
            ? new GridRect(rect.X0 - Step, rect.Z0 - DeckHold - Step, rect.X1 + Step, rect.Z1 + DeckHold + Step)
            : new GridRect(rect.X0 - DeckHold - Step, rect.Z0 - Step, rect.X1 + DeckHold + Step, rect.Z1 + Step);
        int w = grid.Width;
        for (int cz = Math.Max(0, near.Z0 / Step); cz <= Math.Min(w - 1, (near.Z1 - 1) / Step); cz++)
            for (int cx = Math.Max(0, near.X0 / Step); cx <= Math.Min(w - 1, (near.X1 - 1) / Step); cx++)
                if ((grid.Flags[cx + cz * w] & (PathGrid.Road | PathGrid.UnsharedRoad)) != 0) return true;
        return false;
    }

    /// <summary>The run, in metres, a road off a bridge takes to climb or drop each metre: 1 in 8.</summary>
    public const int RampRun = 8;

    /// <summary>How far past a bridge's end, in metres, roads keep to its deck (the cells <see cref="PlanBridge"/> holds).</summary>
    private const int DeckHold = 10;

    /// <summary>
    /// How far, in metres, the bare ground under a bridge's straight lead may sit over the deck's 1 in
    /// <see cref="RampRun"/> slope. Shore ground on crossings that ramp fine rises by about that slope or a little
    /// more, so 2 m lets a gentle rise pass while a hillside (about 1 in 2) is over it within a few metres of the hold.
    /// </summary>
    private const float GroundAbove = 2f;

    /// <summary>
    /// How far, in metres, bare ground may sit under the deck's slope: the deck's height over the water and a little
    /// more. Dry shore is never lower than the water, and the road may leave the deck level and drop to it, so the
    /// usual shore (6 to 7 m under the deck) passes and a pit does not.
    /// </summary>
    private const float GroundBelow = 8f;

    /// <summary>
    /// Whether the road off a bridge end has room to reach the ground it will meet. No prefab on the straight
    /// <see cref="ApproachRun"/> onto the deck. Held ground (a town's or POI's, which roads don't regrade) ahead of the
    /// end, to <see cref="BridgeLead"/> either side where the road may turn off, no further from the deck's height than a
    /// 1 in <see cref="RampRun"/> slope from where the deck's hold stops. And the bare ground under the road's straight
    /// lead, as wide as the bridge and as long as the held ground reaches, no further from the deck's height than that
    /// slope, to <see cref="GroundAbove"/> over and <see cref="GroundBelow"/> under. The road follows bare ground and
    /// has no grade cap, so a crossing at the foot of a hill would climb it steeply, or drop off a cliff.
    /// </summary>
    private static bool RampRoom(PathGrid grid, BridgePlan plan, Vector2 end, Vector2 outward)
    {
        var across = new Vector2(outward.Y, outward.X);
        for (int along = 0; along <= ApproachRun + PathGrid.HoldReach; along += Step / 2)
            for (int side = -BridgeLead; side <= BridgeLead; side += Step / 2)
            {
                var at = end + outward * along + across * side;
                if (at.X < 0 || at.Y < 0 || at.X >= grid.Width * Step || at.Y >= grid.Width * Step) continue;
                int c = grid.CellOf(at);
                if (along <= ApproachRun && Math.Abs(side) <= BridgeWidth && (grid.Flags[c] & PathGrid.Prefab) != 0) return false;
                float room = Math.Max(0, Vector2.Distance(at, end) - DeckHold) / RampRun;
                float held = grid.Hold[c];
                if (!float.IsNaN(held))
                {
                    if (Math.Abs(held - plan.DeckTop) > room + 0.5f) return false;
                    continue;
                }
                if (Math.Abs(side) <= BridgeWidth / 2 && grid.GroundAt(at) is { } ground
                    && (ground - plan.DeckTop > room + GroundAbove || plan.DeckTop - ground > room + GroundBelow)) return false;
            }
        return true;
    }

    /// <summary>A shortcut bridge is added between two islands whose way round takes this many bridges or more.</summary>
    public const int ShortcutHops = 3;

    /// <summary>
    /// Bridges islands (land masses with towns) whose trip over the bridges already planned takes
    /// <see cref="ShortcutHops"/> or more, nearest pairs first, recounting after each. Returns how many it added.
    /// </summary>
    private static int AddShortcuts(PathGrid grid, BridgeKit kit, List<Town> towns, List<Planned> planned, HighwayOptions options,
        Action<Planned> commit, CancellationToken cancel, byte seaLevel)
    {
        var land = grid.Land();
        var townsOn = towns.GroupBy(t => land[grid.CellOf(t.Centre)]).Where(g => g.Key >= 0).ToDictionary(g => g.Key, g => g.ToList());
        var islands = townsOn.Keys.Order().ToList();
        if (islands.Count < 3) return 0;

        // The closest pair of towns between each two islands, and how far apart they are.
        var pairs = new List<(int A, int B, Town Ta, Town Tb, float Distance)>();
        for (int i = 0; i < islands.Count; i++)
            for (int j = i + 1; j < islands.Count; j++)
            {
                var best = (from ta in townsOn[islands[i]] from tb in townsOn[islands[j]]
                            orderby Vector2.DistanceSquared(ta.Centre, tb.Centre) select (ta, tb)).First();
                pairs.Add((islands[i], islands[j], best.ta, best.tb, Vector2.Distance(best.ta.Centre, best.tb.Centre)));
            }

        var failed = new HashSet<(int, int)>();
        int added = 0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            var links = IslandLinks(grid, planned);
            var hops = islands.ToDictionary(a => a, a => Hops(links, a));
            var pick = pairs
                .Where(p => !failed.Contains((p.A, p.B)) && hops[p.A].TryGetValue(p.B, out int h) && h >= ShortcutHops)
                .OrderBy(p => p.Distance)
                .Select(p => ((int A, int B, Town Ta, Town Tb, float Distance)?)p)
                .FirstOrDefault();
            if (pick is not { } next) return added;
            if (PlanBridge(grid, kit, next.Ta, next.Tb, options, seaLevel) is { } bridged)
            {
                foreach (var p in bridged) commit(p);
                added++;
            }
            else failed.Add((next.A, next.B));
        }
    }

    /// <summary>
    /// Which islands the planned roads link: a bridge links its two towns' islands (one hop); a road crossing a little
    /// water on a causeway links the land it runs between at no hop.
    /// </summary>
    private static Dictionary<int, List<(int To, int Hop)>> IslandLinks(PathGrid grid, List<Planned> planned)
    {
        var land = grid.Land();
        var links = new Dictionary<int, List<(int, int)>>();
        void Link(int a, int b, int hop)
        {
            if (a < 0 || b < 0 || a == b) return;
            (links.TryGetValue(a, out var la) ? la : links[a] = []).Add((b, hop));
            (links.TryGetValue(b, out var lb) ? lb : links[b] = []).Add((a, hop));
        }
        foreach (var p in planned)
        {
            if (p.Bridge is not null)
            {
                if (p.From is { } a && p.To is { } b) Link(land[grid.CellOf(a.Centre)], land[grid.CellOf(b.Centre)], 1);
                continue;
            }
            int last = -1;
            foreach (int c in p.Cells)
            {
                if (land[c] < 0) continue;
                Link(last, land[c], 0);
                last = land[c];
            }
        }
        return links;
    }

    /// <summary>The fewest bridges from <paramref name="from"/> to each island it reaches.</summary>
    private static Dictionary<int, int> Hops(Dictionary<int, List<(int To, int Hop)>> links, int from)
    {
        var best = new Dictionary<int, int> { [from] = 0 };
        var queue = new LinkedList<int>([from]);
        while (queue.First is { } first)
        {
            queue.RemoveFirst();
            int at = first.Value;
            if (!links.TryGetValue(at, out var next)) continue;
            foreach (var (to, hop) in next)
            {
                int d = best[at] + hop;
                if (best.TryGetValue(to, out int had) && had <= d) continue;
                best[to] = d;
                if (hop == 0) queue.AddFirst(to);
                else queue.AddLast(to);
            }
        }
        return best;
    }

    /// <summary>A road from the town's nearest open exit to a bridge end, the last stretch straight onto it.</summary>
    private static (RoadRoute Road, Exit Exit)? Approach(PathGrid grid, Town town, Vector2 end, Vector2 lead, bool unusedExitsOnly, bool reserve)
    {
        foreach (var exit in WaysOut(town).Where(e => !unusedExitsOnly || !e.Used)
                     .OrderBy(e => e.Used).ThenBy(e => Vector2.DistanceSquared(e.Point, lead)).Take(3))
        {
            if (FindRoad(grid, exit, [grid.CellOf(lead)], false, _ => (lead, end, null)) is not { } road) continue;
            if (reserve) exit.Used = true;
            return (road, exit);
        }
        return null;
    }
}
