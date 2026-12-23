using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The ground when features come out (#814). The loose prefabs placed on them keep the level they were given, and the
/// ground around them slopes to what the features took off.
/// </summary>
internal static class FeatureGround
{
    /// <summary>Metres of slope for each metre between a prefab's level and the ground that comes back.</summary>
    private const int SlopeRun = 4;

    /// <summary>A prefab counts as levelled when at least one in this many of its cells is at its level.</summary>
    private const int LevelShare = 4;

    /// <summary>A loose prefab on levelled ground: its cells at that level, and the wilderness POI it belongs to, if any.</summary>
    private sealed record Standing(GridRect Footprint, ushort Level, int Blend, List<(int X, int Z)> Cells, WildernessPoi? Poi);

    /// <summary>
    /// Runs <paramref name="putBack"/>, which puts back all the ground the features took off inside
    /// <paramref name="reaches"/> (already touched for undo), then gives the standing prefabs their level again. The ground
    /// records of the drawn <paramref name="pois"/> follow, so taking those out later leaves the ground without the features.
    /// </summary>
    internal static void PutBack(World world, PrefabLibrary library, List<WildernessPoi>? pois, IReadOnlyList<GridRect> reaches,
        EditSession session, Action putBack)
    {
        var drawn = pois?.Where(p => p.Drawn).ToList() ?? [];
        var standing = FindStanding(world, library, drawn, reaches);
        bool onRecords = drawn.SelectMany(p => p.Road is { } road ? new[] { p.Ground, road.Ground } : [p.Ground])
            .Any(OnFeatures);
        if (standing.Count == 0 && !onRecords)
        {
            putBack();
            return;
        }

        var change = new Change(GroundRecord.SnapshotBeforeAfter(world, reaches, putBack, heightsOnly: true));
        foreach (var s in standing.Where(s => s.Poi is null)) Hold(world, change, s, null);
        // The cells a POI holds back, with the height they have without the POIs.
        var held = new Dictionary<int, (ushort Without, WildernessPoi Poi)>();
        foreach (var s in standing.Where(s => s.Poi is not null)) Hold(world, change, s, held);
        if (onRecords || held.Count > 0) MoveRecords(world, change, pois!, drawn, held, session, OnFeatures);

        bool OnFeatures(byte[] ground) => ground.Length > 0 && reaches.Any(r => GroupGroundEdit.Overlaps(r, GroundRecord.BoundsOf(ground)));
    }

    /// <summary>
    /// The loose prefabs on the features with their ground at their own level. That leaves out one a feature was placed on
    /// top of: its ground comes back whole. Parts and bridges have no level ground of their own, and the level of a prefab
    /// the library doesn't have isn't known. What stands on a placed group follows the group.
    /// </summary>
    private static List<Standing> FindStanding(World world, PrefabLibrary library, List<WildernessPoi> drawn, IReadOnlyList<GridRect> reaches)
    {
        var found = new List<Standing>();
        var riders = PlacedGroupSites.Riders(world, library);
        Dictionary<PrefabInstance, WildernessPoi>? owners = null;
        foreach (var prefab in world.Prefabs)
        {
            if (prefab.Group is not null || library.Find(prefab.Name) is not { IsPart: false, IsBridge: false } info) continue;
            var footprint = PrefabPlacer.Footprint(world, prefab, library).Clamp(world.Size, world.Size);
            if (!reaches.Any(r => GroupGroundEdit.Overlaps(r, footprint)) || riders.Contains(prefab)) continue;
            ushort level = World.MetresToHeight(PrefabPlacer.GroundUnder(info, prefab.Position.Y));
            var cells = new List<(int X, int Z)>();
            for (int z = footprint.Z0; z < footprint.Z1; z++)
            {
                var row = world.Height.Row(z);
                for (int x = footprint.X0; x < footprint.X1; x++)
                    if (row[x] == level) cells.Add((x, z));
            }
            // On ground that was never levelled, a few cells can be at the prefab's level by chance.
            if (cells.Count == 0 || cells.Count * LevelShare < (footprint.X1 - footprint.X0) * (footprint.Z1 - footprint.Z0)) continue;
            owners ??= OwnersOf(world, drawn);
            found.Add(new(footprint, level, info.IsStreetTile ? PrefabPlacer.StreetTileBlend : PrefabPlacer.PoiBlend, cells,
                owners.GetValueOrDefault(prefab)));
        }
        return found;
    }

    private static Dictionary<PrefabInstance, WildernessPoi> OwnersOf(World world, List<WildernessPoi> drawn)
    {
        var owners = new Dictionary<PrefabInstance, WildernessPoi>(ReferenceEqualityComparer.Instance);
        if (drawn.Count == 0) return owners;
        var byRecord = new Dictionary<PlacedPrefab, WildernessPoi>(ReferenceEqualityComparer.Instance);
        foreach (var poi in drawn)
            foreach (var record in poi.Prefabs) byRecord[record] = poi;
        foreach (var (record, prefab) in PlacedPrefab.FindMatches(world.Prefabs, drawn.SelectMany(p => p.Prefabs)))
            owners[prefab] = byRecord[record];
        return owners;
    }

    /// <summary>
    /// Puts a prefab's cells at its level again and slopes the ground around them up or down to the ground that came back. Every
    /// cell stays between its height before and the one that came back, so the land outside the features doesn't change and
    /// their edges get no step. Where slopes meet, a cell keeps the height nearest to the one it had.
    /// </summary>
    private static void Hold(World world, Change change, Standing standing, Dictionary<int, (ushort Without, WildernessPoi Poi)>? held)
    {
        int difference = 0;
        foreach (var (x, z) in standing.Cells)
        {
            var (before, full) = change.At(world, x, z);
            difference = Math.Max(difference, Math.Abs(full - before));
        }
        if (difference == 0) return;

        var f = standing.Footprint;
        int width = WidthFor(difference);
        var area = AreaFor(width);
        // The ground around can be further from the level than what comes back now: a feature taken out earlier left its
        // slope here, or the land rises.
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                var (before, full) = change.At(world, x, z);
                if (before != full) difference = Math.Max(difference, Math.Abs(full - standing.Level));
            }
        width = WidthFor(difference);
        area = AreaFor(width);
        var nearest = NearestCells.Find(area, standing.Cells)!;
        for (int z = area.Z0; z < area.Z1; z++)
        {
            var row = world.Height.Row(z);
            for (int x = area.X0; x < area.X1; x++)
            {
                var (before, full) = change.At(world, x, z);
                if (before == full) continue;
                float share = nearest.Fraction(x, z, width);
                if (share >= 1) continue;
                int slope = standing.Level + (int)MathF.Round((full - standing.Level) * share);
                int height = Math.Clamp(slope, Math.Min(before, full), Math.Max(before, full));
                if (Math.Abs(height - before) >= Math.Abs(row[x] - before)) continue;
                if (held is not null)
                {
                    int key = x + z * world.Size;
                    held[key] = (held.TryGetValue(key, out var had) ? had.Without : row[x], standing.Poi!);
                }
                row[x] = (ushort)height;
            }
        }

        int WidthFor(int raw) => Math.Max(standing.Blend, (int)MathF.Ceiling(World.HeightToMetres((ushort)raw) * SlopeRun));
        GridRect AreaFor(int reach) =>
            new GridRect(f.X0 - reach, f.Z0 - reach, f.X1 + reach, f.Z1 + reach).Clamp(world.Size, world.Size);
    }

    /// <summary>
    /// The POIs' and their roads' records were made on the ground with the features in it. They now put back the ground
    /// without the features. Cells held back outside a POI's record are added to it.
    /// </summary>
    private static void MoveRecords(World world, Change change, List<WildernessPoi> pois, List<WildernessPoi> drawn,
        Dictionary<int, (ushort Without, WildernessPoi Poi)> held, EditSession session, Func<byte[], bool> onFeatures)
    {
        session.TouchList(pois, p => p.Clone(), GridRect.Empty);
        var layers = drawn.Select(p => (p.Order, Poi: p, Road: false))
            .Concat(drawn.Where(p => p.Road is not null).Select(p => (Order: p.RoadOrder, Poi: p, Road: true)))
            .OrderByDescending(l => l.Order);
        var under = new Dictionary<int, GroundRecord.MovedCell>();
        foreach (var (_, poi, isRoad) in layers)
        {
            if (isRoad) poi.Road!.Ground = Move(poi.Road.Ground);
            else poi.Ground = Move(poi.Ground);
        }
        foreach (var cells in held.Where(c => !under.TryGetValue(c.Key, out var moved) || !moved.Moved).GroupBy(c => c.Value.Poi))
            cells.Key.Ground = GroundRecord.AddHeights(cells.Key.Ground, [.. cells.OrderBy(c => c.Key).Select(c =>
            {
                int x = c.Key % world.Size, z = c.Key / world.Size;
                return new GroundRecord.EasedCell(x, z, c.Value.Without, world.Height[x, z]);
            })]);

        byte[] Move(byte[] ground) => !onFeatures(ground) ? ground : GroundRecord.MoveHeights(ground, world.Size, under, (x, z) =>
        {
            ushort now = world.Height[x, z];
            return (change.At(world, x, z).Before, now, held.TryGetValue(x + z * world.Size, out var cell) ? cell.Without : now);
        });
    }

    /// <summary>The heights before the features came out, and with all their ground put back.</summary>
    private sealed class Change
    {
        private readonly GroundRecord.Snapshot _snapshot;
        private readonly Dictionary<(int, int), int> _blocks = [];

        internal Change(GroundRecord.Snapshot snapshot)
        {
            _snapshot = snapshot;
            for (int i = 0; i < snapshot.Rects.Length; i++)
                _blocks[(snapshot.Rects[i].X0 / GroundRecord.Block, snapshot.Rects[i].Z0 / GroundRecord.Block)] = i;
        }

        internal (ushort Before, ushort Full) At(World world, int x, int z)
        {
            if (!_blocks.TryGetValue((x / GroundRecord.Block, z / GroundRecord.Block), out int block))
                return (world.Height[x, z], world.Height[x, z]);
            var rect = _snapshot.Rects[block];
            int i = (z - rect.Z0) * (rect.X1 - rect.X0) + x - rect.X0;
            return (_snapshot.HeightBefore[block][i], _snapshot.HeightAfter[block][i]);
        }
    }
}
