using System.Buffers;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

public enum BrushMode
{
    Raise,
    Lower,
    Flatten,
    Smooth,
    Noise,
}

public enum BrushShape
{
    Circle,
    /// <summary>A square whose half-width is the radius; it can be rotated.</summary>
    Square,
}

public enum BrushFalloff
{
    /// <summary>Smoothstep from full at the centre to nothing at the edge.</summary>
    Smooth,
    Linear,
    /// <summary>Full strength right up to the edge, for flat pads and sharp cuts.</summary>
    Hard,
}

/// <summary>The outline and edge of a brush tip, shared by the height and layer brushes.</summary>
public readonly record struct BrushTip(float Radius, BrushShape Shape = BrushShape.Circle, BrushFalloff Falloff = BrushFalloff.Smooth, float RotationDegrees = 0)
{
    /// <summary>Cells that can be inside the tip centred on (cx, cz).</summary>
    public GridRect Bounds(float cx, float cz) =>
        GridRect.AroundCircle(cx, cz, Shape == BrushShape.Square ? Radius * 1.41422f : Radius);

    /// <summary>Distance of offset (dx, dz) from the centre as a fraction of the radius; 1 or more is outside.</summary>
    public float Distance(float dx, float dz) => Distance(dx, dz, Turn);

    /// <summary>The sine and cosine of the rotation (a circle has none), to work out once for many cells.</summary>
    internal (float Sin, float Cos) Turn =>
        Shape == BrushShape.Circle ? (0, 1) : MathF.SinCos(RotationDegrees * MathF.PI / 180f);

    /// <summary><see cref="Distance(float, float)"/> with this tip's <see cref="Turn"/> already worked out.</summary>
    internal float Distance(float dx, float dz, (float Sin, float Cos) turn)
    {
        if (Shape == BrushShape.Circle) return MathF.Sqrt(dx * dx + dz * dz) / Radius;
        // RotationDegrees is clockwise on the north-up map, as for stamps; undo it to get tip-space (u, v).
        float u = dx * turn.Cos - dz * turn.Sin, v = dx * turn.Sin + dz * turn.Cos;
        return Math.Max(MathF.Abs(u), MathF.Abs(v)) / Radius;
    }

    /// <summary>Weight 0..1 at a distance fraction from <see cref="Distance"/>.</summary>
    public float Weight(float distance)
    {
        if (distance >= 1) return 0;
        return Falloff switch
        {
            BrushFalloff.Hard => 1,
            BrushFalloff.Linear => 1 - distance,
            _ => TerrainBrush.Falloff(distance),
        };
    }
}

/// <param name="Radius">Brush radius in metres (half-width for a square).</param>
/// <param name="Strength">0..1. Raise/Lower/Noise move up to 4 m per dab at full strength; Flatten/Smooth blend that fraction per dab.</param>
/// <param name="TargetHeight">Flatten target in metres.</param>
/// <param name="NoiseScale">Noise feature size in metres.</param>
public sealed record BrushSettings(
    BrushMode Mode,
    float Radius,
    float Strength,
    float TargetHeight = 0,
    int NoiseSeed = 1,
    float NoiseScale = 64,
    BrushShape Shape = BrushShape.Circle,
    BrushFalloff Falloff = BrushFalloff.Smooth,
    float RotationDegrees = 0)
{
    public BrushTip Tip => new(Radius, Shape, Falloff, RotationDegrees);
}

/// <summary>Height brushes. A stroke is a series of dabs; each dab edits the cells under the brush tip.</summary>
public static class TerrainBrush
{
    private const float MaxStepMetres = 4f;
    private const float MaxHeight = 255f;

    /// <summary>Applies one dab centred on grid cell (cx, cz). Returns the cells changed.</summary>
    public static GridRect Dab(Grid<ushort> height, float cx, float cz, BrushSettings s, EditSession session, Noise? noise = null)
    {
        var tip = s.Tip;
        var rect = tip.Bounds(cx, cz).Clamp(height.Width, height.Height);
        if (rect.IsEmpty || s.Radius <= 0) return GridRect.Empty;
        session.Touch(height, rect);

        noise ??= s.Mode == BrushMode.Noise ? new Noise(s.NoiseSeed) : null;
        var turn = tip.Turn;
        int width = rect.X1 - rect.X0;
        // Noise costs far more per cell, so it gains from more threads much sooner.
        bool parallel = (long)width * (rect.Z1 - rect.Z0) >= (s.Mode == BrushMode.Noise ? 4_096 : 32_768);
        // The blur is read from a table made before the first write, so the rows don't depend on each other.
        var blur = s.Mode == BrushMode.Smooth ? new BlurTable(height, rect, Math.Max(1, (int)(s.Radius / 12)), parallel) : null;
        try
        {
            ForEach(rect.Z0, rect.Z1, parallel, z => DabRow(height, rect, z, cx, cz, s, tip, turn, noise, blur));
        }
        finally
        {
            blur?.Dispose();
        }
        return rect;
    }

    private static void DabRow(Grid<ushort> height, GridRect rect, int z, float cx, float cz, BrushSettings s, BrushTip tip,
        (float Sin, float Cos) turn, Noise? noise, BlurTable? blur)
    {
        var row = height.Row(z);
        float dz = z - cz;
        for (int x = rect.X0; x < rect.X1; x++)
        {
            float distance = tip.Distance(x - cx, dz, turn);
            if (distance >= 1) continue;
            float weight = tip.Weight(distance);
            if (weight <= 0) continue;
            float h = row[x] / 257f;
            h = s.Mode switch
            {
                BrushMode.Raise => h + MaxStepMetres * s.Strength * weight,
                BrushMode.Lower => h - MaxStepMetres * s.Strength * weight,
                BrushMode.Flatten => h + (s.TargetHeight - h) * Math.Min(1f, s.Strength * weight),
                BrushMode.Smooth => h + (blur!.Average(x, z) - h) * Math.Min(1f, s.Strength * weight),
                BrushMode.Noise => h + MaxStepMetres * s.Strength * weight * noise!.Fbm(x / s.NoiseScale, z / s.NoiseScale),
                _ => h,
            };
            row[x] = ToRaw(h);
        }
    }

    private static void ForEach(int from, int to, bool parallel, Action<int> action)
    {
        if (parallel) Parallel.For(from, to, action);
        else
            for (int i = from; i < to; i++) action(i);
    }

    /// <summary>Smooth 1 at the centre to 0 at the rim.</summary>
    public static float Falloff(float distanceFraction)
    {
        float t = Math.Clamp(1 - distanceFraction, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public static ushort ToRaw(float metres) => (ushort)Math.Clamp(MathF.Round(metres * 257f), 0, MaxHeight * 257f);

    /// <summary>
    /// Box-blurred heights (metres) for the cells of a rectangle, from a summed-area table of the heights as they were
    /// when it was made. The table is a rented buffer: a large brush would otherwise allocate tens of megabytes per dab.
    /// </summary>
    private sealed class BlurTable : IDisposable
    {
        private const int BandColumns = 256;
        private readonly GridRect _outer;
        private readonly int _reach, _width, _height, _stride;
        private readonly double[] _sums;

        public BlurTable(Grid<ushort> height, GridRect rect, int reach, bool parallel)
        {
            // Pad by the reach so the blur near the rect edge still sees real neighbours.
            _outer = new GridRect(rect.X0 - reach, rect.Z0 - reach, rect.X1 + reach, rect.Z1 + reach).Clamp(height.Width, height.Height);
            _reach = reach;
            _width = _outer.X1 - _outer.X0;
            _height = _outer.Z1 - _outer.Z0;
            _stride = _width + 1;
            _sums = ArrayPool<double>.Shared.Rent(_stride * (_height + 1));
            Array.Clear(_sums, 0, _stride);

            // First the running sum along each row, then down each column. Every cell gets the same additions in the
            // same order as in one pass, so the threads don't change the rounding.
            ForEach(0, _height, parallel, z =>
            {
                var row = height.Row(_outer.Z0 + z).Slice(_outer.X0, _width);
                var sums = _sums.AsSpan((z + 1) * _stride, _stride);
                double rowSum = 0;
                sums[0] = 0;
                for (int x = 0; x < row.Length; x++)
                {
                    rowSum += row[x] / 257.0;
                    sums[x + 1] = rowSum;
                }
            });
            ForEach(0, (_stride + BandColumns - 1) / BandColumns, parallel, band =>
            {
                int x0 = band * BandColumns, columns = Math.Min(BandColumns, _stride - x0);
                for (int z = 1; z <= _height; z++)
                {
                    var above = _sums.AsSpan((z - 1) * _stride + x0, columns);
                    var sums = _sums.AsSpan(z * _stride + x0, columns);
                    for (int x = 0; x < sums.Length; x++) sums[x] = above[x] + sums[x];
                }
            });
        }

        public float Average(int x, int z)
        {
            int gx = x - _outer.X0, gz = z - _outer.Z0;
            int x0 = Math.Max(gx - _reach, 0), x1 = Math.Min(gx + _reach + 1, _width);
            int z0 = Math.Max(gz - _reach, 0), z1 = Math.Min(gz + _reach + 1, _height);
            int south = z0 * _stride, north = z1 * _stride;
            double sum = _sums[x1 + north] - _sums[x0 + north] - _sums[x1 + south] + _sums[x0 + south];
            return (float)(sum / ((x1 - x0) * (z1 - z0)));
        }

        public void Dispose() => ArrayPool<double>.Shared.Return(_sums);
    }
}
