using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class BiomeBlendTests
{
    [Fact]
    public void Zero_width_and_zero_density_keep_the_original_grid()
    {
        var grid = StraightBorder(128, 128);
        var before = grid.Clone();
        Assert.Equal(0, Blend(grid, 0, seed: 42));
        Assert.Equal(0, Blend(grid, 16, seed: 42, density: 0));
        Assert.Equal(before.Data, grid.Data);
    }

    [Fact]
    public void The_mix_is_seeded_on_both_sides_and_tapers_away_from_the_border()
    {
        const int width = 16;
        var original = StraightBorder(128, 512);
        var a = original.Clone();
        var sameSeed = original.Clone();
        var otherSeed = original.Clone();
        Assert.True(Blend(a, width, seed: 42) > 0);
        Blend(sameSeed, width, seed: 42);
        Blend(otherSeed, width, seed: 43);
        Assert.Equal(a.Data, sameSeed.Data);
        Assert.False(a.Data.AsSpan().SequenceEqual(otherSeed.Data));

        for (int side = -1; side <= 1; side += 2)
        {
            int CountChanges(int near, int far)
            {
                int count = 0;
                for (int distance = near; distance <= far; distance++)
                    for (int z = 0; z < a.Height; z++)
                    {
                        int x = side < 0 ? 64 - distance : 63 + distance;
                        if (a[x, z] != original[x, z]) count++;
                    }
                return count;
            }

            int near = CountChanges(1, 4), mid = CountChanges(6, 9), far = CountChanges(11, 14);
            Assert.True(near > mid && mid > far && far > 0);
            Assert.Equal(0, CountChanges(width, 64));
        }
    }

    [Fact]
    public void The_mix_only_writes_inside_the_region_and_keeps_protected_cells()
    {
        var grid = StraightBorder(128, 128);
        var before = grid.Clone();
        var region = new GridRect(48, 32, 80, 96);
        var protection = new BitArray(grid.Data.Length);
        for (int z = 32; z < 64; z++)
            for (int x = region.X0; x < region.X1; x++)
                protection[x + z * grid.Width] = true;

        var unrestricted = before.Clone();
        Blend(unrestricted, 16, seed: 42);
        Assert.True(Blend(grid, 16, seed: 42, region: region, protection: protection) > 0);
        for (int z = 0; z < grid.Height; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                bool canChange = region.Contains(x, z) && !protection[x + z * grid.Width];
                Assert.Equal(canChange ? unrestricted[x, z] : before[x, z], grid[x, z]);
            }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Each_patch_uses_the_nearest_eligible_other_biome_at_a_three_way_border(bool skipSources)
    {
        const int width = 12;
        var grid = StraightBorder(48, 48);
        for (int z = 24; z < grid.Height; z++)
            grid.Row(z)[24..].Fill(2);
        var before = grid.Clone();
        bool SourceAllowed(int x, int z) => !skipSources || (x + z * 3) % 7 >= 3;
        Assert.True(Blend(grid, width, seed: 42, sourceAllowed: skipSources ? SourceAllowed : null) > 0);
        int nearJunction = 0;
        for (int z = 0; z < grid.Height; z++)
            for (int x = 0; x < grid.Width; x++)
            {
                if (before[x, z] == grid[x, z]) continue;
                if (Math.Abs(x - 24) < 6 && Math.Abs(z - 24) < 6) nearJunction++;
                int nearest = int.MaxValue, nearestNew = int.MaxValue;
                for (int nz = Math.Max(0, z - width); nz < Math.Min(grid.Height, z + width + 1); nz++)
                    for (int nx = Math.Max(0, x - width); nx < Math.Min(grid.Width, x + width + 1); nx++)
                    {
                        if (!SourceAllowed(nx, nz)) continue;
                        int dx = nx - x, dz = nz - z;
                        int distance = dx * dx + dz * dz;
                        if (before[nx, nz] != before[x, z]) nearest = Math.Min(nearest, distance);
                        if (before[nx, nz] == grid[x, z]) nearestNew = Math.Min(nearestNew, distance);
                    }
                Assert.InRange(nearest, 1, width * width);
                Assert.Equal(nearest, nearestNew);
            }
        Assert.True(nearJunction > 0);
    }

    [Theory]
    [InlineData(1f, 1f, false)]
    [InlineData(2.75f, 0.6f, true)]
    [InlineData(32f, 1f, true)]
    [InlineData(150f, 1.4f, false)]
    public void Blend_matches_brute_force_including_ties_and_callback_order(float width, float density, bool filter)
    {
        const int seed = 42;
        var random = new Random(719);
        var grid = new Grid<byte>(113, 94);
        for (int z = 0; z < grid.Height; z++)
            grid.Row(z)[96..].Fill(1);
        // Leave a large uniform interior and scatter several colours around tile and batch boundaries.
        for (int i = 0; i < 160; i++)
            grid[random.Next(94, grid.Width), random.Next(grid.Height)] = (byte)random.Next(3);
        grid[31, 65] = 1;
        grid[33, 65] = 2;
        grid[32, 64] = 2;
        grid[32, 66] = 1;

        var before = grid.Clone();
        var expected = grid.Clone();
        var region = new GridRect(3, 1, 108, 91);
        var protection = new BitArray(grid.Data.Length);
        for (int i = 0; i < protection.Length; i++)
            protection[i] = random.Next(9) == 0;

        bool SourceAllowed(int x, int z) => !filter || (x + z * 3) % 7 >= 3;
        bool CanMix(int cell, int source) => (cell + source) % 5 != 0;
        var expectedChanges = new List<(int Cell, int Source, byte Old, byte Value)>();
        for (int z = region.Z0; z < region.Z1; z++)
            for (int x = region.X0; x < region.X1; x++)
            {
                int cell = x + z * grid.Width;
                if (protection[cell]) continue;
                int source = ReferenceSource(before, x, z, width, SourceAllowed, out float best);
                if (source < 0 || !CanMix(cell, source)) continue;
                float edge = width == 1 ? 1 : TerrainBrush.Falloff((MathF.Sqrt(best) - 1) / (width - 1));
                if (BiomeBlend.PatchValue(x, z, seed) >= 0.5f * edge * Math.Min(1, density)) continue;
                expectedChanges.Add((cell, source, before.Data[cell], before.Data[source]));
                expected.Data[cell] = before.Data[source];
            }

        var changes = new List<(int Cell, int Source, byte Old, byte Value)>();
        int changed = 0, thread = Environment.CurrentManagedThreadId;
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        var world = WorldWith(grid, 1);
        Assert.True(runner.Run(world, "Blend biomes", session =>
            changed = BiomeBlend.Apply(grid, width, density, seed, session, region, protection,
                cancel: TestContext.Current.CancellationToken, sourceAllowed: filter ? SourceAllowed : null,
                canMix: CanMix, onChange: (cell, source, old, value) =>
                {
                    Assert.Equal(thread, Environment.CurrentManagedThreadId);
                    Assert.Equal(old, grid.Data[cell]);
                    changes.Add((cell, source, old, value));
                })));
        Assert.NotEmpty(expectedChanges);
        Assert.Equal(expectedChanges.Count, changed);
        Assert.Equal(expectedChanges, changes);
        Assert.Equal(expected.Data, grid.Data);
        Assert.Equal(1, grid.Version);
        Assert.NotNull(undo.Undo());
        Assert.Equal(before.Data, grid.Data);
    }

    [Fact]
    public void Patch_rejection_skips_the_pair_filter_when_no_patch_can_pass()
    {
        var grid = StraightBorder(2, 1);
        const int seed = 42;
        float minPatch = Math.Min(BiomeBlend.PatchValue(0, 0, seed), BiomeBlend.PatchValue(1, 0, seed));
        Assert.True(minPatch > 0);
        int calls = 0, changed = -1;
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(WorldWith(grid, 1), "Blend biomes", session =>
            changed = BiomeBlend.Apply(grid, 1, minPatch, seed, session, canMix: (_, _) =>
            {
                calls++;
                return true;
            })));
        Assert.Equal(0, changed);
        Assert.Equal(0, grid.Version);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Progress_is_ordered_on_the_calling_thread_and_completes()
    {
        var grid = StraightBorder(80, 144);
        var reports = new List<double>();
        int thread = Environment.CurrentManagedThreadId;
        var progress = new InlineProgress(value =>
        {
            Assert.Equal(thread, Environment.CurrentManagedThreadId);
            if (reports.Count > 0) Assert.True(value >= reports[^1]);
            reports.Add(value);
        });
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(WorldWith(grid, 1), "Blend biomes", session =>
            BiomeBlend.Apply(grid, 16, 1, 42, session, progress: progress,
                cancel: TestContext.Current.CancellationToken)));
        Assert.True(reports.Count > 2);
        Assert.Equal(0, reports[0]);
        Assert.Equal(1, reports[^1]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Cancellation_propagates_and_rolls_back(bool cancelDuringLookup)
    {
        var grid = StraightBorder(96, 144);
        var before = grid.Clone();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Exception? failure = null;
        runner.Failed += (_, args) => failure = args.Error;
        int callbacks = 0;
        Assert.False(runner.Run(WorldWith(grid, 1), "Blend biomes", session =>
            BiomeBlend.Apply(grid, 256, 1, 42, session, cancel: cts.Token,
                sourceAllowed: (x, z) =>
                {
                    if (cancelDuringLookup && x == 7 && z == 3) cts.Cancel();
                    return true;
                },
                onChange: (_, _, _, _) =>
                {
                    if (++callbacks == 3) cts.Cancel();
                })));
        Assert.IsType<OperationCanceledException>(failure);
        Assert.Equal(!cancelDuringLookup, callbacks >= 3);
        Assert.Equal(before.Data, grid.Data);
        Assert.Null(undo.Undo());
    }

    private static int ReferenceSource(Grid<byte> grid, int x, int z, float width,
        Func<int, int, bool> allowed, out float distance)
    {
        byte old = grid[x, z];
        float best = width * width;
        int source = -1;

        // Equal distances prefer the current row, then the nearer row above before below, then the left cell.
        for (int dz = 0; dz <= Math.Min((int)width, grid.Height - 1); dz++)
        {
            TryRow(z - dz);
            if (dz != 0) TryRow(z + dz);
        }
        distance = best;
        return source;

        void TryRow(int nz)
        {
            if (nz < 0 || nz >= grid.Height || (nz - z) * (nz - z) > best) return;
            int reach = (int)width;
            for (int nx = Math.Max(0, x - reach); nx <= Math.Min(grid.Width - 1, x + reach); nx++)
            {
                int dx = nx - x, dz = nz - z;
                int d = dx * dx + dz * dz;
                if (d > best || (d == best && source >= 0) || grid[nx, nz] == old || !allowed(nx, nz)) continue;
                best = d;
                source = nx + nz * grid.Width;
            }
        }
    }

    private sealed class InlineProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    private static int Blend(Grid<byte> grid, float width, int seed, float density = 1,
        GridRect? region = null, BitArray? protection = null, Func<int, int, bool>? sourceAllowed = null)
    {
        var world = WorldWith(grid, 1);
        int changed = -1;
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Blend biomes", session =>
            changed = BiomeBlend.Apply(grid, width, density, seed, session, region, protection,
                cancel: TestContext.Current.CancellationToken, sourceAllowed: sourceAllowed)));
        return changed;
    }

    private static Grid<byte> StraightBorder(int width, int height)
    {
        var grid = new Grid<byte>(width, height);
        for (int z = 0; z < height; z++) grid.Row(z)[(width / 2)..].Fill(1);
        return grid;
    }

    private static World WorldWith(Grid<byte> grid, int cellSize) => new()
    {
        Name = "Blend test",
        Size = grid.Width * cellSize,
        Height = new(grid.Width * cellSize, grid.Width * cellSize),
        Biomes = new(grid, [0x004000, 0xFFE477, 0xFFFFFF]),
    };
}
