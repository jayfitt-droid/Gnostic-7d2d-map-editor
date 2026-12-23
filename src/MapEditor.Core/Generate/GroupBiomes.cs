using MapEditor.Core.GameData;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Generate;

/// <summary>
/// The biomes a POI group belongs in. Mods often allow every biome in their group file, although each group is made for
/// one, so the group's name comes first ("Mall snow"), then the biome the game ties its trader to, then the file.
/// </summary>
/// <param name="Tags">The biome tags, or null for any biome.</param>
/// <param name="IsHome">The group is made for one biome.</param>
public sealed record GroupBiomes(IReadOnlyList<string>? Tags, bool IsHome)
{
    public static GroupBiomes Of(PoiGroup group, RwgMixer mixer)
    {
        string name = PoiGroupFile.DisplayName(group.File.Name).ToLowerInvariant();
        // "Burnt forest" is one biome, not two.
        if (name.Contains("burnt")) name = name.Replace("forest", "");
        var words = name.Split([' ', '-', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Select(PoiGroupRules.BiomeTag);
        if (OnlyOne(words.Where(TownSiteStage.BiomeTags.Contains)) is { } named) return new([named], true);

        var traders = group.Layout(0).Members.Where(m => m.Info is { IsTrader: true, IsPart: false, IsStreetTile: false }).Select(m => m.Info.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var biomes = traders.SelectMany(trader => mixer.SpawnAdjusts
            .Where(rule => rule.PartialName.Length > 0 && trader.Contains(rule.PartialName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(rule => rule.BiomeTags).Select(tag => PoiGroupRules.BiomeTag(tag.Trim())));
        return OnlyOne(biomes) is { } home ? new([home], true) : new(group.File.Rules?.Biomes, group.File.Rules?.Biomes is [_]);
    }

    private static string? OnlyOne(IEnumerable<string> tags) => tags.Distinct().Take(2).ToArray() is [var tag] ? tag : null;

    public bool Allows(string? biome) => Tags is null || biome is not null && Tags.Contains(biome, StringComparer.OrdinalIgnoreCase);
}
