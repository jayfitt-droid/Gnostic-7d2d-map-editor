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
    /// <summary>The side length in metres of the map square for a missing prefab.</summary>
    public const int MissingPrefabSize = 8;

    public static string FormatGameCoordinates(int x, int z) =>
        $"{FormatEastWest(x)}, {FormatNorthSouth(z)}";

    internal static string FormatEastWest(int x) => FormatCoordinate(x, 'E', 'W');

    internal static string FormatNorthSouth(int z) => FormatCoordinate(z, 'N', 'S');

    private static string FormatCoordinate(int value, char positive, char negative) =>
        $"{Math.Abs((long)value)} {(value >= 0 ? positive : negative)}";

    /// <summary>Describes grid cell (<paramref name="x"/>, <paramref name="z"/>); null if outside the world.</summary>
    public static PointInfo? At(World world, int x, int z, BiomeTable biomes, PrefabLibrary prefabs, Ops.TunnelOwners? tunnels = null)
    {
        if (!world.Height.Contains(x, z)) return null;

        string? biome = ShownBiomeColourAt(world, x, z) is uint rgb
            ? biomes.FindByColor(rgb)?.Name ?? $"#{rgb:X6}"
            : null;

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
            PrefabAt(world, wx, wz, prefabs, tunnels: tunnels));
    }

    /// <summary>
    /// The biome tag ("forest", "burntforest", "desert"...) at the centre of <paramref name="prefab"/>'s footprint, or
    /// null if the world has no biome map or the colour there is not a known biome. A prefab missing from the game
    /// folder (<paramref name="info"/> null) counts as 1 m square.
    /// </summary>
    public static string? BiomeOf(World world, BiomeTable biomes, PrefabInstance prefab, PrefabInfo? info) =>
        BiomeAtPrefab(world, biomes, prefab, info) is { } def ? Ops.TownGenerator.BiomeTag(def.Name) : null;

    /// <summary>The known biome at the footprint centre, including its map colour.</summary>
    public static BiomeDefinition? BiomeAtPrefab(World world, BiomeTable biomes, PrefabInstance prefab, PrefabInfo? info)
    {
        var (sx, sz) = info?.Footprint(prefab.Rotation) ?? (1, 1);
        int x = Math.Clamp(world.WorldToGrid(prefab.Position.X) + sx / 2, 0, world.Size - 1);
        int z = Math.Clamp(world.WorldToGrid(prefab.Position.Z) + sz / 2, 0, world.Size - 1);
        return ShownBiomeColourAt(world, x, z) is uint rgb ? biomes.FindByColor(rgb) : null;
    }

    private static uint? ShownBiomeColourAt(World world, int x, int z)
    {
        if (world.Biomes is not { } layer) return null;
        var palette = world.ShownBiomePalette(layer).Span;
        int scale = Math.Max(1, world.Size / layer.Indices.Width);
        int index = layer.Indices[x / scale, z / scale];
        return index < palette.Length ? palette[index] : null;
    }

    /// <summary>
    /// The prefab whose footprint covers world point (wx, wz), preferring the smallest. The pieces of <paramref name="tunnels"/> are
    /// left out: a tunnel is one thing, and it can lie under a POI.
    /// </summary>
    public static PrefabInstance? PrefabAt(World world, int wx, int wz, PrefabLibrary prefabs, Func<PrefabInfo?, bool>? accept = null,
        bool includeGroupParts = false, Ops.TunnelOwners? tunnels = null)
    {
        PrefabInstance? best = null;
        long bestArea = long.MaxValue;
        // What the map shows, which is safe to read while a background edit runs.
        foreach (var p in world.ShownPrefabs)
        {
            var info = prefabs.Find(p.Name);
            if (accept is not null && !(includeGroupParts && p.Group is not null) && !accept(info)) continue;
            var (sx, sz) = info?.Footprint(p.Rotation) ?? p.Group?.Facts?.GetValueOrDefault(p.Name)?.Footprint(p.Rotation)
                ?? (MissingPrefabSize, MissingPrefabSize);
            if (wx < p.Position.X || wz < p.Position.Z || wx >= (long)p.Position.X + sx || wz >= (long)p.Position.Z + sz) continue;
            if (tunnels?.Owns(p) == true) continue;
            long area = (long)sx * sz;
            if (area < bestArea) { best = p; bestArea = area; }
        }
        return best;
    }
}
