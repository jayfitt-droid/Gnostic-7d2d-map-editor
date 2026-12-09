using MapEditor.Core.Edit;

namespace MapEditor.Core.Model;

internal static class WetGround
{
    internal static bool At(World world, int x, int z) =>
        world.Water?[x, z] is > 0 and var level && IsWet(world.Height[x, z], level);

    /// <summary>The street tile water check, sampling every 3 m from the rectangle's origin.</summary>
    internal static bool InTile(World world, GridRect rect)
    {
        if (world.Water is not { } water) return false;
        for (int z = rect.Z0; z < rect.Z1; z += 3)
            for (int x = rect.X0; x < rect.X1; x += 3)
                if (water[x, z] is > 0 and var level && IsWet(world.Height[x, z], level)) return true;
        return false;
    }

    // From 1 to 255 m, subtracting 0.5f from the height is exact. Below 1 m both forms pass for positive water levels.
    internal static bool IsWet(ushort height, byte level) => World.HeightToMetres(height) <= level + 0.5f;
}
