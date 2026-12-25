using System.Numerics;

namespace MapEditor.Core.Outskirts;

/// <summary>Finds the cheapest way for a street across the ground round a town: short, not steep, and clear of what is in the way.</summary>
internal sealed class StreetRouter(OutskirtSite site, Func<Vector2, bool>? blocked = null, Func<Vector2, bool>? crowded = null,
    Func<Vector2, bool>? allowed = null)
{
    private const int Cell = 6;

    // Sixteen directions, so a route isn't bent to the grid.
    private static readonly (int X, int Z)[] Moves =
    [
        (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, 1), (-1, -1), (1, -1),
        (2, 1), (1, 2), (-1, 2), (-2, 1), (-2, -1), (-1, -2), (1, -2), (2, -1),
    ];

    private readonly int _width = (site.Area.X1 - site.Area.X0) / Cell, _depth = (site.Area.Z1 - site.Area.Z0) / Cell;

    // What the ground is like in each cell, worked out when a search first gets there. It stays the same for all searches.
    private readonly float[] _height = Filled((site.Area.X1 - site.Area.X0) / Cell * ((site.Area.Z1 - site.Area.Z0) / Cell));
    private readonly byte[] _allowed = new byte[(site.Area.X1 - site.Area.X0) / Cell * ((site.Area.Z1 - site.Area.Z0) / Cell)];

    // One search's costs. A cell's belong to the search whose number it has.
    private readonly int[] _search = new int[(site.Area.X1 - site.Area.X0) / Cell * ((site.Area.Z1 - site.Area.Z0) / Cell)];
    private readonly (float Cost, int Came, bool Done)[] _cells = new (float, int, bool)[(site.Area.X1 - site.Area.X0) / Cell * ((site.Area.Z1 - site.Area.Z0) / Cell)];
    private int _searches;

    private static float[] Filled(int count)
    {
        var heights = new float[count];
        Array.Fill(heights, float.NaN);
        return heights;
    }

    private float HeightAt(int cell) => float.IsNaN(_height[cell]) ? _height[cell] = site.HeightAt(At(cell)) : _height[cell];

    private bool Allowed(int cell)
    {
        if (_allowed[cell] == 0) _allowed[cell] = (byte)((allowed ?? site.Allows)(At(cell)) ? 1 : 2);
        return _allowed[cell] == 1;
    }

    /// <summary>
    /// The way from <paramref name="from"/> to where <paramref name="arrived"/> is true, or null when it would cost more
    /// than <paramref name="most"/> metres of level street.
    /// </summary>
    public List<Vector2>? Find(Vector2 from, Func<Vector2, bool> arrived, float most, Vector2? towards = null)
    {
        int start = CellOf(from);
        int search = ++_searches;
        _search[start] = search;
        _cells[start] = (0, -1, false);
        var open = new PriorityQueue<int, float>();
        open.Enqueue(start, 0);
        while (open.TryDequeue(out int cell, out _))
        {
            if (_cells[cell].Done) continue;
            _cells[cell].Done = true;
            var here = At(cell);
            if (cell != start && arrived(here))
            {
                var line = new List<Vector2> { here };
                while (_cells[cell].Came is >= 0 and var before) line.Add(At(cell = before));
                line[^1] = from;
                line.Reverse();
                return line;
            }
            float height = HeightAt(cell), so = _cells[cell].Cost;
            foreach (var (dx, dz) in Moves)
            {
                int x = cell % _width + dx, z = cell / _width + dz;
                if (x < 0 || z < 0 || x >= _width || z >= _depth) continue;
                int next = x + z * _width;
                bool seen = _search[next] == search;
                if (seen && _cells[next].Done || !Allowed(next)) continue;
                float run = MathF.Sqrt(dx * dx + dz * dz) * Cell;
                float grade = MathF.Abs(HeightAt(next) - height) / run;
                if (grade > site.Options.SteepestGround * 1.5f) continue;
                float share = grade / site.Options.SteepestGround;
                float way = run * (1 + 4 * share * share), total = so + way, known = seen ? _cells[next].Cost : float.MaxValue;
                // What is in the way takes longer to look up, so only where the cell would be cheaper by this way.
                if (total > most || known <= total) continue;
                var there = At(next);
                if (blocked?.Invoke(there) == true || blocked?.Invoke((here + there) / 2) == true) continue;
                // Running along beside another street costs extra: better to join it.
                if (crowded?.Invoke(there) == true && ((total = so + way * 2.2f) > most || known <= total)) continue;
                _search[next] = search;
                _cells[next] = (total, cell, false);
                open.Enqueue(next, total + (towards is { } goal ? Vector2.Distance(there, goal) : 0));
            }
        }
        return null;
    }

    /// <summary>A found route as a street: even pieces, with the corners of the search grid rounded off.</summary>
    public static List<Vector2> Smoothed(List<Vector2> route)
    {
        var line = Geometry.Resample(route, StreetGraph.Step / 2);
        Geometry.Smooth(line, 14);
        return Geometry.Resample(line, StreetGraph.Step);
    }

    private int CellOf(Vector2 p) =>
        Math.Clamp((int)((p.X - site.Area.X0) / Cell), 0, _width - 1) + Math.Clamp((int)((p.Y - site.Area.Z0) / Cell), 0, _depth - 1) * _width;

    private Vector2 At(int cell) => new(site.Area.X0 + (cell % _width + 0.5f) * Cell, site.Area.Z0 + (cell / _width + 0.5f) * Cell);
}
