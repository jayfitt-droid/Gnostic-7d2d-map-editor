using System.Numerics;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// Streets while they are being laid out: short straight pieces between nodes, so a street can be joined or crossed
/// anywhere. A piece that meets another always shares a node with it.
/// </summary>
internal sealed class StreetGraph
{
    /// <summary>The length of a street piece, in metres.</summary>
    public const float Step = 12;

    /// <summary>The sharpest corner between two streets at a junction, as the cosine of the angle (about 40 degrees).</summary>
    private const float SharpestCos = 0.77f;

    private readonly List<Vector2> _at = [];
    private readonly List<List<int>> _next = [];
    private readonly HashSet<int> _roots = [];
    private readonly HashSet<int> _existing = [];
    private readonly HashSet<(int, int)> _existingPieces = [];
    private readonly Dictionary<(int, int), int> _tags = [];

    /// <summary>The nodes by the square of <see cref="Bucket"/> metres they are in. Nodes that move change theirs (<see cref="Move"/>).</summary>
    private readonly Dictionary<(int, int), List<int>> _buckets = [];
    private const float Bucket = 48;

    /// <summary>Whether a street can't be led straight from one place to another to join a street there.</summary>
    public Func<Vector2, Vector2, bool>? Barred { get; init; }

    public int Count => _at.Count;
    public Vector2 At(int node) => _at[node];
    public IReadOnlyList<int> Next(int node) => _next[node];

    /// <summary>Nodes where streets leave the town or an existing road. Streets that lose touch with them are dropped.</summary>
    public IReadOnlySet<int> Roots => _roots;

    /// <summary>Whether a node lies on a road that was there before.</summary>
    public bool IsExisting(int node) => _existing.Contains(node);

    public bool IsExisting(int a, int b) => _existingPieces.Contains(Key(a, b));

    /// <summary>The kind of street a piece belongs to, for methods that keep kinds apart.</summary>
    public int Tag(int a, int b) => _tags.GetValueOrDefault(Key(a, b));

    public IEnumerable<(int A, int B)> Pieces()
    {
        for (int a = 0; a < _at.Count; a++)
            foreach (int b in _next[a])
                if (a < b) yield return (a, b);
    }

    private static (int, int) BucketOf(Vector2 p) => ((int)MathF.Floor(p.X / Bucket), (int)MathF.Floor(p.Y / Bucket));

    /// <summary>The nodes in the squares within <paramref name="reach"/> metres of a place, east-west and north-south, and some just outside.</summary>
    private IEnumerable<int> Near(Vector2 p, float reach)
    {
        var (x0, z0) = BucketOf(p - new Vector2(reach));
        var (x1, z1) = BucketOf(p + new Vector2(reach));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
                if (_buckets.TryGetValue((x, z), out var nodes))
                    foreach (int n in nodes) yield return n;
    }

    private void Move(int node, Vector2 to)
    {
        var (from, bucket) = (BucketOf(_at[node]), BucketOf(to));
        _at[node] = to;
        if (from == bucket) return;
        _buckets[from].Remove(node);
        InBucket(bucket).Add(node);
    }

    private List<int> InBucket((int, int) bucket) => _buckets.TryGetValue(bucket, out var nodes) ? nodes : _buckets[bucket] = [];

    public int AddNode(Vector2 at, bool root = false, bool existing = false)
    {
        _at.Add(at);
        _next.Add([]);
        int node = _at.Count - 1;
        InBucket(BucketOf(at)).Add(node);
        if (root) _roots.Add(node);
        if (existing) _existing.Add(node);
        return node;
    }

    public void Connect(int a, int b, int tag = 0, bool existing = false)
    {
        if (a == b || _next[a].Contains(b)) return;
        _next[a].Add(b);
        _next[b].Add(a);
        if (tag != 0) _tags[Key(a, b)] = tag;
        if (existing) _existingPieces.Add(Key(a, b));
    }

    public void Disconnect(int a, int b)
    {
        _next[a].Remove(b);
        _next[b].Remove(a);
        _tags.Remove(Key(a, b));
        _existingPieces.Remove(Key(a, b));
    }

    /// <summary>Adds a road that is already there, as pieces that streets can join.</summary>
    public List<int> AddExisting(IReadOnlyList<Vector2> line)
    {
        var nodes = new List<int>();
        for (int i = 0; i < line.Count; i++)
        {
            int node = AddNode(line[i], existing: true);
            if (nodes.Count > 0) Connect(nodes[^1], node, existing: true);
            nodes.Add(node);
        }
        if (nodes.Count > 0) _roots.Add(nodes[0]);
        return nodes;
    }

    /// <summary>Puts a node into the piece from <paramref name="a"/> to <paramref name="b"/>, or gives the end it would fall on.</summary>
    public int Split(int a, int b, Vector2 at)
    {
        if (Vector2.Distance(at, _at[a]) < 3) return a;
        if (Vector2.Distance(at, _at[b]) < 3) return b;
        int tag = Tag(a, b);
        bool existing = IsExisting(a, b);
        Disconnect(a, b);
        int node = AddNode(at, existing: existing);
        Connect(a, node, tag, existing);
        Connect(node, b, tag, existing);
        return node;
    }

    /// <summary>The nearest point on any street within <paramref name="reach"/>, leaving out pieces that <paramref name="skip"/> takes.</summary>
    public (int A, int B, Vector2 Point, float Distance)? Nearest(Vector2 p, float reach, Func<int, int, bool>? skip = null)
    {
        (int, int, Vector2, float)? best = null;
        float limit = reach;
        int first = -1;
        foreach (int a in Near(p, reach + 3 * Step))
        {
            var from = _at[a];
            if (MathF.Abs(from.X - p.X) > reach + 3 * Step || MathF.Abs(from.Y - p.Y) > reach + 3 * Step) continue;
            foreach (int b in _next[a])
            {
                if (b < a || skip?.Invoke(a, b) == true) continue;
                var q = Geometry.NearestOn(from, _at[b], p);
                float d = Vector2.Distance(q, p);
                // Of streets just as near, such as the two that meet at a node, the first one laid.
                if (d > limit || d >= reach || d == limit && a >= first) continue;
                (limit, first) = (d, a);
                best = (a, b, q, d);
            }
        }
        return best;
    }

    /// <summary>The first street the line from <paramref name="p"/> to <paramref name="q"/> crosses, leaving out pieces at <paramref name="from"/>.</summary>
    public (int A, int B, Vector2 Point)? Crossing(Vector2 p, Vector2 q, int from = -1)
    {
        (int, int, Vector2)? best = null;
        float nearest = float.MaxValue;
        var middle = (p + q) / 2;
        float reach = Vector2.Distance(p, q) / 2 + 3 * Step;
        int first = -1;
        foreach (int a in Near(middle, reach))
        {
            if (MathF.Abs(_at[a].X - middle.X) > reach || MathF.Abs(_at[a].Y - middle.Y) > reach) continue;
            foreach (int b in _next[a])
            {
                if (b < a || a == from || b == from) continue;
                if (Geometry.Crossing(p, q, _at[a], _at[b]) is not { } at) continue;
                float d = Vector2.Distance(p, at);
                if (d > nearest || d == nearest && a >= first) continue;
                (nearest, first) = (d, a);
                best = (a, b, at);
            }
        }
        return best;
    }

    /// <summary>Nodes at most <paramref name="hops"/> pieces from <paramref name="node"/>.</summary>
    public HashSet<int> Around(int node, int hops)
    {
        var seen = new HashSet<int> { node };
        var edge = new List<int> { node };
        for (int i = 0; i < hops && edge.Count > 0; i++)
        {
            var further = new List<int>();
            foreach (int n in edge)
                foreach (int m in _next[n])
                    if (seen.Add(m)) further.Add(m);
            edge = further;
        }
        return seen;
    }

    /// <summary>Whether a street towards <paramref name="to"/> leaves <paramref name="node"/> at a wide enough angle to the others there.</summary>
    public bool RoomFor(int node, Vector2 to)
    {
        var dir = Vector2.Normalize(to - _at[node]);
        foreach (int n in _next[node])
            if (Vector2.Dot(dir, Vector2.Normalize(_at[n] - _at[node])) > SharpestCos) return false;
        return true;
    }

    /// <summary>How a street's next piece ended.</summary>
    public enum Growth
    {
        /// <summary>A new node: the street can go on.</summary>
        Open,
        /// <summary>It met another street and joined it.</summary>
        Joined,
        /// <summary>There was no room.</summary>
        Blocked,
    }

    /// <summary>
    /// Adds the next piece of a street. If it crosses a street it stops there and joins it, and if it ends within
    /// <paramref name="snap"/> of one it is led to that street. A join that would be too sharp is refused.
    /// </summary>
    public (Growth Result, int Node) Grow(int from, Vector2 to, float snap, int tag = 0)
    {
        if (!RoomFor(from, to)) return (Growth.Blocked, from);
        if (Crossing(_at[from], to, from) is { } hit) return Join(from, hit.A, hit.B, hit.Point, tag);
        var near = Around(from, (int)MathF.Ceiling(snap / Step) + 2);
        if (Nearest(to, snap, (a, b) => near.Contains(a) || near.Contains(b)) is { } close)
            return Join(from, close.A, close.B, close.Point, tag);
        int node = AddNode(to);
        Connect(from, node, tag);
        return (Growth.Open, node);
    }

    /// <summary>Joins <paramref name="from"/> to the piece a-b at <paramref name="at"/>, in pieces of about <see cref="Step"/>.</summary>
    public (Growth Result, int Node) Join(int from, int a, int b, Vector2 at, int tag = 0)
    {
        // Join at a junction that is already there rather than right beside it.
        foreach (int end in new[] { a, b })
            if (_next[end].Count > 2 && Vector2.Distance(_at[end], at) < Step) at = _at[end];
        if (Vector2.Distance(_at[from], at) < 2 || !RoomFor(from, at) || Barred?.Invoke(_at[from], at) == true) return (Growth.Blocked, from);
        var back = Vector2.Normalize(_at[from] - at);
        if (Vector2.Dot(back, Vector2.Normalize(_at[a] - at + back * 0.001f)) > SharpestCos && Vector2.Distance(_at[a], at) > 0.5f
            || Vector2.Dot(back, Vector2.Normalize(_at[b] - at + back * 0.001f)) > SharpestCos && Vector2.Distance(_at[b], at) > 0.5f)
            return (Growth.Blocked, from);
        if (Crossing(_at[from], at + back, from) is not null) return (Growth.Blocked, from);
        int node = Split(a, b, at);
        if (node == from || !RoomFor(node, _at[from])) return (Growth.Blocked, from);
        int last = from;
        float length = Vector2.Distance(_at[from], _at[node]);
        int pieces = Math.Max(1, (int)MathF.Round(length / Step));
        for (int i = 1; i < pieces; i++)
        {
            int n = AddNode(Vector2.Lerp(_at[from], _at[node], i / (float)pieces));
            Connect(last, n, tag);
            last = n;
        }
        Connect(last, node, tag);
        return (Growth.Joined, node);
    }

    /// <summary>
    /// Lays a whole street along <paramref name="line"/> from <paramref name="start"/> (a new node when -1), crossing the
    /// streets in its way with a junction at each. With <paramref name="end"/>, the line's last point is that node.
    /// Returns the street's last node.
    /// </summary>
    public int Lay(int start, IReadOnlyList<Vector2> line, int tag = 0, int end = -1)
    {
        int node = start >= 0 ? start : AddNode(line[0]);
        for (int i = 1; i < line.Count; i++)
        {
            for (int guard = 0; guard < 8; guard++)
            {
                if (Crossing(_at[node], line[i], node) is not { } hit) break;
                int crossed = Split(hit.A, hit.B, hit.Point);
                if (crossed == node) break;
                Connect(node, crossed, tag);
                node = crossed;
            }
            bool last = i == line.Count - 1 && end >= 0;
            if (node == end || !last && Vector2.Distance(_at[node], line[i]) < 2) continue;
            int next = last ? end : AddNode(line[i]);
            Connect(node, next, tag);
            node = next;
        }
        return node;
    }

    /// <summary>
    /// Runs of pieces between junctions and dead ends, as lists of nodes. A change between a new street and an existing
    /// road also ends a run.
    /// </summary>
    public List<List<int>> Runs()
    {
        bool Ends(int n) => _next[n].Count != 2 || _roots.Contains(n) || IsExisting(n, _next[n][0]) != IsExisting(n, _next[n][1]);
        var runs = new List<List<int>>();
        var seen = new HashSet<(int, int)>();
        void Follow(int start, int next)
        {
            if (!seen.Add(Key(start, next))) return;
            var run = new List<int> { start, next };
            while (!Ends(run[^1]))
            {
                int to = _next[run[^1]][0] == run[^2] ? _next[run[^1]][1] : _next[run[^1]][0];
                if (!seen.Add(Key(run[^1], to))) break;
                run.Add(to);
            }
            runs.Add(run);
        }
        for (int n = 0; n < _at.Count; n++)
            if (Ends(n))
                foreach (int m in _next[n].ToArray()) Follow(n, m);
        // Closed rings with no junction.
        foreach (var (a, b) in Pieces().ToList()) Follow(a, b);
        return runs;
    }

    public float Length(IReadOnlyList<int> run)
    {
        float length = 0;
        for (int i = 1; i < run.Count; i++) length += Vector2.Distance(_at[run[i - 1]], _at[run[i]]);
        return length;
    }

    /// <summary>
    /// Rounds off the streets, also where one runs on through a junction. <paramref name="freedom"/> says how far a node may
    /// follow (0 to 1), and a node only moves to a place that <paramref name="allowed"/> takes.
    /// </summary>
    public void Smooth(int passes, Func<Vector2, bool> allowed, Func<Vector2, float>? freedom = null)
    {
        var nodes = Enumerable.Range(0, Count).Where(n => _next[n].Count > 1 && !_roots.Contains(n) && !IsExisting(n)).ToList();
        var free = nodes.ToDictionary(n => n, n => freedom?.Invoke(_at[n]) ?? 1);
        for (int pass = 0; pass < passes; pass++)
        {
            var moved = new List<(int Node, Vector2 To)>();
            foreach (int n in nodes)
            {
                if (free[n] <= 0) continue;
                var (a, b) = Through(n);
                var to = _at[n] + (_at[a] + _at[b] - 2 * _at[n]) * 0.25f * free[n];
                if (allowed(to)) moved.Add((n, to));
            }
            foreach (var (n, to) in moved) Move(n, to);
        }
    }

    /// <summary>The two neighbours that make the straightest way through a node.</summary>
    private (int A, int B) Through(int n)
    {
        var next = _next[n];
        if (next.Count == 2) return (next[0], next[1]);
        var best = (next[0], next[1]);
        float straightest = float.MaxValue;
        for (int i = 0; i < next.Count; i++)
            for (int j = i + 1; j < next.Count; j++)
            {
                float dot = Vector2.Dot(Vector2.Normalize(_at[next[i]] - _at[n]), Vector2.Normalize(_at[next[j]] - _at[n]));
                if (dot < straightest) (best, straightest) = ((next[i], next[j]), dot);
            }
        return best;
    }

    /// <summary>Opens loops too small to hold a lot, by taking out the longest street of each.</summary>
    public void OpenSmallLoops(float smallest)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var run in Runs().Where(r => !IsExisting(r[0], r[1])).OrderByDescending(Length))
            {
                float length = Length(run);
                if (length >= smallest) continue;
                for (int i = 1; i < run.Count; i++) Disconnect(run[i - 1], run[i]);
                if (run[0] == run[^1] || Distance(run[0], run[^1], smallest - length) is not null)
                {
                    changed = true;
                    break;
                }
                for (int i = 1; i < run.Count; i++) Connect(run[i - 1], run[i]);
            }
        }
    }

    /// <summary>The way along the streets between two nodes in metres, or null when it is longer than <paramref name="most"/>.</summary>
    public float? Distance(int from, int to, float most)
    {
        var known = new Dictionary<int, float> { [from] = 0 };
        var open = new PriorityQueue<int, float>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out int n, out float d))
        {
            if (n == to) return d;
            if (d > known[n]) continue;
            foreach (int m in _next[n])
            {
                float further = d + Vector2.Distance(_at[n], _at[m]);
                if (further > most || known.TryGetValue(m, out float old) && old <= further) continue;
                known[m] = further;
                open.Enqueue(m, further);
            }
        }
        return null;
    }

    /// <summary>
    /// Takes out the streets no lot uses: a dead end stops soon after its last lot, and a street at the edge with no lots
    /// goes when the rest stays joined up without it. <paramref name="used"/> are the places where lots meet the streets.
    /// Without <paramref name="outness"/> only the dead ends are trimmed.
    /// </summary>
    public void Trim(IReadOnlyList<Vector2> used, Func<Vector2, float>? outness)
    {
        var busy = new HashSet<(int, int)>();
        foreach (var p in used)
            if (Nearest(p, 12) is { } at) busy.Add(Key(at.A, at.B));
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (int end in Enumerable.Range(0, Count).ToList())
            {
                int n = end;
                // A drive needs a little street beyond it.
                while (_next[n].Count == 1 && !_roots.Contains(n) && !IsExisting(n) && !busy.Contains(Key(n, _next[n][0]))
                    && !_next[_next[n][0]].Any(m => busy.Contains(Key(_next[n][0], m))))
                {
                    int before = _next[n][0];
                    Disconnect(n, before);
                    n = before;
                    changed = true;
                }
            }
            if (outness is null) continue;
            var idle = Runs().Where(r => !IsExisting(r[0], r[1]) && !Enumerable.Range(1, r.Count - 1).Any(i => busy.Contains(Key(r[i - 1], r[i]))))
                .Where(r => (Length(r) < 140 || r.Average(n => outness(_at[n])) > 0.45f) && _next[r[0]].Count > 1 && _next[r[^1]].Count > 1)
                .OrderByDescending(r => r.Average(n => outness(_at[n])));
            foreach (var run in idle)
            {
                for (int i = 1; i < run.Count; i++) Disconnect(run[i - 1], run[i]);
                if (Reached().Contains(run[0]) && Reached().Contains(run[^1]))
                {
                    changed = true;
                    break;
                }
                for (int i = 1; i < run.Count; i++) Connect(run[i - 1], run[i]);
            }
        }
    }

    private HashSet<int> Reached()
    {
        var reached = new HashSet<int>(_roots);
        var queue = new Queue<int>(_roots);
        while (queue.TryDequeue(out int n))
            foreach (int m in _next[n])
                if (reached.Add(m)) queue.Enqueue(m);
        return reached;
    }

    /// <summary>Takes out dead ends shorter than <paramref name="shortest"/>, and streets that no longer reach a root.</summary>
    public void Tidy(float shortest)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (var run in Runs())
            {
                if (IsExisting(run[0], run[1]) || Length(run) >= shortest || FromTown(run[0]) || FromTown(run[^1])) continue;
                bool loose = Loose(run[0]) || Loose(run[^1]);
                if (!loose) continue;
                for (int i = 1; i < run.Count; i++) Disconnect(run[i - 1], run[i]);
                changed = true;
                break;
            }
        }
        var reached = Reached();
        foreach (var (a, b) in Pieces().ToList())
            if (!reached.Contains(a)) Disconnect(a, b);

        // The first stretch out of a town's tile stays, however short: without it the tile's own street would end at nothing.
        bool FromTown(int n) => _roots.Contains(n) && !IsExisting(n) && _next[n].Count == 1;
        bool Loose(int n) => _next[n].Count == 1 && !_roots.Contains(n);
    }

    private static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);
}

internal static class Geometry
{
    public static Vector2 NearestOn(Vector2 a, Vector2 b, Vector2 p)
    {
        var ab = b - a;
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / Math.Max(ab.LengthSquared(), 1e-6f), 0, 1);
        return a + ab * t;
    }

    /// <summary>How far a point is from a line.</summary>
    public static float DistanceTo(IReadOnlyList<Vector2> line, Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 1; i < line.Count; i++) best = Math.Min(best, Vector2.Distance(NearestOn(line[i - 1], line[i], p), p));
        return best;
    }

    /// <summary>Where segment p-q crosses segment a-b, or null.</summary>
    public static Vector2? Crossing(Vector2 p, Vector2 q, Vector2 a, Vector2 b)
    {
        var r = q - p;
        var s = b - a;
        float cross = r.X * s.Y - r.Y * s.X;
        if (MathF.Abs(cross) < 1e-6f) return null;
        var d = a - p;
        float t = (d.X * s.Y - d.Y * s.X) / cross, u = (d.X * r.Y - d.Y * r.X) / cross;
        return t is >= 0 and <= 1 && u is >= 0 and <= 1 ? p + r * t : null;
    }

    public static Vector2 Turn(Vector2 v, float radians)
    {
        var (sin, cos) = MathF.SinCos(radians);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }

    public static float Radians(float degrees) => degrees * MathF.PI / 180;

    /// <summary>The line in equal pieces of about <paramref name="step"/> metres, ends kept.</summary>
    public static List<Vector2> Resample(IReadOnlyList<Vector2> line, float step)
    {
        float length = 0;
        for (int i = 1; i < line.Count; i++) length += Vector2.Distance(line[i - 1], line[i]);
        int pieces = Math.Max(1, (int)MathF.Round(length / step));
        var result = new List<Vector2> { line[0] };
        float every = length / pieces, next = every, done = 0;
        for (int i = 1; i < line.Count && result.Count < pieces; i++)
        {
            float d = Vector2.Distance(line[i - 1], line[i]);
            while (d > 0 && done + d >= next && result.Count < pieces)
            {
                result.Add(Vector2.Lerp(line[i - 1], line[i], (next - done) / d));
                next += every;
            }
            done += d;
        }
        result.Add(line[^1]);
        return result;
    }

    /// <summary>Rounds off corners by averaging each point with its neighbours, ends kept.</summary>
    public static void Smooth(List<Vector2> line, int passes)
    {
        for (int pass = 0; pass < passes; pass++)
        {
            var before = line.ToArray();
            for (int i = 1; i < line.Count - 1; i++) line[i] = before[i] * 0.5f + (before[i - 1] + before[i + 1]) * 0.25f;
        }
    }

    /// <summary>Distance from a point to a rectangle; 0 inside.</summary>
    public static float Distance(Edit.GridRect r, Vector2 p)
    {
        float dx = MathF.Max(0, MathF.Max(r.X0 - p.X, p.X - r.X1)), dz = MathF.Max(0, MathF.Max(r.Z0 - p.Y, p.Y - r.Z1));
        return MathF.Sqrt(dx * dx + dz * dz);
    }
}
