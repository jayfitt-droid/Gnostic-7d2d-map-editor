using System.Numerics;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Generate;

public static partial class HighwayStage
{
    /// <summary>Finds a way through a Keep area from each blocked exit of a town with no way out.</summary>
    internal static (int Opened, int Shut) OpenWaysOut(World world, PrefabLibrary library, List<Town> towns, KeptPlaces kept,
        CancellationToken cancel = default)
    {
        if (!towns.Any(t => t.Exits.Count > 0 && t.Exits.All(e => !HasWayOut(e, kept.Region)))) return default;
        cancel.ThrowIfCancellationRequested();
        var originalExits = towns.ToDictionary(t => t, t => t.Exits.ToList());
        var all = WithKeptRoads(world, library, towns, kept);
        var seen = new HashSet<Town>();
        var cutOff = new List<(List<Exit> Exits, List<Town> Towns)>();
        foreach (var town in towns)
        {
            if (!seen.Add(town)) continue;
            var joined = new List<Town> { town };
            for (int i = 0; i < joined.Count; i++) joined.AddRange(joined[i].Touching.Where(seen.Add));
            var realTowns = joined.Where(originalExits.ContainsKey).ToList();
            if (joined.Any(t => t.KeptRoads is { GoesOn: true } || t.Exits.Any(e => !e.IsClosed))) continue;
            // With no other town, an exit still has somewhere to go if it can join a kept highway.
            if (realTowns.Count == towns.Count && !all.Any(t => t.KeptRoads is not null && !joined.Contains(t)
                && t.Exits.Any(e => e.Tile.Gateway && !e.Used))) continue;
            var exits = realTowns.SelectMany(t => originalExits[t]).ToList();
            if (exits.Count > 0) cutOff.Add((exits, realTowns));
        }
        if (cutOff.Count == 0) return default;

        var finder = new WayOutFinder(world, kept, [.. cutOff.SelectMany(t => t.Exits)], cancel);
        foreach (var (exits, realTowns) in cutOff)
        {
            var centres = finder.OpenExits(exits) ? kept.Region.TownsWithStrips : kept.Region.TownsWithoutStrips;
            centres.UnionWith(realTowns.Select(t => t.Centre));
        }
        foreach (var strip in finder.Strips)
            kept.Region.OpenStrip(strip.Exit.Point, strip.Line, strip.Half, strip.Barred, strip.Country);
        return (kept.Region.TownsWithStrips.Count, kept.Region.TownsWithoutStrips.Count);
    }

    private sealed class WayOutFinder(World world, KeptPlaces kept, List<Exit> exits, CancellationToken cancel)
    {
        private static readonly float[] Leads = [Lead, 40, 50, 60];

        /// <summary>How much longer a way counts where it runs near a gravel road, so that it crosses straight over.</summary>
        private const float NearGravel = 5;

        private readonly KeptRegion _region = kept.Region;
        private readonly int _width = world.Size / Step;
        internal sealed record Strip(Exit Exit, List<Vector2> Line, float Half, KeptRegion Barred, float Cost, bool Country);
        internal List<Strip> Strips { get; } = [];

        private KeptRegion? _barred;
        private List<(KeptRegion Barred, KeptRegion Gravel)>? _crossings;

        internal bool OpenExits(List<Exit> exits)
        {
            int before = Strips.Count;
            var barred = _barred ??= _region.Barred((x, z) => IsWater(x, z) || IsPaint(x, z));
            foreach (var exit in exits)
                if ((Find([exit], country: false, barred) ?? Find([exit], country: true, barred)) is { } strip) Strips.Add(strip);
            if (Strips.Count > before) return true;

            // Only one exit can cross gravel, and it can cross the road of only one POI.
            _crossings ??= [.. GravelOfPois().Select(gravel =>
                (_region.Barred((x, z) => IsWater(x, z) || IsPaint(x, z) && !gravel.Contains(x, z)), gravel))];
            if ((AcrossGravel(country: false) ?? AcrossGravel(country: true)) is not { } crossing) return false;
            Strips.Add(crossing);
            return true;

            Strip? AcrossGravel(bool country)
            {
                Strip? best = null;
                foreach (var (barred, gravel) in _crossings)
                    if (Find(exits, country, barred, gravel) is { } strip && (best is null || strip.Cost < best.Cost)) best = strip;
                return best;
            }
        }

        private bool IsWater(int x, int z) => world.Water is { } water && water[x, z] > 0
            || world.Roads is { } roads && roads[x, z] == (byte)RoadType.Water;

        private bool IsPaint(int x, int z) => BuiltRoadAt(world, new(x, z))
            // An organic town's own paint extends a few metres past the point used for its exit.
            && !exits.Any(e => e.End is not null && e.IsOnWayOut(new(x + 0.5f, z + 0.5f), 3, HighwayRadius));

        /// <summary>The gravel paint that each wilderness POI road laid inside the area.</summary>
        private IEnumerable<KeptRegion> GravelOfPois()
        {
            if (world.Roads is not { } roads) yield break;
            foreach (var road in kept.Pois.Where(p => p.Drawn && p.Road is { Type: RoadType.Gravel }).Select(p => p.Road!))
            {
                var cells = new List<(int X, int Z)>();
                foreach (var (z, x0, count) in GroundRecord.RoadRuns(road.Ground))
                    for (int x = x0; x < x0 + count; x++)
                        if (kept.Region.Contains(x, z) && roads[x, z] == (byte)RoadType.Gravel) cells.Add((x, z));
                if (cells.Count > 0) yield return _region.Only(cells);
            }
        }

        private Strip? Find(List<Exit> exits, bool country, KeptRegion barred, KeptRegion? gravel = null)
        {
            // The planner keeps a road this far from the areas. A smoothed line can come a little nearer.
            float half = RoadReach(country) + Step;
            var from = new Dictionary<int, int>();
            var starts = new Dictionary<int, (Exit Exit, float Lead)>();
            var cost = new Dictionary<int, float>();
            var queue = new PriorityQueue<int, (float, int)>();
            foreach (var exit in exits)
            {
                foreach (float lead in Leads)
                {
                    if (!IsLeadFree(barred, exit, country, lead)) break;
                    int cell = CellAt(exit.Point + exit.Direction * lead);
                    if (cell < 0 || !IsFree(barred, cell, half) || starts.ContainsKey(cell)) continue;
                    starts[cell] = (exit, lead);
                    cost[cell] = lead;
                    queue.Enqueue(cell, (lead, cell));
                    break;
                }
            }
            while (queue.TryDequeue(out int cell, out var at))
            {
                cancel.ThrowIfCancellationRequested();
                if (at.Item1 > cost[cell]) continue;
                var middle = Middle(cell);
                if (!Near(_region, middle, half)) return Follow(cell, from, starts, half, barred, at.Item1, country);
                float height = HeightAt(cell);
                foreach (var (dx, dz) in Neighbours8)
                {
                    int x = cell % _width + dx, z = cell / _width + dz;
                    if (!InsideRoadGrid(x, z, _width)) continue;
                    int next = x + z * _width;
                    float rise = MathF.Abs(HeightAt(next) - height);
                    if (rise > MaxRoadStep(country)) continue;
                    bool diagonal = dx != 0 && dz != 0;
                    float length = diagonal ? 1.414214f : 1;
                    if (gravel is not null && Near(gravel, Middle(next), half)) length *= NearGravel;
                    float reached = at.Item1 + Step * (length + RoadHeightCost(rise, country));
                    if (cost.TryGetValue(next, out float known) && known <= reached || !IsFree(barred, next, half)) continue;
                    if (diagonal && (!IsFree(barred, cell + dx, half) || !IsFree(barred, cell + dz * _width, half))) continue;
                    (cost[next], from[next]) = (reached, cell);
                    queue.Enqueue(next, (reached, next));
                }
            }
            return null;
        }

        private Strip Follow(int cell, Dictionary<int, int> from, Dictionary<int, (Exit Exit, float Lead)> starts,
            float half, KeptRegion barred, float cost, bool country)
        {
            var line = new List<Vector2> { Middle(cell) };
            // A start can be reached from another one, so the way back ends where nothing leads on.
            while (from.TryGetValue(cell, out int before)) line.Add(Middle(cell = before));
            var (exit, lead) = starts[cell];
            for (float ahead = 0; ahead <= lead; ahead += Step / 2f) line.Add(exit.Point + exit.Direction * ahead);
            return new(exit, line, half, barred, cost, country);
        }

        private bool IsLeadFree(KeptRegion barred, Exit exit, bool country, float lead)
        {
            var across = new Vector2(-exit.Direction.Y, exit.Direction.X);
            float radius = country ? CountryRadius : HighwayRadius;
            ReadOnlySpan<float> sides = [0, -radius, radius];
            for (int ahead = 2; ahead <= lead; ahead++)
                foreach (float side in sides)
                    if (exit.Point + exit.Direction * ahead + across * side is var p && (CellAt(p) < 0 || barred.Contains((int)p.X, (int)p.Y))) return false;
            int previous = CellAt(exit.Point);
            for (float ahead = Step; ahead <= lead; ahead += Step)
            {
                int next = CellAt(exit.Point + exit.Direction * ahead);
                if (previous < 0 || next < 0 || MathF.Abs(HeightAt(next) - HeightAt(previous)) > MaxRoadStep(country)) return false;
                previous = next;
            }
            return true;
        }

        private bool IsFree(KeptRegion barred, int cell, float half)
        {
            var p = Middle(cell);
            int x = (int)p.X, z = (int)p.Y;
            return !Near(barred, p, half) && !IsWater(x, z);
        }

        private static bool Near(KeptRegion mask, Vector2 p, float half)
        {
            int radius = (int)MathF.Ceiling(half);
            return mask.Overlaps(new((int)p.X - radius, (int)p.Y - radius, (int)p.X + radius + 1, (int)p.Y + radius + 1));
        }

        private int CellAt(Vector2 p)
        {
            int x = (int)MathF.Floor(p.X / Step), z = (int)MathF.Floor(p.Y / Step);
            return InsideRoadGrid(x, z, _width) ? x + z * _width : -1;
        }

        private float HeightAt(int cell) =>
            World.HeightToMetres(world.Height[cell % _width * Step + Step / 2, cell / _width * Step + Step / 2]);

        private Vector2 Middle(int cell) => new(cell % _width * Step + Step / 2, cell / _width * Step + Step / 2);
    }
}
