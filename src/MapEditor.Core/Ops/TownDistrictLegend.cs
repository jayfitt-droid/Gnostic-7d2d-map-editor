using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
using DistrictColour = (byte R, byte G, byte B);

namespace MapEditor.Core.Ops;

/// <summary>The map's district legend for built and planned towns: one row per colour, most tiles first.</summary>
public static class TownDistrictLegend
{
    public readonly record struct BuiltTile(PrefabInstance Prefab, GridRect Footprint, string DistrictName,
        DistrictColour Colour);

    public readonly record struct Row(string Label, DistrictColour Colour, int Count);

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

    public static IReadOnlyList<Row> BuiltRows(IEnumerable<BuiltTile> tiles) =>
        Rows(tiles.Select(tile => (tile.DistrictName, tile.Colour)));

    public static IReadOnlyList<Row> MergeRows(IEnumerable<(string Name, DistrictColour Colour)> planned,
        IEnumerable<BuiltTile> built) => Rows(planned.Concat(built.Select(tile => (tile.DistrictName, tile.Colour))));

    public static IReadOnlyList<Row> Rows(IEnumerable<(string Name, DistrictColour Colour)> tiles) =>
        tiles.GroupBy(tile => tile.Colour)
            .Select(colour =>
            {
                var district = colour.GroupBy(tile => tile.Name, StringComparer.Ordinal)
                    .OrderBy(group => group.Key.Length)
                    .ThenByDescending(group => group.Count())
                    .ThenBy(group => group.Key, StringComparer.Ordinal)
                    .First();
                return new Row(Label(district.Key), colour.Key, colour.Count());
            })
            .OrderByDescending(row => row.Count)
            .ThenBy(row => row.Label, StringComparer.Ordinal)
            .ToArray();

    /// <summary>The Town tool's tile counts (#776), keyed by the displayed rows after merging by colour.</summary>
    public static IReadOnlyDictionary<Row, int> Counts(IEnumerable<Row> plan, IEnumerable<Row> displayed) =>
        displayed.Join(plan, row => row.Colour, row => row.Colour, (row, planned) => (row, planned.Count))
            .ToDictionary(pair => pair.row, pair => pair.Count);

    // The game's names that run words together, shown as words (#790).
    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["countrytown"] = "country town",
        ["countryresidential"] = "country residential",
        ["oldwest"] = "old west",
    };

    private static string Label(string name)
    {
        var label = Words.GetValueOrDefault(name) ?? name.Replace('_', ' ');
        return char.ToUpperInvariant(label[0]) + label[1..];
    }
}
