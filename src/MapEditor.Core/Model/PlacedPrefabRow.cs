using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed prefab with the catalogue and biome data available to the editor.</summary>
public sealed record PlacedPrefabRow(PrefabInstance Instance, PrefabInfo? Info, BiomeDefinition? BiomeInfo)
{
    /// <summary>The tooltip of the Placed list.</summary>
    public const string ClickHint = "Click to zoom to it on the map. Double-click or press Enter to also select it";

    public string Name => Instance.Name;
    public string FriendlyName => GameNames.Current.Poi(Name);
    public uint? BiomeColor => BiomeInfo?.DisplayColor;
    public string? BiomeName => BiomeInfo is { } biome ? GameNames.Current.Biome(biome.Name) : null;
    /// <summary>The biome's tooltip and the list's own, or null without a biome so the list's tooltip shows.</summary>
    public string? BiomeTooltip => BiomeInfo is { } biome ? $"{biome.Tooltip}\n{ClickHint}" : null;
    public string? Biome => BiomeInfo is { } def ? TownGenerator.BiomeTag(def.Name) : null;
    public string Label => Biome is { } tag ? $"{FriendlyName} ({tag})" : FriendlyName;
    public string Location => WorldQuery.FormatGameCoordinates(Instance.Position.X, Instance.Position.Z);
    public string EastWest => WorldQuery.FormatEastWest(Instance.Position.X);
    public string NorthSouth => WorldQuery.FormatNorthSouth(Instance.Position.Z);
    public int? Tier => Info is { HasDifficultyTier: true } info ? info.DifficultyTier : null;
    public string TierHeading => Info is null ? "Not in the game folder" : Tier is int tier ? $"Tier {tier}" : "No tier";
    public string Detail => $"{Location}  \u00b7  {TierDetail}";

    private string TierDetail => TierHeading.ToLowerInvariant();
}
