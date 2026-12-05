using MapEditor.Core.GameData;

namespace MapEditor.Core.Model;

/// <summary>What is at one point of the world, for the editor's cursor readout.</summary>
public sealed record PointInfo(
    int WorldX,
    int WorldZ,
    float HeightMetres,
    string? Biome,
    RoadType Road,
    int WaterSurface,
    bool Radiation,
    PrefabInstance? Prefab);

public static class WorldQuery
{
    public static string FormatGameCoordinates(int x, int z) =>
        $"{Math.Abs((long)x)} {(x >= 0 ? "E" : "W")}, {Math.Abs((long)z)} {(z >= 0 ? "N" : "S")}";

    /// <summary>Describes grid cell (<paramref name="x"/>, <paramref name="z"/>); null if outside the world.</summary>
    public static PointInfo? At(World world, int x, int z, BiomeTable biomes, PrefabLibrary prefabs)
    {
        if (!world.Height.Contains(x, z)) return null;

        string? biome = null;
        if (world.Biomes is { } b)
        {
            int s = Math.Max(1, world.Size / b.Indices.Width);
            uint rgb = b.Palette[b.Indices[x / s, z / s]];
            biome = biomes.FindByColor(rgb)?.Name ?? $"#{rgb:X6}";
        }

        bool radiation = false;
        if (world.Radiation is { } r)
        {
            int s = Math.Max(1, world.Size / r.Width);
            radiation = r[x / s, z / s] > 0;
        }

        int wx = world.GridToWorld(x), wz = world.GridToWorld(z);
        return new PointInfo(
            wx, wz,
            World.HeightToMetres(world.Height[x, z]),
            biome,
            world.Roads is { } roads ? (RoadType)roads[x, z] : RoadType.None,
            world.Water?[x, z] ?? 0,
            radiation,
            PrefabAt(world, wx, wz, prefabs));
    }

    /// <summary>
    /// The biome tag ("forest", "burntforest", "desert"...) at the centre of <paramref name="prefab"/>'s footprint, or
    /// null if the world has no biome map or the colour there is not a known biome. A prefab missing from the game
    /// folder (<paramref name="info"/> null) counts as 1 m square.
    /// </summary>
    public static string? BiomeOf(World world, BiomeTable biomes, PrefabInstance prefab, PrefabInfo? info)
    {
        var (sx, sz) = info?.Footprint(prefab.Rotation) ?? (1, 1);
        int x = world.WorldToGrid(prefab.Position.X) + sx / 2;
        int z = world.WorldToGrid(prefab.Position.Z) + sz / 2;
        return Ops.TownGenerator.BiomeTagAt(world, biomes, x, z);
    }

    /// <summary>The prefab whose footprint covers world point (wx, wz), preferring the smallest.</summary>
    public static PrefabInstance? PrefabAt(World world, int wx, int wz, PrefabLibrary prefabs, Func<PrefabInfo?, bool>? accept = null)
    {
        PrefabInstance? best = null;
        long bestArea = long.MaxValue;
        // What the map shows, which is safe to read while a background edit runs.
        foreach (var p in world.ShownPrefabs)
        {
            var info = prefabs.Find(p.Name);
            if (accept is not null && !accept(info)) continue;
            var (sx, sz) = info?.Footprint(p.Rotation) ?? (1, 1);
            if (wx < p.Position.X || wz < p.Position.Z || wx >= p.Position.X + sx || wz >= p.Position.Z + sz) continue;
            long area = (long)sx * sz;
            if (area < bestArea) { best = p; bestArea = area; }
        }
        return best;
    }
}
