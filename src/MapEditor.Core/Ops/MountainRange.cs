using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public enum MountainRangeType { Mountains, Hills, Highland }
public enum MountainRangeFoothills { Gentle, Steep, RockSteps, Mixed }
/// <summary>What happens to a painted road that goes through the range.</summary>
public enum MountainRangeRoads { KeepGap, MakeTunnels }

public sealed record MountainRangeSettings(MountainRangeType Type = MountainRangeType.Mountains,
    MountainRangeFoothills Foothills = MountainRangeFoothills.Gentle, int Height = 150, int SlopeWidth = 250,
    int RidgeSpacing = 400, int Roughness = 35, int CraggyPeaks = 35, int Seed = 1, int RoadSideSlope = 33)
{
    public const int MinHeight = -200, MaxHeight = 250;
    public const int MinSlopeWidth = 50, MaxSlopeWidth = 1000;
    public const int MinRidgeSpacing = 100, MaxRidgeSpacing = 2000;
    public const int MinRoadSideSlope = 33, MaxRoadSideSlope = 75;
}

/// <summary>Creates additive terrain inside a freehand outline in world grid coordinates.</summary>
public static partial class MountainRange
{
    private const int TileSize = EditSession.TileSize;
    private const int TileCells = TileSize * TileSize;
    internal sealed record DistanceTile(GridRect Area, float[] Cells)
    {
        public float[] Profile { get; } = new float[ProfileKnots * ProfileKnots];
    }

    public sealed class Outline
    {
        internal Outline(GridRect bounds, DistanceTile[] tiles)
        {
            (Bounds, Tiles) = (bounds, tiles);
            TileIndices = tiles.Select((tile, i) => (Key: TileKey(tile.Area.X0, tile.Area.Z0), Index: i))
                .ToDictionary(t => t.Key, t => t.Index);
        }

        internal GridRect Bounds { get; }
        internal DistanceTile[] Tiles { get; }
        internal Dictionary<(int X, int Z), int> TileIndices { get; }

        /// <summary>The distance from a cell inside the outline to the nearest one outside, in metres. 0 outside.</summary>
        internal float DistanceAt(int x, int z) =>
            Bounds.Contains(x, z) && TileIndices.TryGetValue(TileKey(x, z), out int tile) ? Tiles[tile].Cells[TileIndex(x, z)] : 0;
    }

    public sealed class ProtectedOutline
    {
        private readonly float[]?[] _roads, _other;
        private readonly float[]?[]? _tunnels;

        internal ProtectedOutline(Outline outline, float[]?[] roads, float[]?[] other, float[]?[]? tunnels) =>
            (Outline, _roads, _other, _tunnels) = (outline, roads, other, tunnels);

        public Outline Outline { get; }

        /// <summary>
        /// The distances of a tile's cells to protected ground. Those to standing tunnels only count for a basin, which would uncover
        /// them. A mountain may rise over a tunnel, and the road paint in front of its openings keeps them open.
        /// </summary>
        internal (float[]? Roads, float[]? Other, float[]? Tunnels) Distances(int tile) => (_roads[tile], _other[tile], _tunnels?[tile]);

        /// <summary>The same with the distances to other road paint.</summary>
        internal ProtectedOutline WithRoads(World world, Grid<byte> roads, CancellationToken cancel) =>
            new(Outline, MeasureDistances(world, roads, null, null, Outline, cancel), _other, _tunnels);
    }

    public sealed class Delta
    {
        internal Delta(Outline outline, float[][] tiles, float roadGrade) =>
            (Outline, Tiles, RoadGrade) = (outline, tiles, roadGrade);

        internal Outline Outline { get; }
        internal float[][] Tiles { get; }
        internal float RoadGrade { get; }
        public GridRect Bounds => Outline.Bounds;

        public float At(int x, int z) =>
            Bounds.Contains(x, z) && Outline.TileIndices.TryGetValue(TileKey(x, z), out int tile) ? Tiles[tile][TileIndex(x, z)] : 0;
    }

    /// <summary>The same proposed heights feed the map preview and the committed edit.</summary>
    public sealed class HeightPatch
    {
        private readonly Dictionary<(int X, int Z), ushort[]> _heights;
        private readonly IReadOnlySet<(int X, int Z)>? _hiddenRoads;

        internal HeightPatch(GridRect bounds, Dictionary<(int, int), ushort[]> heights, GridRect[] changedTiles, IReadOnlySet<(int X, int Z)>? hiddenRoads = null) =>
            (Bounds, _heights, ChangedTiles, _hiddenRoads) = (bounds, heights, changedTiles, hiddenRoads);

        public GridRect Bounds { get; }
        public IReadOnlyList<GridRect> ChangedTiles { get; }
        public bool HasChanges => ChangedTiles.Count > 0;

        public ushort ReadHeight(Grid<ushort> height, int x, int z) =>
            Bounds.Contains(x, z) && _heights.TryGetValue(TileKey(x, z), out var tile) ? tile[TileIndex(x, z)] : height[x, z];

        internal bool HidesRoads => _hiddenRoads is { Count: > 0 };

        /// <summary>Whether a cell loses its road paint, because the road runs through a tunnel there.</summary>
        internal bool HidesRoad(int x, int z) => _hiddenRoads?.Contains((x, z)) == true;

        /// <summary>The same patch, changed to what a copy of the world has now.</summary>
        /// <param name="session">The edit that changed the copy.</param>
        internal HeightPatch With(World changed, EditSession session, IReadOnlySet<(int X, int Z)> hiddenRoads)
        {
            var heights = new Dictionary<(int X, int Z), ushort[]>(_heights);
            var tiles = ChangedTiles.ToDictionary(t => TileKey(t.X0, t.Z0));
            foreach (var tile in session.Touched.Where(t => ReferenceEquals(t.Source, changed.Height)))
            {
                var area = tile.Cells;
                var key = TileKey(area.X0, area.Z0);
                if (!tile.Differs)
                {
                    // A way in took off all that the range had put there.
                    heights.Remove(key);
                    tiles.Remove(key);
                    continue;
                }
                var cells = heights[key] = new ushort[TileCells];
                for (int z = area.Z0; z < area.Z1; z++)
                    changed.Height.Row(z)[area.X0..area.X1].CopyTo(cells.AsSpan(TileIndex(area.X0, z)));
                tiles[key] = area;
            }
            return new(tiles.Values.Aggregate(Bounds, (all, t) => all.Union(t)), heights, [.. tiles.Values], hiddenRoads);
        }

        /// <summary>Counts active planned routes whose line crosses ground changed by at least one metre.</summary>
        public int CountCoveredRoads(Grid<ushort> height, RoadPlan? plan, CancellationToken cancel = default)
        {
            if (!HasChanges || plan is null || plan.Roads.IsDefaultOrEmpty) return 0;

            int count = 0;
            foreach (var road in plan.Roads)
            {
                cancel.ThrowIfCancellationRequested();
                if (!road.Removed && Covers(road)) count++;
            }
            return count;

            bool Covers(PlannedRoad road)
            {
                if (road.Line.IsDefaultOrEmpty) return false;
                var start = road.Line[0].ToVector();
                if (ChangesGround(start)) return true;
                for (int i = 1; i < road.Line.Length; i++)
                {
                    var end = road.Line[i].ToVector();
                    int steps = (int)MathF.Ceiling(Vector2.Distance(start, end));
                    for (int step = 1; step <= steps; step++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (ChangesGround(Vector2.Lerp(start, end, (float)step / steps))) return true;
                    }
                    start = end;
                }
                return false;
            }

            bool ChangesGround(Vector2 point)
            {
                int x = (int)Math.Clamp(point.X, 0, height.Width - 1);
                int z = (int)Math.Clamp(point.Y, 0, height.Height - 1);
                return Bounds.Contains(x, z)
                    && Math.Abs(ReadHeight(height, x, z) - height[x, z]) >= World.MetresToHeight(1);
            }
        }

        public void Apply(World world, EditSession session)
        {
            foreach (var tile in ChangedTiles)
            {
                session.Touch(world.Height, tile);
                var heights = _heights[TileKey(tile.X0, tile.Z0)];
                int width = tile.X1 - tile.X0;
                for (int z = tile.Z0; z < tile.Z1; z++)
                    heights.AsSpan(TileIndex(tile.X0, z), width).CopyTo(world.Height.Row(z).Slice(tile.X0, width));
            }
        }
    }

    private static (int X, int Z) TileKey(int x, int z) => (x / TileSize, z / TileSize);
    private static int TileIndex(int x, int z) => z % TileSize * TileSize + x % TileSize;

    /// <summary>Returns null for an outline with fewer than four usable interior cells.</summary>
    public static Delta? Plan(int worldSize, IReadOnlyList<(int X, int Z)> outline, MountainRangeSettings settings,
        CancellationToken cancel = default) =>
        MeasureOutline(worldSize, outline, cancel) is { } measured ? Plan(measured, settings, cancel) : null;

    /// <summary>Rasterizes and measures an outline once for repeated previews.</summary>
    public static Outline? MeasureOutline(int worldSize, IReadOnlyList<(int X, int Z)> outline,
        CancellationToken cancel = default)
    {
        if (outline.Count < 3 || IsCollinear(outline)) return null;
        var bounds = new GridRect(outline.Min(p => p.X), outline.Min(p => p.Z),
            outline.Max(p => p.X) + 1, outline.Max(p => p.Z) + 1).Clamp(worldSize, worldSize);
        if (bounds.IsEmpty) return null;
        var tiles = Rasterize(outline, bounds, cancel);
        if (!MeasureDistance(tiles, bounds, cancel)) return null;
        var measured = new Outline(bounds, tiles);
        BuildSlopeProfiles(measured, cancel);
        return measured;
    }

    public static Delta Plan(Outline outline, MountainRangeSettings settings, CancellationToken cancel = default)
    {
        float height = Math.Clamp(settings.Height, MountainRangeSettings.MinHeight, MountainRangeSettings.MaxHeight);
        int angle = Math.Clamp(settings.RoadSideSlope, MountainRangeSettings.MinRoadSideSlope, MountainRangeSettings.MaxRoadSideSlope);
        // Preserve the original grade at the default angle.
        float roadGrade = angle == MountainRangeSettings.MinRoadSideSlope ? ProtectionSlope : MathF.Tan(angle * (MathF.PI / 180));
        var terrain = new MountainRangeTerrain(settings);
        var tiles = new float[outline.Tiles.Length][];
        var parallel = new ParallelOptions { CancellationToken = cancel };
        Parallel.For(0, tiles.Length, parallel, i =>
        {
            var values = tiles[i] = new float[TileCells];
            if (height != 0) FillTerrain(outline.Tiles[i], terrain, values);
        });
        if (height == 0) return new Delta(outline, tiles, roadGrade);

        float peak = SmoothDelta(outline, tiles, parallel);
        float scale = peak > 0 ? height / peak : 0;
        Parallel.For(0, tiles.Length, parallel, i =>
        {
            var values = tiles[i];
            for (int j = 0; j < values.Length; j++)
                if (values[j] != 0) values[j] *= scale;
        });
        return new Delta(outline, tiles, roadGrade);
    }

    private static void FillTerrain(DistanceTile tile, MountainRangeTerrain terrain, float[] values)
    {
        var (area, distances) = tile;
        int ox = area.X0 / TileSize * TileSize, oz = area.Z0 / TileSize * TileSize;
        var profile = tile.Profile;
        Span<float> row = stackalloc float[ProfileKnots];
        for (int z = area.Z0 - oz; z < area.Z1 - oz; z++)
        {
            var weights = ProfileWeights[z % ProfileStep];
            int start = z / ProfileStep * ProfileKnots;
            for (int x = 0; x < ProfileKnots; x++)
                row[x] = Interpolate(weights, profile[start + x], profile[start + x + ProfileKnots],
                    profile[start + x + 2 * ProfileKnots], profile[start + x + 3 * ProfileKnots]);
            for (int x = area.X0 - ox; x < area.X1 - ox; x++)
            {
                int cell = z * TileSize + x;
                float distance = distances[cell];
                if (distance == 0) continue;
                int k = x / ProfileStep;
                float smooth = Interpolate(ProfileWeights[x % ProfileStep], row[k], row[k + 1], row[k + 2], row[k + 3]);
                float taper = Math.Min(distance / 20, 1);
                taper = taper * taper * (3 - 2 * taper);
                // Retain the exact distance near the boundary and on strips narrower than the profile grid.
                distance = float.Lerp(0.72f * distance, Math.Max(0, smooth), taper);
                values[cell] = terrain.Height(distance, terrain.Sample(ox + x, oz + z));
            }
        }
    }

    private static float Interpolate(Vector4 w, float a, float b, float c, float d) =>
        w.X * a + w.Y * b + w.Z * c + w.W * d;

    private static float SmoothDelta(Outline outline, float[][] tiles, ParallelOptions parallel)
    {
        // Separable five-tap blur at the metre grid, with samples from adjacent sparse tiles.
        var horizontal = new float[tiles.Length][];
        var zero = new float[TileCells];
        var peaks = new float[tiles.Length];
        Parallel.For(0, tiles.Length, parallel, i =>
        {
            var area = outline.Tiles[i].Area;
            var (tx, tz) = TileKey(area.X0, area.Z0);
            var left = Neighbour(tiles, tx - 1, tz);
            var right = Neighbour(tiles, tx + 1, tz);
            var blurred = horizontal[i] = new float[TileCells];
            var values = tiles[i];
            Span<float> row = stackalloc float[TileSize + 4];
            for (int z = area.Z0; z < area.Z1; z++)
            {
                int start = z % TileSize * TileSize;
                left.AsSpan(start + TileSize - 2, 2).CopyTo(row);
                values.AsSpan(start, TileSize).CopyTo(row[2..]);
                right.AsSpan(start, 2).CopyTo(row[(TileSize + 2)..]);
                for (int x = 0; x < TileSize; x++)
                    blurred[start + x] = Blur(row[x], row[x + 1], row[x + 2], row[x + 3], row[x + 4]);
            }
        });
        Parallel.For(0, tiles.Length, parallel, i =>
        {
            var (area, distances) = outline.Tiles[i];
            var (tx, tz) = TileKey(area.X0, area.Z0);
            var above = Neighbour(horizontal, tx, tz - 1);
            var below = Neighbour(horizontal, tx, tz + 1);
            var center = horizontal[i];
            var values = tiles[i];
            float peak = 0;
            for (int z = area.Z0 - tz * TileSize; z < area.Z1 - tz * TileSize; z++)
            {
                var a = Row(z - 2);
                var b = Row(z - 1);
                var c = Row(z);
                var d = Row(z + 1);
                var e = Row(z + 2);
                int start = z * TileSize;
                for (int x = area.X0 - tx * TileSize; x < area.X1 - tx * TileSize; x++)
                {
                    float distance = distances[start + x];
                    if (distance == 0) continue;
                    float taper = Math.Min(distance / 4, 1);
                    float value = Blur(a[x], b[x], c[x], d[x], e[x]) * taper * taper * (3 - 2 * taper);
                    values[start + x] = value;
                    peak = Math.Max(peak, value);
                }
            }
            peaks[i] = peak;

            ReadOnlySpan<float> Row(int z)
            {
                var tile = z < 0 ? above : z >= TileSize ? below : center;
                return tile.AsSpan(((z + TileSize) % TileSize) * TileSize, TileSize);
            }
        });
        return peaks.Max();

        float[] Neighbour(float[][] source, int x, int z) =>
            outline.TileIndices.TryGetValue((x, z), out int i) ? source[i] : zero;
    }

    private static float Blur(float a, float b, float c, float d, float e) =>
        (a + e + 4 * (b + d) + 6 * c) * (1f / 16);

    /// <summary>Resolves protection for repeated previews on the same, unchanged world.</summary>
    public static ProtectedOutline Protect(World world, PrefabLibrary library, Outline outline,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null, IReadOnlyList<PrefabInstance>? prefabs = null,
        CancellationToken cancel = default)
    {
        prefabs ??= world.ShownPrefabs;
        PrefabInstance[] pieces = [.. prefabs.Where(p => TunnelPrefabs.IsPiece(p.Name))];
        if (pieces.Length > 0) prefabs = [.. prefabs.Where(p => !TunnelPrefabs.IsPiece(p.Name))];
        var footprints = new ErosionFootprints(world, library, prefabs, storedPrefabs, cancel);
        return new ProtectedOutline(outline, MeasureDistances(world, world.Roads, null, null, outline, cancel),
            MeasureDistances(world, null, world.Water, footprints, outline, cancel),
            pieces.Length == 0 ? null : MeasureDistances(world, null, null,
                new ErosionFootprints(world, library, pieces, storedPrefabs, cancel, groupSites: false), outline, cancel));
    }

    public static HeightPatch Prepare(World world, PrefabLibrary library, Delta delta,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null, IReadOnlyList<PrefabInstance>? prefabs = null,
        CancellationToken cancel = default) =>
        Prepare(world, Protect(world, library, delta.Outline, storedPrefabs, prefabs, cancel), delta, cancel);

    /// <summary>The lowest ground a basin digs to, in metres.</summary>
    public const float BasinFloorMetres = 5;
    /// <summary>How far above the floor the bottom of a basin starts to round off, in metres.</summary>
    public const float BasinKneeMetres = 10;

    /// <summary>
    /// Lowers <paramref name="current"/> toward <paramref name="target"/> (both raw heights) but never below the floor:
    /// below floor + knee the depth eases off smoothly, so a basin deeper than the land gets a rounded bottom, not a flat
    /// cut. Ground that is already below the target height is never raised.
    /// </summary>
    internal static ushort BasinFloor(ushort current, int target)
    {
        const float floor = BasinFloorMetres * 257, knee = BasinKneeMetres * 257;
        float lowered = target >= floor + knee ? target : floor + knee * MathF.Exp((target - floor - knee) / knee);
        return (ushort)Math.Min(current, (int)MathF.Round(lowered));
    }

    /// <summary>Adds the range to the existing ground with a gradual transition to protected ground.</summary>
    public static HeightPatch Prepare(World world, ProtectedOutline protection, Delta delta,
        CancellationToken cancel = default)
    {
        if (!ReferenceEquals(delta.Outline, protection.Outline))
            throw new ArgumentException("Protection must use the same outline as the delta.", nameof(protection));
        var output = new ushort[delta.Tiles.Length][];
        Parallel.For(0, output.Length, new ParallelOptions { CancellationToken = cancel }, i =>
        {
            var area = delta.Outline.Tiles[i].Area;
            var metres = delta.Tiles[i];
            var (roads, other, tunnels) = protection.Distances(i);
            Span<ushort> heights = stackalloc ushort[TileCells];
            bool changed = false;
            for (int z = area.Z0; z < area.Z1; z++)
            {
                var source = world.Height.Row(z);
                int start = TileIndex(area.X0, z) - area.X0;
                for (int x = area.X0; x < area.X1; x++)
                {
                    int cell = start + x;
                    ushort current = source[x];
                    float change = metres[cell];
                    if (change != 0 && (roads is not null || other is not null || tunnels is not null))
                    {
                        float distance = other?[cell] ?? float.PositiveInfinity;
                        if (change < 0 && tunnels is not null) distance = Math.Min(distance, tunnels[cell]);
                        change = LimitProtectedDelta(change, roads?[cell] ?? float.PositiveInfinity, distance, delta.RoadGrade, x, z);
                    }
                    int adjustment = (int)MathF.Round(change * 257);
                    // A positive adjustment can only raise the ground, including dry ground at sea level.
                    ushort target = adjustment < 0
                        ? BasinFloor(current, current + adjustment)
                        : (ushort)Math.Min(current + adjustment, ushort.MaxValue);
                    heights[cell] = target;
                    changed |= current != target;
                }
            }
            if (changed) output[i] = heights.ToArray();
        });
        var heightsByTile = new Dictionary<(int, int), ushort[]>();
        var changedTiles = new List<GridRect>();
        for (int i = 0; i < output.Length; i++)
        {
            if (output[i] is not { } heights) continue;
            var area = delta.Outline.Tiles[i].Area;
            heightsByTile.Add(TileKey(area.X0, area.Z0), heights);
            changedTiles.Add(area);
        }
        return new HeightPatch(delta.Bounds, heightsByTile, changedTiles.ToArray());
    }
}
