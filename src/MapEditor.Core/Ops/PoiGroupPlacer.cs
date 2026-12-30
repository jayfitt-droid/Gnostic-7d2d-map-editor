using System.Buffers;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public sealed record PoiGroupPlan(GridRect Bounds, string? Blocked, int Ground = 0, long Delta = 0,
    double Cut = 0, double Fill = 0, double DeepestCut = 0, double HighestFill = 0, int WetPercent = 0)
{
    public IReadOnlyDictionary<PrefabInstance, GridRect> Replaced { get; init; } = new Dictionary<PrefabInstance, GridRect>();
}

public sealed record PoiGroupPlacement(PoiGroupFile Group, int Ground, IReadOnlyList<PrefabInstance> Placed, int Replaced);

public sealed class PoiGroupPlacer(World world, PrefabLibrary library, IReadOnlyList<StoredPrefabInfo>? stored = null,
    BridgeOwners? bridges = null, List<WildernessPoi>? standingWilderness = null, List<PlacedTunnel>? tunnels = null)
{
    /// <summary>The lowest height for the bottom of a piece, in metres.</summary>
    internal const int LowestPiece = 2;
    internal const string TooLow = "The group would put a prefab under 2 m.";

    /// <summary>The Keep areas with what stands in them. The groups there are not levelled again beside a new one.</summary>
    internal KeptRegion? Kept { get; init; }

    private readonly Dictionary<string, StoredPrefabInfo>? _stored = stored is { Count: > 0 } ? PoiCompatibility.Index(stored) : null;

    private PlacedPoiGroup[] _previewGroups = [];
    private int _previewPrefabs;
    private GroupGroundEdit.GroundPreview? _preview;
    private Grid<ushort>? _previewHeight;
    private int _previewVersion;

    /// <summary>Plans against the live world. Call between edits or from the edit that owns the world.</summary>
    public PoiGroupPlan Plan(PoiGroup group, int x, int z, int turn)
    {
        var (width, depth) = group.Size(turn);
        int left = x - width / 2, bottom = z - depth / 2;
        var bounds = new GridRect(left, bottom, left + width, bottom + depth);
        if (bounds.IsEmpty) return new(bounds, "The group has no available prefabs.");
        if (bounds != bounds.Clamp(world.Size, world.Size)) return new(bounds, "The group would put a prefab outside the map.");

        var layout = group.Layout(turn);
        var site = new PlacedGroupSites.Site(bounds, layout.Runs);
        var plan = CheckSite(site, layout.Members.Where(m => m.Info.IsStreetTile)
            .Select(m => PoiGroup.Offset(m.Bounds, left, bottom)).ToArray());
        if (plan.Blocked is not null) return plan;
        var leaving = plan.Replaced.Keys.ToHashSet();
        var edit = FindEdit(site, leaving);
        var groups = edit.Entries.Select(e => e.Group).ToArray();
        if (!ReferenceEquals(_previewHeight, world.Height) || _previewVersion != world.Height.Version ||
            _previewPrefabs != world.Prefabs.Count || !_previewGroups.SequenceEqual(groups))
        {
            _previewHeight = world.Height;
            _previewVersion = world.Height.Version;
            _previewGroups = groups;
            _previewPrefabs = world.Prefabs.Count;
            var boundsOfRecords = edit.Records.Select(GroundRecord.BoundsOf).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
            _preview = edit.Preview(boundsOfRecords, Layers(standingWilderness));
        }
        return AtGround(plan, site, group.Ground, layout.Members.Select(m => m.Piece.Position.Y), _preview);
    }

    internal PoiGroupPlan CheckSite(PlacedGroupSites.Site site, IReadOnlyList<GridRect> tiles,
        IReadOnlySet<PrefabInstance>? moving = null, Func<PrefabInstance, bool>? bridgePiece = null, bool replaceCovered = true,
        int blend = PrefabPlacer.StreetTileBlend)
    {
        var bounds = site.Bounds;
        if (bounds != bounds.Clamp(world.Size, world.Size)) return new(bounds, "The group would put a prefab outside the map.");
        if (bridges?.Areas(world, library).Any(site.Overlaps) == true) return new(bounds, "The group would overlap a bridge.");
        if (TunnelBuffer.Overlaps(tunnels, site, blend)) return new(bounds, LocalizedText.Shared.Get("Tunnel_NearGroup"));
        var replaced = new Dictionary<PrefabInstance, GridRect>();
        var roots = new List<PrefabInstance>();
        var oldGroups = new HashSet<PlacedPoiGroup>();
        foreach (var group in world.Prefabs.Where(p => p.Group is not null && moving?.Contains(p) != true).GroupBy(p => p.Group!))
            if (PlacedGroupSites.For(world, library, group).Areas.Any(site.Overlaps)) oldGroups.Add(group.Key);

        foreach (var prefab in world.Prefabs)
        {
            if (moving?.Contains(prefab) == true) continue;
            var rect = Footprint(prefab);
            bool wholeGroup = prefab.Group is { } group && oldGroups.Contains(group);
            if (!wholeGroup && !site.Overlaps(rect)) continue;
            var info = library.Find(prefab.Name);
            var facts = _stored?.GetValueOrDefault(prefab.Name) ?? prefab.Group?.Facts?.GetValueOrDefault(prefab.Name);
            // Its level ground would uncover or bury the tunnel, and what it covers is removed.
            if (TunnelPrefabs.IsPiece(prefab.Name)) return new(bounds, "The group would overlap a tunnel.");
            if (IsBridge(prefab) || bridgePiece?.Invoke(prefab) == true) return new(bounds, "The group would overlap a bridge.");
            if (replaceCovered && !wholeGroup && (info?.IsStreetTile ?? facts?.IsStreetTile ?? prefab.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)))
            {
                int cx = rect.X0 + (rect.X1 - rect.X0) / 2, cz = rect.Z0 + (rect.Z1 - rect.Z0) / 2;
                if (!tiles.Any(tile => tile.Contains(cx, cz)))
                    return new(bounds, $"The group would partly overlap {prefab.Name}.");
            }
            replaced.Add(prefab, rect);
            if ((info?.IsPart ?? facts?.IsPart) == false) roots.Add(prefab);
        }
        foreach (var piece in PlacedGroupSites.CaptureRiders(world, library, world.Prefabs, roots, _stored).Keys)
        {
            if (moving?.Contains(piece) == true) continue;
            if (IsBridge(piece) || bridgePiece?.Invoke(piece) == true) return new(bounds, "The group would replace part of a bridge.");
            replaced.TryAdd(piece, Footprint(piece));
        }

        return new(bounds, null) { Replaced = replaced };
    }

    internal PoiGroupPlan AtGround(PoiGroupPlan plan, PlacedGroupSites.Site site, long originalGround,
        IEnumerable<int> heights, GroupGroundEdit.GroundPreview? restored = null, int? keepGround = null)
    {
        var stats = Measure(site.Runs, site.Bounds.X0, site.Bounds.Z0, restored);
        int level = keepGround ?? stats.Level;
        long delta = (long)level - originalGround;
        if (heights.Any(y => y + delta < LowestPiece))
            return plan with { Blocked = TooLow };
        if (heights.Any(y => y + delta > int.MaxValue))
            return plan with { Blocked = "The group would put a prefab too high." };

        return plan with { Ground = level, Delta = delta, Cut = stats.Cut, Fill = stats.Fill,
            DeepestCut = stats.Deepest, HighestFill = stats.Highest, WetPercent = stats.WetPercent };
    }

    private (int Level, double Cut, double Fill, double Deepest, double Highest, int WetPercent)
        Measure(IReadOnlyList<SiteRun> runs, int left, int bottom, GroupGroundEdit.GroundPreview? restored = null)
    {
        const int bins = 1 << 16;
        int[] counts = ArrayPool<int>.Shared.Rent(bins);
        try
        {
            Array.Clear(counts, 0, bins);
            int count = 0, wet = 0;
            var water = world.Water;
            Span<ushort> scratch = restored is null ? [] : stackalloc ushort[world.Size];
            foreach (var run in runs)
            {
                int length = run.X1 - run.X0, z = run.Z + bottom, x = run.X0 + left;
                scoped Span<ushort> heights = world.Height.Row(z).Slice(x, length);
                if (restored is not null)
                {
                    heights.CopyTo(scratch);
                    heights = scratch[..length];
                    restored.CopyRow(x, z, heights);
                }
                count += length;
                if (water is null)
                {
                    foreach (ushort height in heights) counts[height]++;
                }
                else
                {
                    var waters = water.Row(z).Slice(x, length);
                    for (int i = 0; i < length; i++)
                    {
                        int height = heights[i], surface = waters[i];
                        counts[height]++;
                        if (surface > 0 && height <= surface * 257 + 128) wet++;
                    }
                }
            }

            int lo = 0, hi = bins - 1;
            while (counts[lo] == 0) lo++;
            while (counts[hi] == 0) hi--;
            int lower = lo, upper = lo, total = 0;
            for (; upper <= hi; upper++)
            {
                total += counts[upper];
                if (total <= (count - 1) / 2) lower = upper + 1;
                if (total > count / 2) break;
            }
            // Skip empty bins between the lower and upper middle samples.
            while (counts[lower] == 0) lower++;
            int level = (int)Math.Round((lower + upper) / 514d, MidpointRounding.AwayFromZero);
            int target = level * 257;
            long cut = 0, fill = 0;
            for (int i = lo; i <= hi; i++)
                if (i < target) fill += (long)(target - i) * counts[i];
                else cut += (long)(i - target) * counts[i];
            return (level, cut / 257d, fill / 257d, Math.Max(0, hi - target) / 257d,
                Math.Max(0, target - lo) / 257d, wet == 0 ? 0 : (int)Math.Max(1, wet * 100L / count));
        }
        finally { ArrayPool<int>.Shared.Return(counts); }
    }

    public PoiGroupPlacement Place(PoiGroup group, int x, int z, int turn, EditSession session,
        List<WildernessPoi>? wilderness = null, PoiGroupOrigin? stage = null)
    {
        var layout = group.Layout(turn);
        int left = x - layout.Width / 2, bottom = z - layout.Depth / 2;
        var bounds = new GridRect(left, bottom, left + layout.Width, bottom + layout.Depth);
        if (bounds.IsEmpty) throw new EditRefusedException("The group has no available prefabs.");
        var site = new PlacedGroupSites.Site(bounds, layout.Runs);
        var plan = CheckSite(site, layout.Members.Where(m => m.Info.IsStreetTile)
            .Select(m => PoiGroup.Offset(m.Bounds, left, bottom)).ToArray());
        if (plan.Blocked is { } reason) throw new EditRefusedException(reason + " Place the group somewhere else.");
        var leaving = plan.Replaced.Keys.ToHashSet();
        var replacedGroups = leaving.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
        var edit = FindEdit(site, leaving);
        edit.Lift(session, Layers(wilderness ?? standingWilderness));
        plan = AtGround(plan, site, group.Ground, layout.Members.Select(m => m.Piece.Position.Y));
        if (plan.Blocked is { } heightProblem) throw new EditRefusedException(heightProblem + " Place the group somewhere else.");
        var placed = layout.Members.Select(m => new PrefabInstance
        {
            Name = m.Info.Name,
            Position = new Int3(world.GridToWorld(plan.Bounds.X0 + m.Bounds.X0), checked((int)(m.Piece.Position.Y + plan.Delta)),
                world.GridToWorld(plan.Bounds.Z0 + m.Bounds.Z0)),
            Rotation = m.Rotation,
        }).ToArray();

        edit.LevelAgain(session, replacedGroups, extraProtected: site.Areas);
        long order = GroupGroundEdit.NextOrder(world);
        var ground = Level(site, plan.Ground, leaving, session);
        var identity = new PlacedPoiGroup(Guid.NewGuid(), group.File.Name, plan.Ground, ground,
            PlacedGroupSites.Facts(layout.Members.Select(m => m.Info)), Order: order) { Stage = stage };
        PlacedGroupSites.Remember(identity, site);
        foreach (var prefab in placed) prefab.Group = identity;
        var changed = plan.Replaced.Values.Aggregate(plan.Bounds, (bounds, r) => bounds.Union(r)).Clamp(world.Size, world.Size);
        if ((wilderness ?? standingWilderness) is { } pois)
            WildernessStage.ForgetReplacedPrefabs(world, pois, plan.Replaced, changed, session);
        session.TouchList(world.Prefabs, p => p.Clone(), changed);
        world.Prefabs.RemoveAll(plan.Replaced.ContainsKey);
        world.Prefabs.AddRange(placed);
        return new(group.File, plan.Ground, placed, plan.Replaced.Count);
    }

    private GroupGroundEdit FindEdit(PlacedGroupSites.Site site, HashSet<PrefabInstance> leaving) =>
        GroupGroundEdit.Find(world, library, leaving.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet(),
            leaving, [(site, PrefabPlacer.StreetTileBlend)], bridges: bridges, covered: leaving, region: Kept);

    internal IEnumerable<GroupGroundEdit.Layer> Layers(List<WildernessPoi>? pois) =>
        (bridges?.RoadLayers(world, library) ?? []).Concat(pois is null ? [] : GroupGroundEdit.WildernessLayers(pois, world, library))
            .Concat(bridges?.ToolLayers(world, library) ?? [])
            .Concat(tunnels is null ? [] : GroupGroundEdit.TunnelLayers(tunnels));

    internal int TerrainBlend(PlacedGroupSites.Site site, int ground)
    {
        var stats = Measure(site.Runs, site.Bounds.X0, site.Bounds.Z0);
        double difference = Math.Max(stats.Deepest + stats.Level - ground, stats.Highest + ground - stats.Level);
        return Math.Max(TerrainStage.Feather, (int)Math.Ceiling(difference * 4));
    }

    internal byte[] Level(PlacedGroupSites.Site layout, int ground, IReadOnlySet<PrefabInstance> ignore,
        EditSession session, int blend = PrefabPlacer.StreetTileBlend, IEnumerable<GridRect>? extraProtected = null,
        Func<int, int, bool>? sparedRoads = null)
    {
        var b = layout.Bounds;
        var area = new GridRect(b.X0 - blend, b.Z0 - blend, b.X1 + blend, b.Z1 + blend).Clamp(world.Size, world.Size);
        int width = area.X1 - area.X0, height = area.Z1 - area.Z0;
        var mask = new byte[width * height];
        foreach (var r in layout.Runs)
            mask.AsSpan((r.Z + b.Z0 - area.Z0) * width + r.X0 + b.X0 - area.X0, r.X1 - r.X0).Fill(1);
        var site = SiteDistance.Measure(mask, width, height, 1);
        // A nearest-edge distance changes direction abruptly where two edges meet.
        // Soften that change across the wider terrain band and keep both ends of the band fixed.
        int radius = blend >= TerrainStage.Feather ? Math.Min(60, blend / 6) : 0;
        var soft = radius == 0 ? null : SoftenDistances(site, width, height, blend, radius);
        var ignoredGroups = ignore.Select(p => p.Group).OfType<PlacedPoiGroup>().ToHashSet();
        var protectedAreas = world.Prefabs.Where(p => !ignore.Contains(p)).Select(Footprint)
            .Concat(PlacedGroupSites.Read(world, library, ignoredGroups).Areas).Concat(extraProtected ?? []);
        if (bridges is not null) protectedAreas = protectedAreas.Concat(bridges.Areas(world, library));
        var index = new PrefabPlacer.StreetTileIndex(world, PrefabLibrary.Empty, protectedAreas.ToArray(), protectGroups: false);
        // A wide band changes the ground more, so it needs more room to ease in beside what stays.
        int protectedClearance = Math.Clamp(blend / 4, 2 * PrefabPlacer.RoadClearance, 48);
        var protectedDistance = index.DistanceTo(area, null, protectedClearance);
        var roadDistance = PrefabPlacer.RoadDistance(world, area, PrefabPlacer.RoadClearance, sparedRoads);

        return GroundRecord.CaptureGroup(world, area, Draw, SparedRoads());

        List<GroundRecord.GroundRun> SparedRoads()
        {
            List<GroundRecord.GroundRun> runs = [];
            if (roadDistance is null) return runs;
            for (int z = area.Z0; z < area.Z1; z++)
            {
                int rowStart = (z - area.Z0) * width - area.X0;
                for (int x = area.X0; x < area.X1; x++)
                {
                    if (!Spared(rowStart + x)) continue;
                    int start = x;
                    while (x < area.X1 && Spared(rowStart + x)) x++;
                    var values = new int[2 * (x - start)];
                    for (int i = start; i < x; i++) values[2 * (i - start)] = values[2 * (i - start) + 1] = world.Height[i, z];
                    runs.Add(new(4, z, start, x - start, values));
                }
            }
            return runs;

            bool Spared(int i) => roadDistance[i] == 0 && site[i] > 0 && site[i] < blend * blend;
        }

        void Draw(Grid<byte>? water)
        {
            session.Touch(world.Height, area);
            if (water is not null) session.Touch(water, area);
            ushort flat = World.MetresToHeight(ground);
            for (int z = area.Z0; z < area.Z1; z++)
            {
                var row = world.Height.Row(z);
                for (int x = area.X0; x < area.X1; x++)
                {
                    int i = (z - area.Z0) * width + x - area.X0;
                    int d = site[i];
                    if (d >= blend * blend) continue;
                    if (d == 0) row[x] = flat;
                    else if (row[x] != flat)
                    {
                        float clearance = Math.Min((protectedDistance?[i] ?? float.MaxValue) / protectedClearance,
                            (roadDistance?[i] ?? float.MaxValue) / PrefabPlacer.RoadClearance);
                        if (clearance == 0) continue;
                        float distance = MathF.Sqrt(d);
                        if (soft is not null)
                        {
                            float edge = Math.Min(1, Math.Min(distance, blend - distance) / radius);
                            distance += (soft[i] - distance) * edge * edge * (3 - 2 * edge);
                        }
                        float s = PrefabPlacer.BlendFraction(distance / blend, clearance, roadDistance is not null);
                        row[x] = World.MetresToHeight(World.HeightToMetres(row[x]) * s + ground * (1 - s));
                    }
                    if (water is not null && water[x, z] > 0 && World.HeightToMetres(row[x]) - 0.5f > water[x, z])
                        water[x, z] = 0;
                }
            }
        }
    }

    private static float[] SoftenDistances(int[] distances, int width, int height, int band, int radius)
    {
        var horizontal = new float[width * height];
        var softened = new float[horizontal.Length];
        float weight = 1f / (2 * radius + 1);
        Parallel.For(0, height, z =>
        {
            int start = z * width;
            var row = new float[width];
            for (int x = 0; x < width; x++) row[x] = Math.Min(band, MathF.Sqrt(distances[start + x]));
            double sum = 0;
            for (int x = -radius; x <= radius; x++) sum += row[Math.Clamp(x, 0, width - 1)];
            for (int x = 0; x < width; x++)
            {
                horizontal[start + x] = (float)(sum * weight);
                sum += row[Math.Min(width - 1, x + radius + 1)] - row[Math.Max(0, x - radius)];
            }
        });
        Parallel.For(0, width, x =>
        {
            double sum = 0;
            for (int z = -radius; z <= radius; z++) sum += horizontal[Math.Clamp(z, 0, height - 1) * width + x];
            for (int z = 0; z < height; z++)
            {
                softened[z * width + x] = (float)(sum * weight);
                sum += horizontal[Math.Min(height - 1, z + radius + 1) * width + x]
                    - horizontal[Math.Max(0, z - radius) * width + x];
            }
        });
        return softened;
    }

    private bool IsBridge(PrefabInstance p) =>
        (p.Group is null && (library.Find(p.Name)?.IsBridge ?? _stored?.GetValueOrDefault(p.Name)?.IsBridge ??
            PrefabInfo.HasBridgeName(p.Name))) ||
        bridges?.IsBridgePiece(p) == true;

    private GridRect Footprint(PrefabInstance p)
    {
        const int missing = WorldQuery.MissingPrefabSize;
        var (sx, sz) = library.Find(p.Name)?.Footprint(p.Rotation) ??
            _stored?.GetValueOrDefault(p.Name)?.Footprint(p.Rotation) ??
            p.Group?.Facts?.GetValueOrDefault(p.Name)?.Footprint(p.Rotation) ?? (missing, missing);
        int x = world.WorldToGrid(p.Position.X), z = world.WorldToGrid(p.Position.Z);
        return new(x, z, x + sx, z + sz);
    }

}
