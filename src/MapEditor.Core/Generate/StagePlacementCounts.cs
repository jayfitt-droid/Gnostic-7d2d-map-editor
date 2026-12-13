namespace MapEditor.Core.Generate;

/// <summary>Counts for the generation summaries in the editor and CLI.</summary>
public static class StagePlacementCounts
{
    /// <summary>Count each standalone feature and each long river, including its end lake, once.</summary>
    public static IReadOnlyList<(FeatureKind Kind, int Count)> Features(IEnumerable<Feature> features)
    {
        var standalone = new HashSet<Feature>(ReferenceEqualityComparer.Instance);
        var chains = new HashSet<int>();
        return features.Where(f => f.Chain == 0 ? standalone.Add(f) : f.Kind == FeatureKind.River && chains.Add(f.Chain))
            .GroupBy(f => f.Kind).OrderBy(g => g.Key).Select(g => (g.Key, g.Count())).ToArray();
    }

    /// <summary>Count roads by kind in display order, omitting kinds with no roads.</summary>
    public static IReadOnlyList<(HighwayKind Kind, int Count)> Highways(IEnumerable<HighwayRoad> roads) =>
        roads.GroupBy(r => r.Kind).Where(g => Enum.IsDefined(g.Key)).OrderBy(g => g.Key)
            .Select(g => (g.Key, g.Count())).ToArray();

    public static int DrawnFeatureStamps(IEnumerable<Feature> features) => features.Count(f => f.Drawn);

    public static float RoadKilometres(IEnumerable<HighwayRoad> roads) => roads.Sum(r => r.Length) / 1000;
}
