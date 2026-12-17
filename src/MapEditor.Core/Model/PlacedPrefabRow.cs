using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Model;

/// <summary>One placed prefab with the catalogue and biome data available to the editor.</summary>
public sealed record PlacedPrefabRow(PrefabInstance Instance, PrefabInfo? Info, BiomeDefinition? BiomeInfo)
{
    public string Name => Instance.Name;
    public string FriendlyName => GameNames.Current.Poi(Name);
    public uint? BiomeColor => BiomeInfo is { } biome ? Rendering.MapRenderer.BiomeDisplayColor(biome) : null;
    public string? BiomeName => BiomeInfo is { } biome ? GameNames.Current.Biome(biome.Name) : null;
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
