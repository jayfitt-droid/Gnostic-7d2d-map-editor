using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Cached closed footprints of the placed groups in a world, in grid metres.</summary>
public sealed class PlacedGroupSites
{
    private static readonly ConditionalWeakTable<PlacedPoiGroup, Site> Cache = new();
    private static readonly PlacedGroupSites Empty = new([]);
    private readonly Site[] _sites;

    private readonly KeptRegion? _region;

    private PlacedGroupSites(Site[] sites, KeptRegion? region = null) => (_sites, _region) = (sites, region);

    /// <summary>These sites and the Keep areas with what stands in them, for a take-down that must spare both.</summary>
    internal PlacedGroupSites With(KeptRegion? region) => region is null ? this : new(_sites, region);

    public static PlacedGroupSites Read(World world, PrefabLibrary? library = null,
        IReadOnlySet<PlacedPoiGroup>? ignore = null)
    {
        var groups = world.Prefabs.Where(p => p.Group is { } group && ignore?.Contains(group) != true)
            .GroupBy(p => p.Group!);
        Site[] sites = groups.Select(g => Cache.GetValue(g.Key,
            _ => Site.From(Footprints(world, library, g.Key, g)))).ToArray();
        return sites.Length == 0 ? Empty : new(sites);
    }

    public bool IsEmpty => _sites.Length == 0 && _region is null;
    public bool Contains(int x, int z)
    {
        foreach (var site in _sites)
            if (site.Contains(x, z)) return true;
        return _region?.Contains(x, z) == true;
    }

    public bool Overlaps(GridRect rect)
    {
        foreach (var site in _sites)
            if (site.Overlaps(rect)) return true;
        return _region?.Overlaps(rect) == true;
    }

    internal IEnumerable<GridRect> Areas => _sites.SelectMany(s => s.Areas);

    /// <summary>What makes up a group's site: the footprints of its members, and the areas its pieces left empty.</summary>
    private static IEnumerable<GridRect> Footprints(World world, PrefabLibrary? library, PlacedPoiGroup group,
        IEnumerable<PrefabInstance> members) => members.Select(p => Footprint(world, p, library)).Concat(group.EmptiedAreas ?? []);

    /// <summary>The box round the group's site.</summary>
    public static GridRect BoundsOf(World world, PrefabLibrary? library, PlacedPoiGroup group, IEnumerable<PrefabInstance> members) =>
        Footprints(world, library, group, members).Aggregate(GridRect.Empty, (bounds, r) => bounds.Union(r));

    /// <summary>
    /// The areas after a quarter turn (<paramref name="turns"/> times, counter-clockwise) and a move that puts
    /// <paramref name="from"/> at <paramref name="to"/>.
    /// </summary>
    internal static IReadOnlyList<GridRect>? MoveAreas(IReadOnlyList<GridRect>? areas, int turns, GridRect from, GridRect to)
    {
        if (areas is null) return null;
        GridRect Turn(GridRect r) => (turns & 3) switch
        {
            1 => new(-r.Z1, r.X0, -r.Z0, r.X1),
            2 => new(-r.X1, -r.Z1, -r.X0, -r.Z0),
            3 => new(r.Z0, -r.X1, r.Z1, -r.X0),
            _ => r,
        };
        var turned = Turn(from);
        return [.. areas.Select(area => PoiGroup.Offset(Turn(area), to.X0 - turned.X0, to.Z0 - turned.Z0))];
    }

    /// <summary>
    /// Gives a group whose pieces were removed or replaced a new record with the same site: the ground stays level, so
    /// nothing else may build on it, and a later move or delete restores all of it. Call it after the change.
    /// </summary>
    internal static PlacedPoiGroup KeepSite(World world, PrefabLibrary library, PlacedPoiGroup group, Site site, IEnumerable<GridRect> emptied)
    {
        var members = world.Prefabs.Where(p => p.Group == group).ToArray();
        var facts = new Dictionary<string, StoredPrefabInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var member in members)
            if (library.Find(member.Name) is { } info) facts[member.Name] = PoiCompatibility.FactsFor(info);
            else if (group.Facts?.GetValueOrDefault(member.Name) is { } known) facts[member.Name] = known;
        var areas = new List<GridRect>(group.EmptiedAreas ?? []);
        foreach (var area in emptied)
            if (!areas.Any(a => a.Union(area) == a)) areas.Add(area);
        var updated = group with { Facts = facts, EmptiedAreas = areas.Count == 0 ? null : areas };
        Remember(updated, site);
        foreach (var member in members) member.Group = updated;
        return updated;
    }

    public static GridRect Footprint(World world, PrefabInstance prefab, PrefabLibrary? library)
    {
        if (prefab.Group is null && library is not null) return PrefabPlacer.Footprint(world, prefab, library);
        var (width, depth) = library?.Find(prefab.Name)?.Footprint(prefab.Rotation) ??
            prefab.Group?.Facts?.GetValueOrDefault(prefab.Name)?.Footprint(prefab.Rotation) ??
            (WorldQuery.MissingPrefabSize, WorldQuery.MissingPrefabSize);
        int x = world.WorldToGrid(prefab.Position.X), z = world.WorldToGrid(prefab.Position.Z);
        return new(x, z, x + width, z + depth);
    }

    internal static Dictionary<PrefabInstance, PrefabInstance> CaptureRiders(World world, PrefabLibrary library,
        IReadOnlyList<PrefabInstance> prefabs, IEnumerable<PrefabInstance> parents,
        IReadOnlyDictionary<string, StoredPrefabInfo>? stored = null)
    {
        var ordered = parents.Select(p => (Prefab: p, Info: library.Find(p.Name),
                Facts: p.Group?.Facts?.GetValueOrDefault(p.Name) ?? stored?.GetValueOrDefault(p.Name)))
            .Where(p => (p.Info?.IsPart ?? p.Facts?.IsPart) == false)
            .OrderByDescending(p => p.Info?.IsStreetTile ?? p.Facts?.IsStreetTile).ToArray();
        var riders = new Dictionary<PrefabInstance, PrefabInstance>();
        if (ordered.Length == 0) return riders;

        var parentsWithAreas = ordered.Select(p =>
        {
            var (width, depth) = p.Info?.Footprint(p.Prefab.Rotation) ?? p.Facts!.Footprint(p.Prefab.Rotation);
            int x = world.WorldToGrid(p.Prefab.Position.X), z = world.WorldToGrid(p.Prefab.Position.Z);
            return (p.Prefab, Area: new GridRect(x, z, x + width, z + depth), Tile: p.Info?.IsStreetTile ?? p.Facts!.IsStreetTile);
        }).ToArray();
        var bounds = parentsWithAreas.Aggregate(GridRect.Empty, (rect, p) => rect.Union(p.Area));
        // A contained prefab's lower corner is always inside its parent's footprint.
        const int bucket = 64;
        var buckets = new Dictionary<(int X, int Z), List<(PrefabInstance Prefab, GridRect Area, bool Part)>>();
        foreach (var p in prefabs)
        {
            int x = world.WorldToGrid(p.Position.X), z = world.WorldToGrid(p.Position.Z);
            // A tunnel under a prefab stays where it is.
            if (p.Group is not null || !bounds.Contains(x, z) || TunnelPrefabs.IsPiece(p.Name) || library.Find(p.Name) is not { IsStreetTile: false } info) continue;
            var (width, depth) = info.Footprint(p.Rotation);
            var key = (x / bucket, z / bucket);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = [];
            list.Add((p, new GridRect(x, z, x + width, z + depth), info.IsPart));
        }
        foreach (var (parent, area, tile) in parentsWithAreas)
        {
            if (riders.ContainsKey(parent)) continue;
            for (int z = area.Z0 / bucket; z <= (area.Z1 - 1) / bucket; z++)
                for (int x = area.X0 / bucket; x <= (area.X1 - 1) / bucket; x++)
                    if (buckets.TryGetValue((x, z), out var list))
                        foreach (var (p, r, part) in list)
                            if (p != parent && (tile || part) && area.Contains(r.X0, r.Z0) && r.X1 <= area.X1 && r.Z1 <= area.Z1)
                                riders.TryAdd(p, parent);
        }
        return riders;
    }

    internal static HashSet<PrefabInstance> Riders(World world, PrefabLibrary library) =>
        CaptureRiders(world, library, world.Prefabs, world.Prefabs.Where(p => p.Group is not null)).Keys.ToHashSet();

    internal static IReadOnlyDictionary<string, StoredPrefabInfo> Facts(IEnumerable<PrefabInfo> infos) =>
        infos.DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(i => i.Name,
            PoiCompatibility.FactsFor, StringComparer.OrdinalIgnoreCase);

    internal static Site For(World world, PrefabLibrary library, IGrouping<PlacedPoiGroup, PrefabInstance> group) =>
        For(world, library, group.Key, group);

    internal static Site For(World world, PrefabLibrary library, PlacedPoiGroup group, IEnumerable<PrefabInstance> members) =>
        Cache.GetValue(group, _ => Site.From(Footprints(world, library, group, members)));

    internal static void Remember(PlacedPoiGroup group, Site site) => Cache.Add(group, site);

    /// <summary>
    /// Turns a group into normal prefabs. Its site stays level: what the generated POIs, roads and tool bridges replaced
    /// there no longer comes back when they are taken down, as nothing protects the site after this.
    /// </summary>
    public static void Ungroup(World world, PrefabLibrary library, PlacedPoiGroup group, EditSession session,
        BridgeOwners? bridges, List<WildernessPoi>? wilderness, List<PlacedTunnel>? tunnels = null)
    {
        var members = world.Prefabs.Where(p => p.Group == group).ToArray();
        if (members.Length == 0) return;
        var site = For(world, library, group, members);
        foreach (var layer in new PoiGroupPlacer(world, library, bridges: bridges, tunnels: tunnels).Layers(wilderness).ToArray())
            if (layer.Grounds.Any(ground => GroundRecord.Touches(ground, site, 0)))
                layer.Replace([.. layer.Grounds.Select(ground => GroundRecord.PinHeights(world, ground, site.Contains))], session);
        session.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty);
        foreach (var member in members) member.Group = null;
    }

    internal static Func<int, int, bool> KeepOnRestore(World world, PrefabLibrary library,
        IReadOnlySet<PlacedPoiGroup> restoring, IReadOnlySet<PrefabInstance> leaving, BridgeOwners? bridges)
    {
        var otherSites = Read(world, library, restoring);
        var protectedAreas = world.Prefabs.Where(p => !leaving.Contains(p) && !TunnelPrefabs.IsPiece(p.Name))
            .Select(p => Footprint(world, p, library)).Concat(bridges?.Areas(world, library) ?? []);
        const int bucket = 64;
        var index = new Dictionary<(int, int), List<GridRect>>();
        foreach (var rect in protectedAreas.Select(r => r.Clamp(world.Size, world.Size)))
        {
            if (rect.IsEmpty) continue;
            for (int z = rect.Z0 / bucket; z <= (rect.Z1 - 1) / bucket; z++)
                for (int x = rect.X0 / bucket; x <= (rect.X1 - 1) / bucket; x++)
                {
                    if (!index.TryGetValue((x, z), out var areas)) index[(x, z)] = areas = [];
                    areas.Add(rect);
                }
        }
        bool Keep(int x, int z)
        {
            if (otherSites.Contains(x, z)) return true;
            if (index.TryGetValue((x / bucket, z / bucket), out var areas))
                foreach (var area in areas)
                    if (area.Contains(x, z)) return true;
            return false;
        }
        return Keep;
    }

    internal sealed record Site(GridRect Bounds, IReadOnlyList<SiteRun> Runs)
    {
        internal static Site From(IEnumerable<GridRect> footprints)
        {
            var rects = footprints.ToArray();
            var bounds = rects.Aggregate(GridRect.Empty, (b, r) => b.Union(r));
            int width = bounds.X1 - bounds.X0, depth = bounds.Z1 - bounds.Z0;
            var site = PoiGroup.CloseSite(width, depth, rects.Select(r => PoiGroup.Offset(r, -bounds.X0, -bounds.Z0)));
            return new(bounds, PoiGroup.ReadRuns(site, width, depth));
        }

        internal Site Turned(int turn, GridRect bounds)
        {
            turn &= 3;
            if (turn == 0) return this with { Bounds = bounds };
            int width = Bounds.X1 - Bounds.X0, depth = Bounds.Z1 - Bounds.Z0;
            int stride = bounds.X1 - bounds.X0;
            var mask = new byte[width * depth];
            foreach (var run in Runs)
            {
                if (turn == 2) mask.AsSpan((depth - 1 - run.Z) * stride + width - run.X1, run.X1 - run.X0).Fill(1);
                else
                {
                    int x = turn == 1 ? depth - 1 - run.Z : run.Z;
                    int start = turn == 1 ? run.X0 : width - run.X1;
                    for (int z = start; z < start + run.X1 - run.X0; z++) mask[z * stride + x] = 1;
                }
            }
            return new(bounds, PoiGroup.ReadRuns(mask, stride, bounds.Z1 - bounds.Z0));
        }

        internal IEnumerable<GridRect> Areas => Runs.Select(r =>
            new GridRect(r.X0 + Bounds.X0, r.Z + Bounds.Z0, r.X1 + Bounds.X0, r.Z + Bounds.Z0 + 1));

        /// <summary>The same cells as <see cref="Areas"/> in fewer rectangles.</summary>
        internal IEnumerable<GridRect> Rectangles() => PoiGroupLayout.Merge(Runs).Select(r => PoiGroup.Offset(r, Bounds.X0, Bounds.Z0));

        internal GridRect BandBounds(int blend) =>
            new(Bounds.X0 - blend, Bounds.Z0 - blend, Bounds.X1 + blend, Bounds.Z1 + blend);

        internal bool BandOverlaps(GridRect rect, int blend)
        {
            if (!GroupGroundEdit.Overlaps(rect, BandBounds(blend))) return false;
            if (blend == 0) return Overlaps(rect);
            int bottom = rect.Z0 - Bounds.Z0 - blend + 1;
            for (int i = FirstRun(bottom); i < Runs.Count && Runs[i].Z + Bounds.Z0 < rect.Z1 + blend - 1; i++)
            {
                var run = Runs[i];
                int z = run.Z + Bounds.Z0;
                int dz = Math.Max(0, Math.Max(rect.Z0 - z, z - rect.Z1 + 1));
                int dx = Math.Max(0, Math.Max(rect.X0 - (run.X1 + Bounds.X0) + 1, run.X0 + Bounds.X0 - rect.X1 + 1));
                if (dx * dx + dz * dz < blend * blend) return true;
            }
            return false;
        }

        internal bool BandOverlaps(Site other, int blend, int otherBlend)
        {
            if (!GroupGroundEdit.Overlaps(BandBounds(blend), other.BandBounds(otherBlend))) return false;
            int reach = Math.Max(0, blend + otherBlend - 1);
            return other.Areas.Any(r => BandOverlaps(r, reach));
        }

        private int FirstRun(int bottom)
        {
            int lo = 0, hi = Runs.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (Runs[mid].Z < bottom) lo = mid + 1;
                else hi = mid;
            }
            return lo;
        }

        internal bool Contains(int x, int z) => Bounds.Contains(x, z) && Overlaps(new(x, z, x + 1, z + 1));

        internal bool Overlaps(GridRect rect)
        {
            if (rect.IsEmpty || rect.X0 >= Bounds.X1 || rect.X1 <= Bounds.X0 || rect.Z0 >= Bounds.Z1 || rect.Z1 <= Bounds.Z0)
                return false;
            for (int i = FirstRun(rect.Z0 - Bounds.Z0); i < Runs.Count && Runs[i].Z + Bounds.Z0 < rect.Z1; i++)
                if (Runs[i].X0 + Bounds.X0 < rect.X1 && Runs[i].X1 + Bounds.X0 > rect.X0) return true;
            return false;
        }
    }
}
