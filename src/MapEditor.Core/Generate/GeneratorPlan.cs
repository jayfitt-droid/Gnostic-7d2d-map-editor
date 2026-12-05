using MapEditor.Core.GameData;

namespace MapEditor.Core.Generate;

/// <summary>Stage selection for the Generate panel.</summary>
public static class GeneratorPlan
{
    public static bool IsOff(GeneratorSettings settings, RwgMixer mixer, GeneratorStage stage) => stage switch
    {
        GeneratorStage.TownSites => settings.Towns.Rows.All(row => row.Count == 0),
        GeneratorStage.Features => FeatureStage.RowsFor(settings.Features, mixer).All(row => row.Count == 0),
        GeneratorStage.Wilderness => settings.Wilderness.CountScale <= 0,
        _ => false,
    };

    /// <summary>
    /// Whether a stage counts as done: it has its tick or its last run placed nothing. Town sites with planned towns
    /// not built yet are not done, so the run builds them.
    /// </summary>
    public static bool IsComplete(GeneratorSettings settings, GeneratorStage stage) =>
        (settings.Done.Contains(stage) || settings.RanEmpty.Contains(stage))
        && !(stage == GeneratorStage.TownSites && settings.Sites.Any(s => !s.Built));

    public static List<GeneratorStage> Remaining(GeneratorSettings settings, RwgMixer mixer) =>
        [.. GeneratorRunner.Order.Where(stage => !IsComplete(settings, stage) && !IsOff(settings, mixer, stage))];
}
