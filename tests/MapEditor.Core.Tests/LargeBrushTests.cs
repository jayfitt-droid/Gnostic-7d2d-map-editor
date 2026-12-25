using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Large terrain brushes (#738): faster dabs and dabs made in slices must leave exactly the same ground.</summary>
public sealed class LargeBrushTests
{
    private const int Size = 640;

    private static World Rough()
    {
        var world = TestWorlds.Flat(Size);
        var random = new Random(738);
        // Reaches both ends of the height range, so the clamp is covered as well.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = (ushort)Math.Clamp(32768 + 34000 * MathF.Sin(x / 37f) * MathF.Cos(z / 53f) + random.Next(-600, 600), 0, 65535);
        return world;
    }

    public static TheoryData<BrushMode, BrushShape, BrushFalloff> Tips()
    {
        var data = new TheoryData<BrushMode, BrushShape, BrushFalloff>();
        foreach (var mode in Enum.GetValues<BrushMode>())
            foreach (var shape in Enum.GetValues<BrushShape>())
                foreach (var falloff in Enum.GetValues<BrushFalloff>())
                    data.Add(mode, shape, falloff);
        return data;
    }

    [Theory]
    [MemberData(nameof(Tips))]
    public void Dab_gives_the_same_heights_as_the_plain_calculation(BrushMode mode, BrushShape shape, BrushFalloff falloff)
    {
        var world = Rough();
        var expected = world.Height.Clone();
        var noise = new Noise(5);
        // Small and large, inside the map and over its edges and corners. They overlap, so an error would carry on.
        foreach (var (x, z, radius) in new[]
                 {
                     (300.25f, 310.75f, 7f), (320.5f, 300.1f, 230f), (12.3f, 400f, 9f), (20f, 610.6f, 210f), (600.7f, -15f, 180f),
                     (330f, 290f, 230f),
                 })
        {
            var settings = new BrushSettings(mode, radius, 0.7f, TargetHeight: 90, NoiseSeed: 5, NoiseScale: 48, Shape: shape,
                Falloff: falloff, RotationDegrees: 30);
            PlainDab(expected, x, z, settings, noise);
            TerrainBrush.Dab(world.Height, x, z, settings, new EditSession("Brush"), noise);
            Assert.True(expected.Data.AsSpan().SequenceEqual(world.Height.Data), $"Radius {radius} at ({x}, {z})");
        }
    }

    private static readonly BrushMode[] Modes = Enum.GetValues<BrushMode>();

    private sealed record QueuedDab(float X, float Z, BrushSettings Settings);

    /// <summary>A stroke whose brush changes size, strength and mode on the way.</summary>
    private static List<QueuedDab> Stroke() =>
    [
        .. Enumerable.Range(0, 15).Select(i => new QueuedDab(150 + i * 20, 200 + i * 9,
            new BrushSettings(Modes[i % Modes.Length], 20 + i * 8, 0.3f + i * 0.04f, TargetHeight: 60 + i))),
    ];

    private static ushort[] MadeAtOnce(List<QueuedDab> stroke)
    {
        var height = Rough().Height;
        var session = new EditSession("Brush");
        foreach (var dab in stroke) TerrainBrush.Dab(height, dab.X, dab.Z, dab.Settings, session);
        return height.Data;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(35)]
    [InlineData(100_000)]
    public void Any_slice_length_makes_the_same_dabs_in_the_same_order(int budget)
    {
        var stroke = Stroke();
        var world = Rough();
        var session = new EditSession("Brush");
        var now = TimeSpan.Zero;
        var made = new List<QueuedDab>();
        var queue = new DabQueue<QueuedDab>(dab =>
        {
            made.Add(dab);
            TerrainBrush.Dab(world.Height, dab.X, dab.Z, dab.Settings, session);
            now += TimeSpan.FromMilliseconds(10);
        }, () => now);

        // New dabs arrive while older ones still wait, as they do under a moving mouse.
        for (int i = 0; i < stroke.Count; i += 3)
        {
            foreach (var dab in stroke.Skip(i).Take(3)) queue.Add(dab);
            queue.MakeSlice(TimeSpan.FromMilliseconds(budget));
        }
        while (!queue.IsEmpty) queue.MakeSlice(TimeSpan.FromMilliseconds(budget));

        Assert.Equal(stroke, made);
        Assert.True(MadeAtOnce(stroke).AsSpan().SequenceEqual(world.Height.Data));
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(10, 1)]
    [InlineData(12, 2)]
    [InlineData(25, 3)]
    [InlineData(1000, 8)]
    public void A_slice_stops_when_its_time_has_gone_but_makes_at_least_one_dab(int budget, int expected)
    {
        var now = TimeSpan.FromHours(3);
        var made = new List<int>();
        var queue = new DabQueue<int>(dab =>
        {
            made.Add(dab);
            now += TimeSpan.FromMilliseconds(10);
        }, () => now);
        for (int i = 0; i < 8; i++) queue.Add(i);

        queue.MakeSlice(TimeSpan.FromMilliseconds(budget));

        Assert.Equal(Enumerable.Range(0, expected), made);
        Assert.Equal(expected == 8, queue.IsEmpty);
    }

    [Fact]
    public void Ending_a_stroke_makes_the_dabs_that_are_left_and_undo_puts_the_ground_back()
    {
        var stroke = Stroke();
        var world = Rough();
        var before = world.Height.Clone();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var session = edits.Begin(world, "Brush");
        var queue = new DabQueue<QueuedDab>(dab => TerrainBrush.Dab(world.Height, dab.X, dab.Z, dab.Settings, session), () => TimeSpan.Zero);
        foreach (var dab in stroke) queue.Add(dab);
        Assert.True(edits.Step(session, _ => queue.MakeAll()));
        Assert.True(queue.IsEmpty);
        Assert.True(edits.Commit(session));

        var after = MadeAtOnce(stroke);
        Assert.True(after.AsSpan().SequenceEqual(world.Height.Data));
        undo.Undo();
        Assert.True(before.Data.AsSpan().SequenceEqual(world.Height.Data));
        undo.Redo();
        Assert.True(after.AsSpan().SequenceEqual(world.Height.Data));
        Assert.False(undo.CanRedo);
    }

    [Fact]
    public void Clearing_the_queue_drops_the_dabs_that_are_left()
    {
        var made = new List<int>();
        var queue = new DabQueue<int>(made.Add, () => TimeSpan.Zero);
        for (int i = 0; i < 4; i++) queue.Add(i);
        queue.MakeSlice(TimeSpan.Zero);
        queue.Clear();

        Assert.True(queue.IsEmpty);
        queue.MakeSlice(TimeSpan.FromSeconds(1));
        queue.MakeAll();
        Assert.Equal([0], made);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_dab_that_fails_drops_the_rest_and_rolls_the_stroke_back(bool ending)
    {
        var world = Rough();
        var before = world.Height.Clone();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var session = edits.Begin(world, "Brush");
        int asked = 0;
        var queue = new DabQueue<QueuedDab>(dab =>
        {
            TerrainBrush.Dab(world.Height, dab.X, dab.Z, dab.Settings, session);
            if (++asked == 3) throw new InvalidOperationException("Test");
        }, () => TimeSpan.Zero);
        // By the time the failure is reported nothing may be left: the message it shows lets the window run on.
        bool? emptyWhenReported = null;
        edits.Failed += (_, _) => emptyWhenReported = queue.IsEmpty;
        foreach (var dab in Stroke()) queue.Add(dab);

        Assert.False(edits.Step(session, _ =>
        {
            if (ending) queue.MakeAll();
            else queue.MakeSlice(TimeSpan.FromSeconds(1));
        }));

        Assert.True(emptyWhenReported);
        Assert.Equal(3, asked);
        Assert.True(before.Data.AsSpan().SequenceEqual(world.Height.Data));
        Assert.False(undo.CanUndo);
    }

    // ---- the calculation as it was before #738, on one thread --------------

    private static void PlainDab(Grid<ushort> height, float cx, float cz, BrushSettings s, Noise noise)
    {
        var rect = GridRect.AroundCircle(cx, cz, s.Shape == BrushShape.Square ? s.Radius * 1.41422f : s.Radius)
            .Clamp(height.Width, height.Height);
        float[]? smoothed = s.Mode == BrushMode.Smooth ? PlainBlur(height, rect, Math.Max(1, (int)(s.Radius / 12))) : null;
        int w = rect.X1 - rect.X0;
        for (int z = rect.Z0; z < rect.Z1; z++)
            for (int x = rect.X0; x < rect.X1; x++)
            {
                float weight = PlainWeight(x - cx, z - cz, s);
                if (weight <= 0) continue;
                float h = height[x, z] / 257f;
                h = s.Mode switch
                {
                    BrushMode.Raise => h + 4f * s.Strength * weight,
                    BrushMode.Lower => h - 4f * s.Strength * weight,
                    BrushMode.Flatten => h + (s.TargetHeight - h) * Math.Min(1f, s.Strength * weight),
                    BrushMode.Smooth => h + (smoothed![(x - rect.X0) + (z - rect.Z0) * w] - h) * Math.Min(1f, s.Strength * weight),
                    _ => h + 4f * s.Strength * weight * noise.Fbm(x / s.NoiseScale, z / s.NoiseScale),
                };
                height[x, z] = (ushort)Math.Clamp(MathF.Round(h * 257f), 0, 255f * 257f);
            }
    }

    private static float PlainWeight(float dx, float dz, BrushSettings s)
    {
        float distance;
        if (s.Shape == BrushShape.Circle)
            distance = MathF.Sqrt(dx * dx + dz * dz) / s.Radius;
        else
        {
            var (sin, cos) = MathF.SinCos(s.RotationDegrees * MathF.PI / 180f);
            float u = dx * cos - dz * sin, v = dx * sin + dz * cos;
            distance = Math.Max(MathF.Abs(u), MathF.Abs(v)) / s.Radius;
        }
        if (distance >= 1) return 0;
        float t = Math.Clamp(1 - distance, 0, 1);
        return s.Falloff switch
        {
            BrushFalloff.Hard => 1,
            BrushFalloff.Linear => 1 - distance,
            _ => t * t * (3 - 2 * t),
        };
    }

    private static float[] PlainBlur(Grid<ushort> height, GridRect rect, int k)
    {
        var outer = new GridRect(rect.X0 - k, rect.Z0 - k, rect.X1 + k, rect.Z1 + k).Clamp(height.Width, height.Height);
        int ow = outer.X1 - outer.X0, oh = outer.Z1 - outer.Z0;
        var sat = new double[(ow + 1) * (oh + 1)];
        for (int z = 0; z < oh; z++)
        {
            double rowSum = 0;
            for (int x = 0; x < ow; x++)
            {
                rowSum += height[outer.X0 + x, outer.Z0 + z] / 257.0;
                sat[(x + 1) + (z + 1) * (ow + 1)] = sat[(x + 1) + z * (ow + 1)] + rowSum;
            }
        }

        int w = rect.X1 - rect.X0, h = rect.Z1 - rect.Z0;
        var result = new float[w * h];
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                int gx = rect.X0 + x - outer.X0, gz = rect.Z0 + z - outer.Z0;
                int x0 = Math.Max(gx - k, 0), x1 = Math.Min(gx + k + 1, ow);
                int z0 = Math.Max(gz - k, 0), z1 = Math.Min(gz + k + 1, oh);
                double sum = sat[x1 + z1 * (ow + 1)] - sat[x0 + z1 * (ow + 1)] - sat[x1 + z0 * (ow + 1)] + sat[x0 + z0 * (ow + 1)];
                result[x + z * w] = (float)(sum / ((x1 - x0) * (z1 - z0)));
            }
        return result;
    }
}
