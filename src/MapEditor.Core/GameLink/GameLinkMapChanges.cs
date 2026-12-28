using System.Runtime.InteropServices;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameLink;

/// <summary>
/// Finds the chunks where an export changes the world files already in its folder (#311). A save keeps the chunks it
/// has generated, so only these chunks need a rebuild.
/// </summary>
public static class GameLinkMapChanges
{
    /// <summary>
    /// The chunks where <paramref name="world"/>, as the export will write it, differs from the files now in
    /// <paramref name="folder"/>: ground height (with a one-block margin), paint, water, biomes and radiation, and the
    /// old and new footprint of every POI added, removed, moved or turned. Every POI of the old or new layout that
    /// touches one of these chunks adds all its chunks. With no earlier export in the folder, there are none, or all
    /// the map's chunks if <paramref name="hasSaves"/> says that the game has saves of the world: such saves keep
    /// chunks of a world the editor can't compare. It is asked only then, and an error counts as saves. All the map's
    /// chunks also when the map size changed or an old file can't be read: the check never stops an export.
    /// </summary>
    /// <remarks>
    /// Layer images are compared by what the game reads from each pixel, so other channels don't count. Spawn points,
    /// map_info.xml, main.ttw and extra files are not compared: they hold nothing that the game stores per chunk.
    /// A changed POI that the library doesn't know marks one block, or the whole map with
    /// <paramref name="unknownPoiMarksAll"/>.
    /// </remarks>
    public static HashSet<(int X, int Z)> Find(string folder, World world, PrefabLibrary? library, Func<bool> hasSaves,
        bool unknownPoiMarksAll = false, CancellationToken cancel = default)
    {
        var marks = new Marks(world);
        if (!File.Exists(Path.Combine(folder, WorldFiles.Height)))
        {
            if (HasSaves(hasSaves)) marks.MarkAll();
            return marks.ToSet();
        }

        List<PrefabInstance> previous;
        try
        {
            if (!CompareHeights(folder, world, marks, cancel)) return marks.MarkAll().ToSet();
            foreach (string file in WorldWriter.LayerFiles)
                if (!CompareImage(folder, file, world, marks, cancel)) return marks.MarkAll().ToSet();
            string prefabs = Path.Combine(folder, WorldFiles.Prefabs);
            previous = File.Exists(prefabs) ? WorldXml.ReadPrefabs(prefabs) : [];
        }
        catch (Exception ex) when (FileErrors.IsBadInput(ex) || ex is InvalidOperationException)
        {
            return marks.MarkAll().ToSet();
        }

        // A tunnel that changed since the last export left pieces there that no record has any more.
        library?.ReadTunnelPieces(previous.Concat(world.Prefabs).Select(p => p.Name));
        var footprints = new List<GameLinkRebuildArea.Footprint>();
        var counts = new Dictionary<(string, int, int, int, int, bool), (int Count, PrefabInstance Prefab)>();
        foreach (var prefab in previous)
        {
            footprints.Add(GameLinkRebuild.PrefabFootprint(prefab, library?.Find(prefab.Name)));
            Count(Key(prefab, library), prefab, 1);
        }
        foreach (var prefab in world.Prefabs)
        {
            footprints.Add(GameLinkRebuild.PrefabFootprint(prefab, library?.Find(prefab.Name)));
            Count(Key(prefab, library), prefab, -1);
        }
        foreach (var (count, prefab) in counts.Values)
            if (count != 0)
            {
                var info = library?.Find(prefab.Name);
                if (info is null && unknownPoiMarksAll) return marks.MarkAll().ToSet();
                marks.Mark(GameLinkRebuild.PrefabFootprint(prefab, info));
            }

        return GameLinkRebuildArea.Grow(marks.ToSet(), marks.Bounds, footprints);

        void Count((string, int, int, int, int, bool) key, PrefabInstance prefab, int step)
        {
            counts.TryGetValue(key, out var entry);
            // Old and new prefabs with the same key share a footprint, so either one marks it.
            counts[key] = (entry.Count + step, prefab);
        }
    }

    /// <summary>
    /// The chunks that differ between two world folders, for a restore that replaces the one with the other (#838). The
    /// whole map if they can't be compared for any reason, so only <paramref name="cancel"/> can stop the restore.
    /// </summary>
    public static GameLinkPendingChunks Between(string oldFolder, string newFolder, PrefabLibrary? library, CancellationToken cancel)
    {
        try
        {
            var world = WorldReader.Read(newFolder);
            cancel.ThrowIfCancellationRequested();
            var found = Find(oldFolder, world, library, () => true, unknownPoiMarksAll: true, cancel);
            return found.Count >= GameLinkRebuildArea.ChunkCount(GameLinkRebuild.Bounds(world))
                ? GameLinkPendingChunks.All : new(false, found);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return GameLinkPendingChunks.All; }
    }

    /// <summary>What <paramref name="hasSaves"/> says. An error counts as saves.</summary>
    internal static bool HasSaves(Func<bool> hasSaves)
    {
        try { return hasSaves(); }
        catch (Exception ex) when (FileErrors.IsBadInput(ex) || ex is System.Security.SecurityException) { return true; }
    }

    /// <summary>
    /// Where the game places a prefab: its name, position and rotation, with a ground-level Y turned into box Y when
    /// the library knows the prefab's YOffset, so the same POI matches in either form of prefabs.xml.
    /// </summary>
    private static (string, int, int, int, int, bool) Key(PrefabInstance prefab, PrefabLibrary? library)
    {
        var (y, atGroundLevel) = GroundLevel.ForComparison(prefab, library);
        return (prefab.Name.ToUpperInvariant(), prefab.Position.X, y, prefab.Position.Z, prefab.Rotation, atGroundLevel);
    }

    /// <summary>Marks the chunks where dtm.raw changes. False if the old heightmap has another size.</summary>
    private static bool CompareHeights(string folder, World world, Marks marks, CancellationToken cancel)
    {
        int size = world.Size;
        using var stream = new FileStream(Path.Combine(folder, WorldFiles.Height), FileMode.Open, FileAccess.Read,
            FileShare.Read, 1 << 20);
        if (stream.Length != 2L * size * size) return false;
        var buffer = new byte[size * 2];
        for (int z = 0; z < size; z++)
        {
            cancel.ThrowIfCancellationRequested();
            stream.ReadExactly(buffer);
            ReadOnlySpan<ushort> before = MemoryMarshal.Cast<byte, ushort>(buffer);
            ReadOnlySpan<ushort> after = world.Height.Row(z);
            foreach (var (start, end) in Differences(before, after))
                // Ground next to a changed block may join it differently, so mark the chunks one block around it.
                marks.MarkCells(start - 1, z - 1, end + 1, z + 2);
        }
        return true;
    }

    /// <summary>
    /// Marks the chunks where a layer image changes what the game reads (see <see cref="GameValue"/>). A missing
    /// paint, water or radiation image counts as an empty one. False if the change can't be placed: a different size,
    /// or a biome map added or removed.
    /// </summary>
    private static bool CompareImage(string folder, string file, World world, Marks marks, CancellationToken cancel)
    {
        string path = Path.Combine(folder, file);
        var value = GameValue(file);
        var after = WorldWriter.LayerImage(world, file);
        PngInfo? info = File.Exists(path) ? Png.ReadInfo(path) : null;
        if (info is null && after is null) return true;

        int width = info?.Width ?? after!.Value.Width, height = info?.Height ?? after!.Value.Height;
        if (info is not null && after is { } layer && (layer.Width != width || layer.Height != height)) return false;
        if ((after?.Rows ?? EmptyRows(file, width)) is not { } rows) return false;

        var expected = new byte[width * 4];
        if (info is null)
        {
            var empty = EmptyRows(file, width);
            if (empty is null) return false;
            var blank = new byte[width * 4];
            for (int y = 0; y < height; y++)
            {
                empty(y, blank);
                rows(y, expected);
                MarkRow(blank, expected, y);
            }
            return true;
        }

        Png.ReadRows(path, PngPixelFormat.Rgba8, null, (y, row) =>
        {
            cancel.ThrowIfCancellationRequested();
            rows(y, expected);
            MarkRow(row, expected, y);
        });
        return true;

        void MarkRow(ReadOnlySpan<byte> before, ReadOnlySpan<byte> now, int y)
        {
            // Rows are top-down, and the first grid row is the south edge.
            int row = height - 1 - y;
            foreach (var (start, end) in Differences(MemoryMarshal.Cast<byte, uint>(before), MemoryMarshal.Cast<byte, uint>(now), value))
                marks.MarkCells(Scale(start, width, world.Size, false), Scale(row, height, world.Size, false),
                    Scale(end, width, world.Size, true), Scale(row + 1, height, world.Size, true));
        }
    }

    /// <summary>The rows of an empty layer, as the game reads a missing file; null for the biome map, which it needs.</summary>
    private static Png.RowSource? EmptyRows(string file, int width)
    {
        var empty = new Grid<byte>(width, 1);
        return file switch
        {
            WorldFiles.Roads => (_, row) => LayerImages.EncodeRoadsRow(empty, 0, row),
            WorldFiles.Water => (_, row) => LayerImages.EncodeWaterRow(empty, 0, row),
            WorldFiles.Radiation => (_, row) => LayerImages.EncodeRadiationRow(empty, 0, row),
            _ => null,
        };
    }

    /// <summary>
    /// What the game reads from a layer pixel (R, G, B and A in a little-endian <see cref="uint"/>), with the editor's
    /// own reading rules (<see cref="LayerImages"/>): the biome colour, the road type, the water height in blue and
    /// the radiation in red. Other channels can differ between the game's generator and the editor's export.
    /// </summary>
    private static Func<uint, uint> GameValue(string file) => file switch
    {
        WorldFiles.Biomes => pixel => pixel & 0xFFFFFF,
        WorldFiles.Roads => pixel => LayerImages.RoadAt((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16)),
        WorldFiles.Water => pixel => (pixel >> 16) & 0xFF,
        WorldFiles.Radiation => pixel => pixel & 0xFF,
        _ => pixel => pixel,
    };

    /// <summary>The runs of pixels where <paramref name="value"/> differs, as start and exclusive end.</summary>
    private static List<(int Start, int End)> Differences(ReadOnlySpan<uint> before, ReadOnlySpan<uint> after,
        Func<uint, uint> value)
    {
        var runs = new List<(int, int)>();
        int x = 0, length = before.Length;
        while (x < length)
        {
            // Equal pixels read the same, so skip them quickly.
            x += before[x..].CommonPrefixLength(after[x..]);
            if (x >= length) break;
            if (value(before[x]) == value(after[x]))
            {
                x++;
                continue;
            }
            int start = x;
            while (x < length && value(before[x]) != value(after[x])) x++;
            runs.Add((start, x));
        }
        return runs;
    }

    /// <summary>Maps a pixel edge of an image <paramref name="pixels"/> wide to a grid edge, rounding outward.</summary>
    private static int Scale(int pixel, int pixels, int size, bool up) =>
        (int)(up ? ((long)pixel * size + pixels - 1) / pixels : (long)pixel * size / pixels);

    /// <summary>The runs of positions where the two rows differ, as start and exclusive end.</summary>
    private static List<(int Start, int End)> Differences<T>(ReadOnlySpan<T> before, ReadOnlySpan<T> after)
        where T : IEquatable<T>
    {
        var runs = new List<(int, int)>();
        int x = 0, length = before.Length;
        while (x < length)
        {
            x += before[x..].CommonPrefixLength(after[x..]);
            if (x >= length) break;
            int start = x;
            while (x < length && !before[x].Equals(after[x])) x++;
            runs.Add((start, x));
        }
        return runs;
    }

    /// <summary>One flag per chunk of the world.</summary>
    private sealed class Marks
    {
        private readonly int _size, _half, _minChunk, _chunks;
        private readonly bool[] _marked;

        public Marks(World world)
        {
            _size = world.Size;
            _half = world.GridToWorld(0);
            int max = world.GridToWorld(world.Size);
            Bounds = new(_half, _half, max, max);
            _minChunk = GameLinkRebuildArea.ChunkOf(_half);
            _chunks = _size == 0 ? 0 : GameLinkRebuildArea.ChunkOf(max - 1) - _minChunk + 1;
            _marked = new bool[_chunks * _chunks];
        }

        public GameLinkRebuildArea.Footprint Bounds { get; }

        /// <summary>Marks the chunks of grid cells [x0, x1) by [z0, z1), clipped to the map.</summary>
        public void MarkCells(int x0, int z0, int x1, int z1)
        {
            x0 = Math.Max(0, x0); z0 = Math.Max(0, z0);
            x1 = Math.Min(_size, x1); z1 = Math.Min(_size, z1);
            if (x0 >= x1 || z0 >= z1) return;
            int cx0 = Chunk(x0), cx1 = Chunk(x1 - 1), cz0 = Chunk(z0), cz1 = Chunk(z1 - 1);
            for (int z = cz0; z <= cz1; z++)
                for (int x = cx0; x <= cx1; x++)
                    _marked[z * _chunks + x] = true;
        }

        public void Mark(GameLinkRebuildArea.Footprint area)
        {
            foreach (var (x, z) in GameLinkRebuildArea.ChunksOf(area, Bounds))
                _marked[(z - _minChunk) * _chunks + x - _minChunk] = true;
        }

        public Marks MarkAll()
        {
            Array.Fill(_marked, true);
            return this;
        }

        public HashSet<(int X, int Z)> ToSet()
        {
            var set = new HashSet<(int X, int Z)>();
            for (int i = 0; i < _marked.Length; i++)
                if (_marked[i]) set.Add((i % _chunks + _minChunk, i / _chunks + _minChunk));
            return set;
        }

        private int Chunk(int grid) => GameLinkRebuildArea.ChunkOf(grid + _half) - _minChunk;
    }
}
