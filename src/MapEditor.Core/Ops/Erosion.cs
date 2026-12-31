using System.Runtime.CompilerServices;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public sealed record ErosionSettings(float Strength = 0.5f, int Seed = 1, bool Water = true, bool Weather = true,
    byte? SeaLevel = null)
{
    public const double MinimumPassStrength = 0.01;
}

/// <summary>Moves soil down slopes with hydraulic droplets and talus slumping.</summary>
public static class Erosion
{
    private const float TalusSlope = 0.7f; // Rise/run, about 35 degrees.
    private const byte Fixed = 1;
    internal const byte Wet = 2;
    private const float RawPerMetre = 257;

    /// <summary>Erodes the whole map as one edit. Returns null if the edit fails or is cancelled.</summary>
    public static async Task<GridRect?> RunWholeMapAsync(EditRunner edits, World world, PrefabLibrary library,
        ErosionSettings settings, GeneratorSettings? generator, IProgress<double>? progress = null,
        CancellationToken cancel = default, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null,
        StampLibrary? stamps = null, List<PlacedBridge>? bridges = null, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        GridRect bounds = GridRect.Empty;
        bool ok = await edits.RunInBackgroundAsync(world, "Erode whole map", session =>
        {
            var kept = generator is null ? null
                : KeptRegion.Find(world, generator, bridges, library, stamps ?? StampLibrary.Empty, rebuilds: false, tunnels: tunnels, storedPrefabs: storedPrefabs);
            var guard = KeptGuard.Start(world, kept, session, library);
            // The tails of cut roads stay too: taken down later, each cell must still be as the record has it.
            bounds = Run(world, library, settings, session, -1, null, 0, progress, cancel, storedPrefabs, true, kept, StandingGround.TailLength);
            guard?.Check();
        }, cancel: cancel, finish: session =>
        {
            if (!bounds.IsEmpty && generator is not null) GeneratorStages.ClearRoadPlan(generator, session);
        });
        return ok ? bounds : null;
    }

    /// <summary>Wears the terrain inside the region. Partial runs can fade to the old ground at their edges.</summary>
    public static GridRect Run(World world, PrefabLibrary library, ErosionSettings settings, EditSession session,
        GridRect? region = null, int feather = 0, IProgress<double>? progress = null, CancellationToken cancel = default,
        IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null) =>
        Run(world, library, settings, session, -1, region, feather, progress, cancel, storedPrefabs);

    internal static GridRect Run(World world, PrefabLibrary library, ErosionSettings settings, EditSession session,
        int maxWorkers, GridRect? region = null, int feather = 0, IProgress<double>? progress = null,
        CancellationToken cancel = default, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null, bool groupSites = true,
        KeptRegion? kept = null, int keptMargin = 0)
    {
        var footprints = new ErosionFootprints(world, library, world.Prefabs, storedPrefabs, cancel, groupSites);
        return Apply(world, footprints, new(), settings, session, region ?? new GridRect(0, 0, world.Size, world.Size),
            feather, null, progress, cancel, maxWorkers, kept, keptMargin);
    }

    /// <summary>Wears the terrain inside one brush tip as part of an open stroke.</summary>
    public static GridRect Dab(World world, PrefabLibrary library, float x, float z, BrushTip tip,
        ErosionSettings settings, EditSession session, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null) =>
        new Stroke(world, library, storedPrefabs).Dab(x, z, tip, settings, session);

    /// <summary>Shares the footprint index and simulation buffers across dabs of one stroke.</summary>
    public sealed class Stroke(World world, PrefabLibrary library, IReadOnlyList<StoredPrefabInfo>? storedPrefabs = null)
    {
        private readonly ErosionFootprints _footprints = new(world, library, world.ShownPrefabs, storedPrefabs);
        private readonly Workspace _workspace = new();

        public GridRect Dab(float x, float z, BrushTip tip, ErosionSettings settings, EditSession session) =>
            tip.Radius > 0
                ? Apply(world, _footprints, _workspace, settings, session, tip.Bounds(x, z), 0,
                    new Brush(x, z, tip), null, default, -1)
                : GridRect.Empty;
    }

    private readonly struct Brush
    {
        private readonly float _x, _z, _sin, _cos, _radius;
        private readonly BrushTip _tip;

        public Brush(float x, float z, BrushTip tip)
        {
            (_x, _z, _tip, _radius) = (x, z, tip, tip.Radius);
            (_sin, _cos) = MathF.SinCos(tip.RotationDegrees * MathF.PI / 180);
        }

        public float Weight(int x, int z)
        {
            float dx = x - _x, dz = z - _z;
            float distance = _tip.Shape == BrushShape.Circle ? MathF.Sqrt(dx * dx + dz * dz) : SquareDistance(dx, dz);
            return _tip.Weight(distance / _radius);
        }

        private float SquareDistance(float dx, float dz) =>
            Math.Max(MathF.Abs(dx * _cos - dz * _sin), MathF.Abs(dx * _sin + dz * _cos));
    }

    private sealed class Workspace
    {
        public float[] Ground = [], ThermalRows = [];
        public byte[] Kind = [];
        public ushort[] Output = [];

        public void Resize(int length, bool marked)
        {
            if (Ground.Length < length) Ground = new float[length];
            if (marked && Kind.Length < length / 4) Kind = new byte[length / 4];
        }
    }

    private static GridRect Apply(World world, ErosionFootprints footprints, Workspace buffers, ErosionSettings settings,
        EditSession session, GridRect region, int feather, Brush? brush, IProgress<double>? progress,
        CancellationToken cancel, int maxWorkers, KeptRegion? kept = null, int keptMargin = 0)
    {
        cancel.ThrowIfCancellationRequested();
        region = region.Clamp(world.Size, world.Size);
        if (region.IsEmpty || !(settings.Strength > 0) || !(settings.Water || settings.Weather))
            return GridRect.Empty;

        // Droplets see ground on both sides of an edit boundary. Only the written delta is feathered.
        int margin = settings.Water ? HydraulicErosion.Reach(brush is not null) : 2;
        var area = new GridRect(region.X0 - margin, region.Z0 - margin, region.X1 + margin, region.Z1 + margin)
            .Clamp(world.Size, world.Size);
        int cols = area.X1 - area.X0, rows = area.Z1 - area.Z0;
        // Four two-bit flags per byte. Row padding lets workers fill their own bytes even
        // when a brush or area starts and ends at arbitrary coordinates.
        int stride = (cols + 3) & ~3, length = stride * rows;
        bool parallel = length >= 32_768;
        var options = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = maxWorkers };
        var protection = ErosionProtection.Build(world, footprints, area, cancel, parallel, maxWorkers);
        progress?.Report(0.05);

        buffers.Resize(length, protection is not null);
        var ground = buffers.Ground;
        byte[]? kind = protection is null ? null : buffers.Kind;
        if (kind is not null) Array.Clear(kind, 0, length / 4);
        ForRows(0, rows, options, parallel, z =>
        {
            int gz = area.Z0 + z;
            var heights = world.Height.Row(gz).Slice(area.X0, cols);
            var water = world.Water;
            int i = z * stride;
            if (kind is null)
            {
                for (int x = 0; x < cols; x++) ground[i + x] = heights[x] / RawPerMetre;
                return;
            }

            for (int x = 0; x < cols; x++)
            {
                ushort raw = heights[x];
                int cell = i + x, gx = area.X0 + x;
                ground[cell] = raw / RawPerMetre;
                if (!protection!.IsProtected(gx, gz)) continue;
                byte flag = water?[gx, gz] is > 0 and var level && WetGround.IsWet(raw, level) ? Wet : Fixed;
                kind[cell >> 2] |= (byte)(flag << ((cell & 3) * 2));
            }
        });

        float strength = Math.Min(1, settings.Strength);
        // Round the floor upwards to a representable height before limiting cuts.
        float floor = settings.SeaLevel is { } seaLevel ? MathF.Ceiling((seaLevel + 0.5f) * RawPerMetre) / RawPerMetre : 0;
        if (settings.Weather && brush is null) SlumpOnce();
        progress?.Report(0.18);
        if (settings.Water)
            HydraulicErosion.Run(ground, kind, stride, world.Height, area, strength, settings.Seed,
                brush is not null, floor, options, progress);
        if (settings.Weather) SlumpOnce();
        progress?.Report(0.75);

        // Stage one band of rounded output, then capture undo only for tiles with a changed sample.
        // Bands and columns follow the undo grid even when the region does not start on a tile edge.
        const int tile = EditSession.TileSize;
        int firstTile = region.X0 / tile;
        int tileCount = (region.X1 - 1) / tile - firstTile + 1;
        int outputWidth = region.X1 - region.X0;
        int outputLength = outputWidth * Math.Min(tile, region.Z1 - region.Z0);
        if (buffers.Output.Length < outputLength) buffers.Output = new ushort[outputLength];
        var output = buffers.Output;
        var changed = new bool[tileCount];
        bool anyChanged = false;
        // Worked out before the workers start.
        _ = kept?.Distances;
        for (int z0 = region.Z0; z0 < region.Z1;)
        {
            cancel.ThrowIfCancellationRequested();
            int z1 = Math.Min(region.Z1, (z0 / tile + 1) * tile);
            ForRows(0, tileCount, options, parallel, tx =>
            {
                var (start, end) = TileColumns(tx);
                byte[]? mask = protection?.TileAt(start, z0);
                bool tileChanged = false;
                for (int gz = z0; gz < z1; gz++)
                {
                    var row = world.Height.Row(gz);
                    int offset = (gz - area.Z0) * stride - area.X0;
                    int maskStart = (gz % tile) * tile - (firstTile + tx) * tile;
                    int outputStart = (gz - z0) * outputWidth - region.X0;
                    for (int gx = start; gx < end; gx++)
                    {
                        ushort raw = row[gx];
                        float target = RawPerMetre * ground[offset + gx];
                        if (Math.Abs(target - raw) >= 0.5f)
                        {
                            float weight = mask is null ? 1 : ErosionProtection.Weight(mask[maskStart + gx]);
                            if (brush is { } tip) weight *= tip.Weight(gx, gz);
                            if (feather > 0) weight *= RegionWeight(gx, gz, region, world.Size, feather);
                            // Nothing in the Keep areas, nor in the margin round them, and little just outside.
                            if (kept is not null) weight *= 1 - kept.ShareNear(gx, gz, TerrainStage.Feather, keptMargin);
                            raw = (ushort)Math.Clamp(MathF.Round(float.Lerp(raw, target, weight)), 0, ushort.MaxValue);
                        }
                        tileChanged |= raw != row[gx];
                        output[outputStart + gx] = raw;
                    }
                }
                changed[tx] = tileChanged;
            });

            for (int tx = 0; tx < tileCount; tx++)
            {
                if (!changed[tx]) continue;
                var (start, end) = TileColumns(tx);
                session.Touch(world.Height, new GridRect(start, z0, end, z1));
                anyChanged = true;
                for (int gz = z0; gz < z1; gz++)
                    output.AsSpan((gz - z0) * outputWidth + start - region.X0, end - start)
                        .CopyTo(world.Height.Row(gz)[start..end]);
            }
            progress?.Report(0.75 + 0.25 * (z1 - region.Z0) / (region.Z1 - region.Z0));
            z0 = z1;
        }
        cancel.ThrowIfCancellationRequested();
        return anyChanged ? region : GridRect.Empty;

        (int Start, int End) TileColumns(int tx) =>
            (Math.Max(region.X0, (firstTile + tx) * tile), Math.Min(region.X1, (firstTile + tx + 1) * tile));

        void SlumpOnce() => Slump(buffers, kind, stride, cols, rows, strength, world.Height, area, floor, options, parallel);
    }


    private static void ForRows(int start, int end, ParallelOptions options, bool parallel, Action<int> process)
    {
        if (parallel)
            Parallel.For(start, end, options, process);
        else
            for (int z = start; z < end; z++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                process(z);
            }
    }

    private static float RegionWeight(int x, int z, GridRect region, int size, int feather)
    {
        int distance = feather;
        if (region.X0 > 0) distance = Math.Min(distance, x - region.X0);
        if (region.Z0 > 0) distance = Math.Min(distance, z - region.Z0);
        if (region.X1 < size) distance = Math.Min(distance, region.X1 - 1 - x);
        if (region.Z1 < size) distance = Math.Min(distance, region.Z1 - 1 - z);
        return TerrainBrush.Falloff(1 - distance / (float)feather);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int KindAt(byte[]? kind, int cell) =>
        kind is null ? 0 : (kind[cell >> 2] >> ((cell & 3) * 2)) & 3;

    private static void Slump(Workspace buffers, byte[]? kind, int stride, int cols, int rows, float strength,
        Grid<ushort> source, GridRect area, float floor, ParallelOptions options, bool parallel)
    {
        const float diagonalTalus = TalusSlope * 1.41421356f;
        float rate = strength / 10;
        int workers = options.MaxDegreeOfParallelism < 0 ? Environment.ProcessorCount : options.MaxDegreeOfParallelism;
        int bands = parallel ? Math.Min(workers, (rows + 31) / 32) : 1;
        int length = bands * 4 * stride;
        if (buffers.ThermalRows.Length < length) buffers.ThermalRows = new float[length];
        var rolling = buffers.ThermalRows;
        var ground = buffers.Ground;

        // Save the original rows across band boundaries before any worker writes.
        for (int band = 0; band < bands; band++)
        {
            int first = band * rows / bands, end = (band + 1) * rows / bands;
            int saved = band * 4 * stride;
            if (first > 0) Array.Copy(ground, (first - 1) * stride, rolling, saved, cols);
            if (end < rows) Array.Copy(ground, end * stride, rolling, saved + stride, cols);
        }

        ForRows(0, bands, options, bands > 1, band =>
        {
            int first = band * rows / bands, end = (band + 1) * rows / bands;
            int saved = band * 4 * stride;
            int previous = saved + 2 * stride, next = previous + stride;
            for (int z = first; z < end; z++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                int start = z * stride;
                var original = source.Row(area.Z0 + z).Slice(area.X0, cols);
                for (int x = 0; x < cols; x++)
                {
                    int i = start + x;
                    float h = ground[i];
                    if (KindAt(kind, i) != 0)
                    {
                        rolling[next + x] = h;
                        continue;
                    }
                    float change = 0;
                    bool left = x > 0, right = x + 1 < cols;
                    if (left) change += Transfer(h, ground[i - 1], i - 1, TalusSlope);
                    if (right) change += Transfer(h, ground[i + 1], i + 1, TalusSlope);
                    if (z > 0)
                        change += z == first ? AcrossRow(h, rolling, saved + x, i - stride, left, right)
                            : AcrossRow(h, ground, i - stride, i - stride, left, right);
                    if (z + 1 < rows)
                        change += z + 1 == end ? AcrossRow(h, rolling, saved + stride + x, i + stride, left, right)
                            : AcrossRow(h, ground, i + stride, i + stride, left, right);
                    float target = h + change * rate;
                    rolling[next + x] = target < floor ? Math.Max(target, Math.Min(floor, World.HeightToMetres(original[x]))) : target;
                }

                // This was the last output row that needed the previous row's old heights.
                if (z > first) Array.Copy(rolling, previous, ground, start - stride, cols);
                (previous, next) = (next, previous);
            }
            Array.Copy(rolling, previous, ground, (end - 1) * stride, cols);
        });

        float AcrossRow(float height, float[] heights, int index, int other, bool left, bool right)
        {
            float sum = Transfer(height, heights[index], other, TalusSlope);
            if (left) sum += Transfer(height, heights[index - 1], other - 1, diagonalTalus) * 0.70710678f;
            if (right) sum += Transfer(height, heights[index + 1], other + 1, diagonalTalus) * 0.70710678f;
            return sum;
        }

        float Transfer(float height, float neighbour, int other, float talus)
        {
            float drop = height - neighbour;
            return drop > talus ? talus - drop
                : drop < -talus && KindAt(kind, other) == 0 ? -drop - talus : 0;
        }
    }
}
