namespace MapEditor.Core.Generate;

/// <summary>
/// The nearest cell of the Keep areas for each cell less than <see cref="Reach"/> metres from them (#1006). It is exact, so what fades
/// out by it has no rings. Only the 64 m blocks near the edge are kept, so it is quick on the largest map.
/// </summary>
internal sealed class KeptDistance
{
    /// <summary>Metres. The distance along each axis fits a signed byte.</summary>
    internal const int Reach = TerrainStage.Feather;

    private const int Block = GroundRecord.Block, Around = (Reach + Block - 1) / Block, Window = (2 * Around + 1) * Block;
    private const sbyte None = sbyte.MinValue;

    private readonly int _across;
    /// <summary>By block, how far each cell's nearest one lies in x and z. Null where no cell is in reach, or all are in the areas.</summary>
    private readonly (sbyte X, sbyte Z)[]?[] _offsets;

    /// <param name="blocks">One bit per cell of the areas: 64 rows of 64 cells for each block.</param>
    internal KeptDistance(ulong[]?[] blocks, int across)
    {
        _across = across;
        _offsets = new (sbyte, sbyte)[]?[blocks.Length];
        Parallel.For(0, across, bz => FindRow(blocks, bz));
    }

    /// <summary>Whether <paramref name="block"/> has cells in reach, outside the areas.</summary>
    internal bool Has(int block) => _offsets[block] is not null;

    /// <summary>The nearest cell of the areas, or null when it is not in reach. For a cell in the areas that is the cell itself, or null.</summary>
    internal (int X, int Z)? Nearest(int x, int z) =>
        _offsets[x / Block + z / Block * _across] is { } cells && cells[x % Block + z % Block * Block] is { X: not None } offset
            ? (x + offset.X, z + offset.Z) : null;

    private void FindRow(ulong[]?[] blocks, int bz)
    {
        // The nearest cell of the areas straight up or down from each cell, by column of blocks.
        var columns = new sbyte[]?[_across];
        var done = new bool[_across];
        Span<int> best = stackalloc int[Window], centres = stackalloc int[Window];
        Span<double> starts = stackalloc double[Window];
        for (int bx = 0; bx < _across; bx++)
        {
            if (blocks[bx + bz * _across] is { } own && !own.AsSpan().ContainsAnyExcept(ulong.MaxValue)) continue;
            bool any = false;
            for (int cx = Math.Max(0, bx - Around); cx <= Math.Min(_across - 1, bx + Around); cx++)
            {
                if (!done[cx]) columns[cx] = Column(blocks, cx, bz);
                done[cx] = true;
                any |= columns[cx] is not null;
            }
            if (!any) continue;

            var cells = new (sbyte, sbyte)[Block * Block];
            bool found = false;
            for (int z = 0; z < Block; z++)
            {
                // The lowest of the parabolas x*x + z*z round the columns (Felzenszwalb and Huttenlocher).
                int count = 0;
                for (int w = 0; w < Window; w++)
                {
                    int cx = bx - Around + w / Block;
                    int dz = cx < 0 || cx >= _across || columns[cx] is not { } column ? None : column[w % Block + z * Block];
                    if (dz == None) continue;
                    double from = double.NegativeInfinity;
                    while (count > 0)
                    {
                        int last = centres[count - 1];
                        from = (dz * dz + w * w - best[count - 1] * best[count - 1] - last * last) / (2.0 * (w - last));
                        if (from > starts[count - 1]) break;
                        count--;
                        from = double.NegativeInfinity;
                    }
                    (centres[count], best[count], starts[count]) = (w, dz, from);
                    count++;
                }
                for (int x = 0, k = 0; x < Block; x++)
                {
                    int at = Around * Block + x;
                    while (k + 1 < count && starts[k + 1] < at) k++;
                    int dx = count == 0 ? Reach : centres[k] - at;
                    bool near = count > 0 && dx * dx + best[k] * best[k] < Reach * Reach;
                    cells[x + z * Block] = near ? ((sbyte)dx, (sbyte)best[k]) : (None, None);
                    found |= near;
                }
            }
            if (found) _offsets[bx + bz * _across] = cells;
        }
    }

    private sbyte[]? Column(ulong[]?[] blocks, int bx, int bz)
    {
        bool any = false;
        for (int b = Math.Max(0, bz - Around); b <= Math.Min(_across - 1, bz + Around); b++) any |= blocks[bx + b * _across] is not null;
        if (!any) return null;
        var nearest = new sbyte[Block * Block];
        Array.Fill(nearest, None);
        Span<int> last = stackalloc int[Block];
        int from = bz * Block;
        last.Fill(int.MinValue / 2);
        for (int z = Math.Max(0, from - Reach); z < from + Block; z++) Pass(z, last);
        last.Fill(int.MaxValue / 2);
        for (int z = Math.Min(_across * Block, from + Block + Reach) - 1; z >= from; z--) Pass(z, last);
        return nearest;

        void Pass(int z, Span<int> seen)
        {
            ulong bits = blocks[bx + z / Block * _across]?[z % Block] ?? 0;
            for (; bits != 0; bits &= bits - 1) seen[System.Numerics.BitOperations.TrailingZeroCount(bits)] = z;
            if (z < from || z >= from + Block) return;
            for (int x = 0; x < Block; x++)
            {
                int offset = seen[x] - z;
                ref sbyte cell = ref nearest[x + (z - from) * Block];
                if (Math.Abs(offset) < Reach && (cell == None || Math.Abs(offset) < Math.Abs((int)cell))) cell = (sbyte)offset;
            }
        }
    }
}
