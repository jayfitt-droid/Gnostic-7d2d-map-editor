using MapEditor.Core.Edit;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>A Keep area as the map shows it: the cells that stay, and not the line as it was drawn.</summary>
public sealed class KeepAreaShape
{
    /// <summary>The runs of each row, from the lowest row on, from west to east and without two that touch.</summary>
    private readonly List<(int Z, List<(int Start, int End)> Runs)> _rows = [];
    private readonly int _cell;

    public KeepAreaShape(KeepArea area, int worldSize, int cell)
    {
        Area = area;
        _cell = cell;
        var bounds = GridRect.Empty;
        foreach (var row in area.Spans(worldSize, cell).GroupBy(s => s.Z))
        {
            var runs = new List<(int Start, int End)>();
            foreach (var (_, start, end) in row.OrderBy(s => s.Start))
                if (runs.Count > 0 && start <= runs[^1].End) runs[^1] = (runs[^1].Start, Math.Max(runs[^1].End, end));
                else runs.Add((start, end));
            _rows.Add((row.Key, runs));
            Cells += runs.Sum(r => (long)r.End - r.Start);
            bounds = bounds.Union(new(runs[0].Start, row.Key, runs[^1].End, row.Key + 1));
        }
        Bounds = bounds.Scale(cell);
    }

    public KeepArea Area { get; }

    /// <summary>How many cells the area covers.</summary>
    public long Cells { get; }

    /// <summary>The box round its cells, in metres.</summary>
    public GridRect Bounds { get; }

    /// <summary>"640 × 512 m" for a rectangle, "outline, 0.3 km²" for an outline.</summary>
    public string SizeText
    {
        get
        {
            if (Area.IsBox) return $"{Bounds.X1 - Bounds.X0:N0} × {Bounds.Z1 - Bounds.Z0:N0} m";
            double metres = (double)Cells * _cell * _cell;
            return "outline, " + (metres < 100_000 ? $"{metres:N0} m²" : $"{metres / 1_000_000:N1} km²");
        }
    }

    /// <summary>A point well inside, for the area's number: the middle of its longest row, the one nearest the middle of the area.</summary>
    public LandPoint Middle
    {
        get
        {
            if (_rows.Count == 0) return default;
            int half = (_rows[0].Z + _rows[^1].Z) / 2;
            var (z, start, end) = _rows.SelectMany(r => r.Runs, (row, run) => (row.Z, run.Start, run.End))
                .OrderByDescending(r => r.End - r.Start).ThenBy(r => Math.Abs(r.Z - half)).First();
            return new((start + end) * _cell / 2, z * _cell + _cell / 2);
        }
    }

    public bool Contains(LandPoint at)
    {
        if (!Bounds.Contains(at.X, at.Z)) return false;
        int row = _rows.FindIndex(r => r.Z == at.Z / _cell);
        return row >= 0 && _rows[row].Runs.Any(r => at.X / _cell >= r.Start && at.X / _cell < r.End);
    }

    /// <summary>The smallest of the areas at this point, so that one inside a larger one can be picked. -1 for none.</summary>
    public static int SmallestAt(IReadOnlyList<KeepAreaShape> areas, LandPoint at)
    {
        int found = -1;
        for (int i = 0; i < areas.Count; i++)
            if ((found < 0 || areas[i].Cells <= areas[found].Cells) && areas[i].Contains(at)) found = i;
        return found;
    }

    /// <summary>
    /// The edge of the cells as closed lines of corner points in metres, also those round holes. Cells that only touch at a corner
    /// get a line each.
    /// </summary>
    public List<List<LandPoint>> Edges()
    {
        // Each edge has its cells on the left. Rows are a cell apart, so an upright edge goes from one row line to the next.
        var from = new Dictionary<(int X, int Z), List<(int X, int Z)>>();
        void Add(int x0, int z0, int x1, int z1)
        {
            if (!from.TryGetValue((x0, z0), out var ends)) from[(x0, z0)] = ends = [];
            ends.Add((x1, z1));
        }
        (int Z, List<(int Start, int End)> Runs) below = (int.MinValue, []);
        foreach (var row in _rows)
        {
            if (below.Z != row.Z - 1)
            {
                Level(below.Z + 1, below.Runs, []);
                below = (row.Z - 1, []);
            }
            Level(row.Z, below.Runs, row.Runs);
            foreach (var (start, end) in row.Runs)
            {
                Add(end, row.Z, end, row.Z + 1);
                Add(start, row.Z + 1, start, row.Z);
            }
            below = row;
        }
        Level(below.Z + 1, below.Runs, []);

        var lines = new List<List<LandPoint>>();
        while (from.Count > 0)
        {
            var first = from.Keys.First();
            var line = new List<(int X, int Z)>();
            var at = first;
            (int X, int Z) way = default;
            do
            {
                var ends = from[at];
                // Where two cells touch at a corner, the turn to the left stays with the same cell.
                int next = ends.Count == 1 ? 0 : Math.Max(0, ends.FindIndex(e => Way(at, e) == (-way.Z, way.X)));
                var to = ends[next];
                ends.RemoveAt(next);
                if (ends.Count == 0) from.Remove(at);
                if (Way(at, to) != way) line.Add(at);
                (way, at) = (Way(at, to), to);
            }
            while (at != first || from.TryGetValue(at, out var open) && open.Any(e => Way(at, e) == (-way.Z, way.X)));
            // The start can lie in the middle of a straight stretch.
            if (Way(line[0], line[1]) == way) line.RemoveAt(0);
            lines.Add([.. line.Select(p => new LandPoint(p.X * _cell, p.Z * _cell))]);
        }
        return lines;

        static (int X, int Z) Way((int X, int Z) a, (int X, int Z) b) => (Math.Sign(b.X - a.X), Math.Sign(b.Z - a.Z));

        // The flat edges on one row line, where only one side of it has cells.
        void Level(int z, List<(int Start, int End)> under, List<(int Start, int End)> over)
        {
            var stops = under.Concat(over).SelectMany(r => new[] { r.Start, r.End }).Distinct().Order().ToList();
            for (int i = 1; i < stops.Count; i++)
            {
                var (x0, x1) = (stops[i - 1], stops[i]);
                bool low = under.Any(r => r.Start <= x0 && r.End >= x1), high = over.Any(r => r.Start <= x0 && r.End >= x1);
                if (high && !low) Add(x0, z, x1, z);
                else if (low && !high) Add(x1, z, x0, z);
            }
        }
    }
}
