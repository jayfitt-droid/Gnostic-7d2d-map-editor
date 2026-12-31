using System.Collections.Immutable;
using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

public static partial class HighwayStage
{
    private static PathGrid CreatePlanGrid(World world, PrefabLibrary library, HighwayOptions options,
        IReadOnlyList<GridRect>? keepClear = null, bool detach = false, KeptRegion? kept = null, IEnumerable<Town>? towns = null)
    {
        var grid = new PathGrid(world, library, options, detach, kept: kept);
        foreach (var area in keepClear ?? []) grid.KeepClear(area);
        foreach (var prefab in world.Prefabs)
        {
            if (library.Find(prefab.Name) is not { IsStreetTile: true } info) continue;
            grid.ProtectStreet(PrefabPlacer.Footprint(world, info, prefab.Position.X, prefab.Position.Z, prefab.Rotation)
                .Clamp(world.Size, world.Size));
        }
        if (kept is not null)
            foreach (var exit in (towns ?? []).SelectMany(t => t.Exits)) grid.FitLead(exit);
        return grid;
    }

    private static int LastCrossing(IEnumerable<PlannedRoad> roads) => roads.Max(r => r.Crossing) ?? 0;

    private static IEnumerable<PlannedRoad> SaveRoutes(IEnumerable<Planned> roads, IEnumerable<Town> towns,
        int nextCrossing, bool pinned = false)
    {
        var exits = ExitsByPoint(towns);
        bool At(Vector2 point, bool keptRoad) => exits[point].Any(e => e.EndsKeptRoad == keptRoad);
        int approaches = 0;
        foreach (var road in roads)
        {
            PlannedRoadBridge? bridge = null;
            if (road.Bridge is { } b)
            {
                nextCrossing++;
                approaches = 3;
                bridge = new(b.AlongZ, b.Line, b.Start, b.Pieces, b.Y);
            }
            yield return new(road.Kind, [.. road.Points.Select(p => new RoadPlanPoint(p))],
                [.. (bridge is null ? road.Line : road.Points).Select(p => new RoadPlanPoint(p))],
                bridge is null && At(road.Line[0], keptRoad: false), bridge is null && At(road.Line[^1], keptRoad: false),
                bridge, approaches > 0 ? nextCrossing : null, Pinned: pinned)
            {
                StartsAtKeptRoad = bridge is null && At(road.Line[0], keptRoad: true), EndsAtKeptRoad = bridge is null && At(road.Line[^1], keptRoad: true),
            };
            if (approaches > 0) approaches--;
        }
    }

    private static ILookup<Vector2, Exit> ExitsByPoint(IEnumerable<Town> towns) =>
        towns.SelectMany(t => t.Exits).ToLookup(e => e.Point);

    private static (Exit? Start, Exit? End) RoadExits(PlannedRoad road, ILookup<Vector2, Exit> exits) =>
        (road.StartsAtTown || road.StartsAtKeptRoad ? exits[road.Line[0].ToVector()].FirstOrDefault(e => e.EndsKeptRoad == road.StartsAtKeptRoad) : null,
            road.EndsAtTown || road.EndsAtKeptRoad ? exits[road.Line[^1].ToVector()].FirstOrDefault(e => e.EndsKeptRoad == road.EndsAtKeptRoad) : null);

    private static List<Town> CrossingTowns(IEnumerable<PlannedRoad> crossing, ILookup<Vector2, Exit> exits) =>
        crossing.Where(r => r.Bridge is null && !r.Removed)
            .Select(r => RoadExits(r, exits))
            .Select(r => (r.Start ?? r.End)?.Tile.Town).OfType<Town>().ToList();

    private static List<PlannedRoad> KeepPinnedRoads(RoadPlan? previous, ILookup<Vector2, Exit> exits,
        List<string> notes)
    {
        var pinned = previous?.Roads.Where(r => r.Pinned && !r.Removed).ToList() ?? [];
        var approaches = pinned.Where(r => r.Crossing.HasValue).ToLookup(r => r.Crossing);
        bool CutOff(PlannedRoad road)
        {
            if (road.Bridge is not null)
                return CrossingTowns(approaches[road.Crossing], exits).Count != 2;
            var (start, end) = RoadExits(road, exits);
            return (road.StartsAtTown && start is null) || (road.EndsAtTown && end is null) || LostKeptRoad(road, exits);
        }

        if (DropRoads(pinned, CutOff))
            notes.Add("Dropped pinned roads or crossings that no longer meet their town exits.");
        return pinned;
    }

    private static bool DropRoads(List<PlannedRoad> roads, Func<PlannedRoad, bool> isCutOff)
    {
        var cut = roads.Where(isCutOff).ToHashSet();
        if (cut.Count == 0) return false;
        var crossings = cut.Where(r => r.Crossing.HasValue).Select(r => r.Crossing).ToHashSet();
        roads.RemoveAll(r => cut.Contains(r) || crossings.Contains(r.Crossing));
        return true;
    }

    private static bool InTunnelBuffer(PlannedRoad road, IReadOnlyList<PlacedTunnel> tunnels) =>
        road.Bridge is { } b
            ? TunnelBuffer.Overlaps(tunnels, BridgePlan.Footprint(b.AlongZ, b.Line, b.Start, b.Pieces))
            : TunnelBuffer.CrossesRoad(tunnels, road.Line.Select(p => p.ToVector()).ToArray(),
                road.Kind == HighwayKind.Country ? CountryRadius : HighwayRadius, road.StartsAtKeptRoad, road.EndsAtKeptRoad);

    internal static void RefuseRoadsInTunnelBuffer(IEnumerable<PlannedRoad> roads, IReadOnlyList<PlacedTunnel>? tunnels)
    {
        if (tunnels is not { Count: > 0 }) return;
        foreach (var road in roads)
            if (InTunnelBuffer(road, tunnels)) throw TunnelRoadRefusal(road);
    }

    private static EditRefusedException TunnelRoadRefusal(PlannedRoad road) => new(LocalizedText.Shared.Get(road.Bridge is null
        ? "Tunnel_NearPinnedRoad" : "Tunnel_NearPinnedBridge"));

    internal static RoadPlan KeepRoadsOffTunnels(RoadPlan plan, IReadOnlyList<PlacedTunnel>? tunnels)
    {
        if (tunnels is not { Count: > 0 }) return plan;
        var roads = plan.Roads.ToList();
        bool Blocked(PlannedRoad road)
        {
            if (road.Removed || !InTunnelBuffer(road, tunnels)) return false;
            if (road.Pinned) throw TunnelRoadRefusal(road);
            return true;
        }
        return DropRoads(roads, Blocked)
            ? plan with { Roads = [.. roads], Notes = [.. plan.Notes, LocalizedText.Shared.Get("Tunnel_SkippedRoads")] }
            : plan;
    }

    /// <summary>
    /// Nothing is painted inside a placed group's site, so a group put on a planned road would cut the road in two (#836).
    /// </summary>
    private static void RefuseRoadsCutByGroups(IEnumerable<PlannedRoad> planned, PlacedGroupSites sites)
    {
        if (sites.IsEmpty) return;
        var cut = planned.Where(r => r.Bridge is null && IsCutBy(r, sites)).ToList();
        if (cut.Count == 0) return;
        // A new plan keeps the pinned roads, so it doesn't help there.
        throw new EditRefusedException(cut.Any(r => r.Pinned)
            ? "A road that you added or changed crosses a placed POI group. Move the group, or select the road and move or remove it."
            : "A road in this road plan crosses a placed POI group. Make a new road plan, or move the group.");
    }

    /// <summary>
    /// If the site covers the middle half of the road somewhere. A road that only brushes a site stays open, and one that
    /// ends at a street of the group runs along the site's edge there.
    /// </summary>
    private static bool IsCutBy(PlannedRoad road, PlacedGroupSites sites)
    {
        float radius = road.Kind == HighwayKind.Country ? CountryRadius : HighwayRadius;
        Vector2 first = road.Line[0].ToVector(), last = road.Line[^1].ToVector();
        bool Inside(Vector2 p) => sites.Contains((int)MathF.Floor(p.X), (int)MathF.Floor(p.Y));
        for (int i = 1; i < road.Line.Length; i++)
        {
            Vector2 a = road.Line[i - 1].ToVector(), b = road.Line[i].ToVector();
            float length = Vector2.Distance(a, b);
            if (length == 0) continue;
            var along = (b - a) / length;
            var side = new Vector2(-along.Y, along.X) * (radius / 2);
            for (float d = 0; d <= length; d++)
            {
                var p = a + along * d;
                if ((road.StartsAtTown && Vector2.Distance(p, first) <= radius)
                    || (road.EndsAtTown && Vector2.Distance(p, last) <= radius)) continue;
                if (Inside(p) && Inside(p + side) && Inside(p - side)) return true;
            }
        }
        return false;
    }

    /// <summary>Ends of active planned roads that meet neither a town exit nor another road.</summary>
    public static ImmutableArray<(int RoadIndex, RoadPlanPoint End)> OpenRoadEnds(World world, RoadPlan plan)
    {
        var ends = ImmutableArray.CreateBuilder<(int, RoadPlanPoint)>();
        for (int i = 0; i < plan.Roads.Length; i++)
        {
            var road = plan.Roads[i];
            if (road.Removed) continue;
            foreach (var end in OpenEnds(world, road, plan.Roads))
                ends.Add((i, end));
        }
        return ends.ToImmutable();
    }

    private static IEnumerable<RoadPlanPoint> OpenEnds(World world, PlannedRoad road, IEnumerable<PlannedRoad> roads) =>
        RoadEnds(road).Where(end => !BuiltRoadAt(world, end.ToVector())
            && !roads.Any(other => RoadMeetsEnd(road, other, end)));

    private static IEnumerable<RoadPlanPoint> RoadEnds(PlannedRoad road)
    {
        if (road.Bridge is not null) yield break;
        if (!road.StartsAtTown && !road.StartsAtKeptRoad) yield return road.Line[0];
        if (!road.EndsAtTown && !road.EndsAtKeptRoad) yield return road.Line[^1];
    }

    private static bool RoadMeetsEnd(PlannedRoad road, PlannedRoad other, RoadPlanPoint end)
    {
        if (ReferenceEquals(road, other) || other.Removed) return false;
        if (other.Bridge is not null && (road.Crossing is null || road.Crossing != other.Crossing)) return false;
        var line = other.Line;
        const float tolerance = 0.01f;
        var point = end.ToVector();
        for (int i = 1; i < line.Length; i++)
        {
            var a = line[i - 1];
            var b = line[i];
            if (end.X < Math.Min(a.X, b.X) - tolerance || end.X > Math.Max(a.X, b.X) + tolerance
                || end.Z < Math.Min(a.Z, b.Z) - tolerance || end.Z > Math.Max(a.Z, b.Z) + tolerance) continue;
            if (DistanceToSegment(point, a.ToVector(), b.ToVector()) <= tolerance) return true;
        }
        return false;
    }

    private static IEnumerable<PlannedRoad> RoadConnections(PlannedRoad start, IReadOnlyList<PlannedRoad> roads,
        bool bothWays = false)
    {
        var visited = new HashSet<PlannedRoad>(ReferenceEqualityComparer.Instance) { start };
        var pending = new Queue<PlannedRoad>();
        pending.Enqueue(start);
        while (pending.TryDequeue(out var road))
        {
            yield return road;
            var ends = RoadEnds(road).ToArray();
            if (!bothWays && ends.Length == 0 && road.Crossing is null) continue;
            foreach (var other in roads)
            {
                if (other.Removed || visited.Contains(other)) continue;
                if ((road.Crossing is not null && road.Crossing == other.Crossing)
                    || ends.Any(end => RoadMeetsEnd(road, other, end))
                    || (bothWays && RoadEnds(other).Any(end => RoadMeetsEnd(other, road, end))))
                {
                    visited.Add(other);
                    pending.Enqueue(other);
                }
            }
        }
    }

    private static ImmutableArray<PlannedRoad> PinRoadConnections(ImmutableArray<PlannedRoad> roads, PlannedRoad start)
    {
        var connected = RoadConnections(start, roads).ToHashSet(ReferenceEqualityComparer.Instance);
        return [.. roads.Select(r => !r.Pinned && connected.Contains(r) ? r with { Pinned = true } : r)];
    }

    private static List<Planned> RestorePinnedRoads(PathGrid grid, ILookup<Vector2, Exit> exits,
        IReadOnlyList<PlannedRoad> roads, BridgeKit? kit)
    {
        var crossings = roads.Where(r => r.Crossing.HasValue).ToLookup(r => r.Crossing);
        var fixedRoads = new List<Planned>();
        foreach (var road in roads)
        {
            var points = road.Points.Select(p => p.ToVector()).ToList();
            if (road.Bridge is { } bridge)
            {
                var plan = bridge.WithKit(kit ?? throw new EditRefusedException("The game's bridge prefabs are needed to keep the bridges you added or changed. Check the game folder."));
                HoldBridge(grid, plan);
                var towns = CrossingTowns(crossings[road.Crossing], exits);
                fixedRoads.Add(new Planned(road.Kind, points, towns[0], towns[1]) { Bridge = plan });
                continue;
            }
            var line = road.Line.Select(p => p.ToVector()).ToList();
            var (start, end) = RoadExits(road, exits);
            if (start is not null) start.Used = true;
            if (end is not null) end.Used = true;
            var from = start?.Tile.Town;
            var to = end?.Tile.Town;
            if (from is not null && !road.EndsAtTown && !road.EndsAtKeptRoad && road.Crossing is null)
            {
                to = RoadConnections(road, roads).Skip(1)
                    .Select(other => RoadExits(other, exits))
                    .SelectMany(other => new[] { other.Start?.Tile.Town, other.End?.Tile.Town })
                    .FirstOrDefault(town => town is not null && town != from);
            }
            fixedRoads.Add(new Planned(road.Kind, points, from, to)
                { Line = line, Cells = [.. line.Select(grid.CellOf)], JoinsRoad = road.JoinedByHand && end is null && to is not null });
        }
        return fixedRoads;
    }

    internal static RoadPlan UpdateRoadWarnings(World world, RoadPlan plan, IReadOnlyList<Town> towns, KeptRegion? region = null, bool building = false)
    {
        var exits = ExitsByPoint(towns);
        var connected = new HashSet<Town>();
        // One town with kept roads: connected if those lead on.
        var toKeptRoads = new List<HashSet<Town>>();
        var reachedThroughStrip = new HashSet<Town>();
        var roads = plan.Roads.Where(r => !r.Removed).ToList();
        var visited = new HashSet<PlannedRoad>(ReferenceEqualityComparer.Instance);
        foreach (var start in roads)
        {
            if (visited.Contains(start)) continue;
            var reachedTowns = new HashSet<Town>();
            var stripTowns = new HashSet<Town>();
            bool reachesBuiltRoad = false, reachesOutsideRoad = false, hasOpenEnd = false;
            // Traffic can pass both ways through a junction, even if only one road ends there.
            foreach (var road in RoadConnections(start, roads, bothWays: true))
            {
                visited.Add(road);
                reachesBuiltRoad = reachesBuiltRoad || RoadEnds(road).Any(end => BuiltRoadAt(world, end.ToVector()));
                hasOpenEnd = hasOpenEnd || OpenEnds(world, road, roads).Any();
                if (road.Bridge is not null) continue;
                var (from, to) = RoadExits(road, exits);
                if (from is not null) reachedTowns.Add(from.Tile.Town);
                if (to is not null) reachedTowns.Add(to.Tile.Town);
                if (region?.HasStrips != true) continue;
                if (from is not null && region.OpenedExit(from.Point)) stripTowns.Add(from.Tile.Town);
                if (to is not null && region.OpenedExit(to.Point)) stripTowns.Add(to.Tile.Town);
                reachesOutsideRoad |= from is null && BuiltRoadAt(world, road.Line[0].ToVector())
                    || to is null && BuiltRoadAt(world, road.Line[^1].ToVector());
            }
            int realTowns = reachedTowns.Count(t => t.KeptRoads is null);
            if (reachesOutsideRoad || realTowns > 1 || reachedTowns.Any(t => t.KeptRoads is not null))
                reachedThroughStrip.UnionWith(stripTowns);
            // A group with no open end is a whole road, for example a ring road between two exits of one city.
            if (reachesBuiltRoad || realTowns > 1) connected.UnionWith(reachedTowns);
            else if (reachedTowns.Any(t => t.KeptRoads is not null)) toKeptRoads.Add(reachedTowns);
            else if (!hasOpenEnd) connected.UnionWith(reachedTowns);
        }
        AddKeptRoads();
        connected.UnionWith(towns.Where(t => t.KeptRoads is null && t.Exits.Any(e => !e.LeadsIntoArea && BuiltRoadAt(world, e.Point + Outward(e.Heading) * e.RoadAhead))));
        // A town also has a road if its streets run into a town that has one.
        var reached = new Queue<Town>(connected);
        while (reached.TryDequeue(out var town))
            foreach (var other in town.Touching)
                if (connected.Add(other)) reached.Enqueue(other);
        var notes = plan.Notes;
        if (region is not null || building)
        {
            // A plan with this note has tried already. A new one would find no more.
            bool tried = notes.Any(n => IsNoteOf(n, "KeepArea_NoWayOutside"));
            notes = [.. notes.Where(n => !IsWayOutNote(n))];
            if (region is not null)
            {
                int opened = 0, shut = region.TownsWithoutStrips.Count, outside = 0, replan = 0;
                reachedThroughStrip.IntersectWith(connected);
                var throughStrip = new Queue<Town>(reachedThroughStrip);
                while (throughStrip.TryDequeue(out var town))
                    foreach (var other in town.Touching)
                        if (reachedThroughStrip.Add(other)) throughStrip.Enqueue(other);
                foreach (var town in towns.Where(t => region.TownsWithStrips.Contains(t.Centre)))
                {
                    if (reachedThroughStrip.Contains(town)) opened++;
                    else if (building && !tried) replan++;
                    else outside++;
                }
                if (opened > 0) notes = notes.Add(LocalizedText.Shared.Plural("KeepArea_WaysOpened", opened));
                if (shut > 0) notes = notes.Add(LocalizedText.Shared.Plural("KeepArea_TownsCutOff", shut));
                if (outside > 0) notes = notes.Add(LocalizedText.Shared.Plural("KeepArea_NoWayOutside", outside));
                if (replan > 0)
                {
                    notes = notes.Remove(LocalizedText.Shared.Get("KeepArea_SkippedRoads"));
                    notes = notes.Add(LocalizedText.Shared.Plural("KeepArea_PlanWaysOut", replan));
                }
            }
        }
        return plan with
        {
            Notes = notes,
            Unconnected = [.. towns.Where(t => t.KeptRoads is null && !connected.Contains(t))
                .Select(t => new RoadPlanPoint(t.Centre))],
        };

        // Kept roads connect what they lead to when they go on outside, or lead to more than one town.
        void AddKeptRoads()
        {
            var parts = toKeptRoads.Concat(towns.Where(t => t.KeptRoads is not null).Select(t => new HashSet<Town>([t, .. t.Touching]))).ToList();
            for (int i = 0; i < parts.Count; i++)
                for (int k = parts.Count - 1; k > i; k--)
                    if (parts[k].Any(t => t.KeptRoads is not null && parts[i].Contains(t)))
                    {
                        parts[i].UnionWith(parts[k]);
                        parts.RemoveAt(k);
                        k = parts.Count;
                    }
            foreach (var part in parts)
                if (part.Count(t => t.KeptRoads is null) > 1 || part.Any(t => t.KeptRoads?.GoesOn == true || connected.Contains(t))) connected.UnionWith(part);
        }
    }

    private static bool IsWayOutNote(string note) => IsNoteOf(note, "KeepArea_WaysOpened") || IsNoteOf(note, "KeepArea_TownsCutOff")
        || IsNoteOf(note, "KeepArea_NoWayOutside") || IsNoteOf(note, "KeepArea_PlanWaysOut");

    private static bool IsNoteOf(string note, string key)
    {
        foreach (var form in new[] { "_one", "_other" })
        {
            var parts = LocalizedText.Shared.Get(key + form).Split("{0}");
            if (parts.Length == 2 && note.StartsWith(parts[0], StringComparison.Ordinal)
                && note.EndsWith(parts[1], StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool BuiltRoadAt(World world, Vector2 point) => world.Roads is { } roads
        && point.X >= 0 && point.Y >= 0 && point.X < world.Size && point.Y < world.Size
        && IsRoad(roads[(int)point.X, (int)point.Y]);

    /// <summary>The closest planned road within the given reach, including a removed road.</summary>
    public static int? HitRoad(RoadPlan plan, RoadPlanPoint point, float reach) => NearestRoad(plan, point, reach)?.Index;

    public static (int Index, RoadPlanPoint Point)? NearestRoad(RoadPlan plan, RoadPlanPoint point, float reach,
        bool includeRemoved = true)
    {
        (int, RoadPlanPoint)? best = null;
        for (int i = 0; i < plan.Roads.Length; i++)
        {
            var road = plan.Roads[i];
            if (road.Removed && !includeRemoved) continue;
            var line = road.Line;
            for (int j = 1; j < line.Length; j++)
            {
                var nearest = NearestOnSegment(point.ToVector(), line[j - 1].ToVector(), line[j].ToVector());
                float distance = Vector2.Distance(point.ToVector(), nearest);
                if (distance >= reach) continue;
                reach = distance;
                best = (i, new(nearest));
            }
        }
        return best;
    }

    /// <summary>The built town with a street tile under the point.</summary>
    public static int? HitTown(IEnumerable<Town> towns, RoadPlanPoint point) =>
        towns.FirstOrDefault(t => t.Tiles.Any(tile => point.X >= tile.Rect.X0 && point.X < tile.Rect.X1
            && point.Z >= tile.Rect.Z0 && point.Z < tile.Rect.Z1))?.Id;

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b) =>
        Vector2.Distance(point, NearestOnSegment(point, a, b));

    private static Vector2 NearestOnSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        var delta = b - a;
        float lengthSquared = delta.LengthSquared();
        float t = lengthSquared == 0 ? 0 : Math.Clamp(Vector2.Dot(point - a, delta) / lengthSquared, 0, 1);
        return a + t * delta;
    }

    /// <summary>
    /// A prepared road or town-join edit. Searches use the ground as it was when the edit was prepared.
    /// Dispose the context once all searches have finished.
    /// </summary>
    public sealed class RoadEditContext : IDisposable
    {
        private readonly PathGrid grid;
        private readonly List<Town> towns;
        private readonly ILookup<Vector2, Exit> exits;
        private readonly BridgeKit? kit;
        private readonly HighwayOptions options;
        private readonly byte seaLevel;
        private readonly int size;
        private readonly int? roadIndex;
        private readonly ImmutableArray<PlannedRoad> otherRoads;

        internal RoadEditContext(World world, PrefabLibrary library, HighwayOptions options, byte seaLevel,
            RoadPlan plan, List<Town> towns, int? roadIndex, IReadOnlyList<GridRect>? keepClear, KeptRegion? kept = null)
        {
            Source = plan;
            this.towns = towns;
            this.options = options;
            this.seaLevel = seaLevel;
            this.roadIndex = roadIndex;
            size = world.Size;
            kit = BridgeKit.From(library);
            exits = ExitsByPoint(towns);
            otherRoads = roadIndex is not int index ? plan.Roads : plan.Roads[index].Bridge is not null
                ? plan.Roads.RemoveAll(r => r.Crossing == plan.Roads[index].Crossing)
                : plan.Roads.RemoveAt(index);
            grid = CreateEditGrid(world, library, options, otherRoads, exits, kit, RoundOutskirts(towns, keepClear),
                roadIndex is int selected && plan.Roads[selected].Bridge is not null, kept, towns);
            this.kept = kept;
        }

        public RoadPlan Source { get; }

        private readonly KeptRegion? kept;

        /// <summary>Refuses a result with a new or changed road that goes into a Keep area, as one from an older plan can.</summary>
        internal void RefuseRoadsInAreas(RoadPlan result)
        {
            if (kept is not null) HighwayStage.RefuseRoadsInAreas(result, result.Roads.Except(Source.Roads).Where(r => !r.Removed), towns, kept);
        }

        public void Dispose() => grid.Dispose();

        /// <summary>The bare ground the bridge search reads at a point (grid metres), for tests.</summary>
        internal float? BridgeGroundAt(Vector2 p) => grid.GroundAt(p);

        internal RoadPlan UpdateWarnings(World world, RoadPlan result) => UpdateRoadWarnings(world, result, towns);

        public RoadPlan? JoinTowns(int from, int to, CancellationToken cancel = default)
        {
            if (roadIndex is not null || from == to || (uint)from >= towns.Count || (uint)to >= towns.Count) return null;
            var a = towns[from];
            var b = towns[to];
            // Kept roads join them already.
            if (a.Touching.Any(t => t.KeptRoads is not null && b.Touching.Contains(t))) return null;
            var added = FindTownJoin(grid, a, b, unusedExitsOnly: true, cancel) is { } join
                ? [new Planned(join.Country ? HighwayKind.Country : HighwayKind.JoinUp, join.Road, a, b)]
                : options.Bridges && kit is not null ? PlanBridge(grid, kit, a, b, options, seaLevel, unusedExitsOnly: true, reserve: false) : null;
            if (added is null) return null;
            return Source with
            {
                Roads = Source.Roads.AddRange(SaveRoutes(added, towns, LastCrossing(Source.Roads), pinned: true)),
            };
        }

        public RoadPlan? JoinTownToRoad(int from, int target, RoadPlanPoint cursor, CancellationToken cancel = default)
        {
            if (roadIndex is not null || (uint)from >= towns.Count || (uint)target >= Source.Roads.Length) return null;
            var road = Source.Roads[target];
            var point = cursor.ToVector();
            if (road.Removed || road.Bridge is not null || (grid.Flags[grid.CellOf(point)] & PathGrid.NoJoin) != 0)
                return null;

            bool country = road.Kind == HighwayKind.Country;
            var obstacles = PathGrid.NoJoin | PathGrid.Blocked | (country ? PathGrid.CountryClearance : PathGrid.HighwayClearance);
            var goals = new Dictionary<int, Vector2>();
            // A shared cell can be indexed to a different road. Use points from this road's own centreline.
            var targetPoints = road.Line.Select(p => p.ToVector()).OrderBy(p => Vector2.DistanceSquared(p, point)).ToArray();
            if (targetPoints.Length == 0 || (grid.Flags[grid.CellOf(targetPoints[0])] & PathGrid.NoJoin) != 0) return null;
            foreach (var candidate in targetPoints)
            {
                int cell = grid.CellOf(candidate);
                if ((grid.Flags[cell] & obstacles) != 0
                    || goals.Keys.Any(g => Vector2.Distance(grid.Centre(g), grid.Centre(cell)) < 60)) continue;
                goals.Add(cell, candidate);
                if (goals.Count == 6) break;
            }
            if (goals.Count == 0) return null;

            (Vector2, Vector2, Exit?) OnRoad(int cell) => (goals[cell], goals[cell], null);
            var goalCells = goals.Keys.ToArray();
            var ways = WaysOut(towns[from]).Where(e => !e.Used).OrderBy(e => Vector2.DistanceSquared(e.Point, point)).Take(2).ToList();
            var best = Join(ways);
            if (best is null && !country)
            {
                // A Keep area can leave room for only a country road.
                country = true;
                best = Join(ways.Where(e => e.CountryOnly));
            }
            if (best is null) return null;

            var added = new PlannedRoad(country ? HighwayKind.Country : HighwayKind.JoinUp,
                [.. best.Points.Select(p => new RoadPlanPoint(p))], [.. best.Line.Select(p => new RoadPlanPoint(p))],
                StartsAtTown: !best.From.EndsKeptRoad, EndsAtTown: false, Pinned: true, JoinedByHand: true) { StartsAtKeptRoad = best.From.EndsKeptRoad };
            return Source with { Roads = PinRoadConnections(Source.Roads, road).Add(added) };

            RoadRoute? Join(IEnumerable<Exit> exits)
            {
                RoadRoute? shortest = null;
                foreach (var exit in exits)
                {
                    cancel.ThrowIfCancellationRequested();
                    var route = FindRoad(grid, exit, goalCells, country, OnRoad, country ? GravelClimb : null);
                    if (route is null && country) route = FindRoad(grid, exit, goalCells, true, OnRoad);
                    if (route is not null && (shortest is null || route.Length < shortest.Length)) shortest = route;
                }
                return shortest;
            }
        }

        public RoadPlan? ChangeRoute(RoadPlanPoint via, CancellationToken cancel = default)
        {
            if (roadIndex is not int index || !(via.X >= 0 && via.X < size && via.Z >= 0 && via.Z < size)) return null;
            var road = Source.Roads[index];
            var point = via.ToVector();
            if (road.Bridge is not null)
            {
                if (kit is null) return null;
                var crossingTowns = CrossingTowns(Source.Roads.Where(r => r.Crossing == road.Crossing), exits);
                return crossingTowns.Count == 2 ? ReplaceWithCrossing(crossingTowns[0], crossingTowns[1]) : null;
            }

            var start = road.Line[0].ToVector();
            var end = road.Line[^1].ToVector();
            var (startExit, endExit) = RoadExits(road, exits);
            var startLead = startExit?.LeadPoint ?? start;
            var endLead = endExit?.LeadPoint ?? end;
            List<Vector2> toStartLead = [start, .. startExit is null ? [] : OnLead(startExit), startLead];
            if (road.Crossing is not null
                && otherRoads.FirstOrDefault(r => r.Crossing == road.Crossing && r.Bridge is not null)?.Bridge is { } bridge)
            {
                int sign = (bridge.AlongZ ? end.Y : end.X) == bridge.Start ? -1 : 1;
                endLead = end + (bridge.AlongZ ? new Vector2(0, sign) : new Vector2(sign, 0)) * ApproachRun;
            }
            List<Vector2> fromEndLead = [endLead, .. endExit is null ? [] : OnLead(endExit).Reverse(), end];
            bool country = road.Kind == HighwayKind.Country;
            var climb = country ? GravelClimb : null;
            var route = Via(climb) ?? (country ? Via(null) : null);
            if (route is null)
                return options.Bridges && kit is not null && startExit is not null && endExit is not null
                    ? ReplaceWithCrossing(startExit.Tile.Town, endExit.Tile.Town) : null;
            var replacement = road with { Points = [.. route.Value.Points.Select(p => new RoadPlanPoint(p))],
                Line = [.. route.Value.Line.Select(p => new RoadPlanPoint(p))], Pinned = true };
            var roads = Source.Roads.SetItem(index, replacement);
            return Source with { Roads = PinRoadConnections(roads, replacement) };

            (List<Vector2> Points, List<Vector2> Line)? Via(Climb? limit)
            {
                int middle = grid.CellOf(point);
                if ((grid.Flags[middle] & PathGrid.Blocked) != 0) return null;
                foreach (bool clear in new[] { false, true })
                {
                    cancel.ThrowIfCancellationRequested();
                    var first = FindPath(grid, grid.CellOf(startLead), [middle], country, clear, limit);
                    var last = FindPath(grid, middle, [grid.CellOf(endLead)], country, clear, limit);
                    if (first is null || last is null) continue;
                    List<Vector2> a = [.. toStartLead, .. Inner(grid, first, startLead, point), point];
                    List<Vector2> b = [point, .. Inner(grid, last, point, endLead), .. fromEndLead];
                    RoundOffCorners(a, country);
                    RoundOffCorners(b, country);
                    float rounding = RoadOp.CornerRounding(country ? RoadType.Gravel : RoadType.Asphalt);
                    // Round the two legs separately so smoothing keeps the point the user dragged.
                    List<Vector2> line = [.. RoadOp.Centreline(a, rounding), .. RoadOp.Centreline(b, rounding).Skip(1)];
                    if (grid.IsClear(line, country, startExit, endExit)) return ([.. a, .. b.Skip(1)], line);
                    if (!clear) continue;
                    List<Vector2> points = [.. toStartLead, .. first.Select(grid.Centre), point,
                        .. last.Skip(1).Select(grid.Centre), .. fromEndLead];
                    line = RoadOp.Centreline(points, 0);
                    if (grid.IsClear(line, country, startExit, endExit)) return (points, line);
                }
                return null;
            }

            RoadPlan? ReplaceWithCrossing(Town a, Town b)
            {
                cancel.ThrowIfCancellationRequested();
                if (PlanBridge(grid, kit!, a, b, options, seaLevel, point, unusedExitsOnly: true, reserve: false) is not { } crossing) return null;
                return Source with
                {
                    Roads = otherRoads.AddRange(SaveRoutes(crossing, towns, LastCrossing(otherRoads), pinned: true)),
                };
            }
        }
    }

    private static PathGrid CreateEditGrid(World world, PrefabLibrary library, HighwayOptions options,
        IEnumerable<PlannedRoad> roads, ILookup<Vector2, Exit> exits, BridgeKit? kit, IReadOnlyList<GridRect>? keepClear, bool movesBridge,
        KeptRegion? kept, IEnumerable<Town> towns)
    {
        var grid = CreatePlanGrid(world, library, options, keepClear, detach: true, kept, towns);
        foreach (var road in roads.Where(r => !r.Removed))
        {
            if (road.Bridge is { } bridge)
            {
                if (kit is not null) HoldBridge(grid, bridge.WithKit(kit));
                else grid.MarkNoJoin(BridgePlan.Footprint(bridge.AlongZ, bridge.Line, bridge.Start, bridge.Pieces));
            }
            else
            {
                var (start, end) = RoadExits(road, exits);
                if (start is not null) start.Used = true;
                if (end is not null) end.Used = true;
                grid.IndexRoad([.. road.Line.Select(p => p.ToVector())]);
            }
        }
        if (kit is not null && (options.Bridges || movesBridge)) grid.FreezeBridgeGround(world);
        return grid;
    }
}
