using System.Security.Cryptography;
using System.Text;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Rendering;

namespace MapEditor.Core.IO;

public static class RecentThumbnail
{
    public const int Size = 64;

    public static string FileName(string path)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(fullPath));
        return Convert.ToHexStringLower(hash.AsSpan(0, 16)) + ".png";
    }

    /// <summary>Renders the used part of the overview tile as a thumbnail.</summary>
    public static byte[] Render(WorldSnapshot snapshot, BiomeTable biomes)
    {
        var renderer = new MapRenderer(snapshot, biomes);
        const MapLayers layers = MapLayers.Hillshade | MapLayers.Biomes | MapLayers.Water | MapLayers.Roads;
        var buffer = renderer.RenderOverview(layers, out int used);
        return ResizeToRgba(buffer, used, used, MapRenderer.TileSize, Size);
    }

    public static void Write(string folder, string path, byte[] rgba)
    {
        Directory.CreateDirectory(folder);
        Png.WriteRgba(Path.Combine(folder, FileName(path)), Size, Size, rgba);
    }

    /// <summary>Box-filters packed BGRA pixels from the used area to a square RGBA image.</summary>
    internal static byte[] ResizeToRgba(ReadOnlySpan<uint> source, int width, int height, int stride, int size)
    {
        var rgba = new byte[checked(size * size * 4)];
        long area = (long)width * height;
        for (int y = 0; y < size; y++)
        {
            int top = y * height, bottom = top + height;
            for (int x = 0; x < size; x++)
            {
                int left = x * width, right = left + width;
                long r = 0, g = 0, b = 0, a = 0;
                // Multiply source coordinates by size so fractional coverage has integer weights.
                for (int sy = top / size; sy <= (bottom - 1) / size; sy++)
                {
                    int dy = Math.Min(bottom, (sy + 1) * size) - Math.Max(top, sy * size);
                    for (int sx = left / size; sx <= (right - 1) / size; sx++)
                    {
                        int dx = Math.Min(right, (sx + 1) * size) - Math.Max(left, sx * size);
                        int weight = dx * dy;
                        uint pixel = source[sy * stride + sx];
                        r += (byte)(pixel >> 16) * weight;
                        g += (byte)(pixel >> 8) * weight;
                        b += (byte)pixel * weight;
                        a += (byte)(pixel >> 24) * weight;
                    }
                }

                int offset = (y * size + x) * 4;
                rgba[offset] = (byte)((r + area / 2) / area);
                rgba[offset + 1] = (byte)((g + area / 2) / area);
                rgba[offset + 2] = (byte)((b + area / 2) / area);
                rgba[offset + 3] = (byte)((a + area / 2) / area);
            }
        }
        return rgba;
    }

    /// <summary>Best-effort cleanup of thumbnail PNGs. Other files and subfolders are left alone.</summary>
    public static void Prune(string folder, IEnumerable<string> recentPaths, IEnumerable<string> pinnedPaths, string writtenPath)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { FileName(writtenPath) };
        foreach (string path in recentPaths.Concat(pinnedPaths))
        {
            try { keep.Add(FileName(path)); }
            catch (Exception ex) when (FileErrors.IsBadInput(ex)) { }
        }

        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.png"))
            {
                string name = Path.GetFileName(file);
                if (name.Length != 36 || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || name.AsSpan(0, 32).ContainsAnyExcept("0123456789abcdefABCDEF") || keep.Contains(name)) continue;
                try { File.Delete(file); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
