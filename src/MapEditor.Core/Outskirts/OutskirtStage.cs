using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Builds the outskirts of an organic town that stands in the world, for the Towns stage and the Town tool. Each
/// gateway that no road leaves yet gets a straight main street to the edge of the land first, so that highways built
/// later can go on from there. The outskirts' streets then grow round these and round the roads that are there.
/// </summary>
public static class OutskirtStage
{
    /// <summary>The land one POI takes up on average, streets included, in square metres.</summary>
    private const float LandPerPoi = 10_000;

    /// <summary>A street reaches this much further than <see cref="OutskirtOptions.Reach"/> where the ragged edge is widest.</summary>
    private const float RaggedEdge = 1.28f;

    /// <summary>The steepest a main street may be, as rise over run, and how near the world's edge it may end, in metres.</summary>
    private const float SteepestMain = 0.2f, WorldEdge = 90;

    /// <summary>The deepest a main street may cut into the ground, and the highest its bank may be, in metres.</summary>
    private const float DeepestCut = 10;

    /// <summary>How far back from a bridge's ramp a main street eases from the ramp's height to its own, in metres.</summary>
    private const float RampEase = 50;

    /// <summary>
    /// How much more room a main street's way round a bridge leaves than it needs, in metres: its curves cut the corners
    /// of the way, and its last stretch runs straight to the edge of the land.
    /// </summary>
    private const float RouteSlack = 16;

    /// <summary>
    /// How far beyond the land the ground is recorded: the bank of a main street that ends at its edge, and the blend round
    /// a lot there.
    /// </summary>
    private const int Beyond = 52;

    /// <summary>What was built, and the plan it was built from.</summary>
    public sealed record Result(TownOutskirts Built, OutskirtPlan Plan);

    /// <summary>
    /// Builds outskirts on <paramref name="land"/> (cells in grid metres) round the street tiles <paramref name="tiles"/>.
    /// Null when no town stands there.
    /// </summary>
    /// <param name="roads">Known roads near the town, such as its link roads: streets branch off them.</param>
    public static Result? Build(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes, TownshipType township, int seed,
        IReadOnlyCollection<GridRect> tiles, IReadOnlyCollection<GridRect> land, IReadOnlyList<RoadPath> roads, EditSession session)
    {
        Result? result = null;
        var area = land.Concat(tiles).Aggregate(GridRect.Empty, (r, c) => r.Union(c)).Clamp(world.Size, world.Size);
        var ground = GroundRecord.Capture(world, [Reach(area)], () =>
        {
            if (Plan(world, library, mixer, biomes, township, seed, tiles, land, roads, session) is not { } plan) return;
            OutskirtBuilder.Apply(world, library, plan, session);
            result = new(new TownOutskirts
            {
                Area = area, Style = plan.Options.Method, Gates = [.. plan.Gates],
                Prefabs = [.. plan.Lots.Select(l => l.Poi).Concat(plan.Parts).Select(PlacedPrefab.Of)],
            }, plan);
        });
        if (result is not null) result.Built.Ground = ground;
        return result;
    }

    /// <summary>
    /// Builds the planned outskirts of a town the Town tool has just put into the world, on the rest of its box, and adds
    /// them to <paramref name="drawn"/> so that roads made later leave from their edge. <see cref="OutskirtDraft"/> makes the plan.
    /// Call it for an ordinary town too: a town that it replaced comes off the list.
    /// </summary>
    public static void BuildDrawn(World world, PrefabLibrary library, TownPlan town, GridRect box, List<TownOutskirts> drawn, EditSession session)
    {
        ForgetGone(world, library, drawn, session, town.Prefabs);
        if (town.Outskirts is not { } plan) return;
        var links = town.Roads.SelectMany(r => GroundRecord.RoadAreas(r, RoadOp.Centreline(r.Points, RoadOp.CornerRounding(r.Type))));
        var ground = GroundRecord.Capture(world, [Reach(box), .. links], () =>
        {
            TownGenerator.DrawLinks(world, library, town, session);
            DrawMainStreets(world, library, plan.MainStreets, plan.Options, session);
            OutskirtBuilder.Apply(world, library, plan, session);
        });
        session.TouchList(drawn, o => o.Clone(), GridRect.Empty);
        drawn.Add(new()
        {
            Area = box, Style = plan.Options.Method, Gates = [.. plan.Gates, .. LinkGates(town, box)], Ground = ground,
            Tiles = [.. town.Tiles.Select(t => new[] { t.X0, t.Z0 })],
            Prefabs = [.. plan.Lots.Select(l => l.Poi).Concat(plan.Parts).Select(PlacedPrefab.Of)],
        });
    }

    /// <summary>The drawn outskirts whose town still stands, not counting the prefabs in <paramref name="except"/>.</summary>
    internal static List<TownOutskirts> Standing(World world, PrefabLibrary library, IReadOnlyCollection<TownOutskirts> drawn,
        IEnumerable<PrefabInstance>? except = null)
    {
        if (drawn.Count == 0) return [];
        var tiles = StreetTiles(world.Prefabs.Except(except ?? []), world, library).Select(t => t.Rect).ToList();
        return [.. drawn.Where(o => tiles.Any(o.Owns))];
    }

    /// <summary>Takes the drawn towns that no longer stand off the list. A new town on the same cells isn't the old one.</summary>
    internal static void ForgetGone(World world, PrefabLibrary library, List<TownOutskirts> drawn, EditSession session, IEnumerable<PrefabInstance>? newer = null)
    {
        var standing = Standing(world, library, drawn, newer);
        if (standing.Count == drawn.Count) return;
        session.TouchList(drawn, o => o.Clone(), GridRect.Empty);
        drawn.RemoveAll(o => !standing.Contains(o));
    }

    /// <summary>
    /// The drawn organic towns that a new town in <paramref name="box"/> takes the place of: those with every tile that still
    /// stands inside it. Gives their tiles and the prefabs of their outskirts too.
    /// </summary>
    internal static (List<TownOutskirts> Towns, List<GridRect> Tiles, HashSet<PrefabInstance> Prefabs) ReplacedBy(World world, PrefabLibrary library,
        IReadOnlyCollection<TownOutskirts> drawn, GridRect box)
    {
        var towns = new List<TownOutskirts>();
        var tiles = new List<GridRect>();
        var prefabs = new HashSet<PrefabInstance>(ReferenceEqualityComparer.Instance);
        if (drawn.Count == 0) return (towns, tiles, prefabs);
        var standing = StreetTiles(world.Prefabs, world, library).Select(t => t.Rect).ToList();
        foreach (var town in drawn)
        {
            var own = standing.Where(town.Owns).ToList();
            if (own.Count == 0 || own.Any(t => t.X0 < box.X0 || t.Z0 < box.Z0 || t.X1 > box.X1 || t.Z1 > box.Z1)) continue;
            towns.Add(town);
            tiles.AddRange(own);
            prefabs.UnionWith(PlacedPrefab.FindMatches(world.Prefabs, town.Prefabs).Select(m => m.Prefab));
        }
        return (towns, tiles, prefabs);
    }

    private static IEnumerable<(PrefabInstance Prefab, GridRect Rect)> StreetTiles(IEnumerable<PrefabInstance> prefabs, World world, PrefabLibrary library) =>
        prefabs.Where(p => p.Group is null && library.Find(p.Name) is { IsStreetTile: true }).Select(p => (p, PrefabPlacer.Footprint(world, p, library)));

    /// <summary>The ground that outskirts on <paramref name="land"/> can change.</summary>
    internal static GridRect Reach(GridRect land) => new(land.X0 - Beyond, land.Z0 - Beyond, land.X1 + Beyond, land.Z1 + Beyond);

    /// <summary>Where the link roads leave the box, so that highways can go on from there as from a main street.</summary>
    private static IEnumerable<OutskirtGate> LinkGates(TownPlan town, GridRect box)
    {
        foreach (var road in town.Roads)
        {
            var from = (from t in town.Tiles from d in Enumerable.Range(0, 4) where Vector2.Distance(t.ExitPoint(d), road.Points[0]) < 20 select (Tile: t, Dir: d)).FirstOrDefault();
            var line = Geometry.Resample(road.Points, 2);
            int last = line.FindIndex(p => p.X < box.X0 + 1 || p.Y < box.Z0 + 1 || p.X > box.X1 - 1 || p.Y > box.Z1 - 1);
            if (from.Tile is null || last < 0) continue;
            var end = line[last];
            int heading = end.Y > box.Z1 - 1 ? 0 : end.X > box.X1 - 1 ? 1 : end.Y < box.Z0 + 1 ? 2 : 3;
            yield return new(from.Tile.Cells.X0, from.Tile.Cells.Z0, from.Dir, heading, end.X, end.Y);
        }
    }

    private static void DrawMainStreets(World world, PrefabLibrary library, IEnumerable<RoadPath> streets, OutskirtOptions options, EditSession session)
    {
        var cellEdits = TownGenerator.KeepBridges(world, options.BridgeAreas);
        foreach (var street in streets)
        {
            var (line, heights) = Surface(world, street, options.BridgeAreas);
            RoadOp.Draw(world, street, line, heights, session, library, cellEdits);
        }
    }

    /// <summary>The line a main street is drawn along, and its height at each point.</summary>
    private static (List<Vector2> Line, float[] Heights) Surface(World world, RoadPath street, IReadOnlyList<GridRect> bridges)
    {
        var line = UpToBridge(RoadOp.Centreline(street.Points, RoadOp.CornerRounding(street.Type)), bridges);
        var heights = RoadOp.HeightProfile(world, line, street.Type);
        if (!On(bridges, line[^1])) return (line, heights);
        // On a gentle slope the profile is levelled to a whole metre, which the ramp's foot isn't.
        float off = World.HeightToMetres(world.Height[(int)line[^1].X, (int)line[^1].Y]) - heights[^1], away = 0;
        float ease = Math.Min(RampEase, RoadOp.Length(line));
        for (int i = line.Count - 1; i >= 0 && away < ease; i--)
        {
            heights[i] += off * (1 - RoadOp.SmoothStep(away / ease));
            if (i > 0) away += Vector2.Distance(line[i], line[i - 1]);
        }
        return (line, heights);
    }

    /// <summary>The part of a main street that is drawn: where it joins a bridge's ramp, the ramp goes on as the road from its edge.</summary>
    private static List<Vector2> UpToBridge(List<Vector2> line, IReadOnlyList<GridRect> bridges)
    {
        int joins = line.FindIndex(p => On(bridges, p));
        if (joins <= 0) return line;
        var end = line[joins];
        var back = Vector2.Normalize(line[joins - 1] - end) / 2;
        for (int i = 0; i < 2 * RoadOp.SampleSpacing && On(bridges, end + back); i++) end += back;
        return [.. line.Take(joins), end];
    }

    /// <summary>A main street without the part on a ramp, for the planner: its streets join only what is drawn.</summary>
    private static RoadPath OffBridge(RoadPath street, IReadOnlyList<GridRect> bridges)
    {
        var line = UpToBridge(RoadOp.Centreline(street.Points, RoadOp.CornerRounding(street.Type)), bridges);
        return On(bridges, line[^1]) ? street with { Points = line } : street;
    }

    private static bool On(IReadOnlyList<GridRect> areas, Vector2 p) => areas.Any(r => r.Contains((int)p.X, (int)p.Y));

    /// <summary>Draws the main streets and plans the rest. Nothing else in the world changes. Null when no town stands there.</summary>
    /// <param name="addParts">Add the props the POIs' part markers call for.</param>
    /// <param name="bridges">The bridges that stand near the town, with their ramps.</param>
    /// <param name="ramps">Those ramps, which a main street can join at the foot.</param>
    internal static OutskirtPlan? Plan(World world, PrefabLibrary library, RwgMixer mixer, BiomeTable biomes,
        TownshipType township, int seed, IReadOnlyCollection<GridRect> tiles, IReadOnlyCollection<GridRect> land, IReadOnlyList<RoadPath> roads,
        EditSession session, CancellationToken cancel = default, bool addParts = true, IReadOnlyList<GridRect>? bridges = null, IReadOnlyList<BridgeRamp>? ramps = null)
    {
        var town = HighwayStage.ReadTowns(world, library, mixer, []).FirstOrDefault(t => t.Tiles.Any(x => tiles.Contains(x.Rect)));
        if (town is null) return null;
        var core = town.Tiles.Where(t => !t.Gateway).Select(t => t.Rect).DefaultIfEmpty(town.Tiles[0].Rect).Aggregate((a, b) => a.Union(b));
        var area = land.Concat(tiles).Aggregate((a, b) => a.Union(b)).Clamp(world.Size, world.Size);
        // The side with the most room: where there is less, the land itself is the limit.
        int room = Math.Max(Math.Max(core.X0 - area.X0, area.X1 - core.X1), Math.Max(core.Z0 - area.Z0, area.Z1 - core.Z1));
        float free = land.Except(tiles).Sum(Size) - (land.Count == 1 ? tiles.Sum(Size) : 0);
        var options = new OutskirtOptions(OrganicTown.StyleFor(seed), township, seed)
        {
            Land = [.. land],
            Reach = Math.Max(60, (room - 30) / RaggedEdge),
            MaxPois = Math.Min(OrganicTown.MostPois(town.Tiles.Count(t => !t.Gateway)), (int)(free / LandPerPoi)),
            AddParts = addParts, BridgeAreas = bridges ?? [], Ramps = ramps ?? [],
        };
        var gates = new List<OutskirtGate>();
        var all = roads.ToList();
        OutskirtSite? ground = null;
        var footprints = world.Prefabs.Where(p => library.Find(p.Name) is not { IsPart: true }).Select(p => PrefabPlacer.Footprint(world, p, library))
            .Where(r => !tiles.Any(t => t.X0 <= r.X0 && t.Z0 <= r.Z0 && t.X1 >= r.X1 && t.Z1 >= r.Z1)).ToList();
        foreach (var exit in town.Exits.Where(e => e.Tile.Gateway && !roads.Any(r => r.Points.Any(p => Vector2.Distance(p, e.Point) < 20))))
        {
            if ((MainStreet(world, library, exit, area, footprints, options) ?? BendingStreet(exit)) is not var (street, heading)) continue;
            cancel.ThrowIfCancellationRequested();
            all.Add(street);
            gates.Add(new(exit.Tile.Rect.X0, exit.Tile.Rect.Z0, exit.Dir, heading, street.Points[^1].X, street.Points[^1].Y));
        }
        var mainStreets = all.GetRange(roads.Count, all.Count - roads.Count);
        DrawMainStreets(world, library, mainStreets, options, session);
        var plan = OutskirtPlanner.Plan(world, library, mixer, biomes, town, [.. roads, .. mainStreets.Select(s => OffBridge(s, options.BridgeAreas))], options, cancel);
        plan.MainStreets = mainStreets;
        plan.Gates = gates;
        return plan;

        // Round what is straight ahead: the easiest way to the edge of the land, and square out of it.
        (RoadPath, int)? BendingStreet(HighwayStage.Exit exit)
        {
            ground ??= new OutskirtSite(world, town, library, [], _ => 0, options);
            var ahead = HighwayStage.Outward(exit.Dir);
            float radius = StreetRadius(world, library, exit);
            var start = exit.Point + ahead * 48;
            bool Allowed(Vector2 p) => ground.IsOpen((int)p.X, (int)p.Y) && ground.TileDistance(p) >= 30 && !WetGround.At(world, (int)p.X, (int)p.Y)
                && !all.Any(r => Geometry.DistanceTo(r.Points, p) < 60) && !NearBridge(options, p, radius + RouteSlack);
            int? Side(Vector2 p) => area.Z1 - p.Y < 9 ? 0 : area.X1 - p.X < 9 ? 1 : p.Y - area.Z0 < 9 ? 2 : p.X - area.X0 < 9 ? 3 : null;
            for (int i = 1; i <= 4; i++)
                if (!ground.IsOpen((int)(exit.Point + ahead * 12 * i).X, (int)(exit.Point + ahead * 12 * i).Y)) return null;
            if (new StreetRouter(ground, allowed: Allowed).Find(start, p => Side(p) is not null, 1500) is not { } route || Side(route[^1]) is not { } side) return null;
            var line = StreetRouter.Smoothed(route);
            // Even, wide curves for a road this wide, then straight to the edge.
            var points = new List<Vector2> { exit.Point, exit.Point + ahead * 24 };
            points.AddRange(line.Where((p, i) => i % 4 == 2 && i < line.Count - 4));
            var end = side switch { 0 => new Vector2(line[^1].X, area.Z1 - 1), 1 => new(area.X1 - 1, line[^1].Y), 2 => new(line[^1].X, area.Z0 + 1), _ => new(area.X0 + 1, line[^1].Y) };
            if (NearWorldEdge(world, end)) return null;
            points.Add(end - HighwayStage.Outward(side) * 30);
            points.Add(end);
            var street = new RoadPath(points, RoadType.Asphalt, radius);
            return Suits(world, street, footprints, options) ? (street, side) : null;
        }

        static float Size(GridRect r) => (float)(r.X1 - r.X0) * (r.Z1 - r.Z0);
    }

    /// <summary>A straight road from a gateway to the edge of the land, or null where water, a steep hill, a prefab or a bridge is in the way.</summary>
    private static (RoadPath Street, int Heading)? MainStreet(World world, PrefabLibrary library, HighwayStage.Exit exit, GridRect area, List<GridRect> footprints,
        OutskirtOptions options)
    {
        var ahead = HighwayStage.Outward(exit.Dir);
        var from = exit.Point;
        float length = MathF.Floor(exit.Dir switch { 0 => area.Z1 - from.Y, 1 => area.X1 - from.X, 2 => from.Y - area.Z0, _ => from.X - area.X0 }) - 1;
        if (length < 30) return null;
        var to = from + ahead * length;
        if (NearWorldEdge(world, to)) return null;
        var street = new RoadPath([from, to], RoadType.Asphalt, StreetRadius(world, library, exit));
        return Suits(world, street, footprints, options) ? (street, exit.Dir) : null;
    }

    private static bool NearWorldEdge(World world, Vector2 p) =>
        p.X < WorldEdge || p.Y < WorldEdge || p.X > world.Size - WorldEdge || p.Y > world.Size - WorldEdge;

    /// <summary>Half the width of the gateway's own street, which its main street goes on with.</summary>
    private static float StreetRadius(World world, PrefabLibrary library, HighwayStage.Exit exit)
    {
        var tile = world.Prefabs.FirstOrDefault(p => library.Find(p.Name) is { IsStreetTile: true } && PrefabPlacer.Footprint(world, p, library) == exit.Tile.Rect);
        return (tile is null ? null : TownGenerator.StreetAt(library, tile, exit.Dir, []))?.Radius ?? HighwayStage.HighwayRadius;
    }

    /// <summary>
    /// Whether a main street with this radius would spoil a bridge or its ramps at <paramref name="p"/>: its bank would end at
    /// a wall there. The way straight ahead of the ramp it <paramref name="joins"/> is free.
    /// </summary>
    private static bool NearBridge(OutskirtOptions options, Vector2 p, float radius, BridgeRamp? joins = null)
    {
        float blend = RoadPath.BlendFor(RoadType.Asphalt);
        bool ahead = joins?.IsAhead(p) == true;
        return options.BridgeAreas.Any(r => Geometry.Distance(r, p) < radius + blend && !(ahead && joins!.IsAlong(r)))
            || options.Ramps.SelectMany(r => r.Raised).Any(r => Geometry.Distance(r.Rect, p) < BridgeRamp.Clearance(r.Rise, radius, blend) && !(ahead && joins!.IsAlong(r.Rect)));
    }

    /// <summary>
    /// Whether a main street keeps dry, clear of prefabs and bridges, and not too steep. It may join a bridge's ramp only at
    /// the foot, straight ahead of it.
    /// </summary>
    private static bool Suits(World world, RoadPath street, List<GridRect> footprints, OutskirtOptions options)
    {
        var bridges = options.BridgeAreas;
        var line = RoadOp.Centreline(street.Points, RoadOp.CornerRounding(street.Type));
        var (drawn, heights) = Surface(world, street, bridges);
        BridgeRamp? ramp = null;
        if (line.FindIndex(p => On(bridges, p)) is >= 0 and var joins)
        {
            if (joins == 0 || line.Skip(joins).Any(p => !On(bridges, p))) return false;
            var way = Vector2.Normalize(line[joins] - line[joins - 1]);
            ramp = options.Ramps.FirstOrDefault(r => Vector2.Dot(way, r.Out) < -0.99f && r.IsAhead(drawn[^1]));
            if (ramp is null) return false;
        }
        if (drawn.Any(p => NearBridge(options, p, street.Radius, ramp))) return false;
        for (int i = 1; i < line.Count; i++)
        {
            if (WetGround.At(world, (int)line[i].X, (int)line[i].Y)) return false;
            if (footprints.Any(r => Geometry.Distance(r, line[i]) < street.Radius + 8)) return false;
            if (i >= drawn.Count) continue;
            if (MathF.Abs(heights[i] - heights[i - 1]) > SteepestMain * Math.Max(1, Vector2.Distance(drawn[i], drawn[i - 1]))) return false;
            // Straight through a hill the road itself is level enough, but at the bottom of a deep cut.
            if (MathF.Abs(heights[i] - World.HeightToMetres(world.Height[(int)drawn[i].X, (int)drawn[i].Y])) > DeepestCut) return false;
        }
        return true;
    }

    /// <summary>
    /// Removes the outskirts' prefabs and puts back the ground and roads they replaced. The caller levels <paramref name="kept"/>
    /// once all towns are down.
    /// </summary>
    internal static void TakeDown(World world, PrefabLibrary library, TownOutskirts outskirts, EditSession session, KeptGround? kept = null)
    {
        session.TouchList(world.Prefabs, p => p.Clone(), outskirts.Area.Clamp(world.Size, world.Size));
        PlacedPrefab.RemoveMatches(world.Prefabs, outskirts.Prefabs);
        GroundRecord.Restore(world, outskirts.Ground, session, tiles: new StreetTileLevels(world, library), kept: kept);
    }
}
