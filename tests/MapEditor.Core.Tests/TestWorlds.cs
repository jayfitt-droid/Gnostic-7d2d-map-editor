using MapEditor.Core.Model;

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
}
