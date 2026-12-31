using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Rendering;

[Flags]
public enum MapLayers
{
    None = 0,
    Hillshade = 1,
    Biomes = 2,
    Water = 4,
    Roads = 8,
    Radiation = 16,
    All = Hillshade | Biomes | Water | Roads | Radiation,
}

/// <summary>
/// Renders the raster layers of a <see cref="World"/> into square tiles of a mip pyramid, north-up,
/// as premultiplied BGRA32 (alpha is 0 outside the world). Level 0 is one world metre per pixel;
/// each level up halves the resolution. Safe to call from several threads at once.
/// </summary>
public sealed class MapRenderer
{
    public const int TileSize = 256;

    private readonly World _world;
    private readonly BiomeTable _biomeTable;
    private readonly WorldSnapshot? _snapshot;
    private readonly int _metresPerCell;
    // Palette and display colours swapped in together, so a worker never pairs a new palette with old colours.
    private sealed record BiomeColours(ReadOnlyMemory<uint> Palette, uint[] Display);
    private volatile BiomeColours _biomeDisplay = new(ReadOnlyMemory<uint>.Empty, []);

    // Muted display colours by biome name; biomes.png's own colours are id codes, not meant for viewing.
    private static readonly Dictionary<string, uint> DisplayColours = new(StringComparer.OrdinalIgnoreCase)
    {
        ["pine_forest"] = 0x4F7A3A,
        ["burnt_forest"] = 0x5E5048,
        ["desert"] = 0xD6C08A,
        ["snow"] = 0xE6ECF0,
        ["wasteland"] = 0x8C806A,
        ["underwater"] = 0x2F5C8A,
    };

    public MapRenderer(World world, BiomeTable biomeTable) : this(world, biomeTable, 1) { }

    internal MapRenderer(World world, BiomeTable biomeTable, int metresPerCell)
    {
        _world = world;
        _biomeTable = biomeTable;
        _metresPerCell = metresPerCell;
        Levels = LevelCount(world.Size);
    }

    internal MapRenderer(WorldSnapshot snapshot, BiomeTable biomeTable) : this(snapshot.World, biomeTable) =>
        _snapshot = snapshot;

    /// <summary>The biome colour shown by the map before terrain shading.</summary>
    public static uint BiomeDisplayColor(BiomeDefinition biome) =>
        DisplayColours.GetValueOrDefault(biome.Name, biome.Color);

    /// <summary>
    /// Display colours for the biome palette, rebuilt whenever the palette differs: painting adds colours, and undo
    /// can remove them or the whole layer.
    /// </summary>
    private uint[] BiomeDisplay(IndexedLayer biomes)
    {
        var cached = _biomeDisplay;
        var palette = _world.ShownBiomePalette(biomes);
        if (palette.Equals(cached.Palette)) return cached.Display;
        var display = new uint[palette.Length];
        for (int i = 0; i < display.Length; i++)
        {
            uint rgb = palette.Span[i];
            display[i] = _biomeTable.FindByColor(rgb) is { } def ? BiomeDisplayColor(def) : rgb;
        }
        _biomeDisplay = new BiomeColours(palette, display);
        return display;
    }

    public World World => _world;

    /// <summary>Number of mip levels; the top level fits the whole world in one tile.</summary>
    public int Levels { get; }

    public static int LevelCount(int worldSize)
    {
        int levels = 1;
        while ((TileSize << (levels - 1)) < worldSize) levels++;
        return levels;
    }

    /// <summary>World metres covered by one pixel at <paramref name="level"/>.</summary>
    public static int MetresPerPixel(int level) => 1 << level;

    public int TilesAcross(int level) => (_world.Size + (TileSize << level) - 1) / (TileSize << level);

    /// <summary>Renders the top tile and returns the edge length of the part inside the world.</summary>
    public uint[] RenderOverview(MapLayers layers, out int used)
    {
        int top = Levels - 1;
        int step = MetresPerPixel(top);
        used = (_world.Size + step - 1) / step;
        var buffer = new uint[TileSize * TileSize];
        RenderTile(top, 0, 0, layers, buffer);
        return buffer;
    }

    /// <summary>
    /// Renders tile (<paramref name="tx"/>, <paramref name="ty"/>) where ty counts down from the north edge.
    /// </summary>
    public void RenderTile(int level, int tx, int ty, MapLayers layers, Span<uint> bgra,
        MountainRange.HeightPatch? heightPreview = null)
    {
        if (bgra.Length < TileSize * TileSize) throw new ArgumentException("Tile buffer too small.", nameof(bgra));
        int size = _world.Size;
        int step = 1 << level;
        var height = _world.Height;
        var biomeLayer = (layers & MapLayers.Biomes) != 0 ? _world.Biomes : null;
        bool biomes = biomeLayer is not null;
        var biomeDisplay = biomeLayer is null ? [] : BiomeDisplay(biomeLayer);
        int biomeScale = biomeLayer is null ? 1 : Math.Max(1, size / biomeLayer.Indices.Width);
        bool shade = (layers & MapLayers.Hillshade) != 0;
        var water = (layers & MapLayers.Water) != 0 ? _world.Water : null;
        var roads = (layers & MapLayers.Roads) != 0 ? _world.Roads : null;
        var radiation = (layers & MapLayers.Radiation) != 0 ? _world.Radiation : null;
        int radiationScale = radiation is null ? 1 : Math.Max(1, size / radiation.Width);
        var frozenHeight = _snapshot?.Find(height);
        var frozenBiomes = biomeLayer is null ? null : _snapshot?.Find(biomeLayer.Indices);
        var frozenWater = water is null ? null : _snapshot?.Find(water);
        var frozenRoads = roads is null ? null : _snapshot?.Find(roads);
        var frozenRadiation = radiation is null ? null : _snapshot?.Find(radiation);
        Span<byte> roadSamples = frozenRoads is null ? [] : stackalloc byte[Math.Min(step, size)];

        for (int py = 0; py < TileSize; py++)
        {
            int v = (ty * TileSize + py) * step;
            var row = bgra.Slice(py * TileSize, TileSize);
            if (v >= size) { row.Clear(); continue; }
            int z = size - 1 - v;

            for (int px = 0; px < TileSize; px++)
            {
                int x = (tx * TileSize + px) * step;
                if (x >= size) { row[px] = 0; continue; }

                ushort raw = ReadHeight(height, frozenHeight, heightPreview, x, z);
                float h = raw / 257f;
                byte surface = water is null ? (byte)0 : ReadCell(water, frozenWater, x, z);
                bool wet = surface > 0 && h <= surface + 0.5f;
                // A colour painted while this tile renders may not be in biomeDisplay yet; the tile is redrawn after the edit.
                int bi = biomes && !wet ? ReadCell(biomeLayer!.Indices, frozenBiomes, x / biomeScale, z / biomeScale) : 0;
                uint rgb = wet ? CoastColours.AtWaterDepth(surface - h)
                    : biomes && bi < biomeDisplay.Length ? biomeDisplay[bi] : ElevationGrey(h);
                float r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;

                if (!wet && (shade || heightPreview is not null && raw != height[x, z]))
                {
                    float light = Hillshade(height, frozenHeight, heightPreview, x, z, step, size);
                    r *= light; g *= light; b *= light;
                }

                if (roads is not null && RoadAt(roads, frozenRoads, heightPreview, roadSamples, x, z, step, size) is var road and not RoadType.None)
                {
                    Blend(ref r, ref g, ref b, RoadColour(road), 0.9f);
                }

                if (radiation is not null && ReadCell(radiation, frozenRadiation, x / radiationScale, z / radiationScale) > 0)
                    Blend(ref r, ref g, ref b, 0xD02020, 0.45f);

                row[px] = 0xFF000000u | (uint)Math.Min(255f, r) << 16 | (uint)Math.Min(255f, g) << 8 | (uint)Math.Min(255f, b);
            }
        }
    }

    /// <summary>The colour the map gives a road, as RGB.</summary>
    internal static uint RoadColour(RoadType road) => road switch
    {
        RoadType.Asphalt => 0x3C3C40u,
        RoadType.Gravel => 0xB49A6Au,
        _ => 0x3A78B8u,
    };

    private static T ReadCell<T>(Grid<T> grid, FrozenGrid<T>? frozen, int x, int z) where T : unmanaged =>
        frozen is null ? grid[x, z] : frozen.ReadCell(x, z);

    private static ushort ReadHeight(Grid<ushort> height, FrozenGrid<ushort>? frozen,
        MountainRange.HeightPatch? preview, int x, int z) =>
        preview is null ? ReadCell(height, frozen, x, z) : preview.ReadHeight(height, x, z);

    /// <summary>Lambert shading lit from the north-west, returning a brightness multiplier around 1.</summary>
    private float Hillshade(Grid<ushort> height, FrozenGrid<ushort>? frozen, MountainRange.HeightPatch? preview,
        int x, int z, int step, int size)
    {
        int x0 = Math.Max(x - step, 0), x1 = Math.Min(x + step, size - 1);
        int z0 = Math.Max(z - step, 0), z1 = Math.Min(z + step, size - 1);
        const float exaggeration = 2f;
        float dx = (ReadHeight(height, frozen, preview, x1, z) - ReadHeight(height, frozen, preview, x0, z))
            / 257f / Math.Max(1, (x1 - x0) * _metresPerCell) * exaggeration;
        float dz = (ReadHeight(height, frozen, preview, x, z1) - ReadHeight(height, frozen, preview, x, z0))
            / 257f / Math.Max(1, (z1 - z0) * _metresPerCell) * exaggeration;
        // Surface normal (-dx, -dz, 1); light from the north-west at 45 degrees.
        const float lx = -0.5f, lz = 0.5f, ly = 0.70710678f;
        float dot = (-dx * lx - dz * lz + ly) / MathF.Sqrt(dx * dx + dz * dz + 1f);
        return 0.35f + 0.9f * Math.Max(0f, dot);
    }

    /// <summary>Road under a pixel; at coarse levels any road in the pixel's block counts, so roads stay visible.</summary>
    private static RoadType RoadAt(Grid<byte> roads, FrozenGrid<byte>? frozen, MountainRange.HeightPatch? preview, Span<byte> samples,
        int x, int z, int step, int size)
    {
        if (step == 1) return preview?.HidesRoad(x, z) == true ? RoadType.None : (RoadType)ReadCell(roads, frozen, x, z);
        int zEnd = Math.Max(z - step + 1, 0);
        int xEnd = Math.Min(x + step, size);
        var best = RoadType.None;
        for (int zz = z; zz >= zEnd; zz--)
        {
            var row = frozen is null ? roads.Row(zz)[x..xEnd] : samples[..(xEnd - x)];
            frozen?.CopyRowSegment(x, zz, row);
            int i = row.IndexOfAnyExcept((byte)0);
            if (preview?.HidesRoads == true)
                while (i >= 0 && i < row.Length && (row[i] == 0 || preview.HidesRoad(x + i, zz))) i++;
            if (i < 0 || i >= row.Length) continue;
            var found = (RoadType)row[i];
            if (found == RoadType.Asphalt) return found;
            if (best == RoadType.None) best = found;
        }
        return best;
    }

    private static uint ElevationGrey(float metres)
    {
        uint g = (uint)Math.Clamp(70 + metres * 0.7f, 0, 255);
        return g << 16 | g << 8 | g;
    }

    private static void Blend(ref float r, ref float g, ref float b, uint rgb, float amount)
    {
        r += (((rgb >> 16) & 0xFF) - r) * amount;
        g += (((rgb >> 8) & 0xFF) - g) * amount;
        b += ((rgb & 0xFF) - b) * amount;
    }
}
