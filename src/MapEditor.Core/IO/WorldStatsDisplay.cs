namespace MapEditor.Core.IO;

/// <summary>Read-only projections for the World panel.</summary>
public static class WorldStatsDisplay
{
    public const double TierBarMaxHeight = 53;
    private const double TierBarMinHeight = 2.5;

    public static IReadOnlyList<BiomeRow> BiomeRows(WorldStatistics stats) =>
        stats.BiomeLandPercent.Keys.Union(stats.PoisByBiome.Keys, StringComparer.Ordinal)
            .Select(name => new BiomeRow(name, stats.BiomeLandPercent.GetValueOrDefault(name),
                stats.PoisByBiome.GetValueOrDefault(name)))
            .OrderByDescending(row => row.LandPercent)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray();

    public static IReadOnlyList<TierBar> TierBars(WorldStatistics stats)
    {
        if (stats.Pois == 0) return [];

        var tiers = Enumerable.Range(0, 6).Union(stats.PoisByTier.Keys).Order()
            .Select(tier => (Tier: (int?)tier, Count: stats.PoisByTier.GetValueOrDefault(tier))).ToList();
        if (stats.PoisWithUnknownTier > 0) tiers.Add((null, stats.PoisWithUnknownTier));

        int max = tiers.Max(tier => tier.Count);
        return tiers.Select(tier => new TierBar(tier.Tier, tier.Count,
            tier.Count > 0 ? Math.Max(TierBarMinHeight / TierBarMaxHeight, (double)tier.Count / max) : 0)).ToArray();
    }

    public static string GameFolderStatus(int prefabs, int stamps, int biomes, TimeSpan elapsed) =>
        $"{CountWithNoun(prefabs, "prefab")} · {CountWithNoun(stamps, "stamp")} · {CountWithNoun(biomes, "biome")} · {elapsed.TotalSeconds:0.0} s";

    private static string CountWithNoun(int count, string noun) =>
        $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

    public readonly record struct BiomeRow(string Name, double LandPercent, int Pois);
    public readonly record struct TierBar(int? Tier, int Count, double HeightFraction);
}
