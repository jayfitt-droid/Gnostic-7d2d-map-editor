using MapEditor.Core.Edit;

namespace MapEditor.Core.Generate;

/// <summary>The nearest of a set of cells, for every cell of an area (sequential distance propagation).</summary>
internal sealed class NearestCells
{
    private readonly GridRect _area;
    private readonly int _width, _depth;
    private readonly int[] _nearest;

    private NearestCells(GridRect area)
    {
        _area = area;
        _width = area.X1 - area.X0;
        _depth = area.Z1 - area.Z0;
        _nearest = new int[_width * _depth];
        Array.Fill(_nearest, -1);
    }

    /// <summary>Null when no cell lies in <paramref name="area"/>.</summary>
    internal static NearestCells? Find(GridRect area, IReadOnlyList<(int X, int Z)> cells)
    {
        NearestCells? found = null;
        foreach (var (x, z) in cells)
        {
            if (!area.Contains(x, z)) continue;
            found ??= new(area);
            int i = found.Index(x, z);
            found._nearest[i] = i;
        }
        found?.Spread();
        return found;
    }

    internal (int X, int Z) At(int x, int z)
    {
        int i = _nearest[Index(x, z)];
        return (i % _width + _area.X0, i / _width + _area.Z0);
    }

    /// <summary>0 beside the nearest cell, easing to 1 at <paramref name="reach"/> metres.</summary>
    internal float Fraction(int x, int z, int reach)
    {
        var (nx, nz) = At(x, z);
        float t = MathF.Sqrt((float)(nx - x) * (nx - x) + (float)(nz - z) * (nz - z)) / reach;
        return t >= 1 ? 1 : t * t * (3 - 2 * t);
    }

    private int Index(int x, int z) => (z - _area.Z0) * _width + x - _area.X0;

    private void Spread()
    {
        for (int z = 0; z < _depth; z++) Row(z, -1);
        for (int z = _depth - 1; z >= 0; z--) Row(z, 1);

        void Row(int z, int back)
        {
            int other = z + back;
            if (other >= 0 && other < _depth)
                for (int x = 0; x < _width; x++)
                {
                    Take(x, z, x, other);
                    if (x > 0) Take(x, z, x - 1, other);
                    if (x < _width - 1) Take(x, z, x + 1, other);
                }
            for (int x = 1; x < _width; x++) Take(x, z, x - 1, z);
            for (int x = _width - 2; x >= 0; x--) Take(x, z, x + 1, z);
        }

        void Take(int x, int z, int fromX, int fromZ)
        {
            int candidate = _nearest[fromZ * _width + fromX];
            if (candidate < 0) return;
            ref int current = ref _nearest[z * _width + x];
            if (current < 0 || Squared(candidate) < Squared(current)) current = candidate;

            long Squared(int cell)
            {
                long dx = cell % _width - x, dz = cell / _width - z;
                return dx * dx + dz * dz;
            }
        }
    }
}
