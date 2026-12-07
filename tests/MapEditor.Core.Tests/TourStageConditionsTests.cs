using MapEditor.Core.Generate;
using MapEditor.Core.Tours;

namespace MapEditor.Core.Tests;

public sealed class TourStageConditionsTests
{
    [Theory]
    [InlineData(TourCondition.TerrainGenerated, GeneratorStage.Terrain)]
    [InlineData(TourCondition.TownSitesGenerated, GeneratorStage.TownSites)]
    [InlineData(TourCondition.FeaturesGenerated, GeneratorStage.Features)]
    [InlineData(TourCondition.HighwaysGenerated, GeneratorStage.Highways)]
    [InlineData(TourCondition.WildernessGenerated, GeneratorStage.Wilderness)]
    [InlineData(TourCondition.SpawnsGenerated, GeneratorStage.Spawns)]
    public void StageForMapsGeneratorConditions(TourCondition condition, GeneratorStage stage) =>
        Assert.Equal(stage, TourStageConditions.StageFor(condition));

    [Fact]
    public void StageForReturnsNullForOtherConditions()
    {
        Assert.Equal(6, Enum.GetValues<TourCondition>().Count(condition => TourStageConditions.StageFor(condition).HasValue));
    }

    [Fact]
    public void StageRanIsFalseBeforeGeneration() =>
        Assert.False(TourStageConditions.StageRan(new GeneratorSettings(), GeneratorStage.Highways));

    [Fact]
    public void StageRanIsTrueWhenDone()
    {
        var settings = new GeneratorSettings { Done = [GeneratorStage.Highways] };
        Assert.True(TourStageConditions.StageRan(settings, GeneratorStage.Highways));
    }

    [Fact]
    public void StageRanIsTrueWhenNothingWasPlaced()
    {
        var settings = new GeneratorSettings { RanEmpty = [GeneratorStage.Highways] };
        Assert.True(TourStageConditions.StageRan(settings, GeneratorStage.Highways));
    }

    [Fact]
    public void TourAdvancesWhenHighwaysRunWithoutPlacingAnything()
    {
        var settings = new GeneratorSettings { Done = [GeneratorStage.Terrain, GeneratorStage.TownSites] };
        var runner = new TourRunner(GuidedTours.StagesAndTools, condition =>
            TourStageConditions.StageFor(condition) is { } stage
                ? TourStageConditions.StageRan(settings, stage)
                : condition is TourCondition.WorldOpen or TourCondition.OutsideLandMode or TourCondition.Raised or TourCondition.Smoothed or TourCondition.TownBuilt);
        Assert.Equal(TourTarget.Highways, runner.Current?.Target);

        settings.RanEmpty.Add(GeneratorStage.Highways);
        runner.Update();

        Assert.Equal(TourTarget.Road, runner.Current?.Target);
    }
}
