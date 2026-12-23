using MapEditor.Core.GameData;

namespace MapEditor.Core.Generate;

/// <summary>The mark on a Generate stage's card: not run, done, or ran and placed nothing (#464).</summary>
public enum StageMark { NotRun, Done, NothingPlaced }

/// <summary>Stage selection for the Generate panel.</summary>
public static class GeneratorPlan
{
    public static bool IsOff(GeneratorSettings settings, RwgMixer mixer, GeneratorStage stage) => stage switch
    {
        GeneratorStage.TownSites => settings.Towns.Rows.All(row => row.Count == 0)
            && settings.Towns.Groups.All(group => group.Count == 0),
        GeneratorStage.Features => FeatureStage.RowsFor(settings.Features, mixer).All(row => row.Count == 0),
        GeneratorStage.Wilderness => settings.Wilderness.CountScale <= 0,
        _ => false,
    };

    /// <summary>A stage's mark. Done wins when the stage is in both sets.</summary>
    public static StageMark Mark(GeneratorSettings settings, GeneratorStage stage) =>
        settings.Done.Contains(stage) ? StageMark.Done
        : settings.RanEmpty.Contains(stage) ? StageMark.NothingPlaced
        : StageMark.NotRun;

    /// <summary>
    /// Whether a stage counts as done: it has its tick or its last run placed nothing. Town sites with planned towns
    /// or POI groups not built yet are not done, so the run builds them.
    /// </summary>
    public static bool IsComplete(GeneratorSettings settings, GeneratorStage stage) =>
        Mark(settings, stage) != StageMark.NotRun
        && !(stage == GeneratorStage.TownSites && TownOutput.HasPlanned(settings));

    public static List<GeneratorStage> Remaining(GeneratorSettings settings, RwgMixer mixer) =>
        [.. GeneratorRunner.Order.Where(stage => !IsComplete(settings, stage) && !IsOff(settings, mixer, stage))];
}
