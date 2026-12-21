using System.Collections;
using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Mixes patches of neighbouring biomes into the edges of each biome.</summary>
public static class BiomeBlend
{
    private const int TileSize = 32;
    private const int BatchRows = 64;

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
        var options = new ParallelOptions { CancellationToken = cancel };
        var (activeTiles, tileColumns) = FindActiveTiles(before, grid.Width, source, reach, options);
        if (Array.IndexOf(activeTiles, true) < 0)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report(1);
            return 0;
        }
        var (nearest, across) = HorizontalNeighbours(before, grid.Width, source, sourceAllowed, options);
        int changed = 0;
        int regionWidth = region.X1 - region.X0;
        int regionHeight = region.Z1 - region.Z0;
        var results = new int[regionWidth * Math.Min(BatchRows, regionHeight)];
        for (int start = region.Z0; start < region.Z1; start += BatchRows)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report((double)(start - region.Z0) / regionHeight);

            int end = Math.Min(start + BatchRows, region.Z1);
            Parallel.For(start, end, options, z =>
            {
                int resultRow = (z - start) * regionWidth;
                Array.Fill(results, -1, resultRow, regionWidth);
                int tileRow = (z - source.Z0) / TileSize * tileColumns;
                for (int x = region.X0; x < region.X1;)
                {
                    cancel.ThrowIfCancellationRequested();
                    int tile = (x - source.X0) / TileSize;
                    int tileEnd = Math.Min(region.X1, source.X0 + (tile + 1) * TileSize);
                    if (activeTiles[tileRow + tile])
                        for (int column = x; column < tileEnd; column++)
                        {
                            int cell = column + z * grid.Width;
                            if (protectedCells is not null && protectedCells[cell]) continue;
                            float patch = PatchValue(column, z, seed);
                            // The edge factor is at most 1, so this patch can never pass.
                            if (patch >= 0.5f * density) continue;
                            results[resultRow + column - region.X0] = FindSource(column, z, cell, patch);
                        }
                    x = tileEnd;
                }
            });

            // Callbacks can update the biome mask. Apply results in the original row-major order.
            for (int z = start; z < end; z++)
            {
                cancel.ThrowIfCancellationRequested();
                int cell = z * grid.Width + region.X0;
                int result = (z - start) * regionWidth;
                for (int x = 0; x < regionWidth; x++, cell++, result++)
                {
                    int other = results[result];
                    if (other < 0 || before[other] == grid.Data[cell] || canMix?.Invoke(cell, other) == false) continue;
                    if (changed == 0) session.Touch(grid, region, cellSize);
                    onChange?.Invoke(cell, other, before[cell], before[other]);
                    grid.Data[cell] = before[other];
                    changed++;
                }
            }
        }
        cancel.ThrowIfCancellationRequested();
        progress?.Report(1);
        return changed;

        int FindSource(int x, int z, int cell, float patch)
        {
            byte old = before[cell];
            int other = -1;
            float best = limit;
            int row = (z - source.Z0) * stride + x - source.X0;
            TryRow(cell, row, 0);

            // Each row contributes its nearest eligible cell of a different biome.
            int above = Math.Min(reach, z - source.Z0);
            int below = Math.Min(reach, source.Z1 - z - 1);
            int rows = Math.Max(above, below);
            for (int dz = 1; dz <= rows && (float)dz * dz <= best; dz++)
            {
                if ((dz & 63) == 0) cancel.ThrowIfCancellationRequested();
                float vertical = (float)dz * dz;
                if (dz <= above) TryRow(cell - dz * grid.Width, row - dz * stride, vertical);
                if (dz <= below) TryRow(cell + dz * grid.Width, row + dz * stride, vertical);
            }

            if (other < 0) return -1;
            // Adjacent cells are at the border. A one-cell band can only mix those cells.
            float edge = width == 1 ? 1 : TerrainBrush.Falloff((MathF.Sqrt(best) - 1) / (width - 1));
            return patch >= 0.5f * edge * density ? -1 : other;

            void TryRow(int at, int horizontal, float vertical)
            {
                int candidate = nearest is null ? at : Decode(nearest[horizontal], at);
                if (candidate < 0) return;
                if (before[candidate] == old) candidate = Decode(across[horizontal], at);
                if (candidate < 0) return;
                int offset = candidate - at;
                float distance = vertical + (float)offset * offset;
                if (distance > best || (distance == best && other >= 0)) return;
                best = distance;
                other = candidate;
            }
        }
    }

    private static (bool[] Active, int Columns) FindActiveTiles(byte[] before, int width, GridRect source,
        int reach, ParallelOptions options)
    {
        int columns = (source.X1 - source.X0 - 1) / TileSize + 1;
        int rows = (source.Z1 - source.Z0 - 1) / TileSize + 1;
        var colours = new int[columns * rows];
        Parallel.For(0, rows, options, tz =>
        {
            int z0 = source.Z0 + tz * TileSize;
            int z1 = Math.Min(z0 + TileSize, source.Z1);
            for (int tx = 0; tx < columns; tx++)
            {
                options.CancellationToken.ThrowIfCancellationRequested();
                int x0 = source.X0 + tx * TileSize;
                int length = Math.Min(TileSize, source.X1 - x0);
                byte colour = before[z0 * width + x0];
                int tile = tz * columns + tx;
                colours[tile] = colour;
                for (int z = z0; z < z1; z++)
                    if (before.AsSpan(z * width + x0, length).ContainsAnyExcept(colour))
                    {
                        colours[tile] = -1;
                        break;
                    }
            }
        });

        // A rectangle with no mixed tile or colour transition is uniform.
        int pitch = columns + 1;
        var prefix = new int[pitch * (rows + 1)];
        for (int z = 0; z < rows; z++)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            int transitions = 0;
            for (int x = 0; x < columns; x++)
            {
                int tile = z * columns + x;
                int colour = colours[tile];
                if (colour < 0 || (x > 0 && colours[tile - 1] != colour)
                    || (z > 0 && colours[tile - columns] != colour))
                    transitions++;
                prefix[(z + 1) * pitch + x + 1] = prefix[z * pitch + x + 1] + transitions;
            }
        }

        var active = new bool[colours.Length];
        // Round outwards so every tile intersecting the cell search is covered.
        int padding = reach / TileSize + 1;
        for (int z = 0; z < rows; z++)
        {
            options.CancellationToken.ThrowIfCancellationRequested();
            int top = Math.Max(0, z - padding) * pitch;
            int bottom = Math.Min(rows, z + padding + 1) * pitch;
            for (int x = 0; x < columns; x++)
            {
                int left = Math.Max(0, x - padding), right = Math.Min(columns, x + padding + 1);
                active[z * columns + x] = prefix[bottom + right] - prefix[bottom + left]
                    != prefix[top + right] - prefix[top + left];
            }
        }
        return (active, columns);
    }

    // Offsets instead of cell indices halve the memory. The minimum value marks a missing neighbour.
    private static short Encode(int cell, int at) => cell < 0 ? short.MinValue : checked((short)(cell - at));

    private static int Decode(short offset, int at) => offset == short.MinValue ? -1 : at + offset;

    private static (short[]? Nearest, short[] Different) HorizontalNeighbours(byte[] before, int width, GridRect source,
        Func<int, int, bool>? sourceAllowed, ParallelOptions options)
    {
        int stride = source.X1 - source.X0;
        var different = new short[stride * (source.Z1 - source.Z0)];
        var nearest = sourceAllowed is null ? null : new short[different.Length];
        Parallel.For(source.Z0, source.Z1, options, z =>
        {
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
                        different[row + x] = Encode(left >= 0 && (right == stride || x - left <= right - x)
                            ? left : right < stride ? right : -1, x);
                    left = right - 1;
                }
                return;
            }

            // For a row with excluded sources, track the two closest eligible colours in each direction.
            // The second candidate is needed only when the first has the destination's colour.
            int firstSource = -1, secondSource = -1;
            for (int x = 0; x < stride; x++)
            {
                if ((x & 255) == 0) options.CancellationToken.ThrowIfCancellationRequested();
                if (sourceAllowed(source.X0 + x, z)) Advance(start + x);
                nearest![row + x] = Encode(firstSource, start + x);
                different[row + x] = Encode(secondSource, start + x);
            }
            firstSource = secondSource = -1;
            for (int x = stride - 1; x >= 0; x--)
            {
                int at = start + x, slot = row + x;
                int left = Decode(nearest![slot], at);
                if (left == at) Advance(at);
                if (firstSource < 0) continue;
                int leftOther = Decode(different[slot], at);
                if (left >= 0 && at - left <= firstSource - at)
                    different[slot] = Encode(Closer(leftOther, OtherThan(firstSource, secondSource, left), at), at);
                else
                {
                    nearest[slot] = Encode(firstSource, at);
                    different[slot] = Encode(Closer(OtherThan(left, leftOther, firstSource), secondSource, at), at);
                }
            }

            void Advance(int at)
            {
                if (firstSource >= 0 && before[firstSource] != before[at]) secondSource = firstSource;
                firstSource = at;
            }
        });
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
