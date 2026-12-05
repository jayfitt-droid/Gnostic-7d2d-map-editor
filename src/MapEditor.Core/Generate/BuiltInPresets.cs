using MapEditor.Core.GameData;

namespace MapEditor.Core.Generate;

/// <summary>
/// The presets that come with the editor. Each starts from the game's settings and scales the game's town and feature
/// numbers for the world's size (see <see cref="GeneratorPreset.Adjust"/>), so it suits any world size. Read-only.
/// </summary>
public static class BuiltInPresets
{
    public static IReadOnlyList<GeneratorPreset> All { get; } =
    [
        GeneratorPreset.GameDefaults,
        Make("Big cities", "Half the towns, with up to 2.5 times the street tiles per town.",
            (s, m) => ScaleTowns(s, m, towns: 0.5f, roadside: 1, maxTiles: 2.5f)),
        Make("Many cities", "2.5 times the towns, with the game's street tile limits.",
            (s, m) => ScaleTowns(s, m, towns: 2.5f, roadside: 1, maxTiles: 1)),
        Make("Many small towns", "150% of the towns and roadside stops, with town street tile limits reduced to 60% or the minimum.",
            (s, m) => ScaleTowns(s, m, towns: 1.5f, roadside: 1.5f, maxTiles: 0.6f)),
        Make("Road trip", "Twice the roadside stops, more winding highways, a second road allowed between towns, and bridges where water splits the land, including shortcuts.",
            (s, m) =>
            {
                ScaleTowns(s, m, towns: 1, roadside: 2, maxTiles: 1);
                s.Highways.SecondRoad = true;
                s.Highways.Wiggle = 0.3f;
                s.Highways.Bridges = true;
                s.Highways.BridgeShortcuts = true;
            }),
        Make("Frontier", "Half the towns, 150% roadside stops, many harder wilderness POIs, gravel roads up to 1.5 km.",
            (s, m) =>
            {
                ScaleTowns(s, m, towns: 0.5f, roadside: 1.5f, maxTiles: 1);
                s.Wilderness.Amount = 2;
                s.Wilderness.CountScale = 1.5f;
                s.Wilderness.TierBias = 0.5f;
                s.Wilderness.MaxRoad = 1500;
            }),
        Make("Easy start", "Easier wilderness POIs, a trader in each town, and at least 20 spawns across all biomes, by roads within 1.2 km of a trader.",
            (s, _) =>
            {
                s.Towns.Traders = TraderMode.OnePerTown;
                s.Wilderness.TierBias = -0.6f;
                s.Spawns.Biomes = [.. TownSiteStage.BiomeTags];
                s.Spawns.Min = 20;
                s.Spawns.TraderDistance = 1200;
            }),
        Make("Hardcore", "70% of the towns, more and harder wilderness POIs, and twice the craters.",
            (s, m) =>
            {
                ScaleTowns(s, m, towns: 0.7f, roadside: 1, maxTiles: 1);
                s.Wilderness.Amount = 2;
                s.Wilderness.CountScale = 1.5f;
                s.Wilderness.TierBias = 0.8f;
                ScaleFeature(s, FeatureKind.Crater, 2);
            }),
        Make("Rugged", "Plains 1, hills 3, mountains 6, with lakes on mountains too and three times the canyons.",
            (s, _) =>
            {
                s.Terrain.Weights = new TerrainWeights(1, 3, 6);
                s.Features.MountainLakes = true;
                ScaleFeature(s, FeatureKind.Canyon, 3);
            }),
        Make("Flatlands", "Plains 7, hills 3, no mountains; half the canyons.",
            (s, _) =>
            {
                s.Terrain.Weights = new TerrainWeights(7, 3, 0);
                ScaleFeature(s, FeatureKind.Canyon, 0.5f);
            }),
        Make("Waterways", "Long rivers of up to 12 stamps, twice the lakes and rivers, causeways up to 100 m, and bridges where water splits the land.",
            (s, _) =>
            {
                s.Features.LongRivers = true;
                s.Features.RiverSegments = 12;
                ScaleFeature(s, FeatureKind.Lake, 2);
                ScaleFeature(s, FeatureKind.River, 2);
                s.Highways.CausewayMax = 100;
                s.Highways.Bridges = true;
            }),
    ];

    /// <summary>Whether a name belongs to a built-in preset (saving under it is refused).</summary>
    public static bool IsBuiltIn(string name) => All.Any(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Renames saved presets and updates the remembered New World preset name.</summary>
    public static NewWorldPreferences? MigrateSavedPresetNames(List<GeneratorPreset> saved, NewWorldPreferences? newWorld) =>
        RenameClashes(saved, out var renamed) ? newWorld?.FollowPresetRename(renamed) : newWorld;

    /// <summary>Renames saved presets that use built-in names, keeping their list order and settings.</summary>
    public static bool RenameClashes(List<GeneratorPreset> saved, out IReadOnlyDictionary<string, string> renamed)
    {
        var names = All.Concat(saved).Select(p => p.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        renamed = changes;
        foreach (var preset in saved)
        {
            string oldName = preset.Name;
            if (!IsBuiltIn(oldName)) continue;

            string name = oldName.Trim();
            string newName = $"{name} (saved)";
            for (int suffix = 2; !names.Add(newName); suffix++)
                newName = $"{name} (saved {suffix})";

            // A name lookup used the first matching saved preset.
            changes.TryAdd(oldName, newName);
            preset.Name = newName;
        }
        return changes.Count > 0;
    }

    private static GeneratorPreset Make(string name, string summary, Action<GeneratorSettings, RwgMixer> adjust) =>
        new() { Name = name, Summary = summary, BuiltIn = true, Adjust = adjust };

    /// <summary>Multiplies the town rows' counts (towns and roadside stops apart) and their most street tiles.</summary>
    internal static void ScaleTowns(GeneratorSettings s, RwgMixer mixer, float towns, float roadside, float maxTiles)
    {
        foreach (var row in s.Towns.Rows)
        {
            bool isRoadside = mixer.Townships.FirstOrDefault(t => t.Name.Equals(row.Township, StringComparison.OrdinalIgnoreCase)) is { } type
                ? type.IsRoadside : row.Township.EndsWith("roadside", StringComparison.OrdinalIgnoreCase);
            float f = isRoadside ? roadside : towns;
            if (row.Count > 0) row.Count = Math.Max(1, (int)MathF.Round(row.Count * f));
            if (!isRoadside) row.MaxTiles = Math.Max(row.MinTiles, (int)MathF.Round(row.MaxTiles * maxTiles));
        }
    }

    internal static void ScaleFeature(GeneratorSettings s, FeatureKind kind, float f)
    {
        foreach (var row in s.Features.Rows.Where(r => r.Kind == kind))
            row.Count = Math.Max(0, (int)MathF.Round(row.Count * f));
    }
}
