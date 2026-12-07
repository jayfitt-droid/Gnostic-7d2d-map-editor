using MapEditor.Core.Generate;

namespace MapEditor.Core.Tours;

/// <summary>Tour conditions that a Generate stage completes by running.</summary>
public static class TourStageConditions
{
    /// <summary>Identifies conditions that follow the Generate stage's run status (#492).</summary>
    public static GeneratorStage? StageFor(TourCondition condition) => condition switch
    {
        TourCondition.TerrainGenerated => GeneratorStage.Terrain,
        TourCondition.TownSitesGenerated => GeneratorStage.TownSites,
        TourCondition.FeaturesGenerated => GeneratorStage.Features,
        TourCondition.HighwaysGenerated => GeneratorStage.Highways,
        TourCondition.WildernessGenerated => GeneratorStage.Wilderness,
        TourCondition.SpawnsGenerated => GeneratorStage.Spawns,
        _ => null,
    };

    /// <summary>A run completes its tour step even if it placed nothing (#492).</summary>
    public static bool StageRan(GeneratorSettings settings, GeneratorStage stage) =>
        GeneratorPlan.Mark(settings, stage) != StageMark.NotRun;
}
