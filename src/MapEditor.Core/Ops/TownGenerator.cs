using System.Collections;
using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>What to build: the township type from rwgmixer.xml and the seed for the random choices.</summary>
public sealed record TownOptions(TownshipType Township, int Seed)
{
    /// <summary>Clear prefabs in the way; otherwise cells holding prefabs are left out of the town.</summary>
    public bool ReplacePrefabs { get; init; } = true;

    /// <summary>Bridges the Town tool must keep clear of.</summary>
    public BridgeOwners? Bridges { get; init; }

    /// <summary>Tunnels the Town tool and its outskirts must keep clear of.</summary>
    public IReadOnlyList<PlacedTunnel>? Tunnels { get; init; }

    /// <summary>Run a road from each town exit to the nearest road (within <see cref="TownGenerator.RoadSearch"/>).</summary>
    public bool ConnectRoads { get; init; } = true;

    /// <summary>Add the street furniture, cars and props the prefabs' part markers call for.</summary>
    public bool AddParts { get; init; } = true;

    /// <summary>
    /// How many traders the town gets, as long as enough lots are big enough. RWG leaves this to chance, so small
    /// towns often get none and big ones several; here ordinary lots never get a trader, and this many lots are kept
    /// for one: the first nearest the town's middle, the rest spread apart.
    /// </summary>
    public int Traders { get; init; } = 1;

    /// <summary>
    /// RWG's trader caps: a kept lot only takes the trader whose rwgmixer spawn-adjust rule names the lot's biome,
    /// and none once that trader reached its max_count across the world (counting <see cref="Planned"/>). A lot
    /// that gets no trader takes a normal POI.
    /// </summary>
    public bool TraderCaps { get; init; }

    /// <summary>A town drawn by hand: no outskirts round the core. Gateways (the town's exits) still go beyond it.</summary>
    public bool NoOutskirts { get; init; }

    /// <summary>Whose surface and width a link road takes: the road it joins, or the town street it leaves from.</summary>
    public LinkRoadStyle LinkStyle { get; init; } = LinkRoadStyle.JoinedRoad;

    /// <summary>
    /// An organic town (#699): only a core of street tiles, with streets out all round it, for outskirts that go on beyond
    /// the tiles (<see cref="Outskirts.OutskirtStage"/>). In a selection, the core takes the middle.
    /// </summary>
    public bool Organic { get; init; }

    /// <summary>
    /// Use a POI again in the same town only when no other fits a lot, and then as far as possible from its other copies
    /// (#1061). The outskirts of an organic town are part of the town. RWG goes by distance alone.
    /// </summary>
    public bool AvoidRepeats { get; init; }

    /// <summary>
    /// Multiplies rwgmixer's caps on street tiles (maxtiles) and POIs (max_count), for cities bigger than RWG makes,
    /// so they don't run out of tiles and lots. 1 keeps RWG's caps.
    /// </summary>
    public float LimitScale { get; init; } = 1;

    /// <summary>Prefabs of other towns planned alongside this one, counted for the caps and repeat rules as if built.</summary>
    public IReadOnlyList<PrefabInstance> Planned { get; init; } = [];
}

public enum LinkRoadStyle
{
    /// <summary>Match the road the link runs to.</summary>
    JoinedRoad,
    /// <summary>Match the street where it leaves the town's tile.</summary>
    Tile,
}

/// <summary>
/// One 150 m town cell. Cell (Cx, Cz) covers grid metres Origin + CxÂ·150 to Origin + CxÂ·150 + 150 east and the
/// same north. The origin is the corner of the town's selection, so a town lines up with what was drawn rather than
/// with RWG's world-wide grid. Exits are bits: 0 north, 1 east, 2 south, 3 west.
/// </summary>
public sealed class TownTile(int cx, int cz, int originX = 0, int originZ = 0)
{
    public int Cx { get; } = cx;
    public int Cz { get; } = cz;
    public int OriginX { get; } = originX;
    public int OriginZ { get; } = originZ;
    public DistrictType? District { get; set; }
    public int Exits { get; set; }
    public PrefabInstance? Prefab { get; set; }

    public bool IsGateway => District?.Kind == DistrictKind.Gateway;
    public int X0 => OriginX + Cx * PrefabPlacer.StreetTileSize;
    public int Z0 => OriginZ + Cz * PrefabPlacer.StreetTileSize;
    public GridRect Cells => new(X0, Z0, X0 + PrefabPlacer.StreetTileSize, Z0 + PrefabPlacer.StreetTileSize);
    public Vector2 Centre => new(X0 + 75, Z0 + 75);

    /// <summary>The middle of the tile's edge in direction <paramref name="dir"/>, as StreetTile.HighwayExitFromDir has it.</summary>
    public Vector2 ExitPoint(int dir) => dir switch
    {
        0 => new(X0 + 75, Z0 + 149),
        1 => new(X0 + 149, Z0 + 75),
        2 => new(X0 + 75, Z0),
        _ => new(X0, Z0 + 75),
    };

    public override string ToString() => $"{District?.Name ?? "none"} ({Cx}, {Cz}) exits {Exits}";
}

/// <summary>A planned town, ready to preview, reroll or apply as one undo step.</summary>
public sealed class TownPlan
{
    public required TownshipType Township { get; init; }
    public int Seed { get; init; }

    /// <summary>The town gets street furniture and props, its outskirts too (<see cref="TownOptions.AddParts"/>).</summary>
    public bool AddParts { get; init; } = true;

    /// <summary>The town was planned with few repeated POIs, and its outskirts are too (<see cref="TownOptions.AvoidRepeats"/>).</summary>
    public bool AvoidRepeats { get; init; }

    /// <summary>Grid metres of the south-west corner of cell (0, 0): the selection's corner.</summary>
    public int OriginX { get; init; }
    public int OriginZ { get; init; }

    /// <summary>The tiles in RWG's street order: outskirts first, then the core, then gateways.</summary>
    public List<TownTile> Tiles { get; } = [];

    /// <summary>The dtm.raw ground height the whole town is flattened to.</summary>
    public int Ground { get; set; }

    /// <summary>Street tiles, POIs and parts to add.</summary>
    public List<PrefabInstance> Prefabs { get; } = [];

    /// <summary>Prefabs in the way, which the town replaces.</summary>
    public List<PrefabInstance> Removed { get; } = [];

    /// <summary>Roads from the town's exits to the road network, graded.</summary>
    public List<RoadPath> Roads { get; } = [];

    public List<string> Warnings { get; } = [];

    /// <summary>The planned outskirts of an organic town, for the preview.</summary>
    public Outskirts.OutskirtPlan? Outskirts { get; set; }

    internal IReadOnlyList<GridRect> BridgeAreas { get; init; } = [];
    internal TunnelRoom Tunnels { get; init; } = TunnelRoom.None;

    /// <summary>The ramps of those bridges.</summary>
    internal IReadOnlyList<BridgeRamp> Ramps { get; init; } = [];

    public int PoiCount { get; set; }
    public int PartCount { get; set; }
    public int TraderCount { get; set; }

    /// <summary>
    /// How many POIs of the town repeat, those of the <paramref name="outskirts"/> included, or null when
    /// <see cref="AvoidRepeats"/> is off.
    /// </summary>
    public int? CountRepeats(PrefabLibrary library, Outskirts.OutskirtPlan? outskirts) =>
        AvoidRepeats ? RepeatedPois.Count(Prefabs.Concat(outskirts?.Lots.Select(l => l.Poi) ?? []), library) : null;

    /// <summary>How far the ground is blended back around each tile (StreetTile.SmoothTownshipTerrain).</summary>
    public int Blend => BlendOf(Tiles.Count);

    internal static int BlendOf(int tiles) => tiles <= 2 ? PrefabPlacer.StreetTileBlend : 110;

    public GridRect Bounds => Tiles.Aggregate(GridRect.Empty, (r, t) => r.Union(t.Cells));

    /// <summary>The same plan with lists of its own, so that link roads can be turned off here while the copy is in use.</summary>
    internal TownPlan Copy()
    {
        var copy = new TownPlan
        {
            Township = Township, Seed = Seed, OriginX = OriginX, OriginZ = OriginZ, Ground = Ground, BridgeAreas = BridgeAreas, Tunnels = Tunnels, Ramps = Ramps,
            AddParts = AddParts, AvoidRepeats = AvoidRepeats, PoiCount = PoiCount, PartCount = PartCount, TraderCount = TraderCount,
        };
        copy.Tiles.AddRange(Tiles);
        copy.Prefabs.AddRange(Prefabs);
        copy.Removed.AddRange(Removed);
        copy.Roads.AddRange(Roads);
        copy.Warnings.AddRange(Warnings);
        return copy;
    }
}

/// <summary>
/// Builds a town in a selected area the way RWG plans one (TownPlanner, DistrictPlanner, StreetTile): 150 m street
/// tiles, districts grown outwards from the centre, gateways at the edge, streets joined between tiles, a street
/// tile prefab per cell and a POI in every lot group, all on one flattened level.
/// </summary>
public static class TownGenerator
{
    public const int Tile = PrefabPlacer.StreetTileSize;

    /// <summary>How far to look for a road to join the town's exits to, in metres.</summary>
    public const int RoadSearch = 2000;

    /// <summary>
    /// The line of the world's shared 150 m tile grid (counted from the world's corner, as the Town sites stage
    /// uses) nearest <paramref name="metres"/>, kept on a whole tile inside the world.
    /// </summary>
    public static int NearestGridLine(double metres, int worldSize)
    {
        int last = worldSize / Tile * Tile;
        return Math.Clamp((int)Math.Round(metres / Tile) * Tile, 0, last);
    }

    private static readonly (int X, int Z)[] Dir4 = [(0, 1), (1, 0), (0, -1), (-1, 0)];
    private static readonly (int X, int Z)[] Diagonals = [(1, 1), (1, -1), (-1, -1), (-1, 1)];

    /// <summary>StreetTileShared.RoadShapes and the exits of each shape before turning.</summary>
    public static readonly string[] ShapeNames = ["straight", "t", "intersection", "cap", "corner"];
    private static readonly int[] ShapeExits = [5, 7, 15, 4, 6];

    /// <summary>Marker.MarkerSizes: the standard lot sizes. Index 0 is never matched, as in the game.</summary>
    private static readonly int[] MarkerSizes = [1, 25, 42, 60, 100];

    /// <summary>The exits of <paramref name="shape"/> after <paramref name="rotations"/> clockwise quarter turns.</summary>
    public static int ShapeExitsAt(int shape, int rotations)
    {
        int exits = ShapeExits[shape];
        for (int i = 0; i < (rotations & 3); i++) exits = ((exits << 1) & 15) | (exits >> 3);
        return exits;
    }

    /// <summary>The road shape and turn that has exactly these exits (StreetTile.SetRoadShape); (-1, 0) for none.</summary>
    public static (int Shape, int Rotations) ShapeFor(int exits)
    {
        for (int shape = 0; shape < ShapeExits.Length; shape++)
            for (int r = 0; r < 4; r++)
                if (ShapeExitsAt(shape, r) == exits) return (shape, r);
        return (-1, 0);
    }

    /// <summary>The prefab rotation for a street tile prefab turned <paramref name="rotations"/> times (spawnStreetTile).</summary>
    public static int TileRotation(PrefabInfo tile, int rotations) => ((rotations + tile.RotationToFaceNorth) & 3) switch
    {
        1 => 3,
        3 => 1,
        var r => r,
    };

    /// <summary>The biome tag RWG uses for a biome name ("pine_forest" is "forest").</summary>
    public static string BiomeTag(string biome) => biome.ToLowerInvariant() switch
    {
        "pine_forest" => "forest",
        "burnt_forest" => "burntforest",
        var b => b,
    };

    /// <summary>The biome tag at grid point (x, z), or null if the world has no biome map.</summary>
    public static string? BiomeTagAt(World world, BiomeTable biomes, int x, int z)
    {
        if (world.Biomes is not { } b) return null;
        int s = Math.Max(1, world.Size / b.Indices.Width);
        x = Math.Clamp(x, 0, world.Size - 1);
        z = Math.Clamp(z, 0, world.Size - 1);
        return biomes.FindByColor(b.Palette[b.Indices[x / s, z / s]]) is { } def ? BiomeTag(def.Name) : null;
    }

    /// <summary>
    /// The whole 150 m cells in <paramref name="selection"/> (grid metres), counted from its south-west corner:
    /// cell (0, 0) starts at (X0, Z0).
    /// </summary>
    public static List<(int Cx, int Cz)> CellsIn(World world, GridRect selection)
    {
        selection = selection.Clamp(world.Size, world.Size);
        var cells = new List<(int, int)>();
        for (int cz = 0; selection.Z0 + (cz + 1) * Tile <= selection.Z1; cz++)
            for (int cx = 0; selection.X0 + (cx + 1) * Tile <= selection.X1; cx++)
                cells.Add((cx, cz));
        return cells;
    }

    /// <summary>
    /// The township to offer first for a selection: one RWG allows in the biome, whose tile range holds the
    /// number of cells, else the closest range.
    /// </summary>
    public static TownshipType? DefaultTownship(RwgMixer mixer, string? biomeTag, int cells)
    {
        var options = mixer.BuildableTownships.ToList();
        var inBiome = options.Where(t => t.Biomes.Count > 0 && t.AllowsBiome(biomeTag)).ToList();
        if (inBiome.Count == 0) inBiome = options.Where(t => t.AllowsBiome(biomeTag)).ToList();
        if (inBiome.Count == 0) inBiome = options;
        int Miss(TownshipType t) => cells < t.Tiles.Min ? t.Tiles.Min - cells : cells > t.Tiles.Max ? cells - t.Tiles.Max : 0;
        return inBiome.OrderBy(Miss).ThenBy(t => t.IsRoadside ? 1 : 0).FirstOrDefault();
    }

    /// <summary>The same for a box on the map: by the biome in its middle now, and the whole cells in it.</summary>
    public static TownshipType? DefaultTownshipIn(World world, BiomeTable biomes, RwgMixer mixer, GridRect box) =>
        DefaultTownship(mixer, BiomeTagAt(world, biomes, (box.X0 + box.X1) / 2, (box.Z0 + box.Z1) / 2), CellsIn(world, box).Count);

    // ---- planning ------------------------------------------------------------

    /// <summary>Plans a town in <paramref name="selection"/> (grid metres). Nothing in the world changes until <see cref="Apply"/>.</summary>
    public static TownPlan Plan(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, GridRect selection,
        TownOptions options)
    {
        var township = options.Township;
        var clamped = selection.Clamp(world.Size, world.Size);
        GridRect CellRect((int Cx, int Cz) cell)
        {
            int x = clamped.X0 + cell.Cx * Tile, z = clamped.Z0 + cell.Cz * Tile;
            return new GridRect(x, z, x + Tile, z + Tile);
        }

        // Cells a town may use: wholly selected, dry, and free of prefabs unless they are to be replaced.
        var footprints = world.Prefabs.Select(p => (Prefab: p, Rect: PlacedGroupSites.Footprint(world, p, library))).ToList();
        var groupSites = PlacedGroupSites.Read(world, library);
        var bridgeAreas = options.Bridges?.Areas(world, library).Select(r => r.Clamp(world.Size, world.Size))
            .Where(r => !r.IsEmpty).ToArray() ?? [];
        var tunnelRoom = TunnelRoom.Of(options.Tunnels);
        var tunnelAreas = tunnelRoom.Buffer;
        var streetTiles = footprints.Where(f => Overlaps(clamped, TownBuffer(f.Rect))
            && library.Find(f.Prefab.Name) is { IsStreetTile: true }).Select(f => f.Rect).ToList();
        var valid = new HashSet<(int, int)>();
        int wet = 0, taken = 0, bridges = 0;
        foreach (var cell in CellsIn(world, selection))
        {
            var rect = CellRect(cell);
            if (groupSites.Overlaps(rect)) { taken++; continue; }
            if (bridgeAreas.Any(b => Overlaps(b, rect))) { bridges++; continue; }
            if (tunnelAreas.Any(b => Overlaps(b, rect))) continue;
            if (WetGround.InTile(world, rect)) { wet++; continue; }
            if (!options.ReplacePrefabs && footprints.Any(f => Overlaps(f.Rect, rect))) { taken++; continue; }
            valid.Add(cell);
        }

        // Keep a tile's width around every street tile that will still be there. Recheck after clipping: a tile
        // we expected to replace may now stay, in which case it needs its buffer too.
        int nearTown = 0;
        TownPlan plan;
        Dictionary<(int, int), TownTile> town;
        while (true)
        {
            plan = new TownPlan
            {
                Township = township, Seed = options.Seed, OriginX = clamped.X0, OriginZ = clamped.Z0, BridgeAreas = bridgeAreas, Tunnels = tunnelRoom, Ramps = options.Bridges?.Ramps(world, library).ToList() ?? [],
                AddParts = options.AddParts, AvoidRepeats = options.AvoidRepeats,
            };
            var core = options.Organic ? Outskirts.OrganicTown.CoreIn(clamped).Where(valid.Contains).ToList() : null;
            town = valid.Count == 0 || core is { Count: 0 } ? []
                : LayOut(plan, mixer, valid, township, options.Seed, world, core, noOutskirts: options.Organic, biomes);
            if (plan.Tiles.Count == 0 || streetTiles.Count == 0) break;
            var area = plan.Tiles.Select(t => t.Cells).ToList();
            var buffers = streetTiles.Where(t => !options.ReplacePrefabs || !area.Any(a => Overlaps(a, t)))
                .Select(TownBuffer).ToList();
            bool InBuffer(GridRect rect) => buffers.Any(b => Overlaps(b, rect));
            if (!area.Any(InBuffer)) break;
            nearTown += valid.RemoveWhere(c => InBuffer(CellRect(c)));
        }

        if (wet > 0) plan.Warnings.Add($"{wet} cells left out for water");
        if (taken > 0) plan.Warnings.Add($"{taken} cells left out for prefabs");
        if (bridges > 0) plan.Warnings.Add($"{bridges} cell{(bridges == 1 ? "" : "s")} left out for bridges");
        if (nearTown > 0) plan.Warnings.Add($"{nearTown} cells left out to keep a 150 m gap from existing street tiles");
        if (valid.Count == 0)
        {
            plan.Warnings.Add("no 150 m cell inside the selection can take a street tile");
            return plan;
        }

        if (plan.Tiles.Count == 0)
        {
            if (options.Organic)
                plan.Warnings.Add(Outskirts.OrganicTown.CoreIn(clamped).Count > 0 ? "no 150 m cell in the middle can take a street tile"
                    : $"an organic town needs at least {Outskirts.OrganicTown.SmallestBox} × {Outskirts.OrganicTown.SmallestBox} tiles");
            return plan;
        }

        if (plan.Ground == 0) plan.Ground = TownGround(world, CentreTile(plan.Tiles));

        if (options.ReplacePrefabs)
        {
            var area = plan.Tiles.Select(t => t.Cells).ToList();
            // The outskirts take the rest of the box, but leave other towns whole.
            bool InTheWay(GridRect rect) => area.Any(a => Overlaps(a, rect))
                || options.Organic && Overlaps(clamped, rect) && !bridgeAreas.Any(b => Overlaps(b, rect)) && !tunnelAreas.Any(b => Overlaps(b, rect)) && !streetTiles.Any(t => Overlaps(t, rect));
            plan.Removed.AddRange(footprints.Where(f => f.Prefab.Group is null && InTheWay(f.Rect)).Select(f => f.Prefab));
        }
        // Link roads keep clear of every prefab that stays, other towns' street tiles included.
        var removed = plan.Removed.ToHashSet();
        var standing = footprints.Where(f => !removed.Contains(f.Prefab)).Select(f => f.Rect).Concat(groupSites.Areas).Concat(tunnelAreas);
        var reach = TownBuffer(plan.Bounds);
        List<GridRect>? nearby = null;
        var roads = options.ConnectRoads ? RoadPixels(world, plan, town) : [];
        // Tiles are picked before the link roads are routed, so a road can take the width of the street it leaves.
        OpenAndFill(world, library, mixer, biomes, plan, town, options, roads, clamped.Contains, RoadCan, OtherTowns);
        if (options.ConnectRoads) PlanLinks(world, library, plan, town, township, options, roads, standing.ToList());
        return plan;

        // The rule of TownCells.IsOpen, on this town's own grid, which can be off the world's. What stands in the way is
        // measured in metres, over the width of a road.
        bool RoadCan(int x, int z)
        {
            var road = new GridRect(x - 10, z - 10, x + 11, z + 11);
            nearby ??= standing.Concat(bridgeAreas).Where(r => Overlaps(r, reach)).ToList();
            if (nearby.Any(r => Overlaps(r, road))) return false;
            var cell = CellRect(((int)MathF.Floor((x - clamped.X0) / (float)Tile), (int)MathF.Floor((z - clamped.Z0) / (float)Tile)));
            return !TownCells.HasRadiation(world, cell)
                && !TownCells.Steep(world, Math.Clamp(cell.X0 + 75, 0, world.Size - 1), Math.Clamp(cell.Z0 + 75, 0, world.Size - 1));
        }

        // The towns in the world, without those that this one replaces.
        IEnumerable<Vector2> OtherTowns()
        {
            var gone = footprints.Where(f => removed.Contains(f.Prefab)).Select(f => f.Rect).ToHashSet();
            return HighwayStage.ReadTowns(world, library, mixer, []).Where(t => !t.Tiles.All(s => gone.Contains(s.Rect))).Select(t => t.Centre);
        }
    }

    /// <summary>
    /// Plans a town on given cells of the world's own 150 m grid (origin at the south-west corner), as the
    /// generator's town sites do: <paramref name="core"/> are the town's street tiles, and outskirts and gateways may
    /// take other <paramref name="valid"/> cells round them. The town always has a street that a road can join (#1056).
    /// </summary>
    /// <param name="roadCan">Whether a road can cross a cell outside the town, apart from water there. Null for the usable cells.</param>
    /// <param name="otherTowns">The middles of the other towns, which are read only for a town without an open street.</param>
    public static TownPlan PlanCells(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes,
        IReadOnlyCollection<(int Cx, int Cz)> core, IReadOnlySet<(int Cx, int Cz)> valid, TownOptions options,
        Func<(int Cx, int Cz), bool>? roadCan = null, Func<IEnumerable<Vector2>>? otherTowns = null)
    {
        var plan = new TownPlan
        {
            Township = options.Township, Seed = options.Seed, AddParts = options.AddParts, AvoidRepeats = options.AvoidRepeats,
            Tunnels = TunnelRoom.Of(options.Tunnels),
        };
        var usable = new HashSet<(int, int)>(valid);
        usable.UnionWith(core);
        var town = LayOut(plan, mixer, usable, options.Township, options.Seed, world, core, options.NoOutskirts || options.Organic, biomes);
        if (plan.Tiles.Count == 0) return plan;
        if (plan.Ground == 0) plan.Ground = TownGround(world, CentreTile(plan.Tiles));
        OpenAndFill(world, library, mixer, biomes, plan, town, options, [], (x, z) => usable.Contains((x / Tile, z / Tile)),
            (x, z) => (roadCan ?? usable.Contains)((x / Tile, z / Tile)), () => otherTowns?.Invoke() ?? []);
        return plan;
    }

    /// <summary>
    /// Picks the town's tiles, districts, gateways and exits. Exposed with the cell set as input so tests can
    /// lay out a known town. With <paramref name="fixedCore"/>, those cells are the town's core and the rest of
    /// <paramref name="valid"/> is room for outskirts and gateways.
    /// </summary>
    public static Dictionary<(int, int), TownTile> LayOut(TownPlan plan, RwgMixer mixer, HashSet<(int, int)> valid,
        TownshipType township, int seed, World? world = null, IReadOnlyCollection<(int, int)>? fixedCore = null,
        bool noOutskirts = false, BiomeTable? biomes = null)
    {
        var town = new Dictionary<(int, int), TownTile>();
        void Add(TownTile t)
        {
            town[(t.Cx, t.Cz)] = t;
            plan.Tiles.Add(t);
        }
        var order = valid.OrderBy(c => c.Item2).ThenBy(c => c.Item1).ToList();
        mixer.Districts.TryGetValue("gateway", out var gateway);

        if (township.IsRoadside)
        {
            // Roadside stops are gateway tiles only (DistrictPlanner.GenerateGateway).
            if (gateway is null)
            {
                plan.Warnings.Add("no gateway district in rwgmixer.xml");
                return town;
            }
            foreach (var c in fixedCore is null ? order : order.Where(fixedCore.Contains))
                Add(new TownTile(c.Item1, c.Item2, plan.OriginX, plan.OriginZ) { District = gateway });
            SetExitsToTown(plan, town);
            return town;
        }

        // RWG grows outskirts round the town and puts gateways beyond them. Inside a selection that means keeping
        // the outer ring of cells for gateways and the next for outskirts; small selections give up the rings.
        var core = order;
        if (fixedCore is not null) core = order.Where(fixedCore.Contains).ToList();
        else
            for (int ring = township.SpawnGateway ? 2 : 1; ring >= 1; ring--)
            {
                var inner = order.Where(c => Within(valid, c, ring)).ToList();
                if (inner.Count == 0) continue;
                core = inner;
                break;
            }
        var coreSet = core.ToHashSet();

        // Outskirts (TownPlanner.Grow): neighbours of the core, thinned to the township's share.
        var outskirts = new List<(int, int)>();
        if (!noOutskirts && township.OutskirtPercent > 0 && township.OutskirtDistrict is { } outName
            && mixer.Districts.TryGetValue(outName, out var outDistrict))
        {
            var dirs = township.OutskirtPercent < 1 ? Dir4 : Dir4.Concat(Diagonals).ToArray();
            foreach (var c in core)
                foreach (var d in dirs)
                {
                    var n = (c.Item1 + d.X, c.Item2 + d.Z);
                    if (valid.Contains(n) && !coreSet.Contains(n) && !outskirts.Contains(n)) outskirts.Add(n);
                }
            if (township.OutskirtPercent < 1)
            {
                float drop = 1 - township.OutskirtPercent, sum = 0;
                for (int i = outskirts.Count - 1; i >= 0; i--)
                {
                    sum += drop;
                    if (sum < 1) continue;
                    sum--;
                    outskirts.RemoveAt(i);
                }
            }
            foreach (var c in outskirts) Add(new TownTile(c.Item1, c.Item2, plan.OriginX, plan.OriginZ) { District = outDistrict });
        }
        foreach (var c in core) Add(new TownTile(c.Item1, c.Item2, plan.OriginX, plan.OriginZ));
        // A town site with no cells (a hand-edited project) lays out nothing, rather than failing below (#22).
        if (plan.Tiles.Count == 0)
        {
            plan.Warnings.Add("the town has no street tiles");
            return town;
        }

        bool use2x = mixer.GameMajorVersion < 3;
        var centre = CentreTile(plan.Tiles);
        bool isWasteland = use2x && world is not null && biomes is not null
            && BiomeTagAt(world, biomes, (int)centre.Centre.X, (int)centre.Centre.Y) == "wasteland";
        var districts = mixer.Districts.Values
            .Where(d => d.Weight > 0 && d.Townships.Contains(township.Name, StringComparer.OrdinalIgnoreCase)).ToList();
        if (use2x && !isWasteland)
            districts.RemoveAll(d => d.Name.Contains("wasteland", StringComparison.Ordinal));
        if (districts.Count == 0)
        {
            plan.Warnings.Add($"no districts for {township.Name} in rwgmixer.xml");
            plan.Tiles.Clear();
            town.Clear();
            return town;
        }
        if (world is not null) plan.Ground = TownGround(world, centre);
        var unassigned = use2x
            ? AssignDistricts2x(plan.Tiles, districts, seed)
            : AssignDistricts(plan.Tiles, districts, centre);
        foreach (var dropped in unassigned)
        {
            town.Remove((dropped.Cx, dropped.Cz));
            plan.Tiles.Remove(dropped);
        }

        if (township.SpawnGateway && gateway is not null)
        {
            for (int pass = 0; pass < (township.IsBig ? 2 : 1); pass++)
                for (int dir = 0; dir < 4; dir++)
                    AddGateway(plan, town, valid, gateway, dir);
        }

        SetExitsToTown(plan, town);
        var rand = new Random(seed);
        foreach (var t in plan.Tiles.ToList())
        {
            if (t.IsGateway) continue;
            foreach (int dir in Shuffled([0, 1, 2, 3], rand))
            {
                if (Neighbour(town, t, dir) is not { District: { } nd } n || n.IsGateway || nd.Name == t.District!.Name) continue;
                int limit = t.District!.Kind == DistrictKind.Downtown || nd.Kind == DistrictKind.Downtown ? 2 : 1;
                if (CountDistrictExitsBetween(town, t, n) > limit) RemoveExit(town, t, dir);
            }
        }
        int capped = 0;
        foreach (var t in plan.Tiles)
        {
            if (t.IsGateway) continue;
            int bit = 1 << (int)t.District!.Kind;
            if ((capped & bit) == 0 && ChangeLToCap(town, t, rand)) capped |= bit;
        }
        return town;
    }

    /// <summary>
    /// DistrictPlanner.GenerateDistricts: tiles without a district are taken nearest the centre first, each
    /// district taking its share and growing from tiles it already has. Returns the tiles left without one.
    /// </summary>
    public static List<TownTile> AssignDistricts(IReadOnlyList<TownTile> streets, IReadOnlyList<DistrictType> districts, TownTile centreTile)
    {
        float total = districts.Sum(d => d.Weight);
        var avoid = DistrictAvoidances(districts);
        var byCell = streets.ToDictionary(t => (t.Cx, t.Cz));
        var centre = centreTile.Centre + new Vector2(5, 0);
        var free = streets.Where(t => t.District is null).OrderBy(t => Vector2.Distance(centre, t.Centre)).ToList();
        var freeSet = free.ToHashSet();

        bool HasAvoidNeighbour(TownTile t, DistrictType d) => HasAvoidedSide(byCell, t, avoid[d.Name]);

        TownTile? FindFreeWithNeighbour(DistrictType d)
        {
            foreach (var offsets in new[] { Dir4, Diagonals })
                foreach (var t in free)
                {
                    if (!ReferenceEquals(t.District, d)) continue;
                    foreach (var o in offsets)
                        if (byCell.GetValueOrDefault((t.Cx + o.X, t.Cz + o.Z)) is { District: null } n && freeSet.Contains(n)
                            && !HasAvoidNeighbour(n, d))
                            return n;
                }
            return null;
        }

        var ordered = districts.OrderByDescending(d => d.SpawnOrder).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            var d = ordered[i];
            float weight = DistrictWeight(d, total, districts.Count);
            int share = i == ordered.Count - 1 ? int.MaxValue : (int)MathF.Round(free.Count * weight);
            int count = 0;
            for (int k = 0; k < free.Count && count < share; k++)
            {
                var t = free[k];
                if (t.District is not null) continue;
                if (FindFreeWithNeighbour(d) is { } grown)
                {
                    t = grown;
                    k--;
                }
                else if (HasAvoidNeighbour(t, d)) continue;
                count++;
                t.District = d;
            }
        }
        return free.Where(t => t.District is null).ToList();
    }

    /// <summary>DistrictPlanner.GenerateDistricts in game 2.x: deal out shuffled tiles, then group the districts.</summary>
    public static List<TownTile> AssignDistricts2x(IReadOnlyList<TownTile> streets, IReadOnlyList<DistrictType> districts, int seed)
    {
        float total = districts.Sum(d => d.Weight);
        var ordered = districts
            .OrderByDescending(d => d.Name == "downtown")
            .ThenByDescending(d => DistrictWeight(d, total, districts.Count))
            .ToList();
        var avoid = DistrictAvoidances(districts);
        var town = streets.ToDictionary(t => (t.Cx, t.Cz));
        var free = Shuffled(streets.Where(t => t.District is null).ToList(), new Random(seed));
        for (int i = 0; i < ordered.Count; i++)
        {
            var district = ordered[i];
            int share = i == ordered.Count - 1 ? int.MaxValue
                : (int)MathF.Round(free.Count * DistrictWeight(district, total, districts.Count));
            // Tiles already assigned to the outskirts do not use up this share.
            int assigned = 0;
            foreach (var tile in free)
            {
                if (assigned >= share) break;
                if (tile.District is not null || HasAvoidedSide(town, tile, avoid[district.Name])) continue;
                tile.District = district;
                assigned++;
            }
        }

        var dropped = free.Where(t => t.District is null).ToList();
        foreach (var tile in dropped) town.Remove((tile.Cx, tile.Cz));
        // GroupDistricts walks the original district list, independently of the order used for shares.
        GroupDistricts2x(streets, town, districts, avoid, seed);
        return dropped;
    }

    // Weights that add up to nothing share the tiles evenly instead of dividing by zero (#22).
    private static float DistrictWeight(DistrictType district, float total, int count) =>
        total > 0 ? district.Weight / total : 1f / count;

    private static Dictionary<string, HashSet<string>> DistrictAvoidances(IReadOnlyList<DistrictType> districts)
    {
        var avoid = districts.ToDictionary(d => d.Name, d => new HashSet<string>(d.AvoidedNeighbours, StringComparer.OrdinalIgnoreCase));
        foreach (var district in districts)
            foreach (var other in district.AvoidedNeighbours)
                if (avoid.TryGetValue(other, out var set)) set.Add(district.Name);
        return avoid;
    }

    private static bool HasAvoidedSide(Dictionary<(int, int), TownTile> town, TownTile tile, HashSet<string> avoid) =>
        avoid.Count > 0 && Dir4.Any(o =>
            town.GetValueOrDefault((tile.Cx + o.X, tile.Cz + o.Z)) is { District: { } neighbour } && avoid.Contains(neighbour.Name));

    private static void GroupDistricts2x(IReadOnlyList<TownTile> streets, Dictionary<(int, int), TownTile> town,
        IReadOnlyList<DistrictType> districts, Dictionary<string, HashSet<string>> avoid, int seed)
    {
        var labels = new Dictionary<(int, int), int>();
        var patches = new List<(string Name, List<TownTile> Tiles)>();
        for (int round = 0; round < 100; round++)
        {
            labels.Clear();
            patches.Clear();
            // DistrictPlanner.GroupDistricts uses the last matching labelled neighbour in one street-order pass.
            foreach (var tile in streets)
            {
                if (tile.District is not { } district) continue;
                int label = patches.Count;
                foreach (var offset in Dir4)
                {
                    var cell = (tile.Cx + offset.X, tile.Cz + offset.Z);
                    if (labels.TryGetValue(cell, out int neighbourLabel) && patches[neighbourLabel].Name == district.Name)
                        label = neighbourLabel;
                }
                labels.Add((tile.Cx, tile.Cz), label);
                if (label == patches.Count) patches.Add((district.Name, []));
                patches[label].Tiles.Add(tile);
            }
            if (patches.Count <= districts.Count) break;

            foreach (var district in districts)
            {
                var groups = patches.Where(p => p.Name == district.Name).Select(p => p.Tiles)
                    .OrderByDescending(p => p.Count).ToList();
                if (groups.Count < 2) continue;
                var biggest = groups[0];
                foreach (var patch in groups.Skip(1))
                    foreach (var tile in patch)
                    {
                        if (tile.District?.Name != district.Name) continue;
                        for (int dir = 0; dir < Dir4.Length; dir++)
                        {
                            var neighbour = Neighbour(town, tile, dir);
                            if (neighbour?.District is not { } other
                                || other.Kind is DistrictKind.Downtown or DistrictKind.Gateway or DistrictKind.Rural) continue;

                            int swapSeed = unchecked((seed * 31 + neighbour.Cx * 73856093) ^ (neighbour.Cz * 19349663));
                            var swap = FindDistrictSwap(town, biggest, other, avoid[district.Name], swapSeed);
                            if (swap is null) continue;
                            swap.District = district;
                            tile.District = other;
                            biggest.Add(swap);
                            break;
                        }
                    }
            }
        }
    }

    private static TownTile? FindDistrictSwap(Dictionary<(int, int), TownTile> town, List<TownTile> biggest,
        DistrictType other, HashSet<string> avoid, int seed)
    {
        Shuffle(biggest, new Random(seed));
        var directions = Shuffled([0, 1, 2, 3], new Random(seed));
        foreach (var tile in biggest)
            foreach (int dir in directions)
                if (Neighbour(town, tile, dir) is { District: { } district } candidate
                    && district.Name == other.Name && !HasAvoidedSide(town, candidate, avoid))
                    return candidate;
        return null;
    }

    /// <summary>Township.CalcCenterStreetTile: the tile nearest the average tile position.</summary>
    public static TownTile CentreTile(IReadOnlyList<TownTile> tiles)
    {
        if (tiles.Count == 0) throw new ArgumentException("A town needs at least one street tile to have a centre.", nameof(tiles));
        int sx = tiles.Sum(t => t.Cx), sz = tiles.Sum(t => t.Cz);
        int ax = sx / tiles.Count, az = sz / tiles.Count;
        TownTile best = tiles[0];
        int bestD = int.MaxValue;
        foreach (var t in tiles)
        {
            int d = (t.Cx - ax) * (t.Cx - ax) + (t.Cz - az) * (t.Cz - az);
            if (d < bestD) (best, bestD) = (t, d);
        }
        return best;
    }

    /// <summary>
    /// The town's dtm.raw ground: the average of nine samples 50 m apart round the centre tile's middle, rounded
    /// up, plus 3 (Township.CalcCenterStreetTile, without the snow and wasteland lifts).
    /// </summary>
    public static int TownGround(World world, TownTile centre)
    {
        float sum = 0;
        for (int dz = -50; dz <= 50; dz += 50)
            for (int dx = -50; dx <= 50; dx += 50)
            {
                int x = Math.Clamp((int)centre.Centre.X + dx, 0, world.Size - 1), z = Math.Clamp((int)centre.Centre.Y + dz, 0, world.Size - 1);
                sum += World.HeightToMetres(world.Height[x, z]);
            }
        return (int)MathF.Ceiling(sum / 9) + 3;
    }

    private static void AddGateway(TownPlan plan, Dictionary<(int, int), TownTile> town, HashSet<(int, int)> valid,
        DistrictType gateway, int dir)
    {
        foreach (var t in plan.Tiles)
        {
            if (t.IsGateway) continue;
            var c = (t.Cx + Dir4[dir].X, t.Cz + Dir4[dir].Z);
            if (town.ContainsKey(c) || !valid.Contains(c)) continue;
            int inTown = 0, usable = 0;
            foreach (var o in Dir4)
            {
                var n = (c.Item1 + o.X, c.Item2 + o.Z);
                if (!valid.Contains(n)) continue;
                usable++;
                if (town.ContainsKey(n) && ++inTown > 1) break;
            }
            if (inTown != 1 || usable < 2) continue;
            var g = new TownTile(c.Item1, c.Item2, plan.OriginX, plan.OriginZ) { District = gateway };
            town[c] = g;
            plan.Tiles.Add(g);
            return;
        }
    }

    /// <summary>True if every cell within <paramref name="ring"/> cells of <paramref name="c"/> (8-way) can be used.</summary>
    private static bool Within(HashSet<(int, int)> valid, (int X, int Z) c, int ring)
    {
        for (int dz = -ring; dz <= ring; dz++)
            for (int dx = -ring; dx <= ring; dx++)
                if (!valid.Contains((c.X + dx, c.Z + dz))) return false;
        return true;
    }

    private static TownTile? Neighbour(Dictionary<(int, int), TownTile> town, TownTile t, int dir) =>
        town.GetValueOrDefault((t.Cx + Dir4[dir].X, t.Cz + Dir4[dir].Z));

    private static void SetExitsToTown(TownPlan plan, Dictionary<(int, int), TownTile> town)
    {
        foreach (var t in plan.Tiles)
        {
            t.Exits = 0;
            for (int dir = 0; dir < 4; dir++)
                if (Neighbour(town, t, dir) is not null) t.Exits |= 1 << dir;
        }
    }

    private static void RemoveExit(Dictionary<(int, int), TownTile> town, TownTile t, int dir)
    {
        t.Exits &= ~(1 << dir);
        if (Neighbour(town, t, dir) is { } n) n.Exits &= ~(1 << ((dir + 2) & 3));
    }

    /// <summary>The tiles of the same district reachable from <paramref name="start"/> along streets.</summary>
    private static HashSet<TownTile> Connected(Dictionary<(int, int), TownTile> town, TownTile start)
    {
        var seen = new HashSet<TownTile> { start };
        var stack = new Stack<TownTile>([start]);
        while (stack.TryPop(out var t))
            for (int dir = 0; dir < 4; dir++)
                if ((t.Exits & (1 << dir)) != 0 && Neighbour(town, t, dir) is { } n && n.District?.Name == t.District?.Name && seen.Add(n))
                    stack.Push(n);
        return seen;
    }

    /// <summary>StreetTile.CountDistrictExitsBetween: streets joining the two tiles' connected districts.</summary>
    private static int CountDistrictExitsBetween(Dictionary<(int, int), TownTile> town, TownTile a, TownTile b)
    {
        var mine = Connected(town, a);
        var theirs = Connected(town, b);
        int count = 0;
        foreach (var t in mine)
            for (int dir = 0; dir < 4; dir++)
                if ((t.Exits & (1 << dir)) != 0 && Neighbour(town, t, dir) is { } n && theirs.Contains(n))
                    count++;
        return count;
    }

    /// <summary>
    /// StreetTile.ChangeLConnectionToCap: a corner joining two tiles of its own district becomes a dead end if
    /// the district stays connected without it.
    /// </summary>
    private static bool ChangeLToCap(Dictionary<(int, int), TownTile> town, TownTile t, Random rand)
    {
        if (t.Exits is not (3 or 6 or 12 or 9)) return false;
        int before = Connected(town, t).Count;
        var same = Enumerable.Range(0, 4)
            .Where(d => (t.Exits & (1 << d)) != 0 && Neighbour(town, t, d)?.District?.Name == t.District?.Name).ToList();
        if (same.Count != 2) return false;
        int dir = same[rand.Next(same.Count)];
        // The neighbour keeps its street to this tile, so the district is still whole only if a loop comes round.
        t.Exits &= ~(1 << dir);
        if (Connected(town, t).Count == before)
        {
            RemoveExit(town, t, dir);
            return true;
        }
        t.Exits |= 1 << dir;
        return false;
    }

    // ---- roads ---------------------------------------------------------------

    /// <summary>
    /// Opens the town to the outside and fills it: gateways get the exit facing away from town, and a town without an open
    /// exit opens the edge nearest a road. A town that still has none opens a side that a road can reach (#1056, #1063).
    /// </summary>
    /// <param name="roads">The road pixels round the town, or none to not look for a road.</param>
    /// <param name="outskirts">Where the streets out of an organic town's core can go.</param>
    /// <param name="roadCan">Whether a road can cross a point outside the town, apart from water there.</param>
    /// <param name="otherTowns">The middles of the other towns, which are read only for a town without an open street.</param>
    private static void OpenAndFill(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, TownPlan plan,
        Dictionary<(int, int), TownTile> town, TownOptions options, List<Vector2> roads, Func<int, int, bool> outskirts,
        Func<int, int, bool> roadCan, Func<IEnumerable<Vector2>> otherTowns)
    {
        OpenGatewayStreets(plan, roads);
        if (OpenExits(town, plan.Tiles).Count == 0) OpenNearestRoad(plan, town, roads);
        if (OpenExits(town, plan.Tiles).Count > 0) FillEmptyExits(plan);
        if (options.Organic) OpenOuterEdges(plan, town, world, outskirts);
        var filler = new Filler(world, library, mixer, biomes, plan, options);
        if (OpenExits(town, plan.Tiles).Count == 0) OpenOneEdge(plan, town, world, filler, roadCan, [.. otherTowns()]);
        FillEmptyExits(plan);
        filler.Fill();
    }

    /// <summary>Opens the outer edge nearest a road that lies ahead of it, if there is one.</summary>
    private static void OpenNearestRoad(TownPlan plan, Dictionary<(int, int), TownTile> town, List<Vector2> roads)
    {
        (TownTile Tile, int Dir, float Distance)? best = null;
        foreach (var t in plan.Tiles)
            for (int dir = 0; dir < 4; dir++)
            {
                if (Neighbour(town, t, dir) is not null || Nearest(roads, t.ExitPoint(dir), Outward(dir)) is not { } p) continue;
                float d = Vector2.Distance(p, t.ExitPoint(dir));
                if (best is null || d < best.Value.Distance) best = (t, dir, d);
            }
        if (best is { } b) b.Tile.Exits |= 1 << b.Dir;
    }

    /// <summary>Gives a street to each tile that has none, as every street tile has one.</summary>
    private static void FillEmptyExits(TownPlan plan)
    {
        foreach (var t in plan.Tiles.Where(t => t.Exits == 0)) t.Exits = 0b0100;
    }

    /// <summary>Gives each gateway the exit facing away from town.</summary>
    private static void OpenGatewayStreets(TownPlan plan, List<Vector2> roads)
    {
        foreach (var g in plan.Tiles.Where(t => t.IsGateway))
        {
            if (g.Exits == 0)
            {
                // A lone roadside tile runs its street along the axis that points at the nearest road.
                var near = Nearest(roads, g.Centre, null);
                bool eastWest = near is { } p && MathF.Abs(p.X - g.Centre.X) > MathF.Abs(p.Y - g.Centre.Y);
                g.Exits = eastWest ? 0b1010 : 0b0101;
            }
            else if (g.Exits is 1 or 2 or 4 or 8)
            {
                int dir = System.Numerics.BitOperations.TrailingZeroCount(g.Exits);
                g.Exits |= 1 << ((dir + 2) & 3);
            }
        }
    }

    /// <summary>
    /// Opens one outer edge of a town whose streets all end inside it, so that a road meets a street (#1056): of the edges
    /// with room for a road, the one nearest the next town, or nearest the middle of the world without another town.
    /// </summary>
    private static void OpenOneEdge(TownPlan plan, Dictionary<(int, int), TownTile> town, World world, Filler filler,
        Func<int, int, bool> free, IReadOnlyList<Vector2> otherTowns)
    {
        var centre = plan.Tiles.Aggregate(Vector2.Zero, (sum, t) => sum + t.Centre) / plan.Tiles.Count;
        var near = otherTowns.Count > 0 ? otherTowns.MinBy(o => Vector2.DistanceSquared(o, centre)) : new Vector2(world.Size / 2f);
        var edges = plan.Tiles.SelectMany(t => Enumerable.Range(0, 4).Select(dir => (Tile: t, Dir: dir)))
            .Where(e => Neighbour(town, e.Tile, e.Dir) is null)
            .Select(e => (e.Tile, e.Dir, NoRoom: HasRoom(world, e.Tile, e.Dir, free) ? 0 : 1))
            .OrderBy(e => e.NoRoom).ThenBy(e => Vector2.DistanceSquared(e.Tile.ExitPoint(e.Dir), near)).ToList();
        // The street changes the tile's shape, which its district may not have. An empty cell has no street at all.
        (TownTile Tile, int Dir, (int Empty, int NoRoom, int Foreign) Faults)? best = null;
        foreach (var (tile, dir, noRoom) in edges)
        {
            int exits = tile.Exits;
            tile.Exits |= 1 << dir;
            var (empty, foreign) = filler.CountMissing();
            tile.Exits = exits;
            var faults = (empty, noRoom, foreign);
            if (best is null || faults.CompareTo(best.Value.Faults) < 0) best = (tile, dir, faults);
            if (empty + foreign == 0) break;
        }
        if (best is { } b) b.Tile.Exits |= 1 << b.Dir;
    }

    /// <summary>Whether the first stretch of a street or road out of this side is in the world, dry and free.</summary>
    private static bool HasRoom(World world, TownTile tile, int dir, Func<int, int, bool> free) => Enumerable.Range(1, 6).All(i =>
    {
        var p = tile.ExitPoint(dir) + Outward(dir) * 10 * i;
        return p.X >= 0 && p.Y >= 0 && p.X < world.Size && p.Y < world.Size && free((int)p.X, (int)p.Y) && !WetGround.At(world, (int)p.X, (int)p.Y);
    });

    /// <summary>
    /// Opens three in four of the core's outer edges, each the farthest from the exits that are open already, so the
    /// streets out go all round the town.
    /// </summary>
    private static void OpenOuterEdges(TownPlan plan, Dictionary<(int, int), TownTile> town, World world, Func<int, int, bool> free)
    {
        var open = OpenExits(town, plan.Tiles).Select(e => e.Tile.ExitPoint(e.Dir)).ToList();
        var edges = plan.Tiles.Where(t => !t.IsGateway).SelectMany(t => Enumerable.Range(0, 4).Select(dir => (Tile: t, Dir: dir)))
            .Where(e => (e.Tile.Exits & (1 << e.Dir)) == 0 && Neighbour(town, e.Tile, e.Dir) is null && HasRoom(world, e.Tile, e.Dir, free)).ToList();
        for (int i = edges.Count * 3 / 4; i > 0; i--)
        {
            var next = edges.MaxBy(e => open.Count == 0 ? 0 : open.Min(o => Vector2.Distance(o, e.Tile.ExitPoint(e.Dir))));
            edges.Remove(next);
            next.Tile.Exits |= 1 << next.Dir;
            open.Add(next.Tile.ExitPoint(next.Dir));
        }
    }

    /// <summary>
    /// Joins each open exit to the nearest road ahead of it. A link road takes the surface and width of the road
    /// it joins, or of the tile's street where it leaves the town (<see cref="TownOptions.LinkStyle"/>). The
    /// township's own style is only the fallback when neither can be measured.
    /// </summary>
    private static void PlanLinks(World world, PrefabLibrary library, TownPlan plan, Dictionary<(int, int), TownTile> town,
        TownshipType township, TownOptions options, List<Vector2> roads, List<GridRect> obstacles)
    {
        bool asphalt = township.Name.EndsWith("city", StringComparison.OrdinalIgnoreCase)
                       || township.Name.Equals("citybig", StringComparison.OrdinalIgnoreCase)
                       || township.Name.Equals("town", StringComparison.OrdinalIgnoreCase)
                       || township.Name.EndsWith("_town", StringComparison.OrdinalIgnoreCase);
        var fallback = asphalt ? (RoadType.Asphalt, 9f) : (RoadType.Gravel, 4.5f);
        var styles = new Dictionary<Vector2, (RoadType Type, float Radius)>();
        (RoadType Type, float Radius)? street = null;
        (RoadType Type, float Radius) StyleAt(Vector2 p)
        {
            if (street is { } s) return s;
            if (!styles.TryGetValue(p, out var style))
                styles[p] = style = MeasureRoad(world.Roads!, p) ?? fallback;
            return style;
        }
        var views = new Dictionary<(string, int), PrefabTopView?>();
        // The road and the ground it grades must miss prefabs that stay; past the lead it must miss this town too.
        static float Clearance((RoadType Type, float Radius) s) => s.Radius + new RoadPath([], s.Type, s.Radius).BlendDistance;
        var own = plan.Tiles.Select(t => t.Cells).ToList();
        var ramps = plan.Ramps.SelectMany(r => r.Raised).ToList();
        bool Clear(Vector2 a, Vector2 b, bool missTown, (RoadType Type, float Radius) style)
        {
            float clearance = Clearance(style), blend = clearance - style.Radius;
            return !obstacles.Any(r => SegmentHits(a, b, r, clearance)) && !ramps.Any(r => SegmentHits(a, b, r.Rect, BridgeRamp.Clearance(r.Rise, style.Radius, blend)))
                && (!missTown || !own.Any(r => SegmentHits(a, b, r, clearance)));
        }
        // A link ends at a bridge's ramp or stays off it: one that ran across would cut into it or stand above it.
        bool CrossesBridge(Vector2 a, Vector2 b, Vector2 end, (RoadType Type, float Radius) style) => plan.BridgeAreas.Any(r =>
            !(end.X >= r.X0 && end.X <= r.X1 && end.Y >= r.Z0 && end.Y <= r.Z1) && SegmentHits(a, b, r, Clearance(style)));

        int missing = 0, blocked = 0;
        // An organic town's other exits are where its outskirts' streets start.
        foreach (var (tile, dir) in OpenExits(town, plan.Tiles).Where(e => !options.Organic || e.Tile.IsGateway))
        {
            var start = tile.ExitPoint(dir);
            var outward = Outward(dir);
            street = options.LinkStyle == LinkRoadStyle.Tile ? TileStreet(library, tile, dir, views) : null;
            if (Nearest(roads, start, outward) is not { } near)
            {
                missing++;
                continue;
            }
            // Past the 40 m lead, head for the road nearest the lead's end, so the road turns once and runs
            // straight instead of hooking back towards the point nearest the exit. Nearer roads that would cross
            // a prefab or another town are passed over for the nearest clear one.
            var lead = start + outward * 40;
            Vector2[]? points = null;
            if (Vector2.Distance(start, near) <= 60 && Clear(start, near, missTown: false, StyleAt(near))
                && !CrossesBridge(start, near, near, StyleAt(near)))
                points = [start, near];
            else if (NearestWhere(roads, lead, outward, start, p =>
                     {
                         var style = StyleAt(p);
                         return Clear(start, lead, missTown: false, style) && Clear(lead, p, missTown: true, style)
                             && !CrossesBridge(start, lead, p, style) && !CrossesBridge(lead, p, p, style);
                     }) is { } end)
                points = [start, lead, end];
            if (points is null)
            {
                blocked++;
                continue;
            }
            var (type, radius) = StyleAt(points[^1]);
            plan.Roads.Add(new RoadPath(points, type, radius));
        }
        // One link road is enough to join the town. A blocked exit does face a road, and has its own warning.
        if (missing > 0 && blocked == 0 && plan.Roads.Count == 0)
            plan.Warnings.Add(roads.Any(p => IsNearTown(plan, p))
                ? $"no town exit faces a road within {RoadSearch / 1000} km"
                : $"no road within {RoadSearch / 1000} km of the town");
        if (blocked > 0)
            plan.Warnings.Add($"{blocked} town exit{(blocked == 1 ? "" : "s")} left unjoined: prefabs or another town are in the way");
    }

    /// <summary>
    /// Whether a point is within <see cref="RoadSearch"/> of one of the town's tiles. <see cref="RoadPixels"/>
    /// searches a square, whose corners are farther away than that.
    /// </summary>
    private static bool IsNearTown(TownPlan plan, Vector2 p) => plan.Tiles.Any(t =>
    {
        var cells = t.Cells;
        var nearest = Vector2.Clamp(p, new(cells.X0, cells.Z0), new(cells.X1 - 1, cells.Z1 - 1));
        return Vector2.DistanceSquared(p, nearest) < (float)RoadSearch * RoadSearch;
    });

    /// <summary>
    /// The nearest road pixel ahead of <paramref name="aheadOf"/> that <paramref name="accept"/> takes, measured
    /// from <paramref name="from"/>. Pixels are tried nearest first.
    /// </summary>
    private static Vector2? NearestWhere(List<Vector2> roads, Vector2 from, Vector2 ahead, Vector2 aheadOf, Func<Vector2, bool> accept)
    {
        float limit = (float)RoadSearch * RoadSearch;
        var candidates = roads.Where(p => Vector2.Dot(p - aheadOf, ahead) > 0 && (p - from).LengthSquared() < limit)
            .OrderBy(p => (p - from).LengthSquared());
        // Neighbouring pixels share an answer, so skip ones close to a pixel already refused.
        var refused = new List<Vector2>();
        foreach (var p in candidates)
        {
            if (refused.Any(r => Vector2.DistanceSquared(r, p) < 16 * 16)) continue;
            if (accept(p)) return p;
            refused.Add(p);
            if (refused.Count > 400) break;
        }
        return null;
    }

    /// <summary>Whether segment a–b passes within <paramref name="margin"/> of the rectangle.</summary>
    private static bool SegmentHits(Vector2 a, Vector2 b, GridRect rect, float margin)
    {
        // Liang–Barsky clip against the rectangle grown by the margin.
        float x0 = rect.X0 - margin, z0 = rect.Z0 - margin, x1 = rect.X1 + margin, z1 = rect.Z1 + margin;
        var d = b - a;
        float t0 = 0, t1 = 1;
        foreach (var (p, q) in new[] { (-d.X, a.X - x0), (d.X, x1 - a.X), (-d.Y, a.Y - z0), (d.Y, z1 - a.Y) })
        {
            if (p == 0)
            {
                if (q < 0) return false;
                continue;
            }
            float r = q / p;
            if (p < 0) t0 = Math.Max(t0, r);
            else t1 = Math.Min(t1, r);
            if (t0 > t1) return false;
        }
        return true;
    }

    private static Vector2 Outward(int dir) => dir switch { 0 => new(0, 1), 1 => new(1, 0), 2 => new(0, -1), _ => new(-1, 0) };

    private static List<(TownTile Tile, int Dir)> OpenExits(Dictionary<(int, int), TownTile> town, IEnumerable<TownTile> tiles)
    {
        var open = new List<(TownTile, int)>();
        foreach (var t in tiles)
            for (int dir = 0; dir < 4; dir++)
                if ((t.Exits & (1 << dir)) != 0 && Neighbour(town, t, dir) is null) open.Add((t, dir));
        return open;
    }

    /// <summary>Road pixels (every other metre) within <see cref="RoadSearch"/> of the town, outside its tiles.</summary>
    private static List<Vector2> RoadPixels(World world, TownPlan plan, Dictionary<(int, int), TownTile> town)
    {
        var bounds = plan.Bounds;
        var found = new List<Vector2>();
        if (world.Roads is not { } roads || bounds.IsEmpty) return found;
        var area = new GridRect(bounds.X0 - RoadSearch, bounds.Z0 - RoadSearch, bounds.X1 + RoadSearch, bounds.Z1 + RoadSearch)
            .Clamp(world.Size, world.Size);
        for (int z = area.Z0; z < area.Z1; z += 2)
        {
            var row = roads.Row(z);
            for (int x = area.X0; x < area.X1; x += 2)
            {
                if (row[x] is not ((byte)RoadType.Asphalt or (byte)RoadType.Gravel)) continue;
                if (x >= plan.OriginX && z >= plan.OriginZ
                    && town.ContainsKey(((x - plan.OriginX) / Tile, (z - plan.OriginZ) / Tile))) continue;
                found.Add(new Vector2(x, z));
            }
        }
        return found;
    }

    /// <summary>
    /// The surface and half-width of the tile's street where it leaves through edge <paramref name="dir"/>, read
    /// from the tile prefab's blocks: the run of road blocks across the exit, a few metres in from the edge. Null
    /// when the tile has no prefab, its blocks can't be read, or no street crosses near the exit.
    /// </summary>
    private static (RoadType Type, float Radius)? TileStreet(PrefabLibrary library, TownTile tile, int dir,
        Dictionary<(string, int), PrefabTopView?> views)
        => tile.Prefab is { } prefab ? StreetAt(library, prefab, dir, views) : null;

    /// <summary>As above, for a street tile that stands in the world.</summary>
    internal static (RoadType Type, float Radius)? StreetAt(PrefabLibrary library, PrefabInstance prefab, int dir,
        Dictionary<(string, int), PrefabTopView?> views)
    {
        if (library.Find(prefab.Name) is not { } info) return null;
        var key = (prefab.Name, prefab.Rotation);
        if (!views.TryGetValue(key, out var view))
            views[key] = view = PrefabTopViewReader.Read(Path.Combine(info.Folder, info.Name + ".tts"), info.YOffset)?.Turned(prefab.Rotation);
        return view is null ? null : StreetAcross(view, dir);
    }

    /// <summary>
    /// The street crossing edge <paramref name="dir"/> of a top view (row 0 north): the median, over lines 1–5 m
    /// in from the edge, of the run of road pixels nearest the edge's middle.
    /// </summary>
    public static (RoadType Type, float Radius)? StreetAcross(PrefabTopView view, int dir)
    {
        bool northSouth = dir is 0 or 2;
        int length = northSouth ? view.Width : view.Height;
        int depth = northSouth ? view.Height : view.Width;
        uint Pixel(int inset, int i)
        {
            // i runs along the edge; inset counts in from it.
            int col, row;
            switch (dir)
            {
                case 0: col = i; row = inset; break;
                case 2: col = i; row = view.Height - 1 - inset; break;
                case 1: col = view.Width - 1 - inset; row = i; break;
                default: col = inset; row = i; break;
            }
            return view.Pixels[row * view.Width + col];
        }

        // Asphalt first: gravel verges and tracks beside a paved street are not part of it.
        int mid = length / 2;
        foreach (var surface in new[] { RoadType.Asphalt, RoadType.Gravel })
        {
            var widths = new List<int>();
            for (int inset = 1; inset <= 5 && inset < depth; inset++)
            {
                int found = -1;
                for (int off = 0; off <= length / 5 && found < 0; off++)
                    foreach (int i in new[] { mid - off, mid + off })
                        if (i >= 0 && i < length && PrefabTopViewReader.SurfaceOf(Pixel(inset, i)) == surface)
                        {
                            found = i;
                            break;
                        }
                if (found < 0) continue;
                int lo = found, hi = found;
                while (lo > 0 && PrefabTopViewReader.SurfaceOf(Pixel(inset, lo - 1)) == surface) lo--;
                while (hi < length - 1 && PrefabTopViewReader.SurfaceOf(Pixel(inset, hi + 1)) == surface) hi++;
                // A paved street's 1 m gravel shoulder counts, as RoadOp draws one on wide asphalt roads.
                if (surface == RoadType.Asphalt)
                {
                    if (lo > 0 && PrefabTopViewReader.SurfaceOf(Pixel(inset, lo - 1)) == RoadType.Gravel) lo--;
                    if (hi < length - 1 && PrefabTopViewReader.SurfaceOf(Pixel(inset, hi + 1)) == RoadType.Gravel) hi++;
                }
                widths.Add(hi - lo + 1);
            }
            if (widths.Count < 3) continue;
            widths.Sort();
            return (surface, Math.Clamp(widths[widths.Count / 2] / 2f, 1f, 12f));
        }
        return null;
    }

    /// <summary>
    /// The surface and half-width of the road painted at <paramref name="at"/>, measured from the road pixels:
    /// the road's direction is the long axis of the pixels around the point, and its width is the median run
    /// of road pixels straight across it. Asphalt anywhere across the road makes it asphalt, since highways
    /// have a gravel shoulder. Null when there is too little road there to measure.
    /// </summary>
    internal static (RoadType Type, float Radius)? MeasureRoad(Grid<byte> roads, Vector2 at)
    {
        const int Reach = 24;
        static bool IsRoad(byte b) => b is (byte)RoadType.Asphalt or (byte)RoadType.Gravel;
        int px = (int)at.X, pz = (int)at.Y;
        double n = 0, sx = 0, sz = 0, sxx = 0, szz = 0, sxz = 0;
        for (int z = Math.Max(0, pz - Reach); z <= Math.Min(roads.Height - 1, pz + Reach); z++)
        {
            var row = roads.Row(z);
            for (int x = Math.Max(0, px - Reach); x <= Math.Min(roads.Width - 1, px + Reach); x++)
            {
                if (!IsRoad(row[x]) || (x - px) * (x - px) + (z - pz) * (z - pz) > Reach * Reach) continue;
                n++;
                sx += x; sz += z;
                sxx += (double)x * x; szz += (double)z * z; sxz += (double)x * z;
            }
        }
        if (n < 8) return null;
        var centre = new Vector2((float)(sx / n) + 0.5f, (float)(sz / n) + 0.5f);
        double cxx = sxx / n - sx / n * (sx / n), czz = szz / n - sz / n * (sz / n), cxz = sxz / n - sx / n * (sz / n);
        float angle = 0.5f * (float)Math.Atan2(2 * cxz, cxx - czz);
        var along = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var across = new Vector2(-along.Y, along.X);

        bool asphalt = false;
        byte At(Vector2 p)
        {
            int x = (int)MathF.Floor(p.X), z = (int)MathF.Floor(p.Y);
            return x < 0 || z < 0 || x >= roads.Width || z >= roads.Height ? (byte)0 : roads[x, z];
        }
        var widths = new List<float>();
        for (int s = -8; s <= 8; s++)
        {
            var mid = centre + along * s;
            if (!IsRoad(At(mid))) continue;
            float width = 0.5f;
            foreach (var side in new[] { across, -across })
                for (float t = 0.5f; t <= Reach; t += 0.5f)
                {
                    byte b = At(mid + side * t);
                    if (!IsRoad(b)) break;
                    asphalt |= b == (byte)RoadType.Asphalt;
                    width += 0.5f;
                }
            asphalt |= At(mid) == (byte)RoadType.Asphalt;
            widths.Add(width);
        }
        if (widths.Count < 3) return null;
        widths.Sort();
        float radius = Math.Clamp(MathF.Round(widths[widths.Count / 2]) / 2, 1f, 12f);
        return (asphalt ? RoadType.Asphalt : RoadType.Gravel, radius);
    }

    /// <summary>The nearest road pixel within range, ahead of <paramref name="from"/> if a direction is given.</summary>
    private static Vector2? Nearest(List<Vector2> roads, Vector2 from, Vector2? ahead)
    {
        Vector2? best = null;
        float bestD = (float)RoadSearch * RoadSearch;
        foreach (var p in roads)
        {
            var d = p - from;
            if (ahead is { } a && Vector2.Dot(d, a) <= 0) continue;
            float ls = d.LengthSquared();
            if (ls < bestD) (best, bestD) = (p, ls);
        }
        return best;
    }

    // ---- prefabs -------------------------------------------------------------

    /// <summary>Fills a laid-out town with street tiles, POIs and parts (spawnStreetTile, SpawnMarkerPartsAndPrefabs).</summary>
    private sealed class Filler
    {
        private readonly World _world;
        private readonly PrefabLibrary _library;
        private readonly RwgMixer _mixer;
        private readonly BiomeTable _biomes;
        private readonly TownPlan _plan;
        private readonly TownOptions _options;
        private readonly List<PoiScoring.Candidate> _candidates;
        private readonly PoiScoring _scoring;
        private readonly List<(Vector2 Centre, float Density)> _dense = [];
        private readonly TownCopies? _copies; // null when a POI may repeat
        private readonly int _distDiv;
        private int _unfilled;

        public Filler(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, TownPlan plan, TownOptions options)
        {
            _world = world;
            _library = library;
            _mixer = mixer;
            _biomes = biomes;
            _plan = plan;
            _options = options;
            _scoring = new PoiScoring(world, library, mixer, static tier => tier / 5f, Scaled);
            _copies = options.AvoidRepeats ? new TownCopies() : null;
            _distDiv = world.Size > 4500 ? 1 : world.Size > 3500 ? 2 : world.Size > 2500 ? 3 : 4;

            var removed = plan.Removed.ToHashSet();
            foreach (var p in world.Prefabs)
                if (!removed.Contains(p)) Register(p, own: false);
            foreach (var p in options.Planned) Register(p, own: false);

            // PrefabManagerData: tagged prefabs that are not tiles, parts or test pieces, in a seeded shuffle.
            string[] skip = ["streettile", "part", "navonly", "devonly", "testonly", "biomeonly"];
            var list = library.All
                .Where(p => p.Tags.Count > 0 && !p.IsStreetTile && !p.IsPart && !p.IsInternal && !skip.Any(p.HasTag))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(_scoring.MakeCandidate)
                .ToList();
            var shuffled = Shuffled(list, new Random(options.Seed ^ 0x5bd1e995));
            // Traders only go in the lots kept for them.
            _traders = shuffled.Where(c => c.Info.IsTrader).ToList();
            _candidates = shuffled.Where(c => !c.Info.IsTrader).ToList();
        }

        private readonly List<PoiScoring.Candidate> _traders;

        /// <summary>The lots kept for traders: the tile's spot and the lot's start within it.</summary>
        private HashSet<(int X, int Z, Int3 Start)> _traderLots = [];

        private bool IsTraderLot(PrefabSpot spot, PrefabMarker lot, int depth) =>
            depth == 0 && _traderLots.Contains((spot.X, spot.Z, lot.Start));

        /// <summary>How many street tiles there are of each kind, outside this town.</summary>
        private Dictionary<string, int> CountTiles()
        {
            var tileCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _world.Prefabs.Except(_plan.Removed).Concat(_options.Planned))
                if (p.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase))
                    tileCounts[p.Name] = tileCounts.GetValueOrDefault(p.Name) + 1;
            return tileCounts;
        }

        /// <summary>
        /// With the exits as they are now, how many cells would stay empty, and how many would get a tile that is not from
        /// their district. Nothing is placed.
        /// </summary>
        public (int Empty, int Foreign) CountMissing()
        {
            var tileCounts = CountTiles();
            int empty = 0, foreign = 0;
            foreach (var t in _plan.Tiles.Where(t => t.Exits != 0))
            {
                bool offCentre = false;
                var info = PickTile(t, ShapeFor(t.Exits).Shape, tileCounts, ref offCentre, out bool own);
                if (info is null) empty++;
                else
                {
                    if (!own) foreign++;
                    tileCounts[info.Name] = tileCounts.GetValueOrDefault(info.Name) + 1;
                }
            }
            return (empty, foreign);
        }

        /// <summary>The street tile for a cell: of its own district, or else of no district.</summary>
        private PrefabInfo? PickTile(TownTile t, int shape, Dictionary<string, int> tileCounts, ref bool offCentre, out bool own)
        {
            var rand = new Random(SeedHash.Mix(_options.Seed, t.Cx, t.Cz, 1));
            var info = PickTile("rwg_tile_" + t.District!.PrefabName, shape, tileCounts, rand, ref offCentre);
            own = info is not null;
            return info ?? PickTile("rwg_tile_", shape, tileCounts, rand, ref offCentre);
        }

        public void Fill()
        {
            var tileCounts = CountTiles();

            // Every tile is picked before any lot is filled, so the trader's lot can be chosen across the whole town.
            var placed = new List<(TownTile Tile, PrefabInfo Info, PrefabSpot Spot)>();
            foreach (var t in _plan.Tiles)
            {
                var (shape, rotations) = ShapeFor(t.Exits);
                bool offCentre = false;
                var info = PickTile(t, shape, tileCounts, ref offCentre, out _);
                if (info is null)
                {
                    string name = $"rwg_tile_{t.District!.PrefabName}{ShapeNames[shape]}";
                    string warning = offCentre ? $"cells left empty: the streets of {name} tiles don't meet the middle of the tile edge"
                        : $"no {name} prefab";
                    if (!_plan.Warnings.Contains(warning)) _plan.Warnings.Add(warning);
                    continue;
                }
                int y = PrefabPlacer.PrefabY(info, _plan.Ground);
                if (y < 3) continue;
                int rotation = TileRotation(info, rotations);
                var spot = new PrefabSpot(_world.GridToWorld(t.X0), y, _world.GridToWorld(t.Z0), rotation);
                tileCounts[info.Name] = tileCounts.GetValueOrDefault(info.Name) + 1;
                t.Prefab = Add(info, spot);
                placed.Add((t, info, spot));
            }
            if (_options.Traders > 0) _traderLots = TraderLots(placed, _options.Traders);

            foreach (var (t, info, spot) in placed)
            {
                float budget = _mixer.TileMaxDensity.TryGetValue(info.Name, out float max) ? max : 62f;
                var taken = new List<(int X0, int Z0, int X1, int Z1)>();
                FillMarkers(t, info, spot, 0, budget, taken);
                if (t.IsGateway) AddHighwayTransitions(t, info, spot);
            }
            if (_unfilled > 0) _plan.Warnings.Add($"{_unfilled} lots found no POI");
        }

        /// <summary>
        /// Up to <paramref name="count"/> street-tile lots that some trader fits: the first nearest the town's middle,
        /// each next one the farthest from those already kept. At most one lot per group, since a group's lots are
        /// alternatives. Warns when there are fewer than asked for.
        /// </summary>
        private HashSet<(int X, int Z, Int3 Start)> TraderLots(List<(TownTile Tile, PrefabInfo Info, PrefabSpot Spot)> placed, int count)
        {
            var kept = new HashSet<(int, int, Int3)>();
            if (_traders.Count == 0)
            {
                _plan.Warnings.Add("no traders: the game folder has no trader prefabs");
                return kept;
            }
            var lots = new List<(int X, int Z, Int3 Start, string Group, Vector2 Centre)>();
            foreach (var (_, info, spot) in placed)
                foreach (var lot in info.RotatedMarkers(spot.Rotation).Where(m => m.Type == MarkerType.POISpawn))
                    if (_traders.Any(c => PoiScoring.SizeValid(c.Info, 0, 0, lot.Size.X, lot.Size.Z)))
                        lots.Add((spot.X, spot.Z, lot.Start, lot.Group,
                            new Vector2(_world.WorldToGrid(spot.X) + lot.Start.X + lot.Size.X / 2f, _world.WorldToGrid(spot.Z) + lot.Start.Z + lot.Size.Z / 2f)));

            var bounds = _plan.Bounds;
            var middle = new Vector2((bounds.X0 + bounds.X1) / 2f, (bounds.Z0 + bounds.Z1) / 2f);
            var centres = new List<Vector2>();
            var groups = new HashSet<(int, int, string)>();
            while (kept.Count < count)
            {
                int best = -1;
                float bestScore = 0;
                for (int i = 0; i < lots.Count; i++)
                {
                    var l = lots[i];
                    if (groups.Contains((l.X, l.Z, l.Group))) continue;
                    // The first is the nearest the middle; later ones the farthest from every trader so far.
                    float score = centres.Count == 0 ? -Vector2.Distance(l.Centre, middle) : centres.Min(c => Vector2.Distance(c, l.Centre));
                    if (best < 0 || score > bestScore) (best, bestScore) = (i, score);
                }
                if (best < 0) break;
                var pick = lots[best];
                kept.Add((pick.X, pick.Z, pick.Start));
                groups.Add((pick.X, pick.Z, pick.Group));
                centres.Add(pick.Centre);
            }
            if (kept.Count < count)
                _plan.Warnings.Add(kept.Count == 0
                    ? "no traders: no lot in this town is big enough for one"
                    : $"only {kept.Count} of {count} traders: not enough lots are big enough");
            return kept;
        }

        /// <summary>The best scoring trader that fits a lot, ignoring the district, density and repeat rules.</summary>
        private PrefabInfo? ChooseTrader(int maxX, int maxZ, Vector2 centre)
        {
            string? biome = BiomeTagAt(_world, _biomes, (int)centre.X, (int)centre.Y);
            PoiScoring.Candidate? best = null;
            float bestScore = float.MinValue;
            foreach (var c in _traders)
            {
                if (!PoiScoring.SizeValid(c.Info, 0, 0, maxX, maxZ)) continue;
                float score = _scoring.Score(c, biome);
                if (_options.TraderCaps && (score == float.MinValue
                    || c.Rule is { } rule && _scoring.UseCount(c.Info.Name) >= rule.MaxCount)) continue;
                if (best is null || score > bestScore) (best, bestScore) = (c, score);
            }
            return best?.Info;
        }

        /// <summary>
        /// A random tile whose name starts with <paramref name="prefix"/> and the shape. Tiles with a street clearly off
        /// the middle of an open edge are passed over, as it can't meet the next tile's; <paramref name="offCentre"/> is
        /// set when there were any. They are checked best first, so only tiles that may be used have to be read.
        /// </summary>
        private PrefabInfo? PickTile(string prefix, int shape, Dictionary<string, int> counts, Random rand, ref bool offCentre)
        {
            prefix += ShapeNames[shape];
            var ranked = _library.All
                .Where(p => p.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                            && (!_mixer.TileCounts.TryGetValue(p.Name, out var c) || counts.GetValueOrDefault(p.Name) < Scaled(c.Max)))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Select(p => (p, Key: (_mixer.TileCounts.TryGetValue(p.Name, out var c) ? c.Min : 0) + rand.NextDouble()))
                .ToList()
                .OrderByDescending(e => e.Key)
                .Select(e => e.p);
            foreach (var tile in ranked)
            {
                if (!TileStreets.OffCentre(tile, shape)) return tile;
                offCentre = true;
            }
            return null;
        }

        private void FillMarkers(TownTile tile, PrefabInfo parent, PrefabSpot spot, int depth, float densityLeft,
            List<(int X0, int Z0, int X1, int Z1)> taken)
        {
            var markers = parent.RotatedMarkers(spot.Rotation);
            var district = tile.District!;
            var lots = markers.Where(m => m.Type == MarkerType.POISpawn).OrderByDescending(m => m.Size.X + m.Size.Y + m.Size.Z).ToList();
            if (depth < 5 && lots.Count > 0)
            {
                var rand = new Random(SeedHash.Mix(_options.Seed, spot.X, spot.Z, depth + 2));
                foreach (var group in lots.Select(m => m.Group).Distinct().ToList())
                {
                    // Lots in a group are alternatives and only one is filled, so the trader's lot goes first.
                    foreach (var lot in Shuffled(lots.Where(m => m.Group == group).ToList(), rand)
                                 .OrderBy(m => IsTraderLot(spot, m, depth) ? 0 : 1))
                    {
                        var (maxX, maxZ) = (lot.Size.X, lot.Size.Z);
                        var (minX, minZ) = (maxX, maxZ);
                        if (district.SpawnCustomSizePrefabs)
                        {
                            int index = maxX == maxZ ? Array.IndexOf(MarkerSizes, maxX, 1) : -1;
                            if (district.Kind != DistrictKind.Gateway && index > 0) (minX, minZ) = (MarkerSizes[index - 1] + 1, MarkerSizes[index - 1] + 1);
                            else (minX, minZ) = (maxX / 2, maxZ / 2);
                        }
                        // Lot centre in grid metres.
                        var centre = new Vector2(_world.WorldToGrid(spot.X) + lot.Start.X + maxX / 2, _world.WorldToGrid(spot.Z) + lot.Start.Z + maxZ / 2);
                        if (depth == 0)
                        {
                            float crowd = 0;
                            foreach (var (c, density) in _dense)
                                if (Vector2.Distance(c, centre) < 190) crowd += density >= 20 ? density * 1.3f : density - 6;
                            if (crowd > 0) densityLeft = Math.Max(6, densityLeft - crowd);
                        }
                        var tags = lot.Tags.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                        var pick = (IsTraderLot(spot, lot, depth) ? ChooseTrader(maxX, maxZ, centre) : null)
                                   ?? Choose(district, tags, minX, minZ, maxX, maxZ, centre, densityLeft, 1)
                                   ?? Choose(district, tags, minX, minZ, maxX, maxZ, centre, densityLeft + 8, 0.3f)
                                   ?? Choose(district, tags, minX, minZ, maxX, maxZ, centre, 18, 0)
                                   // The loosest limits of those three together: a POI the town doesn't have yet, and only then one it has.
                                   ?? (_copies is null ? null
                                       : Choose(district, tags, minX, minZ, maxX, maxZ, centre, Math.Max(densityLeft + 8, 18), 0)
                                         ?? Choose(district, tags, minX, minZ, maxX, maxZ, centre, Math.Max(densityLeft + 8, 18), 0, repeats: true));
                        if (pick is null)
                        {
                            if (depth == 0) _unfilled++;
                            continue;
                        }
                        var poiSpot = PrefabPlacer.LotSpot(spot, lot, pick);
                        if (poiSpot.Y < 3) continue;
                        densityLeft -= pick.DensityScore;
                        Add(pick, poiSpot);
                        _plan.PoiCount++;
                        if (pick.IsTrader) _plan.TraderCount++;
                        FillMarkers(tile, pick, poiSpot, depth + 1, densityLeft, taken);
                        break;
                    }
                }
            }

            if (!_options.AddParts) return;
            // At the tile itself RWG matches part tags against the district's tags, deeper down against its name.
            string partDistrict = depth == 0 ? district.Tags.FirstOrDefault() ?? district.Name : district.Name;
            foreach (var part in PrefabPlacer.MarkerParts(_library, parent, spot, SeedHash.Mix(_options.Seed, spot.X, spot.Z, depth + 9), partDistrict, taken))
            {
                if (part.Name.Contains("highway_transition", StringComparison.OrdinalIgnoreCase)) continue;
                Register(part, own: true);
                _plan.Prefabs.Add(part);
                _plan.PartCount++;
            }
        }

        /// <summary>Gateway tiles get a highway transition on each side with a street into town.</summary>
        private void AddHighwayTransitions(TownTile tile, PrefabInfo info, PrefabSpot spot)
        {
            var (sx, sz) = info.Footprint(spot.Rotation);
            foreach (var m in info.RotatedMarkers(spot.Rotation))
            {
                if (m.Part is null || !m.Part.Contains("highway_transition", StringComparison.OrdinalIgnoreCase)) continue;
                float dx = m.Start.X - sx / 2, dz = m.Start.Z - sz / 2;
                int dir = MathF.Abs(dx) > MathF.Abs(dz) ? (dx > 0 ? 1 : 3) : (dz > 0 ? 0 : 2);
                if ((tile.Exits & (1 << dir)) == 0 || _plan.Tiles.All(t => (t.Cx, t.Cz) != (tile.Cx + Dir4[dir].X, tile.Cz + Dir4[dir].Z))) continue;
                if (_library.FindCandidate(m.Part) is not { } part) continue;
                int turns = m.Rotations switch { 1 => 3, 3 => 1, var r => r };
                int rotation = (spot.Rotation + part.RotationToFaceNorth + turns) & 3;
                var instance = new PrefabInstance { Name = part.Name, Position = new Int3(spot.X + m.Start.X, spot.Y + m.Start.Y, spot.Z + m.Start.Z), Rotation = rotation };
                Register(instance, own: true);
                _plan.Prefabs.Add(instance);
                _plan.PartCount++;
            }
        }

        private readonly Dictionary<string, List<PoiScoring.Candidate>> _districtCandidates = new(StringComparer.OrdinalIgnoreCase);

        private List<PoiScoring.Candidate> CandidatesFor(DistrictType district)
        {
            if (_districtCandidates.TryGetValue(district.Name, out var cached)) return cached;
            if (district.Tags.Count == 0) return _districtCandidates[district.Name] = _candidates;
            var filtered = new List<PoiScoring.Candidate>();
            for (int i = 0; i < _candidates.Count; i++)
            {
                var c = _candidates[i];
                bool ok = true;
                for (int t = 0; t < district.Tags.Count; t++)
                    if (!c.Tags.Contains(district.Tags[t])) { ok = false; break; }
                if (ok) filtered.Add(c);
            }
            return _districtCandidates[district.Name] = filtered;
        }

        /// <summary>
        /// PrefabManager.GetPrefabWithDistrict: the best scoring POI for a lot. To avoid repeats, only POIs that the town doesn't
        /// have yet, or with <paramref name="repeats"/> the one of its own whose nearest copy is farthest away.
        /// </summary>
        private PrefabInfo? Choose(DistrictType district, string[] markerTags, int minX, int minZ, int maxX, int maxZ,
            Vector2 centre, float densityLeft, float distanceScale, bool repeats = false)
        {
            string? biome = BiomeTagAt(_world, _biomes, (int)centre.X, (int)centre.Y);
            var list = CandidatesFor(district);
            PoiScoring.Candidate? best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var p = c.Info;
                if (p.DensityScore > densityLeft) continue;
                if (!PoiScoring.SizeValid(p, minX, minZ, maxX, maxZ)) continue;
                if (markerTags.Length > 0)
                {
                    bool matched = false;
                    for (int t = 0; t < markerTags.Length; t++)
                        if (c.Tags.Contains(markerTags[t])) { matched = true; break; }
                    if (!matched) continue;
                }
                else if (c.Tags.Contains("has")) continue;
                float score = _scoring.Score(c, biome);
                if (_copies is not null && _copies.Has(p) != repeats) continue;
                // First those that the world may have more of. The biome rule holds for all.
                if (repeats && score > float.MinValue) score = _copies!.Nearest(p, centre) + (score > 0 ? _world.Size * 2 : 0);
                if (score <= bestScore) continue;
                int themeDistance = c.HasTraderTheme ? p.ThemeRepeatDistance / _distDiv : p.ThemeRepeatDistance;
                if (!_scoring.ThemeValid(c, centre, themeDistance)) continue;
                if (distanceScale > 0 && !_scoring.NameValid(p, centre, (int)(p.DuplicateRepeatDistance * distanceScale))) continue;
                (best, bestScore) = (c, score);
            }
            return best?.Info;
        }

        /// <summary>An rwgmixer cap, raised for a city bigger than RWG makes (<see cref="TownOptions.LimitScale"/>).</summary>
        private int Scaled(int cap) =>
            cap == int.MaxValue || _options.LimitScale <= 1 ? cap : (int)Math.Min(int.MaxValue, Math.Ceiling(cap * (double)_options.LimitScale));

        private PrefabInstance Add(PrefabInfo info, PrefabSpot spot)
        {
            var instance = new PrefabInstance { Name = info.Name, Position = spot.Position, Rotation = spot.Rotation };
            Register(instance, own: true);
            _plan.Prefabs.Add(instance);
            return instance;
        }

        /// <summary>Notes a prefab for the repeat and theme checks of later picks, and for the density checks one of the town's own.</summary>
        private void Register(PrefabInstance p, bool own)
        {
            if (_scoring.Register(p) is not { } placed || !own) return;
            _copies?.Add(placed.Info, placed.Centre);
            if (placed.Info.DensityScore > 6) _dense.Add((placed.Centre, placed.Info.DensityScore));
        }
    }

    // ---- applying --------------------------------------------------------------

    /// <summary>
    /// Builds the planned town into the world as part of <paramref name="session"/>: removes what is in the way,
    /// flattens every tile to the town's level, adds the prefabs and grades the link roads. The ground it levels stays
    /// when the generated roads and <paramref name="wilderness"/> POIs or the tool <paramref name="bridges"/> that were
    /// there first come down later, also after the town is deleted (#841). With planned outskirts, the link roads are left
    /// to <see cref="Outskirts.OutskirtStage.BuildDrawn"/>. Returns the area changed.
    /// </summary>
    public static GridRect Apply(World world, PrefabLibrary library, TownPlan plan, EditSession session,
        BridgeOwners? bridges = null, List<WildernessPoi>? wilderness = null)
    {
        if (plan.Tiles.Count == 0) return GridRect.Empty;
        var sites = PlacedGroupSites.Read(world, library);
        if (plan.Tiles.Any(t => sites.Overlaps(t.Cells)))
            throw new EditRefusedException("The town plan overlaps a placed POI group. Plan the town again.");

        var bounds = plan.Bounds;
        var changed = new GridRect(bounds.X0 - plan.Blend - 1, bounds.Z0 - plan.Blend - 1, bounds.X1 + plan.Blend + 1, bounds.Z1 + plan.Blend + 1)
            .Clamp(world.Size, world.Size);

        var removed = plan.Removed.ToHashSet();
        var prefabArea = plan.Removed.Aggregate(bounds, (r, p) => r.Union(PrefabPlacer.Footprint(world, p, library)));
        session.TouchList(world.Prefabs, p => p.Clone(), prefabArea.Clamp(world.Size, world.Size));
        world.Prefabs.RemoveAll(p => p.Group is null && removed.Contains(p));

        // RWG leaves splat3 empty under towns (the tiles carry their own streets), so old roads there go.
        if (world.Roads is { } roads)
            foreach (var t in plan.Tiles)
            {
                session.Touch(roads, t.Cells);
                for (int z = t.Z0; z < t.Z0 + Tile; z++) roads.Row(z).Slice(t.X0, Tile).Clear();
            }

        // The blend leaves existing roads, street tiles, bridges, single POIs (#1082) and the ground of tunnels alone.
        var streetTiles = new PrefabPlacer.StreetTileIndex(world, library, plan.BridgeAreas);
        var pois = new PoisBesideTown(world, library, world.Prefabs).StayingBeside(plan).ConvertAll(p => p.Cells);
        var kept = plan.Tunnels.Ground.Count + pois.Count == 0 ? null
            : new PrefabPlacer.StreetTileIndex(world, library, [.. plan.Tunnels.Ground, .. pois], protectGroups: false, protectTiles: false);
        int width = changed.X1 - changed.X0;
        var levelled = new BitArray(width * (changed.Z1 - changed.Z0));
        foreach (var t in plan.Tiles)
            PrefabPlacer.Flatten(world, t.Cells, plan.Ground, plan.Blend, session, true, library, null, streetTiles,
                onLevelled: (x, z) => levelled[x - changed.X0 + (z - changed.Z0) * width] = true, tunnels: kept);
        // The ground of a POI in the slope stays level with the slope when the POI goes later. Not under a road, as in the slope.
        foreach (var poi in pois) MarkInSlope(poi);
        // Before the link roads: a record must still see that they regraded its ground.
        foreach (var layer in new PoiGroupPlacer(world, library, bridges: bridges).Layers(wilderness).ToArray())
            if (layer.Grounds.Any(ground => GroundRecord.Touches(ground, changed)))
                layer.Replace([.. layer.Grounds.Select(ground => GroundRecord.PinHeights(world, ground, Levelled))], session);
        world.Prefabs.AddRange(plan.Prefabs);

        void MarkInSlope(GridRect poi)
        {
            foreach (var t in plan.Tiles.Select(t => t.Cells))
            {
                var near = new GridRect(Math.Max(poi.X0, t.X0 - plan.Blend), Math.Max(poi.Z0, t.Z0 - plan.Blend),
                    Math.Min(poi.X1, t.X1 + plan.Blend), Math.Min(poi.Z1, t.Z1 + plan.Blend));
                for (int z = near.Z0; z < near.Z1; z++)
                    for (int x = near.X0; x < near.X1; x++)
                    {
                        int dx = Math.Max(0, Math.Max(t.X0 - x, x - t.X1 + 1)), dz = Math.Max(0, Math.Max(t.Z0 - z, z - t.Z1 + 1));
                        if (dx * dx + dz * dz < plan.Blend * plan.Blend && !(world.Roads is { } paint && RoadPaint.IsRoad(paint[x, z]))) levelled[x - changed.X0 + (z - changed.Z0) * width] = true;
                    }
            }
        }

        bool Levelled(int x, int z) => changed.Contains(x, z) && levelled[x - changed.X0 + (z - changed.Z0) * width];

        // Those of an organic town go into the record of its streets.
        return plan.Outskirts is null ? changed.Union(DrawLinks(world, library, plan, session)) : changed;
    }

    /// <summary>Draws the plan's link roads. Returns the area changed.</summary>
    internal static GridRect DrawLinks(World world, PrefabLibrary library, TownPlan plan, EditSession session)
    {
        var changed = GridRect.Empty;
        var cellEdits = KeepBridges(world, plan.BridgeAreas);
        foreach (var road in plan.Roads)
        {
            var line = RoadOp.Centreline(road.Points, RoadOp.CornerRounding(road.Type));
            changed = changed.Union(RoadOp.Draw(world, road, line, RoadOp.HeightProfile(world, line, road.Type), session, library, cellEdits,
                keepGround: plan.Tunnels.Ground));
        }
        return changed;
    }

    /// <summary>
    /// The cell limits (<see cref="RoadOp.Draw"/>) for a town's road that can join a bridge's ramp: the ramp keeps its own
    /// ground and paint. The other cells follow <paramref name="elsewhere"/>, or have no limits without it.
    /// </summary>
    internal static Func<int, (bool Paint, bool Grade)>? KeepBridges(World world, IReadOnlyList<GridRect> areas,
        Func<int, (bool Paint, bool Grade)>? elsewhere = null) => areas.Count == 0 ? elsewhere : key =>
        areas.Any(r => r.Contains(key % world.Size, key / world.Size)) ? (world.Roads!.Data[key] == 0, false) : elsewhere?.Invoke(key) ?? (true, true);

    // ---- helpers ---------------------------------------------------------------

    private static GridRect TownBuffer(GridRect r) => new(r.X0 - Tile, r.Z0 - Tile, r.X1 + Tile, r.Z1 + Tile);

    private static bool Overlaps(GridRect a, GridRect b) => a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;

    private static List<T> Shuffled<T>(List<T> list, Random rand)
    {
        var copy = list.ToList();
        Shuffle(copy, rand);
        return copy;
    }

    private static void Shuffle<T>(List<T> list, Random rand)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rand.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
