using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Outskirts;

/// <summary>
/// The sizes and choices of an organic town (#699): a core of street tiles with outskirts of curving streets round it.
/// </summary>
public static class OrganicTown
{
    /// <summary>The name of the Town tool's entry for one. The game has no such township.</summary>
    public const string Name = "organic";

    /// <summary>The fewest street tiles each way of the box the Town tool needs: two for the core, and two on each side for the outskirts.</summary>
    public const int SmallestBox = 6;

    /// <summary>The share of the cells round the core that must be free for the outskirts.</summary>
    internal const float LeastLand = 0.6f;

    /// <summary>Whether a township can have outskirts: RWG gives it some, as it does all but the Old West towns and roadside stops.</summary>
    public static bool CanBe(TownshipType type) => type.OutskirtDistrict is not null && !type.IsRoadside;

    /// <summary>The even chance of a town planned with <paramref name="seed"/> to be organic.</summary>
    internal static bool Chosen(int seed) => (SeedHash.Mix(seed, 699) >> 12) % 2 == 0;

    /// <summary>A town's style of outskirts, by its seed.</summary>
    internal static OutskirtMethod StyleFor(int seed)
    {
        var styles = Enum.GetValues<OutskirtMethod>();
        return styles[(SeedHash.Mix(seed, 1500, 7) >> 8) % styles.Length];
    }

    /// <summary>The cells round the core, each way, that the outskirts take. The gateways stand on the nearest ones.</summary>
    internal const int Ring = 3;

    private const float CoreShare = 0.7f;

    /// <summary>The core of a town that would have <paramref name="size"/> street tiles, in tiles: about two in three of them.</summary>
    internal static (int Wide, int Deep) CoreFor(int size)
    {
        float tiles = size * CoreShare;
        int wide = Math.Clamp((int)MathF.Round(MathF.Sqrt(tiles)), 2, 6);
        return (wide, Math.Clamp((int)MathF.Round(tiles / wide), 2, 6));
    }

    /// <summary>The most POIs in the outskirts of a core of so many tiles, so that a village stays smaller than a city.</summary>
    internal static int MostPois(int coreTiles) => coreTiles * 14;

    /// <summary>The cells of a selection, counted from its south-west corner, that the core takes: the middle, about a third each way.</summary>
    internal static List<(int Cx, int Cz)> CoreIn(GridRect box)
    {
        int wide = (box.X1 - box.X0) / TownGenerator.Tile, deep = (box.Z1 - box.Z0) / TownGenerator.Tile;
        if (wide < SmallestBox || deep < SmallestBox) return [];
        static (int From, int To) Middle(int cells)
        {
            int margin = Math.Clamp((int)MathF.Round(cells / 3f), 2, 3);
            return (margin, cells - margin);
        }
        var (x0, x1) = Middle(wide);
        var (z0, z1) = Middle(deep);
        return [.. from z in Enumerable.Range(z0, z1 - z0) from x in Enumerable.Range(x0, x1 - x0) select (x, z)];
    }

    /// <summary>The game's township that an organic town drawn in a biome takes its districts and POI rules from.</summary>
    public static TownshipType? TownshipFor(RwgMixer mixer, string? biomeTag, int cells)
    {
        var types = mixer.BuildableTownships.Where(CanBe).ToList();
        var inBiome = types.Where(t => t.AllowsBiome(biomeTag)).ToList();
        if (inBiome.Count > 0) types = inBiome;
        int Miss(TownshipType t) => cells < t.Tiles.Min ? t.Tiles.Min - cells : Math.Max(0, cells - t.Tiles.Max);
        return types.OrderBy(Miss).FirstOrDefault();
    }

    /// <summary>The same for a box on the map: by the biome in its middle, and the size of the core it gets.</summary>
    public static TownshipType? TownshipIn(World world, BiomeTable biomes, RwgMixer mixer, GridRect box) =>
        TownshipFor(mixer, TownGenerator.BiomeTagAt(world, biomes, (box.X0 + box.X1) / 2, (box.Z0 + box.Z1) / 2), (int)(CoreIn(box).Count / CoreShare));

    /// <summary>The Town tool's entry, or null when the game's data has no township that can have outskirts.</summary>
    public static TownshipType? Entry(RwgMixer mixer) =>
        mixer.BuildableTownships.Any(CanBe) ? new TownshipType(Name, [], true, true, null, 0) : null;

    public static bool IsEntry(TownshipType type) => type.Name == Name;
}
