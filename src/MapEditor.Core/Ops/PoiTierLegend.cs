using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Ops;

/// <summary>The map's POI tier colours and counts.</summary>
public static class PoiTierLegend
{
    public readonly record struct BuiltPoi(PrefabInstance Prefab, int? Tier, (byte R, byte G, byte B) Colour);

    private static readonly (byte R, byte G, byte B)[] TierColours =
    [
        (56, 200, 105),   // Tier 0: green
        (170, 220, 55),   // Tier 1: yellow-green
        (255, 221, 70),   // Tier 2: yellow
        (255, 149, 54),   // Tier 3: orange
        (250, 75, 83),    // Tier 4: red
        (190, 112, 250),  // Tier 5: violet
    ];

    private static readonly (byte R, byte G, byte B) NoTierColour = (160, 160, 160);

    public static IReadOnlyList<BuiltPoi> BuiltPois(World world, PrefabLibrary library)
    {
        var pois = new List<BuiltPoi>();
        foreach (var prefab in world.ShownPrefabs)
        {
            var info = library.Find(prefab.Name);
            if (TownGroups.StreetTileFootprint(world, prefab, info) is not null) continue;
            if (info is { IsPart: true } or { IsInternal: true }) continue;
            if (info?.IsTrader ?? PrefabInfo.HasTraderName(prefab.Name)) continue;

            if (info is { HasDifficultyTier: true } && (uint)info.DifficultyTier < TierColours.Length)
                pois.Add(new BuiltPoi(prefab, info.DifficultyTier, TierColours[info.DifficultyTier]));
            else
                pois.Add(new BuiltPoi(prefab, null, NoTierColour));
        }
        return pois;
    }

    public static IReadOnlyList<(string Label, int Count, (byte R, byte G, byte B) Colour)> BuiltRows(
        IEnumerable<BuiltPoi> pois) =>
        pois.GroupBy(poi => poi.Tier)
            .OrderBy(group => group.Key ?? TierColours.Length)
            .Select(group => (group.Key is { } tier ? $"Tier {tier}" : "No tier", group.Count(), group.First().Colour))
            .ToArray();
}
