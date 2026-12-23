using System.Globalization;

namespace MapEditor.Core.GameData;

/// <summary>
/// What a mod asks of a group's site: the metres to other prefabs, and the biome tags it may stand in (null for any).
/// Mods list them in a "...Groups.txt" beside the group files, a line per group such as
/// <c>rwg_group_mall;poi_distance:49;biome:forest,snow</c>.
/// </summary>
public sealed record PoiGroupRules(int Distance, IReadOnlyList<string>? Biomes)
{
    private const int MaxDistance = 2000;
    private const int MaxFileSize = 1 << 20;
    private static readonly string[] Fields = ["poi_distance", "biome", "region", "road"];

    /// <summary>The rules in the folder's files, by group file name. A file that can't be read is skipped.</summary>
    internal static IReadOnlyDictionary<string, PoiGroupRules> ReadFolder(string folder)
    {
        var rules = new Dictionary<string, PoiGroupRules>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (string path in Directory.EnumerateFiles(folder, "*Groups.txt",
                new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, IgnoreInaccessible = true })
                .Order(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    if (new FileInfo(path).Length > MaxFileSize) continue;
                    foreach (var (name, found) in Parse(File.ReadLines(path))) rules.TryAdd(name, found);
                }
                catch (Exception ex) when (PoiGroupFile.IsReadError(ex)) { }
            }
        }
        catch (Exception ex) when (PoiGroupFile.IsReadError(ex)) { }
        return rules;
    }

    /// <summary>
    /// Reads the lines that hold a group's rules. Read-me files name the groups too, so other lines are skipped.
    /// </summary>
    public static IEnumerable<(string Name, PoiGroupRules Rules)> Parse(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            var parts = line.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Any(char.IsWhiteSpace)) continue;
            var fields = parts.Skip(1).Select(p => p.Split(':', 2, StringSplitOptions.TrimEntries)).ToList();
            if (fields.Any(f => f.Length != 2) || !fields.Any(f => Fields.Contains(f[0], StringComparer.OrdinalIgnoreCase))) continue;

            string Value(string field) => fields.FirstOrDefault(f => f[0].Equals(field, StringComparison.OrdinalIgnoreCase))?[1] ?? "";
            double.TryParse(Value("poi_distance"), NumberStyles.Float, CultureInfo.InvariantCulture, out double distance);
            var biomes = Value("biome").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(BiomeTag).Distinct().ToArray();
            string name = parts[0].EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? parts[0][..^4] : parts[0];
            yield return (name, new(double.IsFinite(distance) ? (int)Math.Clamp(distance, 0, MaxDistance) : 0,
                biomes.Length == 0 || biomes.Contains("all") || biomes.Contains("any") ? null : biomes));
        }
    }

    /// <summary>The game's tag for a biome as mods write it.</summary>
    internal static string BiomeTag(string biome) => biome.ToLowerInvariant() switch
    {
        "burnt" => "burntforest",
        var b => Ops.TownGenerator.BiomeTag(b),
    };
}
