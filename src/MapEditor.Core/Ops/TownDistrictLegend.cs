using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>The map's district legend for built and planned towns: one row per district, most tiles first.</summary>
public static class TownDistrictLegend
{
    public readonly record struct BuiltTile(PrefabInstance Prefab, GridRect Footprint, string DistrictName,
        (byte R, byte G, byte B) Colour);

    public static IReadOnlyList<BuiltTile> BuiltTiles(World world, PrefabLibrary library, RwgMixer mixer)
    {
        var districts = new Dictionary<string, DistrictType>(StringComparer.OrdinalIgnoreCase);
        foreach (var district in mixer.Districts.Values)
        {
            // TownGenerator uses PrefabName (including its trailing underscore) to pick the street tile.
            // Several districts can use the same tiles. Prefer the district that shares the tile's name.
            string word = district.PrefabName.TrimEnd('_');
            if (!districts.TryAdd(word, district) && word.Equals(district.Name, StringComparison.OrdinalIgnoreCase))
                districts[word] = district;
        }

        var tiles = new List<BuiltTile>();
        foreach (var prefab in world.ShownPrefabs)
        {
            var info = library.Find(prefab.Name);
            if (TownGroups.StreetTileFootprint(world, prefab, info) is not { IsEmpty: false } footprint) continue;
            // A tile the library doesn't know (an old or modded world) still names its district.
            string? word = info is not null ? info.District
                : prefab.Name.Split('_') is { Length: >= 4 } parts ? parts[2] : null;
            var district = word is not null ? districts.GetValueOrDefault(word) : null;
            tiles.Add(new BuiltTile(prefab, footprint, district?.Name ?? "other",
                district?.PreviewColour ?? ((byte)160, (byte)160, (byte)160)));
        }
        return tiles;
    }

    public static IReadOnlyList<(string Label, (byte R, byte G, byte B) Colour)> BuiltRows(IEnumerable<BuiltTile> tiles) =>
        Rows(tiles.Select(tile => (tile.DistrictName, tile.Colour)));

    public static IReadOnlyList<(string Label, TColour Colour)> Rows<TColour>(
        IEnumerable<(string Name, TColour Colour)> tiles) =>
        tiles.GroupBy(tile => tile.Name, StringComparer.Ordinal)
            .OrderByDescending(district => district.Count())
            .ThenBy(district => district.Key, StringComparer.Ordinal)
            .Select(district => (Label(district.Key), district.First().Colour))
            .ToArray();

    /// <summary>The planned tiles of each district, by the label of its legend row (#776).</summary>
    public static IReadOnlyDictionary<string, int> Counts(IEnumerable<string> tileDistricts) =>
        tileDistricts.GroupBy(name => name, StringComparer.Ordinal)
            .ToDictionary(district => Label(district.Key), district => district.Count(), StringComparer.Ordinal);

    private static string Label(string name)
    {
        var label = name.Replace('_', ' ');
        return char.ToUpperInvariant(label[0]) + label[1..];
    }
}
