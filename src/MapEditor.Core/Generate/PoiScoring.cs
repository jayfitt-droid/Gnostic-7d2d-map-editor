using System.Numerics;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.Generate;

/// <summary>Candidate checks and scoring based on prefabs already placed or planned.</summary>
internal sealed class PoiScoring(World world, PrefabLibrary library, RwgMixer mixer, Func<int, float> tierTerm, Func<int, int> maxCount)
{
    public sealed record Candidate(PrefabInfo Info, HashSet<string> Tags, HashSet<string> Themes, string[] ThemeList, SpawnAdjust? Rule, bool RuleByName, bool HasTraderTheme);

    private readonly Dictionary<string, int> _used = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Vector2>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Vector2>> _byTheme = new(StringComparer.OrdinalIgnoreCase);

    public Candidate MakeCandidate(PrefabInfo p)
    {
        var tags = new HashSet<string>(p.Tags, StringComparer.OrdinalIgnoreCase);
        var themes = new HashSet<string>(p.ThemeTags, StringComparer.OrdinalIgnoreCase);
        var (rule, byName) = FirstRule(p, tags, themes);
        return new Candidate(p, tags, themes, [.. themes], rule, byName, themes.Contains("trader"));
    }

    private (SpawnAdjust?, bool) FirstRule(PrefabInfo p, HashSet<string> tags, HashSet<string> themes)
    {
        foreach (var rule in mixer.SpawnAdjusts)
        {
            bool byName = rule.PartialName.Length > 0 && p.Name.Contains(rule.PartialName, StringComparison.OrdinalIgnoreCase);
            if (byName || rule.Tags.Any(tags.Contains) || rule.Tags.Any(themes.Contains)) return (rule, byName);
        }
        return (null, false);
    }

    /// <summary>PrefabManager.isSizeValid: fits within max and is at least min, either way round.</summary>
    public static bool SizeValid(PrefabInfo p, int minX, int minZ, int maxX, int maxZ)
    {
        int sx = p.Size.X, sz = p.Size.Z;
        if ((maxX | maxZ) != 0 && (sx > maxX || sz > maxZ) && (sz > maxX || sx > maxZ)) return false;
        if ((minX | minZ) == 0 || sx >= minX && sz >= minZ) return true;
        return sz >= minX && sx >= minZ;
    }

    public bool ThemeValid(Candidate c, Vector2 centre, int distance)
    {
        var themeList = c.ThemeList;
        if (themeList.Length == 0 || distance <= 0) return true;
        float limit = (float)distance * distance;
        for (int t = 0; t < themeList.Length; t++)
        {
            if (!_byTheme.TryGetValue(themeList[t], out var list)) continue;
            for (int i = 0; i < list.Count; i++)
                if (Vector2.DistanceSquared(list[i], centre) < limit) return false;
        }
        return true;
    }

    public bool NameValid(PrefabInfo p, Vector2 centre, int distance)
    {
        if (distance <= 0 || !_byName.TryGetValue(p.Name, out var list)) return true;
        float limit = (float)distance * distance;
        for (int i = 0; i < list.Count; i++)
            if (Vector2.DistanceSquared(list[i], centre) < limit) return false;
        return true;
    }

    public int UseCount(string name) => _used.GetValueOrDefault(name);

    /// <summary>PrefabManager.getScoreForPrefab: spawn adjust rules, tier, and fewer points for repeats.</summary>
    public float Score(Candidate c, string? biome)
    {
        float bias = 1, weight = 1;
        int used = UseCount(c.Info.Name);
        if (c.Rule is { } rule)
        {
            if (c.RuleByName && rule.BiomeTags.Count > 0 && (biome is null || !rule.BiomeTags.Contains(biome, StringComparer.OrdinalIgnoreCase)))
                return float.MinValue;
            weight = rule.Weight;
            bias += rule.Bias;
            if (used < rule.MinCount) bias += rule.MinCount - used;
            if (used > 0 && used >= maxCount(rule.MaxCount)) weight = 0;
        }
        float score = bias + tierTerm(c.Info.DifficultyTier);
        if (used > 0) score /= used + 1f;
        return score * weight;
    }

    /// <summary>Notes a prefab for the repeat and theme checks of later picks.</summary>
    public (PrefabInfo Info, Vector2 Centre)? Register(PrefabInstance p)
    {
        _used[p.Name] = UseCount(p.Name) + 1;
        if (library.Find(p.Name) is not { } info) return null;
        var (sx, sz) = info.Footprint(p.Rotation);
        var centre = new Vector2(world.WorldToGrid(p.Position.X) + sx / 2, world.WorldToGrid(p.Position.Z) + sz / 2);
        if (!_byName.TryGetValue(p.Name, out var names)) _byName[p.Name] = names = [];
        names.Add(centre);
        foreach (var theme in info.ThemeTags)
        {
            if (!_byTheme.TryGetValue(theme, out var list)) _byTheme[theme] = list = [];
            list.Add(centre);
        }
        return (info, centre);
    }
}
