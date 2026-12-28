using System.Numerics;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Rendering;

/// <summary>What to put in a map image.</summary>
/// <param name="Size">Width and height in pixels; 0 (or more than the world) means the whole world at 1 pixel per metre.</param>
/// <param name="Layers">The terrain layers to draw.</param>
/// <param name="Pois">Draw prefab (POI) outlines and tunnels on top.</param>
/// <param name="Grid">Draw the 150 m world grid.</param>
public sealed record MapImageOptions(int Size, MapLayers Layers, bool Pois, bool Grid = false);

/// <summary>
/// Renders a whole world to one square north-up picture, without any editor marks. Terrain comes from
/// <see cref="MapRenderer"/> at the mip level that fits the size, scaled down to it by area averaging. The world
/// grid and POI outlines are drawn at the picture's scale, with the outlines on top. Rows are produced on demand,
/// top to bottom, from a band of rows and one or two strips of tiles, so a 16k picture never exists in memory whole.
/// </summary>
public sealed class MapImage
{
    private const int BandRows = 256;

    private readonly World _world;
    private readonly MapRenderer _renderer;
    private readonly MapImageOptions _options;
    private readonly PrefabLibrary _prefabLibrary;
    private readonly TunnelOwners _tunnels;

    private readonly int _level;
    private readonly double _factor;     // source pixels per output pixel (at least 1)
    private readonly double _sourceSpan; // the world's width in source pixels
    private readonly int _sourceWidth;   // width of a rendered strip: tiles across * tile size
    private readonly (int First, int Count, float[] Weights)[] _columns;
    private readonly Strip?[] _strips = new Strip?[2]; // newest first
    private readonly uint[] _band;
    private readonly uint[] _overlay;
    private readonly List<PoiBox> _pois = [];
    private int _bandIndex = -1;

    private sealed class Strip(int ty, uint[] pixels)
    {
        public int Ty { get; } = ty;
        public uint[] Pixels { get; } = pixels;
    }

    private readonly record struct PoiBox(int X0, int Y0, int X1, int Y1, PoiKind Kind);
    private enum PoiKind { Street, Part, Poi, Trader }

    public MapImage(World world, BiomeTable biomes, PrefabLibrary prefabs, MapImageOptions options, TunnelOwners? tunnels = null)
    {
        _world = world;
        _options = options;
        _prefabLibrary = prefabs;
        _tunnels = tunnels ?? TunnelOwners.None;
        _renderer = new MapRenderer(world, biomes);
        Size = OutputSize(world.Size, options.Size);

        // The finest-enough level: the largest one that still has at least one source pixel per output pixel.
        _level = 0;
        while (_level + 1 < _renderer.Levels && (world.Size >> (_level + 1)) >= Size) _level++;
        _sourceSpan = (double)world.Size / (1 << _level);
        _factor = _sourceSpan / Size;
        _sourceWidth = _renderer.TilesAcross(_level) * MapRenderer.TileSize;
        _columns = new (int, int, float[])[Size];
        for (int ox = 0; ox < Size; ox++) _columns[ox] = Taps(ox, _sourceSpan, _sourceWidth);
        _band = new uint[Size * BandRows];
        _overlay = options.Pois || options.Grid ? new uint[Size * BandRows] : [];
        if (options.Pois) CollectPois();
    }

    /// <summary>Width and height of the picture.</summary>
    public int Size { get; }

    /// <summary>The picture's size for a requested one: the world's own size for 0, never larger than that.</summary>
    public static int OutputSize(int worldSize, int requested) => requested <= 0 ? worldSize : Math.Min(requested, worldSize);

    /// <summary>
    /// Writes the picture as a PNG with straight alpha. Run it off the UI thread; <paramref name="progress"/> gets 0..1
    /// as bands start.
    /// </summary>
    public void WritePng(string path, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        var row = new uint[Size];
        Png.WriteRows(path, Size, Size, PngPixelFormat.Rgba8, (y, bytes) =>
        {
            cancel.ThrowIfCancellationRequested();
            if (y % BandRows == 0) progress?.Report((double)y / Size);
            ReadRow(y, row);
            for (int x = 0; x < row.Length; x++) ToStraightRgba(row[x], bytes.Slice(x * 4, 4));
        });
        progress?.Report(1);
    }

    /// <summary>Row <paramref name="y"/> (0 is the north edge) as premultiplied BGRA. Cheapest read top to bottom.</summary>
    public void ReadRow(int y, Span<uint> bgra)
    {
        if ((uint)y >= (uint)Size) throw new ArgumentOutOfRangeException(nameof(y));
        if (bgra.Length < Size) throw new ArgumentException("Row buffer too small.", nameof(bgra));
        int band = y / BandRows;
        if (band != _bandIndex) BuildBand(band);
        _band.AsSpan((y - band * BandRows) * Size, Size).CopyTo(bgra);
    }

    private static void ToStraightRgba(uint p, Span<byte> rgba)
    {
        uint a = p >> 24;
        uint r = (p >> 16) & 0xFF, g = (p >> 8) & 0xFF, b = p & 0xFF;
        if (a != 0 && a != 255)
        {
            r = Math.Min(255, (r * 255 + a / 2) / a);
            g = Math.Min(255, (g * 255 + a / 2) / a);
            b = Math.Min(255, (b * 255 + a / 2) / a);
        }
        rgba[0] = (byte)r; rgba[1] = (byte)g; rgba[2] = (byte)b; rgba[3] = (byte)a;
    }

    // ---- terrain -----------------------------------------------------------

    private void BuildBand(int band)
    {
        int y0 = band * BandRows, rows = Math.Min(BandRows, Size - y0);
        var accum = new float[Size * 4];
        for (int r = 0; r < rows; r++)
            ResampleRow(y0 + r, _band.AsSpan(r * Size, Size), accum);
        if (_options.Grid) DrawGrid(y0, rows);
        if (_options.Pois) DrawPois(y0, rows);
        _bandIndex = band;
    }

    /// <summary>The source pixels output pixel <paramref name="o"/> covers, with area weights that sum to 1.</summary>
    private (int First, int Count, float[] Weights) Taps(int o, double span, int available)
    {
        double a = o * _factor, b = Math.Min(span, (o + 1) * _factor);
        int first = Math.Min((int)Math.Floor(a), available - 1);
        int last = Math.Clamp((int)Math.Ceiling(b) - 1, first, available - 1);
        var w = new float[last - first + 1];
        double total = 0;
        for (int i = first; i <= last; i++)
        {
            double overlap = Math.Max(0, Math.Min(b, i + 1) - Math.Max(a, i));
            w[i - first] = (float)overlap;
            total += overlap;
        }
        if (total <= 0) { w[0] = 1; total = 1; }
        for (int i = 0; i < w.Length; i++) w[i] = (float)(w[i] / total);
        return (first, w.Length, w);
    }

    private void ResampleRow(int oy, Span<uint> output, float[] accum)
    {
        if (_factor == 1)
        {
            GetSourceRow(oy)[..Size].CopyTo(output);
            return;
        }
        var (first, count, weights) = Taps(oy, _sourceSpan, (int)Math.Ceiling(_sourceSpan));
        Array.Clear(accum);
        for (int i = 0; i < count; i++)
        {
            var src = GetSourceRow(first + i);
            float wy = weights[i];
            for (int ox = 0; ox < Size; ox++)
            {
                var (cx, cn, cw) = _columns[ox];
                float a = 0, r = 0, g = 0, b = 0;
                for (int k = 0; k < cn; k++)
                {
                    uint p = src[cx + k];
                    float w = cw[k];
                    a += (p >> 24) * w; r += ((p >> 16) & 0xFF) * w; g += ((p >> 8) & 0xFF) * w; b += (p & 0xFF) * w;
                }
                int j = ox * 4;
                accum[j] += a * wy; accum[j + 1] += r * wy; accum[j + 2] += g * wy; accum[j + 3] += b * wy;
            }
        }
        for (int ox = 0; ox < Size; ox++)
        {
            int j = ox * 4;
            output[ox] = (uint)(accum[j] + 0.5f) << 24 | (uint)(accum[j + 1] + 0.5f) << 16 | (uint)(accum[j + 2] + 0.5f) << 8 | (uint)(accum[j + 3] + 0.5f);
        }
    }

    /// <summary>A row of rendered source pixels. Keeps the last two strips of tiles, as neighbouring rows can straddle one.</summary>
    private ReadOnlySpan<uint> GetSourceRow(int sy)
    {
        int ty = sy / MapRenderer.TileSize;
        var strip = _strips[0]?.Ty == ty ? _strips[0] : _strips[1]?.Ty == ty ? _strips[1] : null;
        if (strip is null)
        {
            var pixels = _strips[1]?.Pixels ?? new uint[_sourceWidth * MapRenderer.TileSize];
            strip = RenderStrip(ty, pixels);
            _strips[1] = _strips[0];
            _strips[0] = strip;
        }
        return strip.Pixels.AsSpan((sy - ty * MapRenderer.TileSize) * _sourceWidth, _sourceWidth);
    }

    private Strip RenderStrip(int ty, uint[] pixels)
    {
        Parallel.For(0, _renderer.TilesAcross(_level), () => new uint[MapRenderer.TileSize * MapRenderer.TileSize], (tx, _, tile) =>
        {
            _renderer.RenderTile(_level, tx, ty, _options.Layers, tile);
            for (int py = 0; py < MapRenderer.TileSize; py++)
                tile.AsSpan(py * MapRenderer.TileSize, MapRenderer.TileSize)
                    .CopyTo(pixels.AsSpan(py * _sourceWidth + tx * MapRenderer.TileSize, MapRenderer.TileSize));
            return tile;
        }, _ => { });
        return new Strip(ty, pixels);
    }

    // ---- world grid --------------------------------------------------------

    private const uint WorldGridLine = 0x78787878;   // white at alpha 120, premultiplied
    private const uint WorldGridShadow = 0x37000000; // black at alpha 55

    private void DrawGrid(int y0, int rows)
    {
        Array.Clear(_overlay, 0, Size * rows);
        DrawLines(1, WorldGridShadow);
        DrawLines(0, WorldGridLine);
        CompositeOverlay(rows);

        void DrawLines(int offset, uint colour)
        {
            int size = _world.Size;
            // Floor the scaled position, keeping grid lines on the far edges inside the picture.
            int Pixel(int metres) => Math.Min((int)((long)metres * Size / size), Size - 1);

            for (int g = 0; g <= size; g += TownGenerator.Tile)
            {
                // Count from the south-west corner. Picture rows start at the north edge.
                int x = Pixel(g) + offset, y = Pixel(size - g) + offset;
                if (x < Size)
                    for (int r = 0; r < rows; r++)
                    {
                        int i = r * Size + x;
                        _overlay[i] = Over(colour, _overlay[i]);
                    }

                if (y >= y0 && y < y0 + rows)
                {
                    var row = _overlay.AsSpan((y - y0) * Size, Size);
                    for (int column = 0; column < row.Length; column++)
                        row[column] = Over(colour, row[column]);
                }
            }
        }
    }

    // ---- POIs --------------------------------------------------------------

    /// <summary>The footprints to outline in picture pixels, in the order the map view draws them: street tiles, POIs, traders.</summary>
    private void CollectPois()
    {
        int size = _world.Size, half = size / 2;
        double k = (double)Size / size;
        var all = _world.ShownPrefabs.ToArray();
        PoiBox Box(PrefabInstance p, PoiKind kind)
        {
            var (sx, sz) = _prefabLibrary.Find(p.Name)?.Footprint(p.Rotation) ?? (8, 8);
            double u = p.Position.X + half, v = size - (p.Position.Z + half + sz);
            return new PoiBox(Floor(u * k), Floor(v * k), Floor((u + sx) * k), Floor((v + sz) * k), kind);
        }
        foreach (var p in all)
            if (p.Name.StartsWith("rwg_tile_", StringComparison.Ordinal)) _pois.Add(Box(p, PoiKind.Street));
        var traders = new List<PoiBox>();
        foreach (var p in all)
        {
            if (p.Name.StartsWith("rwg_tile_", StringComparison.Ordinal) || _tunnels.Owns(p)) continue;
            var info = _prefabLibrary.Find(p.Name);
            if (info?.IsPart == true)
            {
                // Parts are small props: outlined only when big enough to tell apart.
                if (k >= 0.5) _pois.Add(Box(p, PoiKind.Part));
            }
            else if (info?.IsTrader == true) traders.Add(Box(p, PoiKind.Trader));
            else _pois.Add(Box(p, PoiKind.Poi));
        }
        _pois.AddRange(traders);
    }

    private static int Floor(double v) => (int)Math.Floor(Math.Clamp(v, -1e6, 1e6));

    private static readonly uint Prefab = PoiColours.Premultiply(PoiColours.Prefab);
    private static readonly uint PrefabTint = PoiColours.Premultiply(PoiColours.PrefabTint);
    private static readonly uint Part = PoiColours.Premultiply(PoiColours.Part);
    private static readonly uint StreetTile = PoiColours.Premultiply(PoiColours.StreetTile);
    private static readonly uint StreetTileTint = PoiColours.Premultiply(PoiColours.StreetTileTint);
    private static readonly uint Trader = PoiColours.Premultiply(PoiColours.Trader);
    private static readonly uint TraderTint = PoiColours.Premultiply(PoiColours.TraderTint);
    private static readonly uint Halo = PoiColours.Premultiply(PoiColours.Halo);

    /// <summary>Draws the outlines into a transparent layer (later ones replace earlier, as in the map view), then lays it over the band.</summary>
    private void DrawPois(int y0, int rows)
    {
        Array.Clear(_overlay, 0, Size * rows);
        foreach (var p in _pois)
        {
            // Everything drawn reaches at most 3 px past its box.
            if (p.Y1 + 4 < y0 || p.Y0 - 4 > y0 + rows) continue;
            switch (p.Kind)
            {
                case PoiKind.Street:
                    Fill(y0, rows, p, StreetTileTint);
                    Outline(y0, rows, p, StreetTile, Halo);
                    break;
                case PoiKind.Part:
                    Outline(y0, rows, p, Part, null);
                    break;
                case PoiKind.Poi:
                    Fill(y0, rows, p, PrefabTint);
                    Outline(y0, rows, p, Prefab, Halo);
                    break;
                default:
                    Fill(y0, rows, p, TraderTint);
                    Outline(y0, rows, p, Trader, Halo);
                    if (p.X1 - p.X0 > 8 && p.Y1 - p.Y0 > 8)
                        Outline(y0, rows, p with { X0 = p.X0 + 1, Y0 = p.Y0 + 1, X1 = p.X1 - 1, Y1 = p.Y1 - 1 }, Trader, null);
                    else // keep them findable when small
                        Outline(y0, rows, p with { X0 = p.X0 - 3, Y0 = p.Y0 - 3, X1 = p.X1 + 3, Y1 = p.Y1 + 3 }, Trader, Halo);
                    break;
            }
        }
        foreach (var tunnel in _tunnels.Outlines) DrawTunnel(y0, rows, tunnel);
        CompositeOverlay(rows);
    }

    private static readonly uint TunnelLine = PoiColours.Premultiply(TunnelLook.Line);
    private static readonly uint TunnelBarHalo = PoiColours.Premultiply(TunnelLook.BarHaloColour);

    /// <summary>The same marks as on the map view, one picture pixel for each of its DIPs.</summary>
    private void DrawTunnel(int y0, int rows, TunnelOutline tunnel)
    {
        double k = (double)Size / _world.Size;
        const int reach = 8; // Wider than the halo and the shortest bar.
        if ((_world.Size - tunnel.Bounds.Z0) * k + reach < y0 || (_world.Size - tunnel.Bounds.Z1) * k - reach > y0 + rows) return;
        Vector2 Pixel(Vector2 p) => new((float)(p.X * k), (float)((_world.Size - p.Y) * k));
        var bars = new[] { tunnel.StartPortal, tunnel.EndPortal }.Select(b => TunnelLook.Bar(Pixel(b.From), Pixel(b.To))).ToArray();
        var edges = new[] { tunnel.Left, tunnel.Right }.Select(e => e.Select(Pixel).ToArray()).ToArray();
        FillShape(y0, rows, [.. edges[0], .. edges[1].Reverse()], PoiColours.Premultiply(TunnelLook.Road(tunnel.Tunnel.Surface)));
        foreach (var edge in edges) Stroke(y0, rows, edge, TunnelLook.EdgeWidth, TunnelLine, dashed: true);
        foreach (var (from, to) in bars) Stroke(y0, rows, [from, to], TunnelLook.BarHalo, TunnelBarHalo);
        foreach (var (from, to) in bars) Stroke(y0, rows, [from, to], TunnelLook.BarWidth, TunnelLine);
    }

    /// <summary>Lays a colour over the pixels whose middle is inside a closed shape.</summary>
    private void FillShape(int bandY, int rows, Vector2[] corners, uint colour)
    {
        int top = Math.Max(bandY, (int)MathF.Floor(corners.Min(c => c.Y))), bottom = Math.Min(bandY + rows - 1, (int)MathF.Ceiling(corners.Max(c => c.Y)));
        var crossings = new List<float>();
        for (int y = top; y <= bottom; y++)
        {
            float middle = y + 0.5f;
            crossings.Clear();
            for (int i = 0; i < corners.Length; i++)
            {
                var (a, b) = (corners[i], corners[(i + 1) % corners.Length]);
                if (a.Y > middle != b.Y > middle) crossings.Add(a.X + (b.X - a.X) * (middle - a.Y) / (b.Y - a.Y));
            }
            crossings.Sort();
            for (int i = 0; i + 1 < crossings.Count; i += 2)
                for (int x = Math.Max(0, (int)MathF.Ceiling(crossings[i] - 0.5f)); x < Size && x + 0.5f < crossings[i + 1]; x++)
                {
                    ref uint pixel = ref _overlay[(y - bandY) * Size + x];
                    pixel = Over(colour, pixel);
                }
        }
    }

    /// <summary>Draws a line of a width in picture pixels, in short pieces so that a slanted one stays cheap.</summary>
    private void Stroke(int bandY, int rows, Vector2[] line, double width, uint colour, bool dashed = false)
    {
        const double piece = 16, period = TunnelLook.DashLength + TunnelLook.GapLength;
        double along = 0;
        for (int i = 1; i < line.Length; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            double length = Vector2.Distance(a, b);
            for (double at = 0; at < length;)
            {
                double phase = (along + at) % period;
                bool drawn = !dashed || phase < TunnelLook.DashLength;
                double next = Math.Min(length, at + (!dashed ? piece : Math.Max(0.01, (drawn ? TunnelLook.DashLength : period) - phase)));
                if (drawn) Piece(Vector2.Lerp(a, b, (float)(at / length)), Vector2.Lerp(a, b, (float)(next / length)));
                at = next;
            }
            along += length;
        }

        void Piece(Vector2 a, Vector2 b)
        {
            float half = (float)width / 2;
            var way = b - a;
            float lengthSq = way.LengthSquared();
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, b.X) - half)), x1 = Math.Min(Size - 1, (int)MathF.Ceiling(MathF.Max(a.X, b.X) + half));
            int top = Math.Max(bandY, (int)MathF.Floor(MathF.Min(a.Y, b.Y) - half)), bottom = Math.Min(bandY + rows - 1, (int)MathF.Ceiling(MathF.Max(a.Y, b.Y) + half));
            for (int y = top; y <= bottom; y++)
                for (int x = x0; x <= x1; x++)
                {
                    var centre = new Vector2(x + 0.5f, y + 0.5f);
                    // Flat ends, so that a dash is as long as on the map view.
                    float t = lengthSq > 0 ? Vector2.Dot(centre - a, way) / lengthSq : 0;
                    // A pixel between two pieces belongs to one of them, or a faded colour would lie on it twice.
                    if (t is < 0 or >= 1 || Vector2.DistanceSquared(centre, a + way * t) > half * half) continue;
                    ref uint pixel = ref _overlay[(y - bandY) * Size + x];
                    pixel = Over(colour, pixel);
                }
        }
    }

    private void CompositeOverlay(int rows)
    {
        for (int r = 0; r < rows; r++)
        {
            var dst = _band.AsSpan(r * Size, Size);
            var over = _overlay.AsSpan(r * Size, Size);
            for (int x = 0; x < Size; x++)
                if (over[x] != 0) dst[x] = Over(over[x], dst[x]);
        }
    }

    /// <summary>Premultiplied source-over.</summary>
    private static uint Over(uint s, uint d)
    {
        uint inv = 255 - (s >> 24);
        uint a = (s >> 24) + (d >> 24) * inv / 255;
        uint r = ((s >> 16) & 0xFF) + ((d >> 16) & 0xFF) * inv / 255;
        uint g = ((s >> 8) & 0xFF) + ((d >> 8) & 0xFF) * inv / 255;
        uint b = (s & 0xFF) + (d & 0xFF) * inv / 255;
        return Math.Min(a, 255u) << 24 | Math.Min(r, 255u) << 16 | Math.Min(g, 255u) << 8 | Math.Min(b, 255u);
    }

    // The same shapes the map view's OverlayRaster draws, in picture pixels.

    private void Fill(int bandY, int rows, PoiBox p, uint colour)
    {
        if (p.X1 - p.X0 < 3 || p.Y1 - p.Y0 < 3) return;
        FillClipped(bandY, rows, p.X0, p.Y0, p.X1, p.Y1, colour);
    }

    private void Outline(int bandY, int rows, PoiBox p, uint colour, uint? halo)
    {
        int x0 = p.X0, y0 = p.Y0, x1 = p.X1, y1 = p.Y1;
        if (halo is { } h)
        {
            if (x1 - x0 >= 4 && y1 - y0 >= 4)
            {
                Ring(bandY, rows, x0 - 1, y0 - 1, x1 + 1, y1 + 1, h);
                Ring(bandY, rows, x0 + 1, y0 + 1, x1 - 1, y1 - 1, h);
            }
            else FillClipped(bandY, rows, x0 - 1, y0 - 1, x0 + 3, y0 + 3, h);
        }
        if (x1 - x0 < 2 || y1 - y0 < 2)
        {
            FillClipped(bandY, rows, x0, y0, x0 + 2, y0 + 2, colour);
            return;
        }
        Ring(bandY, rows, x0, y0, x1, y1, colour);
    }

    private void Ring(int bandY, int rows, int x0, int y0, int x1, int y1, uint colour)
    {
        FillClipped(bandY, rows, x0, y0, x1, y0 + 1, colour);
        FillClipped(bandY, rows, x0, y1 - 1, x1, y1, colour);
        FillClipped(bandY, rows, x0, y0, x0 + 1, y1, colour);
        FillClipped(bandY, rows, x1 - 1, y0, x1, y1, colour);
    }

    private void FillClipped(int bandY, int rows, int x0, int y0, int x1, int y1, uint colour)
    {
        x0 = Math.Max(x0, 0); x1 = Math.Min(x1, Size);
        y0 = Math.Max(y0, bandY); y1 = Math.Min(y1, bandY + rows);
        if (x0 >= x1 || y0 >= y1) return;
        for (int y = y0; y < y1; y++)
            _overlay.AsSpan((y - bandY) * Size + x0, x1 - x0).Fill(colour);
    }
}
