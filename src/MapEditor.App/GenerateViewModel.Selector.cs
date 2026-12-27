using MapEditor.Core.Generate;

namespace MapEditor.App;

public partial class GenerateViewModel
{
    /// <summary>The selected Generate stage, from 1 to 6.</summary>
    public int OpenStage
    {
        get => _state.OpenStage;
        set
        {
            if (value is >= 1 and <= 6) SetState(_state.OpenStage, value, (state, v) => state.OpenStage = v);
        }
    }

    public StageSelector TerrainSelector => Selector(GeneratorStage.Terrain);
    public StageSelector TownSelector => Selector(GeneratorStage.TownSites);
    public StageSelector FeatureSelector => Selector(GeneratorStage.Features);
    public StageSelector HighwaySelector => Selector(GeneratorStage.Highways, !string.IsNullOrEmpty(RoadPlanWarning));
    public StageSelector WildernessSelector => Selector(GeneratorStage.Wilderness);
    public StageSelector SpawnSelector => Selector(GeneratorStage.Spawns);

    private StageSelector Selector(GeneratorStage stage, bool needsAttention = false) =>
        StageSelector.For(stage, GeneratorPlan.Mark(_settings, stage), needsAttention);
}
