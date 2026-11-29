using System.Globalization;

namespace MapEditor.Core.GameLink;

/// <summary>Chunk selection shared by the editor and the game.</summary>
public static class GameLinkRebuildArea
{
    public const int ChunkSize = 1 << ChunkShift;

    /// <summary>The largest chunk coordinate a chunk list may hold, far beyond the edge of any map.</summary>
    public const int MaxChunkCoordinate = 4096;

    /// <summary>
    /// The most chunks a chunk list may hold: those of a 16 km map, the largest the editor makes, with one more chunk
    /// on each axis for a map whose edges are not on chunk boundaries.
    /// </summary>
    public const int MaxChunkCount = 1025 * 1025;

    private const int ChunkShift = 4;
    private const int DecorationBlockShift = 7;
    private const int ChunksPerDecorationBlockShift = DecorationBlockShift - ChunkShift;

    /// <summary>A block rectangle with exclusive upper bounds.</summary>
    public readonly struct Footprint(int minX, int minZ, int maxX, int maxZ)
    {
        public int MinX { get; } = minX;
        public int MinZ { get; } = minZ;
        public int MaxX { get; } = maxX;
        public int MaxZ { get; } = maxZ;
    }

    /// <summary>How much of an area lies in a set of chunks.</summary>
    public enum ChunkOverlap
    {
        /// <summary>None of the area's chunks are in the set, or the area is empty.</summary>
        None,

        /// <summary>Some of the area's chunks are in the set, and some are not.</summary>
        Part,

        /// <summary>All of the area's chunks are in the set.</summary>
        Whole,
    }

    /// <summary>
    /// The chunk count, the number of separate areas (chunks that touch at a side or a corner form one area), and
    /// the distance in whole metres from the player to the farthest area, measured to that area's nearest point.
    /// </summary>
    public readonly struct Summary(int chunkCount, int areaCount, int farthestMetres, int mapChunkCount)
    {
        public int ChunkCount { get; } = chunkCount;
        public int AreaCount { get; } = areaCount;
        public int FarthestMetres { get; } = farthestMetres;
        public int MapChunkCount { get; } = mapChunkCount;
        public bool IsMostOfMap => 2L * ChunkCount > MapChunkCount;
    }

    internal static bool IsValidPosition(float value) =>
        value >= int.MinValue && (double)value < int.MaxValue;

    /// <summary>The chunk that holds block coordinate <paramref name="block"/>.</summary>
    public static int ChunkOf(int block) => block >> ChunkShift;

    /// <summary>Every chunk that <paramref name="area"/> touches inside <paramref name="world"/>.</summary>
    public static IEnumerable<(int X, int Z)> ChunksOf(Footprint area, Footprint world) => InBounds(area, world);

    /// <summary>How much of <paramref name="area"/> lies in <paramref name="chunks"/>, by the chunks it touches.</summary>
    public static ChunkOverlap Overlap(Footprint area, ISet<(int X, int Z)> chunks)
    {
        bool any = false, all = true;
        foreach (var chunk in Chunks(area))
            if (chunks.Contains(chunk)) any = true;
            else all = false;
        return !any ? ChunkOverlap.None : all ? ChunkOverlap.Whole : ChunkOverlap.Part;
    }

    /// <summary>
    /// Whether a rebuild removes the POI volume (sleeper, trigger or wall) with the block bounds
    /// <paramref name="volume"/>. A volume that lies wholly in <paramref name="chunks"/> goes, so that the chunk
    /// generation makes it again from the new POI. A sleeper or trigger volume that lies only partly in them goes only
    /// when <paramref name="hasOwner"/> says that no POI of the new layout has it. A wall volume that lies partly in
    /// them stays, because a chunk outside them can list it, and such a chunk waits for it forever.
    /// </summary>
    public static bool RemovesVolume(Footprint volume, ISet<(int X, int Z)> chunks, bool isWall, Func<bool> hasOwner) =>
        Overlap(volume, chunks) switch
        {
            ChunkOverlap.Whole => true,
            ChunkOverlap.Part => !isWall && !hasOwner(),
            _ => false,
        };

    /// <summary>The number of chunks that the world touches.</summary>
    public static int ChunkCount(Footprint world)
    {
        if (world.MinX >= world.MaxX || world.MinZ >= world.MaxZ) return 0;
        long width = ((world.MaxX - 1) >> ChunkShift) - (world.MinX >> ChunkShift) + 1L;
        long depth = ((world.MaxZ - 1) >> ChunkShift) - (world.MinZ >> ChunkShift) + 1L;
        return (int)Math.Min(int.MaxValue, width * depth);
    }

    /// <summary>
    /// Keeps the chunks inside the world, and adds every chunk of any POI that shares a chunk with them, repeated until
    /// nothing new is added, so no POI is cut in half.
    /// </summary>
    public static HashSet<(int X, int Z)> Grow(IEnumerable<(int X, int Z)> chunks, Footprint world,
        IEnumerable<Footprint> prefabs)
    {
        int minX = world.MinX >> ChunkShift, minZ = world.MinZ >> ChunkShift;
        int maxX = (world.MaxX - 1) >> ChunkShift, maxZ = (world.MaxZ - 1) >> ChunkShift;
        var grown = new HashSet<(int X, int Z)>();
        if (world.MinX >= world.MaxX || world.MinZ >= world.MaxZ) return grown;
        foreach (var chunk in chunks)
            if (chunk.X >= minX && chunk.X <= maxX && chunk.Z >= minZ && chunk.Z <= maxZ)
                grown.Add(chunk);

        var prefabsByChunk = new Dictionary<(int X, int Z), List<(int X, int Z)[]>>();
        foreach (var prefab in prefabs)
        {
            var footprint = InBounds(prefab, world).ToArray();
            foreach (var chunk in footprint)
            {
                if (!prefabsByChunk.TryGetValue(chunk, out var adjacent))
                    prefabsByChunk.Add(chunk, adjacent = new List<(int X, int Z)[]>());
                adjacent.Add(footprint);
            }
        }

        var pending = new Queue<(int X, int Z)>(grown);
        var visited = new HashSet<(int X, int Z)[]>();
        while (pending.Count != 0)
        {
            if (!prefabsByChunk.TryGetValue(pending.Dequeue(), out var adjacent)) continue;
            foreach (var footprint in adjacent)
            {
                if (!visited.Add(footprint)) continue;
                foreach (var chunk in footprint)
                    if (grown.Add(chunk)) pending.Enqueue(chunk);
            }
        }
        return grown;
    }

    /// <summary>
    /// Every decoration block that holds one of <paramref name="chunks"/>, once, in the order in which the game
    /// decorates a new map: rows in ascending Z, and the blocks in a row in ascending X.
    /// </summary>
    public static List<(int X, int Z)> DecorationBlocks(IEnumerable<(int X, int Z)> chunks) =>
        chunks.Select(chunk => (X: chunk.X >> ChunksPerDecorationBlockShift, Z: chunk.Z >> ChunksPerDecorationBlockShift))
            .Distinct().OrderBy(block => block.Z).ThenBy(block => block.X).ToList();

    /// <summary>Counts the chunks and their separate areas, and measures the farthest area from the player.</summary>
    public static Summary Summarize(IReadOnlyCollection<(int X, int Z)> chunks, float x, float z, Footprint world)
    {
        var set = chunks as HashSet<(int X, int Z)> ?? new HashSet<(int X, int Z)>(chunks);
        var seen = new HashSet<(int X, int Z)>();
        var pending = new Stack<(int X, int Z)>();
        int areas = 0;
        double farthest = 0;
        foreach (var start in set)
        {
            if (!seen.Add(start)) continue;
            areas++;
            double nearest = double.MaxValue;
            pending.Push(start);
            while (pending.Count != 0)
            {
                var chunk = pending.Pop();
                nearest = Math.Min(nearest, Distance(chunk, x, z));
                for (int dz = -1; dz <= 1; dz++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var next = (chunk.X + dx, chunk.Z + dz);
                        if (set.Contains(next) && seen.Add(next)) pending.Push(next);
                    }
            }
            farthest = Math.Max(farthest, nearest);
        }
        return new Summary(set.Count, areas, (int)Math.Ceiling(farthest), ChunkCount(world));
    }

    private static double Distance((int X, int Z) chunk, double x, double z)
    {
        double minX = chunk.X << ChunkShift, minZ = chunk.Z << ChunkShift;
        double dx = Math.Max(0, Math.Max(minX - x, x - (minX + ChunkSize)));
        double dz = Math.Max(0, Math.Max(minZ - z, z - (minZ + ChunkSize)));
        return Math.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Writes <paramref name="chunks"/> as one line per chunk row, in ascending order: the row's Z, then each run of
    /// neighbouring chunks as <c>x+count</c>, for example <c>-3 -40+12 7+1</c>.
    /// </summary>
    public static void WriteRows(TextWriter writer, IEnumerable<(int X, int Z)> chunks)
    {
        foreach (var row in chunks.GroupBy(chunk => chunk.Z).OrderBy(row => row.Key))
        {
            writer.Write(row.Key.ToString(CultureInfo.InvariantCulture));
            int[] xs = row.Select(chunk => chunk.X).Distinct().OrderBy(x => x).ToArray();
            for (int i = 0; i < xs.Length;)
            {
                int start = i;
                while (i + 1 < xs.Length && xs[i + 1] == xs[i] + 1) i++;
                writer.Write(' ');
                writer.Write(xs[start].ToString(CultureInfo.InvariantCulture));
                writer.Write('+');
                writer.Write((i - start + 1).ToString(CultureInfo.InvariantCulture));
                i++;
            }
            writer.WriteLine();
        }
    }

    /// <summary>
    /// Reads the rest of <paramref name="reader"/> as written by <see cref="WriteRows"/>, and checks that it holds
    /// exactly <paramref name="count"/> chunks. Rows and runs must be in ascending order, runs must not touch or
    /// overlap, and every chunk must be within <see cref="MaxChunkCoordinate"/>. A count above
    /// <see cref="MaxChunkCount"/> is refused before any run is read.
    /// </summary>
    public static bool TryReadRows(TextReader reader, int count, out HashSet<(int X, int Z)> chunks)
    {
        chunks = new HashSet<(int X, int Z)>();
        if (count < 0 || count > MaxChunkCount) return false;
        long total = 0;
        int? previousZ = null;
        for (string? line = reader.ReadLine(); line != null; line = reader.ReadLine())
        {
            string[] parts = line.Split(' ');
            if (parts.Length < 2 || !TryCoordinate(parts[0], out int z) || previousZ >= z) return false;
            previousZ = z;
            long nextX = long.MinValue;
            for (int i = 1; i < parts.Length; i++)
            {
                string[] run = parts[i].Split('+');
                if (run.Length != 2 || !TryCoordinate(run[0], out int x) || x < nextX ||
                    !int.TryParse(run[1], NumberStyles.None, CultureInfo.InvariantCulture, out int length) ||
                    length < 1 || run[1] != length.ToString(CultureInfo.InvariantCulture) ||
                    (long)x + length - 1 > MaxChunkCoordinate)
                    return false;
                total += length;
                if (total > count) return false;
                for (int dx = 0; dx < length; dx++) chunks.Add((x + dx, z));
                nextX = (long)x + length + 1;
            }
        }
        return total == count;
    }

    private static bool TryCoordinate(string text, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) &&
        text == value.ToString(CultureInfo.InvariantCulture) && value >= -MaxChunkCoordinate && value <= MaxChunkCoordinate;

    private static IEnumerable<(int X, int Z)> InBounds(Footprint area, Footprint world)
    {
        int minX = Math.Max(area.MinX, world.MinX), maxX = Math.Min(area.MaxX, world.MaxX);
        int minZ = Math.Max(area.MinZ, world.MinZ), maxZ = Math.Min(area.MaxZ, world.MaxZ);
        return Chunks(new Footprint(minX, minZ, maxX, maxZ));
    }

    private static IEnumerable<(int X, int Z)> Chunks(Footprint area)
    {
        if (area.MinX >= area.MaxX || area.MinZ >= area.MaxZ) yield break;

        // Arithmetic right shift floors negative block coordinates to the containing chunk.
        for (int z = area.MinZ >> ChunkShift; z <= (area.MaxZ - 1) >> ChunkShift; z++)
            for (int x = area.MinX >> ChunkShift; x <= (area.MaxX - 1) >> ChunkShift; x++)
                yield return (x, z);
    }
}
