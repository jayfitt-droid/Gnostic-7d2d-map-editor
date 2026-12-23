using System.Globalization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;

namespace MapEditor.Core.Ops;

public sealed record PoiGroupMember(PoiGroupPiece Piece, PrefabInfo Info, GridRect Bounds, int Rotation);
public readonly record struct SiteRun(int Z, int X0, int X1);

public sealed class PoiGroupLayout(int width, int depth, IReadOnlyList<PoiGroupMember> members, IReadOnlyList<SiteRun> runs)
{
    public int Width { get; } = width;
    public int Depth { get; } = depth;
    public IReadOnlyList<PoiGroupMember> Members { get; } = members;
    /// <summary>The site's cells, by row and then from west to east.</summary>
    public IReadOnlyList<SiteRun> Runs { get; } = runs;

    /// <summary>The site as rectangles, for work that would be slow run by run.</summary>
    public IReadOnlyList<GridRect> Rectangles() => Merge(Runs);

    /// <summary>Joins equal runs in rows above each other.</summary>
    internal static List<GridRect> Merge(IEnumerable<SiteRun> runs)
    {
        var done = new List<GridRect>();
        // By its west and east end: the last rectangle with these ends.
        var last = new Dictionary<(int, int), int>();
        foreach (var run in runs)
        {
            if (last.TryGetValue((run.X0, run.X1), out int i) && done[i].Z1 == run.Z) done[i] = done[i] with { Z1 = run.Z + 1 };
            else
            {
                last[(run.X0, run.X1)] = done.Count;
                done.Add(new(run.X0, run.Z, run.X1, run.Z + 1));
            }
        }
        return done;
    }

    /// <summary>Whether the site has the cell.</summary>
    public bool Covers(int x, int z)
    {
        int lo = 0, hi = Runs.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (Runs[mid].Z < z || Runs[mid].Z == z && Runs[mid].X1 <= x) lo = mid + 1;
            else hi = mid;
        }
        return lo < Runs.Count && Runs[lo].Z == z && Runs[lo].X0 <= x;
    }
}

public sealed class PoiGroup
{
    private const int GapRadius = 25;
    private readonly PoiGroupMember[] _members;
    private readonly Lazy<PoiGroupLayout[]> _layouts;

    public PoiGroup(PoiGroupFile file, PrefabLibrary library)
    {
        File = file;
        var known = new List<(PoiGroupPiece Piece, PrefabInfo Info)>();
        var missing = new List<string>();
        foreach (var piece in file.Pieces)
            if (library.FindCandidate(piece.Name) is { } info) known.Add((piece, info));
            else missing.Add(piece.Name);

        MissingCount = missing.Count;
        HasTurnedOff = missing.Any(name => library.Find(name) is not null);
        MissingNames = missing.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        Traders = known.Where(p => p.Info.IsTrader)
            .Select(p => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(PoiGroupFile.DisplayName(p.Info.Name)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        var bounds = GridRect.Empty;
        var members = new List<PoiGroupMember>();
        foreach (var (piece, info) in known)
        {
            var (sx, sz) = info.Footprint(piece.Rotation);
            int x = piece.Position.X, z = piece.Position.Z;
            var rect = new GridRect(x, z, checked(x + sx), checked(z + sz));
            bounds = bounds.Union(rect);
            members.Add(new(piece, info, rect, piece.Rotation));
        }

        Width = checked(bounds.X1 - bounds.X0);
        Depth = checked(bounds.Z1 - bounds.Z0);
        var local = _members = members.Select(m => m with { Bounds = Offset(m.Bounds, -(long)bounds.X0, -(long)bounds.Z0) }).ToArray();
        long[] levels = local.Where(m => m.Info.IsStreetTile).Select(Level).ToArray();
        if (levels.Length == 0) levels = local.Where(m => !m.Info.IsPart).Select(Level).ToArray();
        if (levels.Length == 0) levels = local.Select(Level).ToArray();
        Ground = file.SiteGround ?? CommonGround(levels);
        _layouts = new(() => BuildLayouts(local));
    }

    public PoiGroupFile File { get; }
    public int Width { get; }
    public int Depth { get; }
    public long Ground { get; }
    /// <summary>Pieces that aren't placed: prefabs that aren't installed, or whose source is turned off in the library.</summary>
    public int MissingCount { get; }
    public bool HasTurnedOff { get; }
    public IReadOnlyList<string> MissingNames { get; }
    public IReadOnlyList<string> Traders { get; }

    public PoiGroupLayout Layout(int turn) => _layouts.Value[turn & 3];

    public (int Width, int Depth) Size(int turn) => (turn & 1) == 0 ? (Width, Depth) : (Depth, Width);

    private static long Level(PoiGroupMember m) => (long)m.Piece.Position.Y - m.Info.YOffset - 1;

    internal static long CommonGround(IEnumerable<long> levels) =>
        levels.GroupBy(y => y).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).FirstOrDefault();

    internal static GridRect Offset(GridRect r, long x, long z) =>
        new(checked((int)(r.X0 + x)), checked((int)(r.Z0 + z)), checked((int)(r.X1 + x)), checked((int)(r.Z1 + z)));

    private PoiGroupLayout[] BuildLayouts(PoiGroupMember[] members)
    {
        if (members.Length == 0) return Enumerable.Repeat(new PoiGroupLayout(0, 0, [], []), 4).ToArray();

        var site = CloseSite(Width, Depth, members.Select(m => m.Bounds));
        int width = Width, depth = Depth;
        var layouts = new PoiGroupLayout[4];
        for (int turn = 0; turn < layouts.Length; turn++)
        {
            layouts[turn] = new(width, depth, members, ReadRuns(site, width, depth));
            if (turn == 3) break;
            var rotated = new byte[site.Length];
            for (int z = 0; z < depth; z++)
                for (int x = 0; x < width; x++)
                    rotated[x * depth + depth - 1 - z] = site[z * width + x];
            site = rotated;
            members = members.Select(m => m with
            {
                Bounds = new(depth - m.Bounds.Z1, m.Bounds.X0, depth - m.Bounds.Z0, m.Bounds.X1),
                Rotation = (m.Rotation + 1) & 3,
            }).ToArray();
            (width, depth) = (depth, width);
        }
        return layouts;
    }

    internal static byte[] CloseSite(int width, int depth, IEnumerable<GridRect> footprints)
    {
        // Padding holds the dilation outside the bounding box and one row of unmarked cells for erosion.
        const int pad = GapRadius + 1;
        int stride = checked(width + 2 * pad), rows = checked(depth + 2 * pad);
        var mask = new byte[checked(stride * rows)];
        foreach (var r in footprints)
            for (int z = r.Z0; z < r.Z1; z++)
                mask.AsSpan((z + pad) * stride + r.X0 + pad, r.X1 - r.X0).Fill(1);
        var distance = SiteDistance.Measure(mask, stride, rows, 1);
        for (int i = 0; i < mask.Length; i++) mask[i] = distance[i] <= GapRadius * GapRadius ? (byte)1 : (byte)0;
        SiteDistance.Measure(mask, stride, rows, 0, distance);

        var site = new byte[width * depth];
        for (int z = 0; z < depth; z++)
            for (int x = 0; x < width; x++)
                if (distance[(z + pad) * stride + x + pad] > GapRadius * GapRadius) site[z * width + x] = 1;
        return site;
    }

    internal static SiteRun[] ReadRuns(byte[] site, int width, int depth)
    {
        var runs = new List<SiteRun>();
        for (int z = 0; z < depth; z++)
        {
            int x = 0;
            while (x < width)
            {
                if (site[z * width + x] == 0) { x++; continue; }
                int start = x++;
                while (x < width && site[z * width + x] != 0) x++;
                runs.Add(new(z, start, x));
            }
        }
        return runs.ToArray();
    }

    /// <summary>Composes a small north-up image without allocating a metre-resolution group bitmap.</summary>
    public PrefabTopView? Picture(Func<PrefabInfo, PrefabTopView?> read, int maxSide)
    {
        if (Width == 0 || Depth == 0) return null;
        double scale = Math.Min(1, (double)maxSide / Math.Max(Width, Depth));
        int w = Math.Max(1, (int)Math.Ceiling(Width * scale)), h = Math.Max(1, (int)Math.Ceiling(Depth * scale));
        var pixels = new uint[w * h];
        var views = new Dictionary<(PrefabInfo, int), PrefabTopView?>();
        foreach (var member in _members.OrderByDescending(m => m.Info.IsStreetTile))
        {
            var key = (member.Info, member.Rotation);
            if (!views.TryGetValue(key, out var view))
                views[key] = view = read(member.Info)?.Turned(member.Rotation);
            var r = member.Bounds;
            int left = (int)(r.X0 * scale), top = (int)((Depth - r.Z1) * scale);
            int right = (int)Math.Ceiling(r.X1 * scale), bottom = (int)Math.Ceiling((Depth - r.Z0) * scale);
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    uint pixel = view is null ? 0xFF53604Bu : view.Pixels[
                        (y - top) * view.Height / (bottom - top) * view.Width + (x - left) * view.Width / (right - left)];
                    int opacity = (int)(pixel >> 24);
                    if (opacity == 0) continue;
                    int i = y * w + x;
                    uint under = pixels[i], result = 0;
                    for (int shift = 0; shift < 32; shift += 8)
                        result |= (((pixel >> shift) & 255) + ((under >> shift) & 255) * (uint)(255 - opacity) / 255) << shift;
                    pixels[i] = result;
                }
        }
        return new(w, h, pixels);
    }
}
