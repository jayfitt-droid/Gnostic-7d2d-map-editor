using System.Runtime.CompilerServices;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameData;

/// <summary>
/// A place on a POI's front edge where a car can drive in, in the prefab's own coords turned so that its front faces
/// south (z = 0): the drive runs from <paramref name="X0"/> to <paramref name="X1"/> (exclusive).
/// </summary>
/// <param name="Surface">What the POI's own drive is made of there. Concrete counts as asphalt.</param>
/// <param name="Reach">How many cells a car can get to from here, the size of the drive or car park.</param>
/// <param name="Area">Entrances that lead to the same drive or car park share a number.</param>
public sealed record CarEntrance(int X0, int X1, RoadType Surface, int Reach, int Area)
{
    public int Width => X1 - X0;
    public float Middle => (X0 + X1) / 2f;
}

/// <summary>
/// Finds where a car can really enter a POI from its street, by reading the POI's blocks: a stretch of drive on the
/// front edge with nothing above it (a raised pavement, kerb, fence, gate, sign or bollard all count as in the way),
/// that leads on to more drive. Level concrete can be driven on, but a front that is all concrete is a pavement, so it
/// only counts where the game itself puts a driveway.
/// </summary>
public static class PoiAccess
{
    /// <summary>The narrowest gap, in metres, a car gets through.</summary>
    public const int CarWidth = 3;

    /// <summary>A car must get at least this far into the POI, in metres, for a gap to count as an entrance.</summary>
    public const int MinDepth = 8;

    /// <summary>As <see cref="MinDepth"/>, where the game puts a driveway: a short drive up to a garage door.</summary>
    private const int MinDrivewayDepth = 5;

    /// <summary>Above ground, how many blocks high the way must be free.</summary>
    private const int CarHeight = 2;

    /// <summary>The widest entrance, in metres. A longer open front is one car park entrance in its middle, or two.</summary>
    public const int MaxWidth = 8;

    /// <summary>An open front this long, in metres, gets two entrances.</summary>
    private const int TwoEntrances = 36;

    private const byte None = 0, Asphalt = 1, Gravel = 2, Concrete = 3, Soft = 4;

    // Blocks a car drives over or through: paint, plants without wood, litter, and the game's markers.
    private static readonly string[] Passable =
        ["roadpaint", "grass", "newspaper", "rubbish", "questrallymarker", "decal", "paperdecor"];

    // Keyed by the object, not the path: each load of the game data makes new ones, so an edited POI is read again (#959).
    private static readonly ConditionalWeakTable<PrefabInfo, IReadOnlyList<CarEntrance>> Cache = new();

    /// <summary>The POI's car entrances from the left end of its front to the right; empty when a car can't get in, or its blocks can't be read.</summary>
    public static IReadOnlyList<CarEntrance> Entrances(PrefabInfo info) =>
        Cache.GetValue(info, static poi => PrefabBlocks.Read(Path.Combine(poi.Folder, poi.Name + ".tts")) is { } blocks
            ? Find(blocks, poi.YOffset, poi.FrontDirection(0), Driveways(poi)) : []);

    /// <summary>
    /// Reads every POI's entrances ahead. That takes a second or two the first time after the game data is loaded, and
    /// next to nothing after that.
    /// </summary>
    public static void ReadAll(PrefabLibrary library) =>
        Parallel.ForEach(library.All.Where(p => !p.IsStreetTile && !p.IsPart && !p.IsInternal), static p => Entrances(p));

    /// <summary>
    /// Where the game puts a driveway part in front of the POI, as stretches of its front. Only for a front that faces
    /// south as stored, as nearly every POI's does.
    /// </summary>
    private static List<(int From, int To)> Driveways(PrefabInfo info) => info.FrontDirection(0) != 2 ? []
        : [.. info.Markers.Where(m => m.Type == MarkerType.PartSpawn && m.Start.Z < 0 && m.Part?.Contains("driveway", StringComparison.OrdinalIgnoreCase) == true)
            .Select(m => (m.Start.X, m.Start.X + m.Size.X)).Distinct()];

    /// <param name="front">The way the front faces as the prefab is stored: 0 north, 1 west, 2 south, 3 east.</param>
    internal static IReadOnlyList<CarEntrance> Find(PrefabBlocks blocks, int yOffset, int front,
        IReadOnlyList<(int From, int To)>? driveways = null)
    {
        int ground = -yOffset - 1;
        if (ground < 0 || ground >= blocks.SizeY) return [];
        // Seen from the street, u runs along the front and v goes in.
        bool turned = front is 1 or 3;
        int width = turned ? blocks.SizeZ : blocks.SizeX, depth = turned ? blocks.SizeX : blocks.SizeZ;
        var kinds = new Dictionary<int, (byte Surface, bool Passable)>();
        (byte Surface, bool Passable) KindOf(int type)
        {
            if (!kinds.TryGetValue(type, out var kind))
                kinds[type] = kind = blocks.Names.TryGetValue(type, out var name) ? Classify(name) : (None, false);
            return kind;
        }

        var drive = new byte[width * depth];
        for (int v = 0; v < depth; v++)
            for (int u = 0; u < width; u++)
            {
                var (x, z) = front switch
                {
                    2 => (u, v),
                    0 => (width - 1 - u, depth - 1 - v),
                    1 => (v, width - 1 - u),
                    _ => (depth - 1 - v, u),
                };
                byte surface = KindOf(blocks.TypeAt(x, ground, z)).Surface;
                for (int y = ground + 1; y <= ground + CarHeight && y < blocks.SizeY && surface != None; y++)
                    if (blocks.TypeAt(x, y, z) is var type and not 0 && !KindOf(type).Passable) surface = None;
                drive[u + v * width] = surface;
            }

        // The strip between two wheel tracks is part of the track; other soft ground isn't a drive.
        var strips = new List<int>();
        for (int v = 0; v < depth; v++)
            for (int u = 0; u < width; u++)
                if (drive[u + v * width] == Soft && (Track(u - 1, v) && (Track(u + 1, v) || Track(u + 2, v))
                    || Track(u - 2, v) && Track(u + 1, v))) strips.Add(u + v * width);
        bool Track(int u, int v) => u >= 0 && u < width && drive[u + v * width] == Gravel;
        for (int i = 0; i < drive.Length; i++)
            if (drive[i] == Soft) drive[i] = None;
        foreach (int cell in strips) drive[cell] = Gravel;

        // A car stands on a square of CarWidth cells; these are the squares it can stand on, by their south-west cell.
        int across = width - CarWidth + 1, deep = depth - CarWidth + 1;
        if (across <= 0 || deep <= 0) return [];
        var fits = new bool[across * deep];
        for (int v = 0; v < deep; v++)
            for (int u = 0; u < across; u++)
            {
                bool free = true;
                for (int dv = 0; dv < CarWidth && free; dv++)
                    for (int du = 0; du < CarWidth && free; du++)
                        free = drive[u + du + (v + dv) * width] != None;
                fits[u + v * across] = free;
            }

        var area = new int[across * deep];
        var reach = new List<int> { 0 };
        var deepest = new List<int> { 0 };
        var found = new List<CarEntrance>();
        for (int u = 0; u < across; u++)
        {
            if (!fits[u]) continue;
            int start = u;
            while (u + 1 < across && fits[u + 1]) u++;
            if (area[start] == 0) Flood(start);
            int id = area[start];
            if (deepest[id] + CarWidth < MinDrivewayDepth) continue;
            foreach (var (from, to) in Openings(start, u + CarWidth))
            {
                int gravel = 0, asphalt = 0;
                for (int x = from; x < to; x++)
                    if (drive[x] == Gravel) gravel++;
                    else if (drive[x] == Asphalt) asphalt++;
                bool marked = driveways?.Any(d => d.From < to && d.To > from) == true;
                if (!marked && ((gravel + asphalt) * 2 < to - from || deepest[id] + CarWidth < MinDepth)) continue;
                // A drive with gravel verges is still paved.
                found.Add(new CarEntrance(from, to, gravel * 2 > to - from ? RoadType.Gravel : RoadType.Asphalt, reach[id], id));
            }
        }
        return found;

        // The game's own driveways first; without any, the middle of the open front, or two places along a long one.
        IEnumerable<(int From, int To)> Openings(int start, int end)
        {
            var marked = (driveways ?? []).Select(d => (From: Math.Max(d.From, start), To: Math.Min(d.To, end)))
                .Where(d => d.To - d.From >= CarWidth).OrderBy(d => d.From).ToList();
            if (marked.Count > 0) return marked.Select(d => Middle(d.From, d.To));
            if (end - start < TwoEntrances) return [Middle(start, end)];
            int half = (start + end) / 2;
            return [Middle(start, half), Middle(half, end)];

            static (int, int) Middle(int from, int to)
            {
                int spare = Math.Max(0, to - from - MaxWidth);
                return (from + spare / 2, to - (spare - spare / 2));
            }
        }

        void Flood(int from)
        {
            int id = reach.Count, count = 0, far = 0;
            var queue = new Queue<int>([from]);
            area[from] = id;
            while (queue.TryDequeue(out int cell))
            {
                count++;
                int u = cell % across, v = cell / across;
                far = Math.Max(far, v);
                if (u > 0) Visit(cell - 1);
                if (u < across - 1) Visit(cell + 1);
                if (v > 0) Visit(cell - across);
                if (v < deep - 1) Visit(cell + across);
            }
            reach.Add(count);
            deepest.Add(far);

            void Visit(int next)
            {
                if (!fits[next] || area[next] != 0) return;
                area[next] = id;
                queue.Enqueue(next);
            }
        }
    }

    private static (byte Surface, bool Passable) Classify(string name)
    {
        string n = name.ToLowerInvariant();
        if (n == "air") return (None, true);
        bool passable = Passable.Any(n.Contains);
        byte surface = n switch
        {
            _ when n.StartsWith("terrasphalt") => Asphalt,
            _ when n.StartsWith("terrgravel") => Gravel,
            // Concrete ground, or whole blocks level with it, as some drives are built from.
            _ when n.StartsWith("terrconcrete") || n == "concreteshapes:cube" => Concrete,
            _ when n.StartsWith("terr") => Soft,
            _ => None,
        };
        return (surface, passable);
    }
}
