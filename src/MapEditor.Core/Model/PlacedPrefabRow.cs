using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed prefab with the catalogue and biome data available to the editor.</summary>
public sealed record PlacedPrefabRow(PrefabInstance Instance, PrefabInfo? Info, BiomeDefinition? BiomeInfo)
{
    /// <summary>The section that lists the row; set by <see cref="InListOrder"/>.</summary>
    public PrefabSection Section { get; private init; }

    /// <summary>The rows with their sections, in list order: by section, then name, X and Z.</summary>
    public static List<PlacedPrefabRow> InListOrder(IEnumerable<PlacedPrefabRow> rows, PrefabLibrary library)
    {
        var sections = new Dictionary<string, PrefabSection>(StringComparer.OrdinalIgnoreCase);
        PrefabSection SectionOf(string name)
        {
            if (!sections.TryGetValue(name, out var section)) sections[name] = section = library.PlacedSectionFor(name);
            return section;
        }

        return rows.Select(row => row with { Section = SectionOf(row.Name) })
            .OrderBy(row => row.Section)
            .ThenBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(row => row.Instance.Position.X)
            .ThenBy(row => row.Instance.Position.Z)
            .ToList();
    }

    /// <summary>The tooltip of a row in the Placed list.</summary>
    public const string ClickHint = "Click to zoom to it on the map. Double-click or press Enter to also select it";

    /// <summary>Shown in place of <see cref="BiomeName"/> when there is none.</summary>
    public const string UnknownBiome = "Unknown biome";

    public string Name => Instance.Name;
    public string FriendlyName => GameNames.Current.Poi(Name);
    public uint? BiomeColor => BiomeInfo?.DisplayColor;
    public string? BiomeName => BiomeInfo is { } biome ? GameNames.Current.Biome(biome.Name) : null;
    /// <summary>The biome's tooltip and the row's own, or null without a biome so the row's tooltip shows.</summary>
    public string? BiomeTooltip => BiomeInfo is { } biome ? $"{biome.Tooltip}\n{ClickHint}" : null;
    public string? Biome => BiomeInfo is { } def ? TownGenerator.BiomeTag(def.Name) : null;
    public string Label => Biome is { } tag ? $"{FriendlyName} ({tag})" : FriendlyName;
    public string Location => WorldQuery.FormatGameCoordinates(Instance.Position.X, Instance.Position.Z);
    /// <summary>What a screen reader says for the row.</summary>
    public string AccessibleName => $"{FriendlyName}, {BiomeName ?? UnknownBiome}, {Location}";
    public string EastWest => WorldQuery.FormatEastWest(Instance.Position.X);
    public string NorthSouth => WorldQuery.FormatNorthSouth(Instance.Position.Z);
    public int? Tier => Info is { HasDifficultyTier: true } info ? info.DifficultyTier : null;
    public string TierHeading => Info is null ? PrefabSection.NotInstalled.Title : Tier is int tier ? $"Tier {tier}" : "No tier";
    public string Detail => $"{Location}  \u00b7  {TierDetail}";

    private string TierDetail => TierHeading.ToLowerInvariant();
}
