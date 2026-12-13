using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>The fast stamp drawing must give the same cells as the plain per-cell algorithm it replaced.</summary>
public sealed class StampDrawTests
{
    private const int MapSize = 1024;

    [Fact]
    public void A_clipped_row_draws_every_cell_at_the_stamp_edge()
    {
        // Terrain draws each stamp in 128 m tiles. A tile that starts or ends on the stamp's last cell must still draw it.
        var stamp = new StampImage { Name = "flat", Size = 256, HeightConst = 100, AlphaConst = 1 };
        var rng = new Random(108);
        var mismatches = new List<string>();
        for (int trial = 0; trial < 120 && mismatches.Count < 5; trial++)
        {
            // Whole-metre positions, as the generator places them.
            var p = new StampPlacement(rng.Next(200, 824), rng.Next(200, 824), rng.Next(40, 700), (float)(rng.NextDouble() * 360));
            var expected = new Grid<ushort>(MapSize, MapSize);
            ReferenceDraw(expected, stamp, p);

            var actual = new Grid<ushort>(MapSize, MapSize);
            var reach = StampOp.Reach(p, MapSize, MapSize);
            for (int z = reach.Z0; z < reach.Z1; z++)
            {
                var row = expected.Row(z);
                int first = row.IndexOfAnyExcept((ushort)0), last = row.LastIndexOfAnyExcept((ushort)0);
                if (first < 0) continue;
                // Tiles that start on the first or last drawn cell, and tiles that end on them.
                foreach (int x0 in new[] { first, last, first - 15, last - 15 })
                {
                    var clip = new GridRect(Math.Max(0, x0), z, Math.Min(MapSize, x0 + 16), z + 1);
                    StampOp.DrawClipped(actual, null, stamp, p, clip);
                    for (int x = clip.X0; x < clip.X1; x++)
                        if (actual[x, z] != expected[x, z])
                            mismatches.Add($"{p} cell ({x}, {z}): {actual[x, z]}, expected {expected[x, z]}");
                }
            }
        }
        Assert.Empty(mismatches);
    }

    [Fact]
    public void A_stamp_at_a_fractional_position_draws_the_same_cells_as_the_per_cell_algorithm()
    {
        // The hand Stamp tool places stamps at fractional positions. The 8-cell vector rows must round as the per-cell path does.
        // Rounding differs at most by one float step of x - X, where that crosses a power of two far from a small X.
        // A steep checkerboard stamp turns that step into a different raw height, so the test can see it.
        const int map = 2048;
        var rng = new Random(225);
        var stamp = Checkerboard(rng, 512);
        var start = new Grid<ushort>(map, map);
        for (int i = 0; i < start.Data.Length; i++) start.Data[i] = (ushort)rng.Next(20 * 257, 120 * 257);
        var mismatches = new List<string>();
        for (int trial = 0; trial < 12 && mismatches.Count < 5; trial++)
        {
            // Large stamps near the west edge, and smaller ones anywhere (both the row-by-row and the parallel path).
            bool large = trial % 2 == 0;
            var p = new StampPlacement(
                large ? (float)(rng.NextDouble() * 64) : (float)(rng.NextDouble() * map),
                (float)(rng.NextDouble() * map),
                large ? 2048 + (float)rng.NextDouble() * 512 : 50 + (float)rng.NextDouble() * 350,
                (float)(rng.NextDouble() * 360),
                Strength: 0.2f + (float)rng.NextDouble(), Additive: trial % 4 == 1,
                HeightScale: 0.5f + (float)rng.NextDouble(), HeightOffset: (float)(rng.NextDouble() * 10 - 5));
            var expected = start.Clone();
            ReferenceDraw(expected, stamp, p);
            var actual = start.Clone();
            StampOp.Draw(actual, null, stamp, p);
            for (int i = 0; i < actual.Data.Length && mismatches.Count < 5; i++)
                if (actual.Data[i] != expected.Data[i])
                    mismatches.Add($"{p} cell ({i % map}, {i / map}): {actual.Data[i]}, expected {expected.Data[i]}");
        }
        Assert.Empty(mismatches);
    }

    private static StampImage Checkerboard(Random rng, int size)
    {
        var height = new float[size * size];
        var alpha = new float[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                height[x + y * size] = (x + y) % 2 == 0 ? 0 : 255;
                alpha[x + y * size] = 0.5f + (float)rng.NextDouble() / 2;
            }
        return new StampImage { Name = "checkerboard", Size = size, Height = height, Alpha = alpha };
    }

    /// <summary>The stamp drawing from before the fast path: every cell in reach, sampled one at a time.</summary>
    private static void ReferenceDraw(Grid<ushort> height, StampImage stamp, StampPlacement p)
    {
        float scale = p.SizeMetres / stamp.Size;
        var rect = StampOp.Reach(p, height.Width, height.Height);
        float angle = -p.RotationDegrees * MathF.PI / 180f;
        float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
        float centre = stamp.Size / 2f;
        for (int z = rect.Z0; z < rect.Z1; z++)
        {
            var row = height.Row(z);
            float dz = z - p.Z;
            for (int x = rect.X0; x < rect.X1; x++)
            {
                float dx = x - p.X;
                float sx = (dx * cos + dz * sin) / scale + centre;
                float sy = (-dx * sin + dz * cos) / scale + centre;
                float alpha = stamp.SampleAlpha(sx, sy) * p.Strength;
                if (alpha >= 1e-5f)
                {
                    float target = stamp.SampleHeight(sx, sy) * p.HeightScale + p.HeightOffset;
                    float h = row[x] / 257f;
                    h = p.Additive ? h + target * alpha : h + (target - h) * Math.Min(alpha, 1f);
                    row[x] = TerrainBrush.ToRaw(h);
                }
            }
        }
    }
}
