using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>The Keep areas for roads, and the generated roads and POIs that can have a part there (#1006).</summary>
/// <param name="ForPois">Those for new wilderness POIs, which also stay off the ground that only roads may cross.</param>
internal sealed record KeptPlaces(KeptRegion Region, IReadOnlyList<HighwayRoad> Roads, IReadOnlyList<WildernessPoi> Pois, KeptRegion? ForPois = null);

public static partial class HighwayStage
{
    /// <summary>
    /// What is known of the kept roads that meet in the Keep areas. The stage plans with them as with a town (<see cref="Town.KeptRoads"/>):
    /// the exits are the ends at the edge, and the kept towns they lead to touch it.
    /// </summary>
    internal sealed class KeptRoadFacts
    {
        /// <summary>One of them goes on outside, as a road drawn by hand does.</summary>
        internal bool GoesOn { get; set; }

        /// <summary>The wilderness POIs in the areas whose gravel road is one of them.</summary>
        internal List<WildernessPoi> Pois { get; } = [];

        /// <summary>Only the gravel road of a wilderness POI, which leads to no town and to no end of another road.</summary>
        internal bool IsPoiRoad { get; set; }
    }

    /// <summary>The widest gap between two ends that a road goes straight across, in metres.</summary>
    private const float WidestGap = 150;

    /// <summary>The longest straight lead out of an exit, in metres.</summary>
    private const int LongestLead = 100;

    /// <summary>The metres at the end of a road where its middle can still lie in a Keep area, as the end of a kept road does.</summary>
    private const int FirstMetres = 2;

    /// <summary>
    /// The towns, with the exits closed that a Keep area is in front of, then the kept roads that new ones can join at the edge or that
    /// join the kept towns to each other. The one source for the ends of kept roads. An end lies at the same point each time it is
    /// worked out from the same project, so a saved road plan finds it again.
    /// </summary>
    internal static List<Town> WithKeptRoads(World world, PrefabLibrary library, List<Town> towns, KeptPlaces? kept) =>
        kept is null ? towns : [.. towns, .. new KeptRoadFinder(world, library, towns, kept).Find()];

    /// <summary>The exits a road to the town can leave from: its own, and the ends of the kept roads that lead to it.</summary>
    private static IEnumerable<Exit> WaysOut(Town town) => town.Exits.Concat(town.Touching.Where(t => t.KeptRoads is not null).SelectMany(t => t.Exits))
        .Where(e => !e.IsClosed);

    /// <summary>
    /// The line from one end to another that faces it over a short gap, or null if something is in the way. There can be too little room
    /// for a straight lead then, as between two Keep areas that a road runs through.
    /// </summary>
    internal static List<Vector2>? AcrossGap(PathGrid grid, KeptRegion region, Exit from, Exit to, float radius)
    {
        const float step = 8;
        var way = to.Point - from.Point;
        float length = way.Length();
        if (length is < 1 or > WidestGap) return null;
        way /= length;
        // Two highways that only pass each other go on their own way, and roads never turn back to the ones they come from.
        float facing = from.Tile.Town == to.Tile.Town || radius > CountryRadius && from.EndsKeptRoad && to.EndsKeptRoad ? 0.85f : 0.5f;
        if (Vector2.Dot(from.Direction, way) < facing || Vector2.Dot(to.Direction, -way) < facing) return null;
        var points = new List<Vector2>();
        int pieces = Math.Max(2, (int)MathF.Ceiling(length / step));
        for (int i = 0; i <= pieces; i++)
        {
            // A curve that leaves both ends straight ahead.
            float t = (float)i / pieces, t2 = t * t, t3 = t2 * t;
            points.Add((2 * t3 - 3 * t2 + 1) * from.Point + (t3 - 2 * t2 + t) * length * from.Direction
                + (3 * t2 - 2 * t3) * to.Point + (t2 - t3) * length * to.Direction);
        }
        var line = RoadOp.Centreline(points, 0);
        bool country = radius <= CountryRadius;
        return CrossesArea(line, radius, from, to, region) || line.Any(p => !grid.IsFree(p) && !AtStreet(from, p) && !AtStreet(to, p)) || !grid.ClearsStreets(line, country, from, to, acrossGap: true) ? null : line;

        // The cells of a street tile reach a little over its edge.
        static bool AtStreet(Exit exit, Vector2 p) => !exit.EndsKeptRoad && Vector2.Distance(p, exit.Point) <= 2 * Step;
    }

    /// <summary>
    /// The line of a new road with a piece back onto the kept road it joins, at the height of that road. Nothing is drawn in the
    /// area, but at an edge that crosses the road at an angle, the piece fills the corner outside. It stops before the ground of a tunnel in
    /// <paramref name="kept"/>, or its banks would cut into the mountain beside the opening.
    /// </summary>
    internal static (List<Vector2> Line, float[] Profile) OntoKeptRoad(World world, KeptRegion? kept, List<Vector2> line, float[] profile, float radius, bool atStart)
    {
        Vector2 end = line[atStart ? 0 : ^1], back = Vector2.Normalize(end - line[atStart ? 1 : ^2]);
        // Not under the deck of a bridge.
        if (!BuiltRoadAt(world, end + back * 2)) return (line, profile);
        var more = new List<Vector2>();
        var heights = new List<float>();
        float height = profile[atStart ? 0 : ^1];
        var tunnels = kept?.TunnelGround ?? [];
        for (float d = 2; d <= 3 * radius; d += 2)
        {
            var p = end + back * d;
            if (p.X < 0 || p.Y < 0 || p.X >= world.Size || p.Y >= world.Size || tunnels.Any(r => r.Contains((int)p.X, (int)p.Y))) break;
            if (BuiltRoadAt(world, p)) height = World.HeightToMetres(world.Height[(int)p.X, (int)p.Y]);
            more.Add(p);
            heights.Add(height);
        }
        if (!atStart) return ([.. line, .. more], [.. profile, .. heights]);
        more.Reverse();
        heights.Reverse();
        return ([.. more, .. line], [.. heights, .. profile]);
    }

    private static bool CrossesArea(PlannedRoad road, ILookup<Vector2, Exit> exits, KeptRegion region)
    {
        if (road.Bridge is { } b)
            return region.Overlaps(BridgePlan.Footprint(b.AlongZ, b.Line, b.Start, b.Pieces))
                || BridgePlan.Footings(b.AlongZ, b.Line, b.Start, b.Pieces).Any(region.Overlaps);
        var (start, end) = RoadExits(road, exits);
        if (start is { IsClosed: true }) start = null;
        if (end is { IsClosed: true }) end = null;
        return CrossesArea(LineOf(road), RadiusOf(road), start, end, region);
    }

    private static List<Vector2> LineOf(PlannedRoad road) => [.. road.Line.Select(p => p.ToVector())];

    private static float RadiusOf(PlannedRoad road) => road.Kind == HighwayKind.Country ? CountryRadius : HighwayRadius;

    /// <summary>
    /// Opens the closed exits that a road of the plan leaves over a short gap (<see cref="AcrossGap"/>), as the planner does: other roads
    /// can leave there too then. They are closed again each time the towns are read. A road that the user removed counts, as the others stay.
    /// </summary>
    private static void OpenExitsAtGaps(IEnumerable<PlannedRoad> roads, ILookup<Vector2, Exit> exits, KeptRegion region)
    {
        foreach (var road in roads)
        {
            if (road.Bridge is not null || RoadExits(road, exits) is not ({ } start, { } end) || !(start.IsClosed || end.IsClosed)) continue;
            if (!(start.EndsKeptRoad || end.EndsKeptRoad) || Vector2.Distance(start.Point, end.Point) > WidestGap) continue;
            if (!CrossesArea(LineOf(road), RadiusOf(road), start, end, region)) start.IsClosed = end.IsClosed = false;
        }
    }

    private static bool CrossesArea(List<Vector2> line, float radius, Exit? start, Exit? end, KeptRegion region)
    {
        for (int i = 1; i < line.Count; i++)
        {
            int steps = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(line[i - 1], line[i])));
            for (int s = 0; s <= steps; s++)
            {
                var p = Vector2.Lerp(line[i - 1], line[i], (float)s / steps);
                float distance = region.DistanceTo((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
                // A road starts beside the area it leaves: on its own street or kept road, and then right ahead of that. Its middle never
                // goes through the area there, as nothing would be laid.
                int lead = distance > 0 ? LongestLead : FirstMetres;
                if (distance < radius && !(IsLeaving(start, p, lead) || IsLeaving(end, p, lead))) return true;
            }
        }
        return false;

        bool IsLeaving(Exit? exit, Vector2 p, int lead) => exit?.IsOnWayOut(p, lead, radius) == true;
    }

    /// <summary>Whether a road was planned from the end of a kept road that is no longer there.</summary>
    private static bool LostKeptRoad(PlannedRoad road, ILookup<Vector2, Exit> exits)
    {
        var (start, end) = RoadExits(road, exits);
        return road.StartsAtKeptRoad && start is null || road.EndsAtKeptRoad && end is null;
    }

    /// <summary>Refuses these roads of a plan if one goes into a Keep area.</summary>
    internal static void RefuseRoadsInAreas(RoadPlan plan, IEnumerable<PlannedRoad> roads, IReadOnlyList<Town> towns, KeptRegion region)
    {
        var exits = ExitsByPoint(towns);
        OpenExitsAtGaps(plan.Roads, exits, region);
        foreach (var road in roads)
            if (CrossesArea(road, exits, region)) throw KeepAreaRefusal(road);
    }

    private static EditRefusedException KeepAreaRefusal(PlannedRoad road) => new(LocalizedText.Shared.Get(road.Bridge is null
        ? "KeepArea_PinnedRoad" : "KeepArea_PinnedBridge"));

    /// <summary>
    /// The plan without the roads that a Keep area is in the way of, as it can be older than the area, and without those that would then
    /// end in open ground. Refuses to leave out a road that the user added or changed.
    /// </summary>
    /// <param name="readTowns">The towns with the kept roads (<see cref="WithKeptRoads"/>).</param>
    internal static RoadPlan KeepRoadsOffAreas(World world, RoadPlan plan, Func<IReadOnlyList<Town>> readTowns, KeptRegion? region)
    {
        if (region is null && !plan.Roads.Any(r => r.StartsAtKeptRoad || r.EndsAtKeptRoad)) return plan;
        var towns = readTowns();
        var exits = ExitsByPoint(towns);
        if (region is not null) OpenExitsAtGaps(plan.Roads, exits, region);
        var open = OpenRoadEnds(world, plan).Select(e => e.End).ToHashSet();
        var roads = plan.Roads.ToList();
        bool Blocked(PlannedRoad road)
        {
            if (road.Removed || !LostKeptRoad(road, exits) && (region is null || !CrossesArea(road, exits, region))
                && !OpenEnds(world, road, roads).Any(e => !open.Contains(e))) return false;
            if (road.Pinned) throw KeepAreaRefusal(road);
            return true;
        }
        bool any = false;
        // One that goes can have been what another one ends on.
        while (DropRoads(roads, Blocked)) any = true;
        return any ? plan with { Roads = [.. roads], Notes = [.. plan.Notes, LocalizedText.Shared.Get("KeepArea_SkippedRoads")] } : plan;
    }

    private static float DistanceTo(IReadOnlyList<float[]> points, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 1; i < points.Count; i++)
            best = Math.Min(best, DistanceToSegment(p, new(points[i - 1][0], points[i - 1][1]), new(points[i][0], points[i][1])));
        return best;
    }

    /// <summary>Whether the straight lead from a town's exit is clear of the areas, apart from the street it starts on.</summary>
    private static bool HasWayOut(Exit exit, KeptRegion region)
    {
        var across = new Vector2(-exit.Direction.Y, exit.Direction.X);
        float radius = exit.Tile.Gateway && !region.CountryExit(exit.Point) ? HighwayRadius : CountryRadius;
        ReadOnlySpan<float> sides = [0, -radius, radius];
        for (int ahead = 2; ahead <= Lead; ahead++)
            foreach (float side in sides)
            {
                var p = exit.Point + exit.Direction * ahead + across * side;
                if (region.Contains((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y))) return false;
            }
        return true;
    }

    private sealed class KeptRoadFinder(World world, PrefabLibrary library, List<Town> towns, KeptPlaces kept)
    {
        private const int Block = GroundRecord.Block;

        /// <summary>The widest half of a road, in metres, and how far a road's drawn line can be from its saved points.</summary>
        private const float WidestRadius = 20, OffPoints = 8;

        private readonly KeptRegion _region = kept.Region;
        private readonly int _across = (world.Size + Block - 1) / Block;
        /// <summary>By block, the number of the road paint each cell is part of, plus one.</summary>
        private readonly int[]?[] _paint = new int[]?[((world.Size + Block - 1) / Block) * ((world.Size + Block - 1) / Block)];
        /// <summary>What leads to what: road paint, towns, bridges and tunnels.</summary>
        private readonly List<int> _parent = [];

        private sealed record End(int Node, Exit Exit);

        internal IEnumerable<Town> Find()
        {
            var townNodes = towns.ConvertAll(_ => NewNode());
            for (int i = 0; i < towns.Count; i++)
                foreach (var exit in towns[i].Exits)
                {
                    foreach (float ahead in new[] { 0, 1, 2, 3, exit.RoadAhead })
                        JoinPaint(townNodes[i], exit.Point + exit.Direction * ahead);
                    exit.LeadsIntoArea = In(exit.Point + exit.Direction * exit.RoadAhead);
                }

            var ends = new List<End>();
            var goOn = new HashSet<int>();
            FindBridges(ends, goOn);
            FindTunnels();
            FindEdges(ends, goOn);
            foreach (var town in towns)
                for (int i = 0; i < town.Exits.Count; i++)
                {
                    var exit = town.Exits[i];
                    exit.CountryOnly = _region.CountryExit(exit.Point);
                    if (HasWayOut(exit, _region)) continue;
                    if (BehindStrip(exit) is { } moved) town.Exits[i] = moved;
                    else exit.IsClosed = exit.Used = true;
                }
            // The street that ends there is the exit.
            ends.RemoveAll(e => towns.Any(t => t.Exits.Any(x => !x.IsClosed && Vector2.Distance(x.Point, e.Exit.Point) < Lead)));

            var pois = new List<(int Node, WildernessPoi Poi)>();
            foreach (var poi in kept.Pois.Where(p => p.Prefabs.Count > 0 && p.Road is not null && _region.Keeps(p)))
                if (poi.Road!.Points.Select(p => PaintAt(new(p[0], p[1]))).FirstOrDefault(n => n >= 0, -1) is >= 0 and var node) pois.Add((node, poi));

            var found = new List<Town>();
            foreach (int node in ends.Select(e => e.Node).Concat(goOn).Concat(townNodes).Select(Root).Distinct().ToList())
            {
                var own = ends.Where(e => Root(e.Node) == node).ToList();
                var reached = towns.Where((_, i) => Root(townNodes[i]) == node).ToList();
                var facts = new KeptRoadFacts { GoesOn = goOn.Any(n => Root(n) == node) };
                if (own.Count == 0 && !facts.GoesOn && reached.Count < 2) continue;
                facts.Pois.AddRange(pois.Where(p => Root(p.Node) == node).Select(p => p.Poi));
                facts.IsPoiRoad = own.Count > 0 && own.All(e => e.Exit.EndsPoiRoad) && reached.Count == 0 && !facts.GoesOn;
                var road = new Town
                {
                    Id = towns.Count + found.Count, KeptRoads = facts,
                    Centre = own.Count > 0 ? own[0].Exit.LeadPoint : reached.Count > 0 ? reached[0].Centre : default,
                };
                foreach (var (_, exit) in own)
                {
                    exit.Tile.Town = road;
                    road.Tiles.Add(exit.Tile);
                    road.Exits.Add(exit);
                    // The Highways stage leaves it to the Wilderness stage.
                    exit.Used |= facts.IsPoiRoad;
                }
                road.SpawnGateway = road.Exits.Any(e => e.Tile.Gateway);
                foreach (var town in reached)
                {
                    town.Touching.Add(road);
                    road.Touching.Add(town);
                }
                found.Add(road);
            }
            return found;
        }

        /// <summary>
        /// The exit moved to the edge if only a strip of an area lies before the street, as areas are drawn in whole cells of the biome map.
        /// Else null. A road to the town starts there, on what the strip has of an earlier one.
        /// </summary>
        private Exit? BehindStrip(Exit exit)
        {
            for (int ahead = 1; ahead <= KeepArea.CellOf(world); ahead++)
                if (new Exit(exit.Tile, exit.Dir) { End = exit.Point + exit.Direction * ahead, Heading = exit.Heading } is var moved && HasWayOut(moved, _region)) return moved;
            return null;
        }

        // ---- the ends ----

        /// <summary>A bridge leads from end to end. A road to a bridge of the stage came down if it lay outside, and is laid again.</summary>
        private void FindBridges(List<End> ends, HashSet<int> goOn)
        {
            var decks = world.Prefabs.Where(p => library.Find(p.Name) is { IsBridge: true }).Select(p => PrefabPlacer.Footprint(world, p, library))
                .Where(_region.Overlaps).ToList();
            if (decks.Count == 0) return;
            var bridges = TownGroups.Group(decks).Select(d => (Decks: d.ToList(), Node: NewNode())).ToList();
            foreach (var (deck, node) in bridges.SelectMany(b => b.Decks.Select(d => (d, b.Node))))
                for (int beside = 1; beside <= 3; beside++)
                {
                    for (int x = deck.X0; x < deck.X1; x++) { JoinPaint(node, new(x, deck.Z0 - beside)); JoinPaint(node, new(x, deck.Z1 - 1 + beside)); }
                    for (int z = deck.Z0; z < deck.Z1; z++) { JoinPaint(node, new(deck.X0 - beside, z)); JoinPaint(node, new(deck.X1 - 1 + beside, z)); }
                }
            foreach (var bridge in kept.Roads.Where(r => r.Kind == HighwayKind.Bridge && r.Points.Count == 2 && _region.Keeps(r)))
            {
                Vector2 a = new(bridge.Points[0][0], bridge.Points[0][1]), b = new(bridge.Points[1][0], bridge.Points[1][1]);
                foreach (var (at, from) in new[] { (a, b), (b, a) })
                {
                    var way = Vector2.Normalize(at - from);
                    var inside = at - way * 2;
                    int node = bridges.FirstOrDefault(d => d.Decks.Any(r => r.Contains((int)inside.X, (int)inside.Y)), (Decks: [], Node: -1)).Node;
                    var outside = Enumerable.Range(3, 6).Select(ahead => at + way * ahead).ToList();
                    if (node < 0 || outside.Any(In)) continue;
                    if (outside.Any(p => BuiltRoadAt(world, p) && !ComesDown(p))) goOn.Add(node);
                    else ends.Add(new(node, NewExit(at, way, asphalt: true, bridge: true)));
                }
            }
        }

        /// <summary>A tunnel leads from opening to opening, though its road has no paint between them.</summary>
        private void FindTunnels()
        {
            foreach (var tunnel in _region.Tunnels)
            {
                var line = new TunnelLine(tunnel.Line);
                int node = NewNode();
                for (int beside = 1; beside <= 3; beside++)
                    foreach (float along in new[] { tunnel.Start.Along - beside, tunnel.End.Along + beside })
                    {
                        var (x, z, _) = line.At(along);
                        JoinPaint(node, new((float)x, (float)z));
                    }
            }
        }

        private void FindEdges(List<End> ends, HashSet<int> goOn)
        {
            if (world.Roads is null) return;
            // Nearest first in a fixed order, so the same project gives the same ends.
            var cells = _region.EdgeCells().Where(c => OnRoad(c.X, c.Z) && !towns.Any(t => t.Tiles.Any(r => r.Rect.Contains(c.X, c.Z))))
                .OrderBy(c => c.Z).ThenBy(c => c.X).ToList();
            var left = cells.ToHashSet();
            foreach (var first in cells)
            {
                if (!left.Remove(first)) continue;
                List<(int X, int Z)> crossing = [first];
                for (int i = 0; i < crossing.Count; i++)
                    for (int dz = -2; dz <= 2; dz++)
                        for (int dx = -2; dx <= 2; dx++)
                            if (left.Remove((crossing[i].X + dx, crossing[i].Z + dz))) crossing.Add((crossing[i].X + dx, crossing[i].Z + dz));
                int node = PaintAt(new(first.X, first.Z));
                bool goesOn = crossing.Count(c => Neighbours8.Any(n => !_region.Contains(c.X + n.X, c.Z + n.Z)
                    && new Vector2(c.X + n.X, c.Z + n.Z) is var p && BuiltRoadAt(world, p) && !ComesDown(p))) * 3 > crossing.Count;
                if (goesOn) goOn.Add(node);
                if ((FromTunnel(crossing) ?? Measure(crossing) ?? FromRecord(crossing)) is not var (point, way)) continue;
                // An edge in steps can meet the side of the road in more than one place.
                if (ends.Find(e => Vector2.Distance(e.Exit.Point, point) < 3) is { } same)
                {
                    same.Exit.Used |= goesOn;
                    continue;
                }
                bool asphalt = Enumerable.Range(2, 6).Select(back => point - way * back)
                    .Any(p => BuiltRoadAt(world, p) && world.Roads[(int)p.X, (int)p.Y] == (byte)RoadType.Asphalt);
                bool ofPoi = !asphalt && kept.Pois.Any(p => p.Road is { } r && DistanceTo(r.Points, point) <= OffPoints)
                    && !kept.Roads.Any(r => DistanceTo(r.Points, point) <= OffPoints);
                var exit = NewExit(point, goesOn ? way : TurnedOff(point, way, asphalt), asphalt, ofPoi: ofPoi);
                // Roads to a town can start on the pavement that goes on, but it needs none of its own.
                exit.Used = goesOn;
                ends.Add(new(node, exit));
            }
        }

        /// <summary>
        /// The way out, turned off the edge as little as it takes to get clear of the areas. A road that crosses the edge almost along it
        /// never gets clear straight ahead.
        /// </summary>
        private Vector2 TurnedOff(Vector2 point, Vector2 way, bool asphalt)
        {
            foreach (int degrees in new[] { 0, 15, -15, 30, -30, 45, -45, 60, -60 })
            {
                var turned = Vector2.Transform(way, Matrix3x2.CreateRotation(degrees * MathF.PI / 180));
                for (int ahead = 2; ahead <= LongestLead && point + turned * ahead is var p && !In(p); ahead++)
                    if (ahead >= Lead && _region.DistanceTo((int)p.X, (int)p.Y) >= RoadReach(!asphalt)) return turned;
            }
            return way;
        }

        private static Exit NewExit(Vector2 point, Vector2 way, bool asphalt, bool bridge = false, bool ofPoi = false) =>
            new(new Tile(GridRect.Empty, 0, gateway: asphalt), 0) { End = point, Way = way, IsBridge = bridge, EndsPoiRoad = ofPoi };

        /// <summary>
        /// Whether the paint at a point outside is that of a gravel road of the Wilderness stage. It comes down before the
        /// highways are planned or built.
        /// </summary>
        private bool ComesDown(Vector2 p) => kept.Pois.Any(poi => poi is { Drawn: true, Road: { Points.Count: > 1 } r }
            && r.Points.Any(at => !In(new(at[0], at[1]))) && DistanceTo(r.Points, p) <= r.Radius + 3);

        /// <summary>
        /// The same as <see cref="Measure"/> for the road out of a tunnel, from the tunnel's own line. Often its paint is shorter than it is
        /// wide, which doesn't tell which way it goes.
        /// </summary>
        private (Vector2 Point, Vector2 Way)? FromTunnel(List<(int X, int Z)> crossing)
        {
            const double step = 0.25;
            foreach (var tunnel in _region.Tunnels)
            {
                var line = new TunnelLine(tunnel.Line);
                foreach (var (opening, outward) in new[] { ((double)tunnel.Start.Along, -1), (tunnel.End.Along, 1) })
                {
                    double along = opening + 2 * outward;
                    while (along > 0 && along < line.Length && In(At(along + step * outward))) along += step * outward;
                    // The area can go on past the line that is saved with the tunnel.
                    if (along <= 0 || along >= line.Length) continue;
                    var point = At(along);
                    if (crossing.Any(c => Vector2.Distance(new(c.X + 0.5f, c.Z + 0.5f), point) < 2)) return (point, Vector2.Normalize(point - At(along - 2 * outward)));
                }

                Vector2 At(double along)
                {
                    var (x, z, _) = line.At(along);
                    return new((float)x, (float)z);
                }
            }
            return null;
        }

        /// <summary>
        /// The middle of a road where it meets the edge in these cells, and the way it goes on there. Worked out from the paint, which
        /// a road drawn by hand has too. Null for paint that isn't a road across the edge.
        /// </summary>
        private (Vector2 Point, Vector2 Way)? Measure(List<(int X, int Z)> crossing)
        {
            const int turns = 72;
            var middle = new Vector2((float)crossing.Average(c => c.X) + 0.5f, (float)crossing.Average(c => c.Z) + 0.5f);
            Vector2 Turn(double t) => new((float)Math.Cos(t * 2 * Math.PI / turns), (float)Math.Sin(t * 2 * Math.PI / turns));
            var runs = Enumerable.Range(0, turns).Select(t => Run(middle, Turn(t))).ToArray();
            int longest = Array.IndexOf(runs, runs.Max()), low = longest, high = longest;
            while (high - low < turns / 4 && runs[(low - 1 + turns) % turns] >= runs[longest] * 0.9f) low--;
            while (high - low < turns / 4 && runs[(high + 1) % turns] >= runs[longest] * 0.9f) high++;
            var into = Turn((low + high) / 2.0);

            var at = middle;
            float radius = 0;
            for (int pass = 0; pass < 4; pass++)
            {
                if (Edge(at, into) is not { } edge) return null;
                var across = new Vector2(-into.Y, into.X);
                var sections = new List<(float Along, float Off, float Radius)>();
                for (int along = 1; along <= 80 && sections.Count < 20 && In(edge + into * along); along++)
                    if (Side(edge + into * along, across) is { } left && Side(edge + into * along, -across) is { } right)
                        sections.Add((along, (left - right) / 2, (left + right) / 2));
                if (sections.Count < 5) return null;
                float meanAlong = sections.Average(s => s.Along), meanOff = sections.Average(s => s.Off);
                float slope = sections.Sum(s => (s.Along - meanAlong) * (s.Off - meanOff)) / sections.Sum(s => (s.Along - meanAlong) * (s.Along - meanAlong));
                at = edge + into * meanAlong + across * meanOff;
                into = Vector2.Normalize(into + across * slope);
                radius = sections.Select(s => s.Radius).Order().ElementAt(sections.Count / 2);
            }
            if (Edge(at, into) is not { } point) return null;
            for (float back = 1; back <= 2 * radius + 4; back++)
                if (point + into * back is var p && !OnRoad(p) && !towns.Any(t => t.Tiles.Any(r => r.Rect.Contains((int)p.X, (int)p.Y)))) return null;
            return (point, -into);
        }

        /// <summary>
        /// The same for a road that bends right behind the edge, which the paint doesn't tell. A road of a stage has its line saved.
        /// </summary>
        private (Vector2 Point, Vector2 Way)? FromRecord(List<(int X, int Z)> crossing)
        {
            var cells = crossing.ConvertAll(c => new Vector2(c.X + 0.5f, c.Z + 0.5f));
            var lines = kept.Roads.Where(r => r.Kind != HighwayKind.Bridge).Select(r => r.Points).Concat(kept.Pois.Select(p => p.Road?.Points).OfType<List<float[]>>());
            foreach (var part in lines.SelectMany(_region.Clip).Where(p => p.Count > 1))
                foreach (var line in new[] { part, [.. Enumerable.Reverse(part)] })
                {
                    Vector2 end = new(line[0][0], line[0][1]), back = end;
                    var nearest = cells.MinBy(c => Vector2.DistanceSquared(c, end));
                    if (Vector2.Distance(end, nearest) > OffPoints) continue;
                    for (int i = 1; i < line.Count && Vector2.Distance(back, end) < OffPoints; i++) back = new(line[i][0], line[i][1]);
                    if (Vector2.Distance(back, end) < 1) continue;
                    var into = Vector2.Normalize(back - end);
                    if (Edge(nearest, into) is { } point && Enumerable.Range(1, 6).All(d => OnRoad(point + into * d))) return (point, -into);
                }
            return null;
        }

        /// <summary>The metres of road from a point near the edge.</summary>
        private float Run(Vector2 from, Vector2 way)
        {
            float run = 0;
            for (float d = 0; d <= 60; d++)
                if (OnRoad(from + way * d)) run++;
                else if (d > 8) break;
            return run;
        }

        private Vector2? Edge(Vector2 from, Vector2 into)
        {
            const float step = 0.25f;
            // The middle of a crossing can lie just outside.
            for (int i = 0; i < 40 && !In(from); i++) from += into * step * 2;
            if (!In(from)) return null;
            for (int i = 0; i < 400; i++)
            {
                if (!In(from - into * step)) return from;
                from -= into * step;
            }
            return null;
        }

        /// <summary>The metres to the side of the road, or null where that is not in the areas.</summary>
        private float? Side(Vector2 from, Vector2 way)
        {
            for (float d = 0; d <= WidestRadius; d += 0.5f)
                if (!OnRoad(from + way * d)) return d > 0 && In(from + way * d) ? d : null;
            return null;
        }

        // ---- what leads to what ----

        private bool In(Vector2 p) => _region.Contains((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));

        private bool OnRoad(Vector2 p) => OnRoad((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));

        private bool OnRoad(int x, int z) => _region.Contains(x, z) && world.Roads is { } roads && IsRoad(roads[x, z]);

        private int NewNode()
        {
            _parent.Add(_parent.Count);
            return _parent.Count - 1;
        }

        private int Root(int node)
        {
            while (_parent[node] != node) node = _parent[node] = _parent[_parent[node]];
            return node;
        }

        private void JoinPaint(int node, Vector2 at)
        {
            if (PaintAt(at) is >= 0 and var paint) _parent[Root(paint)] = Root(node);
        }

        /// <summary>The node of the road paint in the areas at a point, or -1.</summary>
        private int PaintAt(Vector2 at)
        {
            int x = (int)MathF.Floor(at.X), z = (int)MathF.Floor(at.Y);
            if (!OnRoad(x, z)) return -1;
            if (Cell(x, z) is > 0 and var known) return known - 1;
            int node = NewNode();
            var open = new Stack<(int X, int Z)>([(x, z)]);
            Cell(x, z) = node + 1;
            while (open.TryPop(out var c))
                foreach (var (dx, dz) in Neighbours8)
                {
                    int nx = c.X + dx, nz = c.Z + dz;
                    if (!OnRoad(nx, nz)) continue;
                    ref int cell = ref Cell(nx, nz);
                    if (cell != 0) continue;
                    cell = node + 1;
                    open.Push((nx, nz));
                }
            return node;
        }

        private ref int Cell(int x, int z) => ref (_paint[x / Block + z / Block * _across] ??= new int[Block * Block])[x % Block + z % Block * Block];
    }
}
