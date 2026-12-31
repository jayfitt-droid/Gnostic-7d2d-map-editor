using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>A POI's place beside a street before its ground is known.</summary>
/// <param name="Rect">Its footprint.</param>
/// <param name="Drives">For each entrance used: where it is on the front edge, where it meets the street, and its width.</param>
internal sealed record PlacedLot(PrefabInfo Info, int Rotation, GridRect Rect, string District,
    List<(Vector2 Gate, Vector2 Street, CarEntrance Entrance)> Drives);

/// <summary>
/// Chooses POIs by the town's rules and finds room for them beside the streets: front to the street, clear of other
/// lots, and with a straight way from the street into an entrance a car can use.
/// </summary>
internal sealed class LotFinder
{
    /// <summary>Free ground between a street's edge and a POI, in metres. More than <see cref="PrefabPlacer.RoadTouch"/>, so only the drive meets the POI.</summary>
    private const int Verge = 4;

    /// <summary>The longest connecting road, in metres.</summary>
    private const int LongestDrive = 34;

    /// <summary>The most copies of one POI in a town's outskirts, and how far apart they are at least, in metres.</summary>
    private const int MostCopies = 2, CopyDistance = 450;

    /// <summary>RWG's POI budget of a street tile, used here for the POIs near each other.</summary>
    private const float DensityBudget = 62;

    private const byte StreetCell = 1, LotCell = 2, DriveCell = 4;

    private readonly OutskirtSite _site;
    private readonly World _world;
    private readonly RwgMixer _mixer;
    private readonly BiomeTable _biomes;
    private readonly PoiScoring _scoring;
    private readonly Random _rand;
    private readonly byte[] _taken;
    private readonly int _width;
    private readonly float _factories;
    private readonly List<(DistrictType District, List<PoiScoring.Candidate> Pois)> _districts = [];
    private readonly List<(Vector2 Centre, float Density)> _dense = [];

    /// <summary>The entrances of the POIs that can stand here, the one that leads furthest in first.</summary>
    private readonly Dictionary<PrefabInfo, CarEntrance[]> _entrances = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<string, int> _copies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The score of each POI of a district in a biome, 0 for one that has all its copies. Every POI placed changes them.</summary>
    private readonly Dictionary<(DistrictType District, string? Biome), float[]> _scores = [];

    /// <summary>The town's POIs, those of its core too, to avoid repeats; null when a POI may repeat.</summary>
    private readonly TownCopies? _town;

    public List<PlacedLot> Lots { get; } = [];

    /// <summary>
    /// Where no POI fits that the town doesn't have yet, one it has may stand again. A place where nothing fits only means a try
    /// elsewhere, so this comes after a round over all places without it.
    /// </summary>
    public bool AllowRepeats { get; set; }

    public LotFinder(OutskirtSite site, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, Random rand)
    {
        _site = site;
        _world = site.World;
        _mixer = mixer;
        _biomes = biomes;
        _rand = rand;
        _width = site.Area.X1 - site.Area.X0;
        _taken = new byte[_width * (site.Area.Z1 - site.Area.Z0)];
        _factories = rand.NextSingle() * MathF.Tau;
        _scoring = new PoiScoring(_world, library, mixer, static tier => tier / 5f, static cap => cap);
        _town = site.Options.AvoidRepeats ? new TownCopies() : null;
        // The core counts too: caps, repeats and themes hold for the town and the world as a whole.
        foreach (var p in _world.Prefabs)
        {
            if (_scoring.Register(p) is { } placed)
            {
                if (placed.Info.DensityScore > 6) _dense.Add((placed.Centre, placed.Info.DensityScore));
                if (site.Tiles.Any(t => t.Contains((int)placed.Centre.X, (int)placed.Centre.Y))) _town?.Add(placed.Info, placed.Centre);
            }
            if (library.Find(p.Name) is { IsPart: false }) Mark(PrefabPlacer.Footprint(_world, p, library), LotCell);
        }
        // POIs stay off closed ground, and off the roads that are painted there already.
        var roads = _world.Roads;
        for (int z = site.Area.Z0; z < site.Area.Z1; z++)
            for (int x = site.Area.X0; x < site.Area.X1; x++)
            {
                if (!site.IsOpen(x, z)) _taken[Index(x, z)] |= LotCell;
                if (roads is not null && RoadPaint.IsRoad(roads[x, z])) Mark(new(x - Verge, z - Verge, x + Verge + 1, z + Verge + 1), StreetCell);
            }

        PoiAccess.ReadAll(library);
        var township = site.Options.Township;
        string[] skip = ["streettile", "part", "navonly", "devonly", "testonly", "biomeonly", "has"];
        foreach (var district in mixer.Districts.Values.OrderBy(d => d.Name, StringComparer.Ordinal))
        {
            bool outskirts = district.Name.Equals(township.OutskirtDistrict, StringComparison.OrdinalIgnoreCase);
            if (!outskirts && (district.Weight <= 0 || !district.Townships.Contains(township.Name, StringComparer.OrdinalIgnoreCase))) continue;
            // Downtown belongs in the core, on street tiles.
            if (district.Kind is DistrictKind.Downtown or DistrictKind.Gateway) continue;
            var pois = library.All
                .Where(p => p.Tags.Count > 0 && district.Tags.All(p.HasTag) && !p.IsStreetTile && !p.IsPart && !p.IsInternal && !p.IsTrader && !skip.Any(p.HasTag)
                    // A POI with lots of its own needs a town tile's street round it.
                    && p.Markers.All(m => m.Type != MarkerType.POISpawn) && PoiAccess.Entrances(p).Count > 0)
                .OrderBy(p => SeedHash.Mix(site.Options.Seed, Stable(p.Name)))
                .Select(_scoring.MakeCandidate).ToList();
            if (pois.Count > 0) _districts.Add((district, pois));
            foreach (var info in pois.Select(c => c.Info)) _entrances[info] = [.. PoiAccess.Entrances(info).OrderByDescending(e => e.Reach)];
        }

        static int Stable(string name) => name.Aggregate(17, (h, c) => unchecked(h * 31 + char.ToLowerInvariant(c)));
    }

    // ---- what is taken ----

    private void Mark(GridRect rect, byte kind)
    {
        rect = Inside(rect);
        for (int z = rect.Z0; z < rect.Z1; z++)
            for (int x = rect.X0; x < rect.X1; x++) _taken[Index(x, z)] |= kind;
    }

    private void Clear(GridRect rect)
    {
        rect = Inside(rect);
        for (int z = rect.Z0; z < rect.Z1; z++) Array.Clear(_taken, Index(rect.X0, z), rect.X1 - rect.X0);
    }

    private GridRect Inside(GridRect r) => new(Math.Max(r.X0, _site.Area.X0), Math.Max(r.Z0, _site.Area.Z0), Math.Min(r.X1, _site.Area.X1), Math.Min(r.Z1, _site.Area.Z1));

    private int Index(int x, int z) => x - _site.Area.X0 + (z - _site.Area.Z0) * _width;

    /// <summary>Keeps lots off a street of the given half-width.</summary>
    public void MarkStreet(Vector2 a, Vector2 b, float radius) => MarkLine(a, b, radius + Verge, StreetCell);

    private void MarkLine(Vector2 a, Vector2 b, float reach, byte kind)
    {
        foreach (int i in Along(a, b, reach)) _taken[i] |= kind;
    }

    private IEnumerable<int> Along(Vector2 a, Vector2 b, float reach)
    {
        var area = Inside(new GridRect((int)(MathF.Min(a.X, b.X) - reach), (int)(MathF.Min(a.Y, b.Y) - reach),
            (int)(MathF.Max(a.X, b.X) + reach) + 1, (int)(MathF.Max(a.Y, b.Y) + reach) + 1));
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                var p = new Vector2(x + 0.5f, z + 0.5f);
                if (Vector2.DistanceSquared(Geometry.NearestOn(a, b, p), p) <= reach * reach) yield return Index(x, z);
            }
    }

    private bool Free(GridRect rect, int gap)
    {
        if (rect.X0 < _site.Area.X0 + gap || rect.Z0 < _site.Area.Z0 + gap || rect.X1 > _site.Area.X1 - gap || rect.Z1 > _site.Area.Z1 - gap) return false;
        int width = rect.X1 - rect.X0;
        for (int z = rect.Z0; z < rect.Z1; z++)
            if (_taken.AsSpan(Index(rect.X0, z), width).ContainsAnyExcept((byte)0)) return false;
        // Lots keep apart from each other, but may stand right at a street's verge.
        for (int z = rect.Z0 - gap; z < rect.Z1 + gap; z++)
            if (_taken.AsSpan(Index(rect.X0 - gap, z), width + 2 * gap).ContainsAnyExcept((byte)0, StreetCell)) return false;
        return true;
    }

    /// <summary>Whether a street may run through a place: it isn't on a lot or right beside one.</summary>
    public bool InLot(Vector2 p, float radius)
    {
        int reach = (int)(radius + Verge);
        for (int dz = -reach; dz <= reach; dz += Math.Max(1, reach / 2))
            for (int dx = -reach; dx <= reach; dx += Math.Max(1, reach / 2))
            {
                int x = (int)p.X + dx, z = (int)p.Y + dz;
                if (_site.Area.Contains(x, z) && (_taken[Index(x, z)] & (LotCell | DriveCell)) != 0) return true;
            }
        return false;
    }

    /// <summary>Whether a street runs within about 20 m of a place.</summary>
    public bool NearStreet(Vector2 p)
    {
        for (int dz = -16; dz <= 16; dz += 8)
            for (int dx = -16; dx <= 16; dx += 8)
                if (_site.Area.Contains((int)p.X + dx, (int)p.Y + dz) && (_taken[Index((int)p.X + dx, (int)p.Y + dz)] & StreetCell) != 0) return true;
        return false;
    }

    // ---- choosing POIs ----

    /// <summary>
    /// The district a place belongs to: shops and homes near the town and its main roads, works on one side of it, and
    /// farms and country houses towards the edge.
    /// </summary>
    private DistrictType? DistrictAt(Vector2 p, bool mainStreet)
    {
        float outness = Math.Clamp(_site.Outness(p), 0, 1);
        var way = p - _site.Centre;
        bool works = MathF.Cos(MathF.Atan2(way.Y, way.X) - _factories) > 0.8f;
        float Weight(DistrictKind kind) => kind switch
        {
            DistrictKind.Residential => 1.1f * (1.1f - outness),
            DistrictKind.Commercial => (mainStreet ? 1.1f : 0.35f) * MathF.Max(0, 0.75f - outness),
            DistrictKind.Industrial => works ? 1.4f : 0,
            DistrictKind.Rural => 0.1f + 1.3f * outness * outness,
            _ => 0.4f * (1.1f - outness),
        };
        float total = _districts.Sum(d => Weight(d.District.Kind)), pick = _rand.NextSingle() * total;
        foreach (var (district, _) in _districts)
            if ((pick -= Weight(district.Kind)) <= 0) return district;
        return _districts.Count > 0 ? _districts[^1].District : null;
    }

    /// <summary>
    /// The best POI of a district no longer than <paramref name="longest"/>, by RWG's score, repeat and theme rules, with
    /// the budget that the POIs already near leave. <paramref name="passed"/> are ones that didn't fit here. To avoid repeats,
    /// a POI that the town has already comes only after all others, the one whose nearest copy is farthest away first.
    /// </summary>
    private PoiScoring.Candidate? Choose(DistrictType district, int longest, Vector2 at, HashSet<string> passed)
    {
        float crowd = 0;
        foreach (var (c, density) in _dense)
            if (Vector2.Distance(c, at) < 190) crowd += density >= 20 ? density * 1.3f : density - 6;
        float budget = Math.Max(6, DensityBudget - Math.Max(0, crowd));
        string? biome = TownGenerator.BiomeTagAt(_world, _biomes, (int)at.X, (int)at.Y);
        var pois = _districts.First(d => ReferenceEquals(d.District, district)).Pois;
        if (!_scores.TryGetValue((district, biome), out var scores)) _scores[(district, biome)] = scores = [.. pois.Select(c => ScoreOf(c, biome))];
        return Best(repeats: false) ?? (_town is not null && AllowRepeats ? Best(repeats: true) : null);

        PoiScoring.Candidate? Best(bool repeats)
        {
            foreach (float repeat in new[] { 1, 0.5f, 0.3f })
            {
                PoiScoring.Candidate? best = null;
                float bestScore = 0;
                for (int i = 0; i < scores.Length; i++)
                {
                    if (scores[i] <= (repeats ? 0 : bestScore)) continue;
                    var c = pois[i];
                    var p = c.Info;
                    if (_town is not null && _town.Has(p) != repeats) continue;
                    float score = repeats ? _town!.Nearest(p, at) : scores[i];
                    if (score <= bestScore) continue;
                    if (Math.Max(p.Size.X, p.Size.Z) > longest || p.DensityScore > budget || passed.Contains(p.Name)) continue;
                    if (!_scoring.ThemeValid(c, at, p.ThemeRepeatDistance)
                        || !_scoring.NameValid(p, at, (int)Math.Max(CopyDistance, p.DuplicateRepeatDistance * repeat))) continue;
                    (best, bestScore) = (c, score);
                }
                if (best is not null) return best;
            }
            return null;
        }
    }

    private float ScoreOf(PoiScoring.Candidate c, string? biome)
    {
        // The most a world may have of a POI holds here without exception.
        if (c.Rule is { } rule && _scoring.UseCount(c.Info.Name) >= rule.MaxCount || _copies.GetValueOrDefault(c.Info.Name) >= MostCopies) return 0;
        return _scoring.Score(c, biome);
    }

    // ---- finding room ----

    /// <summary>
    /// Tries to stand a POI beside the street at <paramref name="at"/> on the side <paramref name="side"/> points to. The
    /// lot is kept when it fits.
    /// </summary>
    public PlacedLot? TryBeside(Vector2 at, Vector2 side, float radius, bool mainStreet)
    {
        // POIs only turn by quarters: the front looks along the axis nearest the way to the street.
        int front = Facing(-side);
        var centre = at + side * (radius + 30);
        if (DistrictAt(centre, mainStreet) is not { } district) return null;
        int[] sizes = _rand.NextSingle() < 0.12f ? [100, 60, 45, 30] : [60, 45, 30];
        // Most places are taken already. Whatever stands here, its entrance needs free ground just behind it.
        bool room = false;
        for (int back = (int)radius + Verge + 1; back <= LongestDrive && !room; back += 2)
            room = at - Way(front) * (back + 2) is var p && _site.Area.Contains((int)p.X, (int)p.Y) && _taken[Index((int)p.X, (int)p.Y)] == 0;
        if (!room) return null;
        var passed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (int longest in sizes)
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (Choose(district, longest, centre, passed) is not { } poi) break;
                passed.Add(poi.Info.Name);
                foreach (var entrance in _entrances[poi.Info])
                    for (int back = (int)radius + Verge + 1; back <= LongestDrive; back += 2)
                        if (Fit(poi.Info, front, entrance, at, back, district) is { } lot)
                        {
                            Keep(lot);
                            return lot;
                        }
            }
        return null;
    }

    /// <summary>
    /// Tries to stand a POI with its middle near <paramref name="centre"/>, looking towards <paramref name="towards"/>, and
    /// away from any street. <paramref name="join"/> then has to find a way from in front of its entrance to a street,
    /// and gives false when there is none.
    /// </summary>
    public PlacedLot? TryAlone(Vector2 centre, Vector2 towards, float radius, Func<Vector2, Vector2, PlacedLot, bool> join)
    {
        int front = Facing(towards - centre);
        if (DistrictAt(centre, mainStreet: false) is not { } district) return null;
        var passed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (int longest in _rand.NextSingle() < 0.12f ? new[] { 100, 60, 45 } : [60, 45, 30])
        {
            if (Choose(district, longest, centre, passed) is not { } poi) continue;
            passed.Add(poi.Info.Name);
            var entrance = _entrances[poi.Info][0];
            var way = Way(front);
            int back = (int)radius + Verge + 1;
            var (sx, sz) = poi.Info.Footprint(RotationFor(poi.Info, front));
            var gate = centre + way * ((front is 0 or 2 ? sz : sx) / 2f);
            var street = gate + way * back;
            if (Fit(poi.Info, front, entrance, street, back, district) is not { } lot) continue;
            Mark(lot.Rect, LotCell);
            if (join(lot.Drives[0].Street, way, lot))
            {
                Keep(lot);
                return lot;
            }
            // The place was free before.
            Clear(lot.Rect);
        }
        return null;
    }

    /// <summary>The POI's place when its entrance is <paramref name="back"/> metres straight back from the street point, if there is room.</summary>
    private PlacedLot? Fit(PrefabInfo info, int front, CarEntrance entrance, Vector2 street, int back, DistrictType district)
    {
        var way = Way(front);
        int rotation = RotationFor(info, front);
        var (sx, sz) = info.Footprint(rotation);
        var gate = street - way * back;
        // Along the front, seen from the street with the front looking south: from west to east, turned with the front.
        var along = new Vector2(-way.Y, way.X);
        var corner = gate - along * entrance.Middle;
        int x0 = (int)MathF.Round(front switch { 2 => corner.X, 0 => corner.X - sx, 1 => corner.X, _ => corner.X - sx });
        int z0 = (int)MathF.Round(front switch { 2 => corner.Y, 0 => corner.Y - sz, 1 => corner.Y - sz, _ => corner.Y });
        var rect = new GridRect(x0, z0, x0 + sx, z0 + sz);
        if (!Free(rect, 2) || !GroundSuits(rect, _site.HeightAt(street))) return null;
        var lot = new PlacedLot(info, rotation, rect, district.Name, []);
        // The rounding moved the gate by up to half a metre: take it from the footprint.
        Vector2 GateOf(CarEntrance e) => FrontCorner(rect, front) + along * e.Middle;
        var first = GateOf(entrance);
        var meets = first + way * back;
        if (!DriveFree(first, meets, entrance.Width / 2f)) return null;
        lot.Drives.Add((first, meets, entrance));
        return lot;
    }

    /// <summary>Marks a lot as taken, gives it a second entrance if there is one, and counts its POI.</summary>
    private void Keep(PlacedLot lot)
    {
        Mark(lot.Rect, LotCell);
        var (gate, street, entrance) = lot.Drives[0];
        MarkLine(gate, street, entrance.Width / 2f + 1, DriveCell);
        AddSecondDrive(lot);
        Lots.Add(lot);
        _copies[lot.Info.Name] = _copies.GetValueOrDefault(lot.Info.Name) + 1;
        _scores.Clear();
        var instance = new PrefabInstance
        {
            Name = lot.Info.Name, Rotation = lot.Rotation,
            Position = new Int3(_world.GridToWorld(lot.Rect.X0), 0, _world.GridToWorld(lot.Rect.Z0)),
        };
        if (_scoring.Register(instance) is not { } placed) return;
        _town?.Add(placed.Info, placed.Centre);
        if (placed.Info.DensityScore > 6) _dense.Add((placed.Centre, placed.Info.DensityScore));
    }

    /// <summary>A car park with another entrance well along its front gets a road there too, where a street runs past it.</summary>
    private void AddSecondDrive(PlacedLot lot)
    {
        var (gate, _, entrance) = lot.Drives[0];
        int front = lot.Info.FrontDirection(lot.Rotation);
        var way = Way(front);
        var along = new Vector2(-way.Y, way.X);
        foreach (var other in PoiAccess.Entrances(lot.Info).Where(e => MathF.Abs(e.Middle - entrance.Middle) >= 14)
                     .OrderByDescending(e => MathF.Abs(e.Middle - entrance.Middle)))
        {
            var from = gate + along * (other.Middle - entrance.Middle);
            if (_site.Graph.Crossing(from, from + way * LongestDrive) is not { } hit || _site.Graph.IsExisting(hit.A, hit.B)) continue;
            if (MathF.Abs(_site.HeightAt(hit.Point) - _site.HeightAt(lot.Drives[0].Street)) > 0.1f * Vector2.Distance(from, hit.Point)) continue;
            if (!DriveFree(from, hit.Point, other.Width / 2f)) continue;
            lot.Drives.Add((from, hit.Point, other));
            MarkLine(from, hit.Point, other.Width / 2f + 1, DriveCell);
            return;
        }
    }

    private bool DriveFree(Vector2 gate, Vector2 street, float half)
    {
        var way = Vector2.Normalize(street - gate);
        foreach (int i in Along(gate + way * (half + 1), street, half))
            if ((_taken[i] & LotCell) != 0) return false;
        return true;
    }

    /// <summary>RWG's test of a footprint, against the height the street would give it: dry, and not dug in or built up too far.</summary>
    private bool GroundSuits(GridRect rect, float ground)
    {
        for (int z = rect.Z0; z <= rect.Z1; z += 6)
            for (int x = rect.X0; x <= rect.X1; x += 6)
            {
                if (WetGround.At(_world, Math.Min(x, _world.Size - 1), Math.Min(z, _world.Size - 1))) return false;
                if (MathF.Abs(_site.HeightAt(new Vector2(x, z)) - ground) > 7) return false;
            }
        return _site.TileDistance(new Vector2((rect.X0 + rect.X1) / 2f, (rect.Z0 + rect.Z1) / 2f)) > 12;
    }

    // ---- directions: 0 north, 1 west, 2 south, 3 east, as PrefabInfo.FrontDirection ----

    internal static Vector2 Way(int front) => front switch { 0 => new(0, 1), 1 => new(-1, 0), 2 => new(0, -1), _ => new(1, 0) };

    private static int Facing(Vector2 d) => MathF.Abs(d.X) > MathF.Abs(d.Y) ? (d.X > 0 ? 3 : 1) : d.Y > 0 ? 0 : 2;

    private static int RotationFor(PrefabInfo info, int front) => (front + info.RotationToFaceNorth) & 3;

    /// <summary>The end of the front edge that its entrances are counted from.</summary>
    internal static Vector2 FrontCorner(GridRect rect, int front) => front switch
    {
        2 => new(rect.X0, rect.Z0),
        0 => new(rect.X1, rect.Z1),
        1 => new(rect.X0, rect.Z1),
        _ => new(rect.X1, rect.Z0),
    };
}
