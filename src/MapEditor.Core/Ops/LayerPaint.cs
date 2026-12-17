using MapEditor.Core.Edit;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>Round brushes for the coarse painted layers: biomes (W/8) and radiation (W/32).</summary>
public static class LayerPaint
{
    /// <summary>The value RWG writes into radiation.png's red channel for a radiation zone.</summary>
    public const byte RadiationOn = 255;

    /// <summary>Default biome when a world has no biome layer yet (pine forest).</summary>
    public const uint DefaultBiome = 0x004000;

    private static readonly TerrainGradientNoise BiomeEdgeNoise = new(634);

    /// <summary>
    /// Paints biome colour <paramref name="rgb"/> (a biomes.xml biomemapcolor) over the cells whose centres lie
    /// under <paramref name="tip"/> centred on (cx, cz). Returns the changed area in metres.
    /// </summary>
    /// <remarks>Blend and jitter are fractions of the radius. Use the same blend seed for every dab in a stroke.</remarks>
    public static GridRect PaintBiome(World world, float cx, float cz, BrushTip tip, uint rgb, EditSession session,
        float blend = 0, int seed = 0, float jitter = 0)
    {
        if (CantPaintBiome(world, rgb) is not null) return GridRect.Empty;
        world.Biomes ??= NewBiomeLayer(world.Size);
        var layer = world.Biomes;
        int index = layer.Palette.IndexOf(rgb);
        if (index < 0)
        {
            world.ChangeBiomePalette(layer, palette => palette.Add(rgb));
            index = layer.Palette.Count - 1;
        }
        int scale = Math.Max(1, world.Size / layer.Indices.Width);
        return PaintTip(layer.Indices, scale, cx, cz, tip, (byte)index, session, Math.Clamp(blend, 0, 1), seed,
            Math.Clamp(jitter, 0, 1));
    }

    /// <summary>
    /// Why biome colour <paramref name="rgb"/> can't be painted, or null if it can. A biome map with more than 255
    /// colours is kept only as its original image: painting would replace the whole map, so it is refused.
    /// </summary>
    public static string? CantPaintBiome(World world, uint rgb)
    {
        if (world.Biomes is null && world.PassthroughImages.ContainsKey(IO.WorldFiles.Biomes))
            return "This world's biome map has more than 255 colours or a size that doesn't fit the world, so it is kept as it was and can't be painted.";
        if (world.Biomes is { } layer && layer.Palette.Count >= 256 && !layer.Palette.Contains(rgb))
            return "The biome map already uses 256 colours; paint with one of the biomes already on it.";
        return null;
    }

    /// <summary>Adds (or with <paramref name="erase"/>, removes) radiation under the brush tip.</summary>
    public static GridRect PaintRadiation(World world, float cx, float cz, BrushTip tip, bool erase, EditSession session)
    {
        if (CantPaintRadiation(world) is not null) return GridRect.Empty;
        world.Radiation ??= new Grid<byte>(Math.Max(1, world.Size / 32), Math.Max(1, world.Size / 32));
        int scale = Math.Max(1, world.Size / world.Radiation.Width);
        return PaintTip(world.Radiation, scale, cx, cz, tip, erase ? (byte)0 : RadiationOn, session);
    }

    /// <summary>
    /// Why radiation can't be painted, or null if it can. A radiation map whose size doesn't fit the world is kept only
    /// as its original image: painting would start a new map and drop it (#16).
    /// </summary>
    public static string? CantPaintRadiation(World world) =>
        world.Radiation is null && world.PassthroughImages.ContainsKey(IO.WorldFiles.Radiation)
            ? "This world's radiation map has a size that doesn't fit the world, so it is kept as it was and can't be painted."
            : null;

    public static IndexedLayer NewBiomeLayer(int worldSize) =>
        new(new Grid<byte>(Math.Max(1, worldSize / 8), Math.Max(1, worldSize / 8)), [DefaultBiome]);

    private static GridRect PaintTip(Grid<byte> grid, int scale, float cx, float cz, BrushTip tip, byte value,
        EditSession session, float blend = 0, int seed = 0, float jitter = 0)
    {
        // Brushes smaller than a cell still paint the cell under the cursor. A brush under one cell in radius is
        // too small to show a mixed or wavy edge.
        float radius = tip.Radius / scale;
        bool blended = blend > 0 && radius >= 1;
        bool jittered = jitter > 0 && radius >= 1;
        // Use broad bends with smaller waves, as in generated height-band biomes. Broaden them for larger tips
        // and limit their amplitude so the edge does not fold back and leave holes around the solid core.
        float noiseScale = Math.Max(128, 2.5f * tip.Radius);
        float wander = jittered ? 0.58f * jitter : 0;
        float outerEdge = 1 + wander;
        float gx = cx / scale, gz = cz / scale;
        // Floor, not a cast: a cursor just west or south of the map is outside it, not in cell 0 (#22).
        int cxCell = (int)MathF.Floor(gx), czCell = (int)MathF.Floor(gz);
        var cellTip = tip with { Radius = Math.Max(radius, 0.5f) };
        var boundsTip = cellTip with { Radius = cellTip.Radius * outerEdge };
        var rect = boundsTip.Bounds(gx, gz).Clamp(grid.Width, grid.Height);
        if (rect.IsEmpty) return GridRect.Empty;

        bool touched = false;
        for (int z = rect.Z0; z < rect.Z1; z++)
        {
            float dz = z + 0.5f - gz;
            var row = grid.Row(z);
            for (int x = rect.X0; x < rect.X1; x++)
            {
                if (row[x] == value) continue;
                float distance = cellTip.Distance(x + 0.5f - gx, dz);
                // Keep the cursor cell solid even at maximum jitter and blend.
                if (!jittered || x != cxCell || z != czCell)
                {
                    if (distance > outerEdge) continue;
                    float edge = 1;
                    if (jittered && distance > 1 - wander - (blended ? blend : 0))
                    {
                        float nx = (x + 0.5f) * scale / noiseScale;
                        float nz = (z + 0.5f) * scale / noiseScale;
                        edge += wander * Math.Clamp(BiomeEdgeNoise.Fbm(nx, nz, octaves: 2), -1, 1);
                    }
                    if (distance > edge) continue;

                    // Anchor the patches to biome cells, so revisiting a cell at the same chance cannot fill it in.
                    float innerEdge = edge - blend;
                    if (blended && distance > innerEdge)
                    {
                        float chance = TerrainBrush.Falloff((distance - innerEdge) / blend);
                        if (chance <= BiomeBlend.PatchValue(x, z, seed)) continue;
                    }
                }
                if (!touched)
                {
                    session.Touch(grid, rect, scale);
                    touched = true;
                }
                row[x] = value;
            }
        }
        if (!blended && !touched && grid.Contains(cxCell, czCell) && grid[cxCell, czCell] != value)
        {
            session.Touch(grid, rect, scale);
            grid[cxCell, czCell] = value;
            touched = true;
        }
        return touched ? rect.Scale(scale) : GridRect.Empty;
    }
}
