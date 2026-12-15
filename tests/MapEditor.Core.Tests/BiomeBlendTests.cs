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
