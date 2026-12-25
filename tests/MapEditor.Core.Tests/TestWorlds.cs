using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Builds square worlds for Core tests.</summary>
internal static class TestWorlds
{
    /// <summary>Creates a world at a uniform height using <see cref="World.MetresToHeight"/>, with optional empty water and road grids.</summary>
    public static World Flat(int size, float metres = 40, bool water = false, bool roads = false, string name = "T")
    {
        var world = Blank(size, name);
        Array.Fill(world.Height.Data, World.MetresToHeight(metres));
        if (water) world.Water = new Grid<byte>(size, size);
        if (roads) world.Roads = new Grid<byte>(size, size);
        return world;
    }

    /// <summary>Creates a world with zero heights and no other layers.</summary>
    public static World Blank(int size, string name = "T") =>
        new() { Name = name, Size = size, Height = new Grid<ushort>(size, size) };

    /// <summary>Adds placeholder level-file bytes for tests that save or export a world.</summary>
    public static void AddLevelFile(World world) => world.ExtraFiles[WorldFiles.Level] = [1, 2, 3];

    /// <summary>
    /// Creates main.ttw bytes with a real header, up to the chunk provider: 4 loads dtm.raw, 7 is a flat world.
    /// <paramref name="stateSize"/> empty bytes follow, then <paramref name="guid"/> unless it is null.
    /// </summary>
    public static byte[] Level(int format, int stateSize = 0, int provider = 4, string? guid = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
        string version = "V 3.0 (b1)")
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("ttw\0"u8);
        writer.Write(format);
        writer.Write(version);
        if (format > 14) writer.Write(new byte[16]); // Release type, major, minor, build
        writer.Write(new byte[12]); // Reserved, game mode, reserved
        writer.Write(62.88f); // Water level
        for (int i = 0; i < 3; i++) writer.Write(16); // Chunk size
        writer.Write(0); // Chunk count
        writer.Write(provider);
        writer.Write(new byte[stateSize]);
        if (guid is not null) writer.Write(guid);
        return stream.ToArray();
    }

    /// <summary>Creates flat land with an empty water grid, forest on the west and desert starting two thirds across.</summary>
    public static World FlatWithForestAndDesert(int size)
    {
        var world = Flat(size, water: true);
        int biomeSize = size / 4;
        world.Biomes = SplitBiomes(biomeSize, biomeSize * 2 / 3, [BiomeLayout.ForestColor, BiomeLayout.DesertColor]);
        return world;
    }

    /// <summary>Creates a square biome layer with palette index 1 from <paramref name="splitColumn"/> eastward.</summary>
    public static IndexedLayer SplitBiomes(int size, int splitColumn, List<uint> palette)
    {
        var indices = new Grid<byte>(size, size);
        for (int z = 0; z < size; z++)
            indices.Row(z)[splitColumn..].Fill(1);
        return new IndexedLayer(indices, palette);
    }
}
