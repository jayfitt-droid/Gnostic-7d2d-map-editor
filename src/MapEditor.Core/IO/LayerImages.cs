using MapEditor.Core.Model;

namespace MapEditor.Core.IO;

/// <summary>
/// Converts between the game's PNG masks and editor layers. PNGs are stored north-up (image row 0 =
/// north edge) while layers are south-up, so every conversion flips vertically.
/// </summary>
public static class LayerImages
{
    // splat3 colours written by RWG (PathShared.IdToColor), as RGBA.
    private const uint Splat3None = 0x00000000;
    private const uint Splat3Gravel = 0x00FF00FF;
    private const uint Splat3Asphalt = 0xFF0000FF;
    private const uint Splat3Water = 0x0000FFFF;

    /// <summary>Decodes one image row into a layer row. Returns false if the encoder wouldn't write the same pixels.</summary>
    private delegate bool RowDecoder(ReadOnlySpan<byte> rgba, Span<byte> row);

    private delegate void RowEncoder(Grid<byte> layer, int y, Span<byte> dst);

    /// <summary>
    /// Reads splat3 row by row. <paramref name="original"/> holds its pixels if it has colours RWG never writes, else null.
    /// </summary>
    internal static Grid<byte> ReadRoads(string path, Action<PngInfo> onHeader, out RgbaImage? original) =>
        Read(path, onHeader, DecodeRoadsRow, EncodeRoadsRow, out original);

    /// <summary>
    /// Reads splat4 row by row. <paramref name="original"/> holds its pixels if it has data outside blue, else null.
    /// </summary>
    internal static Grid<byte> ReadWater(string path, Action<PngInfo> onHeader, out RgbaImage? original) =>
        Read(path, onHeader, DecodeWaterRow, EncodeWaterRow, out original);

    private static Grid<byte> Read(string path, Action<PngInfo> onHeader, RowDecoder decode, RowEncoder encode, out RgbaImage? original)
    {
        Grid<byte>? grid = null;
        byte[]? kept = null;
        Png.ReadRows(path, PngPixelFormat.Rgba8, info =>
        {
            onHeader(info);
            grid = new Grid<byte>(info.Width, info.Height);
        }, (y, rgba) =>
        {
            bool canonical = decode(rgba, grid!.Row(grid.Height - 1 - y));
            if (kept is null)
            {
                if (canonical) return;
                // The rows above are all canonical, so encoding them gives back their exact pixels.
                kept = Png.NewRgbaBuffer(grid.Width, grid.Height);
                for (int above = 0; above < y; above++) encode(grid, above, kept.AsSpan(above * rgba.Length, rgba.Length));
            }
            rgba.CopyTo(kept.AsSpan(y * rgba.Length));
        });
        original = kept is null ? null : new RgbaImage(grid!.Width, grid.Height, kept);
        return grid!;
    }

    private static Grid<byte> Decode(byte[] rgba, int width, int height, RowDecoder decode, out bool canonical)
    {
        var grid = new Grid<byte>(width, height);
        canonical = true;
        for (int y = 0; y < height; y++)
            canonical &= decode(rgba.AsSpan(y * width * 4, width * 4), grid.Row(height - 1 - y));
        return grid;
    }

    /// <summary>Decodes splat3. <paramref name="canonical"/> is false if it holds colours RWG never writes.</summary>
    public static Grid<byte> DecodeRoads(byte[] rgba, int width, int height, out bool canonical) =>
        Decode(rgba, width, height, DecodeRoadsRow, out canonical);

    private static bool DecodeRoadsRow(ReadOnlySpan<byte> rgba, Span<byte> row)
    {
        bool canonical = true;
        for (int x = 0, o = 0; x < row.Length; x++, o += 4)
        {
            uint c = (uint)(rgba[o] << 24 | rgba[o + 1] << 16 | rgba[o + 2] << 8 | rgba[o + 3]);
            switch (c)
            {
                case Splat3None: row[x] = (byte)RoadType.None; break;
                case Splat3Gravel: row[x] = (byte)RoadType.Gravel; break;
                case Splat3Asphalt: row[x] = (byte)RoadType.Asphalt; break;
                case Splat3Water: row[x] = (byte)RoadType.Water; break;
                default:
                    canonical = false;
                    row[x] = RoadAt(rgba[o], rgba[o + 1], rgba[o + 2]);
                    break;
            }
        }
        return canonical;
    }

    /// <summary>
    /// The road type of a splat3 pixel: the first of red (asphalt), green (gravel) and blue (water) that is not zero.
    /// RWG's own colours give the same types.
    /// </summary>
    internal static byte RoadAt(byte red, byte green, byte blue) =>
        red > 0 ? (byte)RoadType.Asphalt
        : green > 0 ? (byte)RoadType.Gravel
        : blue > 0 ? (byte)RoadType.Water
        : (byte)RoadType.None;

    public static void EncodeRoadsRow(Grid<byte> roads, int y, Span<byte> dst)
    {
        var row = roads.Row(roads.Height - 1 - y);
        for (int x = 0; x < row.Length; x++)
        {
            uint c = (RoadType)row[x] switch
            {
                RoadType.Gravel => Splat3Gravel,
                RoadType.Asphalt => Splat3Asphalt,
                RoadType.Water => Splat3Water,
                _ => Splat3None,
            };
            dst[x * 4] = (byte)(c >> 24);
            dst[x * 4 + 1] = (byte)(c >> 16);
            dst[x * 4 + 2] = (byte)(c >> 8);
            dst[x * 4 + 3] = (byte)c;
        }
    }

    /// <summary>Decodes splat4 (water surface height in B, everything else 0).</summary>
    public static Grid<byte> DecodeWater(byte[] rgba, int width, int height, out bool canonical) =>
        Decode(rgba, width, height, DecodeWaterRow, out canonical);

    private static bool DecodeWaterRow(ReadOnlySpan<byte> rgba, Span<byte> row)
    {
        bool canonical = true;
        for (int x = 0, o = 0; x < row.Length; x++, o += 4)
        {
            row[x] = rgba[o + 2];
            if ((rgba[o] | rgba[o + 1] | rgba[o + 3]) != 0) canonical = false;
        }
        return canonical;
    }

    public static void EncodeWaterRow(Grid<byte> water, int y, Span<byte> dst)
    {
        var row = water.Row(water.Height - 1 - y);
        dst.Clear();
        for (int x = 0; x < row.Length; x++) dst[x * 4 + 2] = row[x];
    }

    /// <summary>Decodes radiation.png; the game only reads the red channel.</summary>
    public static Grid<byte> DecodeRadiation(byte[] rgba, int width, int height)
    {
        var grid = new Grid<byte>(width, height);
        for (int y = 0; y < height; y++)
        {
            var row = grid.Row(height - 1 - y);
            int o = y * width * 4;
            for (int x = 0; x < width; x++, o += 4) row[x] = rgba[o];
        }
        return grid;
    }

    public static void EncodeRadiationRow(Grid<byte> radiation, int y, Span<byte> dst)
    {
        var row = radiation.Row(radiation.Height - 1 - y);
        for (int x = 0; x < row.Length; x++)
        {
            dst[x * 4] = row[x];
            dst[x * 4 + 1] = 0;
            dst[x * 4 + 2] = 0;
            dst[x * 4 + 3] = 255;
        }
    }

    /// <summary>
    /// Decodes biomes.png into palette indices. Returns null if the image has more than 255 distinct
    /// colours (an unusual hand-made map), in which case the caller keeps the raw pixels.
    /// </summary>
    public static IndexedLayer? DecodeBiomes(byte[] rgba, int width, int height)
    {
        var grid = new Grid<byte>(width, height);
        var palette = new List<uint>();
        var lookup = new Dictionary<uint, byte>();
        for (int y = 0; y < height; y++)
        {
            var row = grid.Row(height - 1 - y);
            int o = y * width * 4;
            for (int x = 0; x < width; x++, o += 4)
            {
                if (!TryIndexBiome(rgba.AsSpan(o, 4), palette, lookup, out row[x])) return null;
            }
        }
        return new IndexedLayer(grid, palette);
    }

    internal static bool TryIndexBiome(ReadOnlySpan<byte> pixel, List<uint> palette,
        Dictionary<uint, byte> lookup, out byte index)
    {
        uint rgb = (uint)(pixel[0] << 16 | pixel[1] << 8 | pixel[2]);
        if (lookup.TryGetValue(rgb, out index)) return true;
        if (palette.Count == 255) return false;
        index = (byte)palette.Count;
        palette.Add(rgb);
        lookup[rgb] = index;
        return true;
    }

    public static void EncodeBiomesRow(IndexedLayer biomes, int y, Span<byte> dst)
    {
        var row = biomes.Indices.Row(biomes.Indices.Height - 1 - y);
        for (int x = 0; x < row.Length; x++)
        {
            uint rgb = biomes.Palette[row[x]];
            dst[x * 4] = (byte)(rgb >> 16);
            dst[x * 4 + 1] = (byte)(rgb >> 8);
            dst[x * 4 + 2] = (byte)rgb;
            dst[x * 4 + 3] = 255;
        }
    }
}
