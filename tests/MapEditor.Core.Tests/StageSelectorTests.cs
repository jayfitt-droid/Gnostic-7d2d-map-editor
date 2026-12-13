using MapEditor.Core.Generate;

namespace MapEditor.Core.Tests;

public sealed class StageSelectorTests
{
    [Theory]
    [InlineData(StageMark.NotRun, false, StageSelectorStatus.NotRun, "Not run")]
    [InlineData(StageMark.Done, false, StageSelectorStatus.Done, "Done")]
    [InlineData(StageMark.NothingPlaced, false, StageSelectorStatus.NothingPlaced, "Nothing placed")]
    [InlineData(StageMark.NotRun, true, StageSelectorStatus.NeedsAttention, "Needs attention")]
    [InlineData(StageMark.Done, true, StageSelectorStatus.NeedsAttention, "Needs attention")]
    [InlineData(StageMark.NothingPlaced, true, StageSelectorStatus.NeedsAttention, "Needs attention")]
    public void StatusUsesMarkUnlessStageNeedsAttention(StageMark mark, bool needsAttention, StageSelectorStatus status, string text)
    {
        var stage = StageSelector.For(GeneratorStage.Highways, mark, needsAttention);

        Assert.Equal(status, stage.Status);
        Assert.Equal(text, stage.StatusText);
        Assert.Equal($"4 Highways, {text.ToLowerInvariant()}", stage.AccessibleName);
    }

    [Theory]
    [InlineData(GeneratorStage.Terrain, 1, "Terrain")]
    [InlineData(GeneratorStage.TownSites, 2, "Town sites")]
    [InlineData(GeneratorStage.Features, 3, "Water & landforms")]
    [InlineData(GeneratorStage.Highways, 4, "Highways")]
    [InlineData(GeneratorStage.Wilderness, 5, "Wilderness POIs")]
    [InlineData(GeneratorStage.Spawns, 6, "Spawn points")]
    public void SelectorAndHeaderUseStageOrderAndName(GeneratorStage stage, int number, string label)
    {
        var selector = StageSelector.For(stage, StageMark.NotRun);

        Assert.Equal(number, selector.Number);
        Assert.Equal(label, selector.Label);
    }
}
