namespace MapEditor.Core.Ops;

/// <summary>The map's district legend for planned towns: one row per district, most tiles first.</summary>
public static class TownDistrictLegend
{
    public static IReadOnlyList<(string Label, TColour Colour)> Rows<TColour>(
        IEnumerable<(string Name, TColour Colour)> tiles) =>
        tiles.GroupBy(tile => tile.Name, StringComparer.Ordinal)
            .OrderByDescending(district => district.Count())
            .ThenBy(district => district.Key, StringComparer.Ordinal)
            .Select(district => (Label(district.Key), district.First().Colour))
            .ToArray();

    private static string Label(string name)
    {
        var label = name.Replace('_', ' ');
        return char.ToUpperInvariant(label[0]) + label[1..];
    }
}
