namespace MapEditor.Core.Generate;

/// <summary>Summaries of the requested settings shown in the Generate panel.</summary>
public static class GenerateSettingsText
{
    public static string SeaLevelAndErosion(int seaLevel, bool erosionEnabled, double erosionStrength) =>
        erosionEnabled ? $"{seaLevel} m · Erosion {erosionStrength * 100:0}%"
            : $"{seaLevel} m · Erosion off";

    public static string BiomeOverrides(int customCount) => customCount switch
    {
        0 => "Defaults",
        1 => "1 custom biome",
        _ => $"{customCount} custom biomes",
    };

    public static (string Count, string Area) TownEstimate(IEnumerable<TownRow> rows)
    {
        long count = 0;
        decimal tiles = 0;
        foreach (var row in rows)
        {
            count += row.Count;
            tiles += row.Count * (row.MinTiles + (decimal)row.MaxTiles) / 2;
        }

        if (count == 0) return ("No towns requested.", "");
        string towns = count == 1 ? "1 town requested" : $"{count:N0} towns requested";
        return (towns, $"≈ {tiles:N0} tiles · {tiles * 0.0225m:N1} km²");
    }
}
