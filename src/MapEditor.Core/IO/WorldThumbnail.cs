using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.IO;

/// <summary>A shaded thumbnail sourced from a world folder or a backup zip.</summary>
public sealed class WorldThumbnail
{
    private const int RenderVersion = 1;
    private const int CacheLimit = 500;
    private const string Hex = "0123456789abcdef";
    private static readonly string[] LayerFiles = [WorldFiles.Height, WorldFiles.Biomes, WorldFiles.Roads, WorldFiles.Water];
    private static readonly object CacheLock = new();

    private readonly string _path;
    private readonly string? _zipWorld;
    private readonly string _pathHash;

    public WorldThumbnail(string folder) : this(folder, null) { }

    public WorldThumbnail(RestoreZip backup) : this(backup.Path, backup.World) { }

    private WorldThumbnail(string path, string? zipWorld)
    {
        _path = WorldFiles.NormalizeFolder(path);
        _zipWorld = zipWorld;
        _pathHash = Hash(_path.ToUpperInvariant());
    }

    public string? CurrentRecentPicture(string recentFolder)
    {
        if (_zipWorld is not null) return null;
        try
        {
            string path = Path.Combine(recentFolder, RecentThumbnail.FileName(_path));
            var picture = new FileInfo(path);
            return picture.Exists && picture.LastWriteTimeUtc >= ReadSignature().LatestWrite ? path : null;
        }
        catch (Exception e) when (IsFileError(e)) { return null; }
    }

    public string? CachedPicture(string cacheFolder)
    {
        try
        {
            string path = CachePath(cacheFolder, ReadSignature().Key);
            return File.Exists(path) ? path : null;
        }
        catch (Exception e) when (IsFileError(e)) { return null; }
    }

    public byte[] RenderAndCache(string cacheFolder, CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        string? before = null;
        try { before = ReadSignature().Key; }
        catch (Exception e) when (IsFileError(e)) { }
        byte[] rgba = Render(cancel);
        if (before is null) return rgba;

        lock (CacheLock)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                if (before != ReadSignature().Key) return rgba;
                Directory.CreateDirectory(cacheFolder);
                string path = CachePath(cacheFolder, before);
                Png.WriteRgba(path, RecentThumbnail.Size, RecentThumbnail.Size, rgba);
                foreach (var file in CacheFiles(cacheFolder))
                    if (file.Name.StartsWith(_pathHash + "-", StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(file.FullName, path, StringComparison.OrdinalIgnoreCase))
                        Delete(file);
                Prune(cacheFolder);
            }
            catch (Exception e) when (IsFileError(e)) { }
        }
        return rgba;
    }

    internal static void Prune(string cacheFolder)
    {
        foreach (var file in CacheFiles(cacheFolder).OrderByDescending(file => file.LastWriteTimeUtc).Skip(CacheLimit))
            Delete(file);
    }

    private static IEnumerable<FileInfo> CacheFiles(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*.png").Where(file => file.Name.Length == 69
            && file.Name[32] == '-' && !file.Name.AsSpan(0, 32).ContainsAnyExcept(Hex)
            && !file.Name.AsSpan(33, 32).ContainsAnyExcept(Hex));

    private static void Delete(FileInfo file)
    {
        try { file.Delete(); }
        catch (Exception e) when (IsFileError(e)) { }
    }

    private string CachePath(string folder, string key) =>
        Path.Combine(Path.GetFullPath(folder), $"{_pathHash}-{Hash(key)}.png");

    private (string Key, DateTime LatestWrite) ReadSignature()
    {
        var key = new StringBuilder().Append(RenderVersion);
        DateTime latest = DateTime.MinValue;
        foreach (string name in _zipWorld is null ? LayerFiles : [_zipWorld])
        {
            var file = new FileInfo(_zipWorld is null ? Path.Combine(_path, name) : _path);
            key.Append('|').Append(name);
            if (!file.Exists) continue;
            var write = file.LastWriteTimeUtc;
            if (write > latest) latest = write;
            key.Append(':').Append(file.Length).Append(':').Append(write.Ticks);
        }
        return (key.ToString(), latest);
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)).AsSpan(0, 16));

    private static bool IsFileError(Exception e) =>
        e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    public byte[] Render(CancellationToken cancel = default)
    {
        cancel.ThrowIfCancellationRequested();
        if (_zipWorld is null)
        {
            return Render(file =>
            {
                try
                {
                    var stream = OpenRead(Path.Combine(_path, file));
                    return (stream, stream.Length);
                }
                catch (FileNotFoundException) { return null; }
            }, cancel);
        }

        using var input = OpenRead(_path);
        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
        return Render(file =>
        {
            var entry = WorldRestore.FindWorldEntry(zip, _zipWorld, file);
            return entry is null ? null : (entry.Open(), entry.Length);
        }, cancel);
    }

    internal static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    private static byte[] Render(Func<string, (Stream Stream, long Length)?> open, CancellationToken cancel)
    {
        var raw = open(WorldFiles.Height) ?? throw new FileNotFoundException("The world has no dtm.raw heightmap.");
        int size, step, used;
        Grid<ushort> height;
        using (raw.Stream)
        {
            size = HeightRaw.ReadSize(raw.Length, WorldFiles.Height);
            step = MapRenderer.MetresPerPixel(MapRenderer.LevelCount(size) - 1);
            used = (size + step - 1) / step;
            height = ReadHeights(raw.Stream, size, step, used, cancel);
        }

        var world = new World
        {
            Name = "", Size = used, Height = height,
            Biomes = ReadBiomes(open(WorldFiles.Biomes), size, step, used, cancel),
            Water = ReadSplat(open(WorldFiles.Water), size, step, used, roads: false, cancel),
            Roads = ReadSplat(open(WorldFiles.Roads), size, step, used, roads: true, cancel),
        };
        cancel.ThrowIfCancellationRequested();
        var renderer = new MapRenderer(world, BiomeTable.Vanilla, step);
        var pixels = renderer.RenderOverview(MapLayers.Hillshade | MapLayers.Biomes | MapLayers.Water | MapLayers.Roads, out _);
        return RecentThumbnail.ResizeToRgba(pixels, used, used, MapRenderer.TileSize, RecentThumbnail.Size);
    }

    private static Grid<ushort> ReadHeights(Stream stream, int size, int step, int used, CancellationToken cancel)
    {
        var height = new Grid<ushort>(used, used);
        var bytes = new byte[size * 2];
        int nextZ = 0;
        for (int row = 0; row < used; row++)
        {
            cancel.ThrowIfCancellationRequested();
            int z = size - 1 - (used - 1 - row) * step;
            if (stream.CanSeek) stream.Position = (long)z * bytes.Length;
            else
            {
                for (; nextZ < z; nextZ++)
                {
                    cancel.ThrowIfCancellationRequested();
                    stream.ReadExactly(bytes);
                }
                nextZ++;
            }
            stream.ReadExactly(bytes);
            var target = height.Row(row);
            for (int x = 0; x < used; x++)
                target[x] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(x * step * 2));
        }
        return height;
    }

    private static IndexedLayer? ReadBiomes((Stream Stream, long Length)? source, int size, int step,
        int used, CancellationToken cancel)
    {
        if (source is not { } image) return null;
        using var stream = image.Stream;
        var indices = new Grid<byte>(used, used);
        var palette = new List<uint>();
        var lookup = new Dictionary<uint, byte>();
        var rowIndices = new byte[size];
        int scale = 0, next = 0;
        Png.ReadRows(stream, image.Length, PngPixelFormat.Rgba8, info =>
        {
            if (!WorldFiles.CoarseLayerFits(size, info.Width, info.Height)) return false;
            scale = size / info.Width;
            return true;
        }, (y, row) =>
        {
            cancel.ThrowIfCancellationRequested();
            if (scale == 0) return;
            for (int x = 0; x < row.Length / 4; x++)
            {
                if (LayerImages.TryIndexBiome(row[(x * 4)..], palette, lookup, out rowIndices[x])) continue;
                scale = 0;
                return;
            }
            // The full renderer divides south-up coordinates by the biome scale.
            while (next < used && next * step / scale == y)
            {
                var target = indices.Row(used - 1 - next++);
                for (int x = 0; x < used; x++) target[x] = rowIndices[x * step / scale];
            }
        }, cancel);
        return scale == 0 ? null : new IndexedLayer(indices, palette);
    }

    private static Grid<byte>? ReadSplat((Stream Stream, long Length)? source, int size, int step,
        int used, bool roads, CancellationToken cancel)
    {
        if (source is not { } image) return null;
        using var stream = image.Stream;
        var samples = new Grid<byte>(used, used);
        Png.ReadRows(stream, image.Length, PngPixelFormat.Rgba8, info =>
        {
            if (info.Width != size || info.Height != size)
                throw new InvalidDataException("A splat does not match the size of the heightmap.");
            return true;
        }, (y, row) =>
        {
            cancel.ThrowIfCancellationRequested();
            var target = samples.Row(used - 1 - y / step);
            if (roads) SampleRoads(row, target, step);
            else if (y % step == 0)
                for (int x = 0; x < used; x++) target[x] = row[x * step * 4 + 2];
        }, cancel);
        return samples;
    }

    private static void SampleRoads(ReadOnlySpan<byte> row, Span<byte> target, int step)
    {
        for (int x = 0; x < target.Length; x++)
        {
            if (target[x] == (byte)RoadType.Asphalt) continue;
            int end = Math.Min(row.Length, (x + 1) * step * 4);
            for (int offset = x * step * 4; offset < end; offset += 4)
            {
                byte found = LayerImages.RoadAt(row[offset], row[offset + 1], row[offset + 2]);
                if (found == 0) continue;
                if (target[x] == 0 || found == (byte)RoadType.Asphalt) target[x] = found;
                if (found == (byte)RoadType.Asphalt) break;
            }
        }
    }
}
