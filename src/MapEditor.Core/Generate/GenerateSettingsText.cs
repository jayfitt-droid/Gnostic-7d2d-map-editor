namespace MapEditor.Core.Generate;

public sealed record WildernessRequestRow(string Biome, int Count, double Fraction);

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

    public static string LakesAndRivers(bool mountainLakes, bool longRivers, int riverStamps)
    {
        string lakes = mountainLakes ? "Mountain lakes" : "Mountain lakes off";
        string rivers = longRivers ? $"Long rivers, up to {riverStamps} stamps" : "Long rivers off";
        return $"{lakes} · {rivers}";
    }

    public static string RouteSettings(int wigglePercent, int causewayMax, bool secondRoad) =>
        $"Wiggle {wigglePercent}% · Causeway {causewayMax} m · {(secondRoad ? "Second road allowed" : "One road per pair")}";

    public static string? SharedFeatureGameCounts(IEnumerable<(int Few, int Default, int Many)> counts)
    {
        var pairs = counts.Where(count => count != default).Select(count => (count.Few, count.Many)).Distinct().Take(2).ToArray();
        return pairs.Length == 1 ? $"Game counts for this world size: few {pairs[0].Few}, many {pairs[0].Many}." : null;
    }

    public static (string Total, IReadOnlyList<WildernessRequestRow> Rows) WildernessRequest(
        IEnumerable<(string Biome, int Count)> counts)
    {
        var requested = counts.Select(row => (row.Biome, Count: Math.Max(0, row.Count))).ToArray();
        int max = requested.Select(row => row.Count).DefaultIfEmpty().Max();
        long total = requested.Sum(row => (long)row.Count);
        string text = total == 1 ? "1 POI requested" : $"{total:N0} POIs requested";
        var rows = requested.Select(row => new WildernessRequestRow(
            row.Biome, row.Count, max == 0 ? 0 : (double)row.Count / max)).ToArray();
        return (text, rows);
    }

    public static (string? Title, string? Detail) RoadPlanWarning(
        int unconnectedTowns, int openRoads, int openEnds, HighwayKind? singleRoadKind)
    {
        string? townTitle = unconnectedTowns switch
        {
            0 => null,
            1 => "1 town has no road",
            _ => $"{unconnectedTowns} towns have no road",
        };
        string? roadTitle = openRoads switch
        {
            0 => null,
            1 => singleRoadKind switch
            {
                HighwayKind.Country => "A planned country road ends in the open",
                HighwayKind.Ring => "A planned ring road ends in the open",
                HighwayKind.JoinUp => "A planned join-up road ends in the open",
                _ => "1 road ends in the open",
            },
            _ => $"{openRoads} roads end in the open",
        };
        if (roadTitle is null && townTitle is null) return (null, null);

        var details = new List<string>();
        if (roadTitle is not null)
        {
            details.Add(openEnds == 1
                ? "Build will leave a dead end. The open end is marked on the map."
                : "Build will leave dead ends. The open ends are marked on the map.");
            details.Add("Connect the road on the map, or select it and press Del to remove it from the plan.");
        }
        if (townTitle is not null)
            details.Add(unconnectedTowns == 1 ? "Build will leave the town without a highway." : "Build will leave these towns without highways.");
        details.Add("To connect a town, drag from the town to a planned road.");

        string title = roadTitle is null ? townTitle! : townTitle is null ? roadTitle : $"{roadTitle} · {townTitle}";
        return (title, string.Join(" ", details));
    }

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
