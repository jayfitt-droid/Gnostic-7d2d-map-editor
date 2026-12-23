using System.Buffers;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public sealed record PoiGroupPlan(GridRect Bounds, string? Blocked, int Ground = 0, long Delta = 0,
    double Cut = 0, double Fill = 0, double DeepestCut = 0, double HighestFill = 0, int WetPercent = 0)
{
    public IReadOnlyDictionary<PrefabInstance, GridRect> Replaced { get; init; } = new Dictionary<PrefabInstance, GridRect>();
}

public sealed record PoiGroupPlacement(PoiGroupFile Group, int Ground, IReadOnlyList<PrefabInstance> Placed, int Replaced);

public sealed class PoiGroupPlacer(World world, PrefabLibrary library, IReadOnlyList<StoredPrefabInfo>? stored = null,
    BridgeOwners? bridges = null)
{
    private readonly Dictionary<string, StoredPrefabInfo>? _stored = stored is { Count: > 0 } ? PoiCompatibility.Index(stored) : null;

    /// <summary>Plans against the live world. Call between edits or from the edit that owns the world.</summary>
    public PoiGroupPlan Plan(PoiGroup group, int x, int z, int turn)
    {
        var (width, depth) = group.Size(turn);
        int left = x - width / 2, bottom = z - depth / 2;
        var bounds = new GridRect(left, bottom, left + width, bottom + depth);
        if (bounds.IsEmpty) return new(bounds, "The group has no available prefabs.");
        if (bounds != bounds.Clamp(world.Size, world.Size)) return new(bounds, "The group would put a prefab outside the map.");

        var layout = group.Layout(turn);
        bool HitsSite(GridRect rect)
        {
            if (!Overlaps(bounds, rect)) return false;
            var runs = layout.Runs;
            int lo = 0, hi = runs.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (runs[mid].Z + bottom < rect.Z0) lo = mid + 1;
                else hi = mid;
            }
            for (int i = lo; i < runs.Count && runs[i].Z + bottom < rect.Z1; i++)
                if (runs[i].X0 + left < rect.X1 && runs[i].X1 + left > rect.X0) return true;
            return false;
        }

        if (bridges?.Areas(world, library).Any(HitsSite) == true) return new(bounds, "The group would overlap a bridge.");
        var replaced = new Dictionary<PrefabInstance, GridRect>();
        var roots = new List<PrefabInstance>();
        foreach (var prefab in world.Prefabs)
        {
            var rect = Footprint(prefab);
            if (!HitsSite(rect)) continue;
            var info = library.Find(prefab.Name);
            var facts = _stored?.GetValueOrDefault(prefab.Name);
            if (IsBridge(prefab)) return new(bounds, "The group would overlap a bridge.");
            if (info?.IsStreetTile ?? facts?.IsStreetTile ?? prefab.Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase))
            {
                int cx = rect.X0 + (rect.X1 - rect.X0) / 2 - left, cz = rect.Z0 + (rect.Z1 - rect.Z0) / 2 - bottom;
                if (!layout.Members.Any(m => m.Info.IsStreetTile && m.Bounds.Contains(cx, cz)))
                    return new(bounds, $"The group would partly overlap {prefab.Name}.");
            }
            replaced.Add(prefab, rect);
            if ((info?.IsPart ?? facts?.IsPart) == false) roots.Add(prefab);
        }
        foreach (var root in roots)
            foreach (var piece in PrefabPlacer.Contents(world, library, root, _stored?.GetValueOrDefault(root.Name)))
            {
                if (IsBridge(piece)) return new(bounds, "The group would replace part of a bridge.");
                replaced.TryAdd(piece, Footprint(piece));
            }

        var stats = Measure(layout.Runs, left, bottom);
        long delta = stats.Level - group.Ground;
        if (layout.Members.Any(m => m.Piece.Position.Y + delta < 2))
            return new(bounds, "The group would put a prefab under 2 m.");
        if (layout.Members.Any(m => m.Piece.Position.Y + delta > int.MaxValue))
            return new(bounds, "The group would put a prefab too high.");

        return new(bounds, null, stats.Level, delta, stats.Cut, stats.Fill, stats.Deepest, stats.Highest, stats.WetPercent)
            { Replaced = replaced };
    }

    private (int Level, double Cut, double Fill, double Deepest, double Highest, int WetPercent)
        Measure(IReadOnlyList<SiteRun> runs, int left, int bottom)
    {
        const int bins = 1 << 16;
        int[] counts = ArrayPool<int>.Shared.Rent(bins);
        try
        {
            Array.Clear(counts, 0, bins);
            int count = 0, wet = 0;
            var water = world.Water;
            foreach (var run in runs)
            {
                int length = run.X1 - run.X0, z = run.Z + bottom, x = run.X0 + left;
                var heights = world.Height.Row(z).Slice(x, length);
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
        List<WildernessPoi>? wilderness = null)
    {
        var plan = Plan(group, x, z, turn);
        if (plan.Blocked is { } reason) throw new InvalidOperationException(reason);
        var layout = group.Layout(turn);
        var placed = layout.Members.Select(m => new PrefabInstance
        {
            Name = m.Info.Name,
            Position = new Int3(world.GridToWorld(plan.Bounds.X0 + m.Bounds.X0), checked((int)(m.Piece.Position.Y + plan.Delta)),
                world.GridToWorld(plan.Bounds.Z0 + m.Bounds.Z0)),
            Rotation = m.Rotation,
        }).ToArray();

        Blend(plan, layout, session);
        var changed = plan.Replaced.Values.Aggregate(plan.Bounds, (bounds, r) => bounds.Union(r)).Clamp(world.Size, world.Size);
        if (wilderness is not null) WildernessStage.ForgetReplacedPrefabs(world, wilderness, plan.Replaced,
            (cx, cz) => layout.Covers(cx - plan.Bounds.X0, cz - plan.Bounds.Z0), changed, session);
        session.TouchList(world.Prefabs, p => p.Clone(), changed);
        world.Prefabs.RemoveAll(plan.Replaced.ContainsKey);
        world.Prefabs.AddRange(placed);
        return new(group.File, plan.Ground, placed, plan.Replaced.Count);
    }

    private void Blend(PoiGroupPlan plan, PoiGroupLayout layout, EditSession session)
    {
        const int blend = PrefabPlacer.StreetTileBlend;
        var b = plan.Bounds;
        var area = new GridRect(b.X0 - blend, b.Z0 - blend, b.X1 + blend, b.Z1 + blend).Clamp(world.Size, world.Size);
        int width = area.X1 - area.X0, height = area.Z1 - area.Z0;
        var mask = new byte[width * height];
        foreach (var r in layout.Runs)
            mask.AsSpan((r.Z + b.Z0 - area.Z0) * width + r.X0 + b.X0 - area.X0, r.X1 - r.X0).Fill(1);
        var site = SiteDistance.Measure(mask, width, height, 1);
        var protectedAreas = world.Prefabs.Where(p => !plan.Replaced.ContainsKey(p)).Select(Footprint);
        if (bridges is not null) protectedAreas = protectedAreas.Concat(bridges.Areas(world, library));
        var index = new PrefabPlacer.StreetTileIndex(world, PrefabLibrary.Empty, protectedAreas.ToArray());
        var protectedDistance = index.DistanceTo(area, null, PrefabPlacer.RoadClearance);
        var roadDistance = PrefabPlacer.RoadDistance(world, area, PrefabPlacer.RoadClearance);

        session.Touch(world.Height, area);
        ushort flat = World.MetresToHeight(plan.Ground);
        for (int z = area.Z0; z < area.Z1; z++)
        {
            var row = world.Height.Row(z);
            for (int x = area.X0; x < area.X1; x++)
            {
                int i = (z - area.Z0) * width + x - area.X0;
                int d = site[i];
                if (d == 0) { row[x] = flat; continue; }
                if (d >= blend * blend || row[x] == flat) continue;
                float clearance = Math.Min(protectedDistance?[i] ?? float.MaxValue, roadDistance?[i] ?? float.MaxValue);
                if (clearance == 0) continue;
                float t = MathF.Sqrt(d) / blend;
                float s = PrefabPlacer.BlendFraction(t, clearance / PrefabPlacer.RoadClearance, roadDistance is not null);
                row[x] = World.MetresToHeight(World.HeightToMetres(row[x]) * s + plan.Ground * (1 - s));
            }
        }
    }

    private bool IsBridge(PrefabInstance p) =>
        (library.Find(p.Name)?.IsBridge ?? _stored?.GetValueOrDefault(p.Name)?.IsBridge ??
            p.Name.StartsWith("rwg_bridge_", StringComparison.OrdinalIgnoreCase)) ||
        bridges?.IsBridgePiece(p) == true;

    private GridRect Footprint(PrefabInstance p)
    {
        const int missing = WorldQuery.MissingPrefabSize;
        var (sx, sz) = library.Find(p.Name)?.Footprint(p.Rotation) ??
            _stored?.GetValueOrDefault(p.Name)?.Footprint(p.Rotation) ?? (missing, missing);
        int x = world.WorldToGrid(p.Position.X), z = world.WorldToGrid(p.Position.Z);
        return new(x, z, x + sx, z + sz);
    }

    private static bool Overlaps(GridRect a, GridRect b) => a.X0 < b.X1 && a.X1 > b.X0 && a.Z0 < b.Z1 && a.Z1 > b.Z0;
}
