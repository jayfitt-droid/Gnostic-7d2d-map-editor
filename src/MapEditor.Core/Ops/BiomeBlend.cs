using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Mixes patches of neighbouring biomes into the edges of each biome.</summary>
public static class BiomeBlend
{
    public static int Apply(Grid<byte> grid, float width, float density, int seed, EditSession session,
        GridRect? region = null, BitArray? protectedCells = null, int cellSize = 1,
        IProgress<double>? progress = null, CancellationToken cancel = default,
        Action<int, int, byte, byte>? onChange = null, Func<int, int, bool>? canMix = null,
        Func<int, int, bool>? sourceAllowed = null)
    {
        cancel.ThrowIfCancellationRequested();
        if (width < 1 || density <= 0) return 0;
        var cells = region ?? new GridRect(0, 0, grid.Width, grid.Height);
        return Mix(grid, (byte[])grid.Data.Clone(), cells, width, density, seed, session, cellSize,
            protectedCells, progress, cancel, onChange, canMix, sourceAllowed);
    }

    private static int Mix(Grid<byte> grid, byte[] before, GridRect region, float width, float density, int seed,
        EditSession session, int cellSize, BitArray? protectedCells = null, IProgress<double>? progress = null,
        CancellationToken cancel = default, Action<int, int, byte, byte>? onChange = null,
        Func<int, int, bool>? canMix = null, Func<int, int, bool>? sourceAllowed = null)
    {
        region = region.Clamp(grid.Width, grid.Height);
        if (region.IsEmpty || width < 1) return 0;
        density = Math.Min(1, density);
        int reach = (int)Math.Min(width, Math.Max(grid.Width, grid.Height));
        float limit = width * width;
        var source = new GridRect(region.X0 - reach, region.Z0 - reach, region.X1 + reach, region.Z1 + reach)
            .Clamp(grid.Width, grid.Height);
        int stride = source.X1 - source.X0;
        var (nearest, across) = HorizontalNeighbours(before, grid.Width, source, sourceAllowed, cancel);
        int changed = 0;
        int reportEvery = Math.Max(1, (region.Z1 - region.Z0) / 100);
        for (int z = region.Z0; z < region.Z1; z++)
        {
            cancel.ThrowIfCancellationRequested();
            if ((z - region.Z0) % reportEvery == 0)
                progress?.Report((double)(z - region.Z0) / (region.Z1 - region.Z0));
            for (int x = region.X0; x < region.X1; x++)
            {
                int cell = x + z * grid.Width;
                if (protectedCells is not null && protectedCells[cell]) continue;

                byte old = before[cell];
                int other = -1;
                float best = limit;
                int column = x - source.X0;
                int row = (z - source.Z0) * stride + column;
                TryRow(cell, row, 0);

                // Each row contributes its nearest eligible cell of a different biome.
                int above = Math.Min(reach, z - source.Z0);
                int below = Math.Min(reach, source.Z1 - z - 1);
                for (int dz = 1; dz <= Math.Max(above, below) && (float)dz * dz <= best; dz++)
                {
                    float vertical = (float)dz * dz;
                    if (dz <= above) TryRow(cell - dz * grid.Width, row - dz * stride, vertical);
                    if (dz <= below) TryRow(cell + dz * grid.Width, row + dz * stride, vertical);
                }

                if (other < 0 || before[other] == grid.Data[cell] || canMix?.Invoke(cell, other) == false) continue;
                // Adjacent cells are at the border. A one-cell band can only mix those cells.
                float edge = width == 1 ? 1 : TerrainBrush.Falloff((MathF.Sqrt(best) - 1) / (width - 1));
                if (PatchValue(x, z, seed) >= 0.5f * edge * density) continue;

                if (changed == 0) session.Touch(grid, region, cellSize);
                onChange?.Invoke(cell, other, old, before[other]);
                grid.Data[cell] = before[other];
                changed++;

                void TryRow(int at, int horizontal, float vertical)
                {
                    int candidate = nearest is null ? at : nearest[horizontal];
                    if (candidate < 0) return;
                    if (before[candidate] == old) candidate = across[horizontal];
                    if (candidate < 0) return;
                    int offset = candidate - at;
                    float distance = vertical + (float)offset * offset;
                    if (distance > best || (distance == best && other >= 0)) return;
                    best = distance;
                    other = candidate;
                }
            }
        }
        cancel.ThrowIfCancellationRequested();
        progress?.Report(1);
        return changed;
    }

    private static (int[]? Nearest, int[] Different) HorizontalNeighbours(byte[] before, int width, GridRect source,
        Func<int, int, bool>? sourceAllowed, CancellationToken cancel)
    {
        int stride = source.X1 - source.X0;
        var different = new int[stride * (source.Z1 - source.Z0)];
        var nearest = sourceAllowed is null ? null : new int[different.Length];
        for (int z = source.Z0; z < source.Z1; z++)
        {
            cancel.ThrowIfCancellationRequested();
            int start = z * width + source.X0;
            int row = (z - source.Z0) * stride;
            if (sourceAllowed is null)
            {
                int left = -1, right = 0;
                while (right < stride)
                {
                    int first = right++;
                    while (right < stride && before[start + right] == before[start + first]) right++;
                    for (int x = first; x < right; x++)
                        different[row + x] = left >= 0 && (right == stride || x - left <= right - x)
                            ? start + left : right < stride ? start + right : -1;
                    left = right - 1;
                }
                continue;
            }

            // For a row with excluded sources, track the two closest eligible colours in each direction.
            // The second candidate is needed only when the first has the destination's colour.
            int firstSource = -1, secondSource = -1;
            for (int x = 0; x < stride; x++)
            {
                if (sourceAllowed(source.X0 + x, z)) Advance(start + x);
                nearest![row + x] = firstSource;
                different[row + x] = secondSource;
            }
            firstSource = secondSource = -1;
            for (int x = stride - 1; x >= 0; x--)
            {
                int at = start + x, slot = row + x;
                int left = nearest![slot];
                if (left == at) Advance(at);
                if (firstSource < 0) continue;
                int leftOther = different[slot];
                if (left >= 0 && at - left <= firstSource - at)
                    different[slot] = Closer(leftOther, OtherThan(firstSource, secondSource, left), at);
                else
                {
                    nearest[slot] = firstSource;
                    different[slot] = Closer(OtherThan(left, leftOther, firstSource), secondSource, at);
                }
            }

            void Advance(int at)
            {
                if (firstSource >= 0 && before[firstSource] != before[at]) secondSource = firstSource;
                firstSource = at;
            }
        }
        return (nearest, different);

        int OtherThan(int first, int second, int cell) => first >= 0 && before[first] != before[cell] ? first : second;

        static int Closer(int left, int right, int at) =>
            left >= 0 && (right < 0 || at - left <= right - at) ? left : right;
    }

    // Jittered Voronoi patches share a uniform random value, so nearby cells tend to change together.
    internal static float PatchValue(int x, int z, int seed)
    {
        // Rotate the lattice so patches do not line up with a north-south or east-west border.
        float u = (0.8f * x - 0.6f * z) / 2.2f;
        float v = (0.6f * x + 0.8f * z) / 2.2f;
        int a = (int)MathF.Round(u), b = (int)MathF.Round(v);
        float best = float.PositiveInfinity;
        uint patch = 0;
        for (int j = b - 1; j <= b + 1; j++)
            for (int i = a - 1; i <= a + 1; i++)
            {
                uint hash = Hash(i, j, seed);
                float du = i - u + (hash & 255) / 512f - 0.25f;
                float dv = j - v + ((hash >> 8) & 255) / 512f - 0.25f;
                float distance = du * du + dv * dv;
                if (distance >= best) continue;
                best = distance;
                patch = hash;
            }
        return (patch >> 16) / 65536f;
    }

    private static uint Hash(int x, int z, int seed)
    {
        unchecked
        {
            uint hash = ((uint)x * 0x9E3779B9) ^ ((uint)z * 0x85EBCA6B) ^ (uint)seed;
            hash = (hash ^ (hash >> 16)) * 0x7FEB352D;
            hash = (hash ^ (hash >> 15)) * 0x846CA68B;
            return hash ^ (hash >> 16);
        }
    }
}
