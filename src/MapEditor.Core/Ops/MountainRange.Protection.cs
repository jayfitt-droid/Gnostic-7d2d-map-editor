using System.Buffers;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public static partial class MountainRange
{
    internal const int ProtectionShoulder = 6;
    internal const float ProtectionSlope = 0.66f;
    private const int ProtectionKnee = 12;
    private const int ProtectionBlend = 12;
    // Move the shoulder a little along the road. The long wavelength keeps the grade close to the chosen slope.
    private const int ProtectionNoiseWidth = 640;
    private const int ProtectionNoiseMetres = 6;
    private static readonly TerrainGradientNoise ProtectionNoise = new(197);
    private const int MaximumShoulder = ProtectionShoulder + ProtectionNoiseMetres + ProtectionKnee / 2;
    private const int ProtectionReach = MaximumShoulder + (int)((MountainRangeSettings.MaxHeight + ProtectionBlend) / ProtectionSlope) + 1;
    private const int ProtectionBlockSize = 8 * TileSize;

    private static (float[]? Roads, float[]? Other)[] MeasureProtection(World world, ErosionFootprints footprints, Outline outline,
        CancellationToken cancel)
    {
        var distances = new (float[]? Roads, float[]? Other)[outline.Tiles.Length];
        // Only visit blocks that contain outline tiles. Read a halo large enough to include every seed that
        // can affect the output, then discard the scratch grids and retain only distances in outline tiles.
        var blocks = Enumerable.Range(0, outline.Tiles.Length).GroupBy(i =>
        {
            var area = outline.Tiles[i].Area;
            return (area.X0 / ProtectionBlockSize, area.Z0 / ProtectionBlockSize);
        });
        var work = new List<(IGrouping<(int, int), int> Tiles, GridRect Target, GridRect Source, GridRect[] Footprints)>();
        foreach (var block in blocks)
        {
            cancel.ThrowIfCancellationRequested();
            var target = block.Aggregate(GridRect.Empty, (area, i) => area.Union(outline.Tiles[i].Area));
            var source = new GridRect(target.X0 - ProtectionReach, target.Z0 - ProtectionReach,
                target.X1 + ProtectionReach, target.Z1 + ProtectionReach).Clamp(world.Size, world.Size);
            // Resolve prefab footprints on one thread before reading the grids in parallel.
            var nearby = footprints.In(source).ToArray();
            if (nearby.Length != 0 || world.Roads is not null || world.Water is not null)
                work.Add((block, target, source, nearby));
        }

        Parallel.ForEach(work, new ParallelOptions { CancellationToken = cancel }, block =>
        {
            int width = block.Source.X1 - block.Source.X0, rows = block.Source.Z1 - block.Source.Z0;
            var buffer = ArrayPool<byte>.Shared.Rent(width * rows);
            try
            {
                var seeds = buffer.AsSpan(0, width * rows);
                if (ErosionProtection.MarkProtectedCells(world.Height, world.Roads, null, block.Source, null, seeds))
                    MeasureProtectionBlock(outline, distances, block.Tiles, block.Target, block.Source, seeds, true, cancel);
                if (ErosionProtection.MarkProtectedCells(world.Height, null, world.Water, block.Source, block.Footprints, seeds))
                    MeasureProtectionBlock(outline, distances, block.Tiles, block.Target, block.Source, seeds, false, cancel);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        });
        return distances;
    }

    private static void MeasureProtectionBlock(Outline outline, (float[]? Roads, float[]? Other)[] distances, IEnumerable<int> tiles,
        GridRect target, GridRect source, ReadOnlySpan<byte> seeds, bool roads, CancellationToken cancel)
    {
        int width = source.X1 - source.X0, rows = source.Z1 - source.Z0;
        int left = target.X0 - source.X0, right = target.X1 - source.X0, columns = right - left;
        Span<int> seedRows = stackalloc int[rows];
        int seedCount = 0;
        for (int z = 0; z < rows; z++)
            if (seeds.Slice(z * width, width).ContainsAnyExcept((byte)0)) seedRows[seedCount++] = z;

        var horizontal = ArrayPool<ushort>.Shared.Rent(seedCount * columns);
        try
        {
            // Keep horizontal distances only for rows that have seeds and columns that need output.
            for (int i = 0; i < seedCount; i++)
            {
                var row = seeds.Slice(seedRows[i] * width, width);
                var dx = horizontal.AsSpan(i * columns, columns);
                int nearest = row[..left].LastIndexOfAnyExcept((byte)0);
                if (nearest < 0) nearest = left - ProtectionReach;
                for (int x = left; x < right; x++)
                {
                    if (row[x] != 0) nearest = x;
                    dx[x - left] = (ushort)(x - nearest);
                }

                nearest = row[right..].IndexOfAnyExcept((byte)0);
                nearest = right + (nearest < 0 ? ProtectionReach : nearest);
                for (int x = right - 1; x >= left; x--)
                {
                    if (row[x] != 0) nearest = x;
                    dx[x - left] = (ushort)Math.Min(dx[x - left], nearest - x);
                }
            }

            Span<int> costs = stackalloc int[rows], sites = stackalloc int[rows];
            Span<double> starts = stackalloc double[rows];
            foreach (var column in tiles.GroupBy(i => outline.Tiles[i].Area.X0 / TileSize))
            {
                var indices = column.ToArray();
                var area = outline.Tiles[indices[0]].Area;
                for (int x = area.X0; x < area.X1; x++)
                {
                    cancel.ThrowIfCancellationRequested();
                    costs.Fill(int.MaxValue);
                    int cell = x - target.X0;
                    for (int i = 0; i < seedCount; i++, cell += columns)
                    {
                        int dx = horizontal[cell];
                        if (dx < ProtectionReach) costs[seedRows[i]] = dx * dx;
                    }
                    int count = BuildEnvelope(costs, sites, starts);
                    if (count == 0) continue;

                    int nearest = 0;
                    // Outline tiles arrive in row order, so the nearest parabola moves forward only.
                    foreach (int index in indices)
                    {
                        var (tile, interior) = outline.Tiles[index];
                        ref var output = ref (roads ? ref distances[index].Roads : ref distances[index].Other);
                        cell = TileIndex(x, tile.Z0);
                        for (int z = tile.Z0; z < tile.Z1; z++, cell += TileSize)
                        {
                            if (interior[cell] == 0) continue;
                            int row = z - source.Z0;
                            while (nearest + 1 < count && starts[nearest + 1] < row) nearest++;
                            int dz = row - sites[nearest];
                            int squared = costs[sites[nearest]] + dz * dz;
                            if (squared >= ProtectionReach * ProtectionReach) continue;
                            if (output is null)
                            {
                                output = new float[TileCells];
                                output.AsSpan().Fill(float.PositiveInfinity);
                            }
                            output[cell] = MathF.Sqrt(squared);
                        }
                    }
                }
            }
        }
        finally { ArrayPool<ushort>.Shared.Return(horizontal); }
    }

    private static float LimitProtectedDelta(float metres, float roadDistance, float otherDistance, float roadGrade, int x, int z)
    {
        if (Math.Min(roadDistance, otherDistance) <= ProtectionShoulder) return 0;
        float magnitude = MathF.Abs(metres);
        if (roadGrade * (roadDistance - MaximumShoulder) >= magnitude + ProtectionBlend
            && ProtectionSlope * (otherDistance - MaximumShoulder) >= magnitude + ProtectionBlend) return metres;

        float noise = ProtectionNoise.Sample(x / (float)ProtectionNoiseWidth, z / (float)ProtectionNoiseWidth);
        float shoulder = ProtectionShoulder + ProtectionNoiseMetres * (0.5f + 0.5f * Math.Clamp(noise, -1, 1));
        float limit = Math.Min(GradeLimit(roadDistance - shoulder, roadGrade), GradeLimit(otherDistance - shoulder, ProtectionSlope));

        // Polynomial smooth minimum. Narrow the blend as both inputs approach zero to preserve the flat shoulder.
        float sum = magnitude + limit;
        if (sum == 0) return 0;
        float width = ProtectionBlend * sum / (ProtectionBlend + sum);
        float overlap = Math.Max(0, 1 - MathF.Abs(magnitude - limit) / width);
        float softened = Math.Min(magnitude, limit) - 0.25f * width * overlap * overlap;
        return MathF.CopySign(softened, metres);
    }

    private static float GradeLimit(float run, float grade)
    {
        run = Math.Max(0, run);
        return grade * (run < ProtectionKnee ? run * run / (2 * ProtectionKnee) : run - ProtectionKnee / 2f);
    }
}
