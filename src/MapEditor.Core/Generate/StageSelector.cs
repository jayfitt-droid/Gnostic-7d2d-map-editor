namespace MapEditor.Core.Generate;

public enum StageSelectorStatus { NotRun, Done, NothingPlaced, NeedsAttention }

/// <summary>Display and accessibility text for a stage in the Generate panel.</summary>
public readonly record struct StageSelector(int Number, string Label, StageSelectorStatus Status)
{
    public string StatusText => Status switch
    {
        StageSelectorStatus.Done => "Done",
        StageSelectorStatus.NothingPlaced => "Nothing placed",
        StageSelectorStatus.NeedsAttention => "Needs attention",
        _ => "Not run",
    };

    public string AccessibleName => $"{Number} {Label}, {StatusText.ToLowerInvariant()}";

    public static StageSelector For(GeneratorStage stage, StageMark mark, bool needsAttention = false)
    {
        var (number, label) = stage switch
        {
            GeneratorStage.Terrain => (1, "Terrain"),
            GeneratorStage.TownSites => (2, "Town sites"),
            GeneratorStage.Features => (3, "Water & landforms"),
            GeneratorStage.Highways => (4, "Highways"),
            GeneratorStage.Wilderness => (5, "Wilderness POIs"),
            GeneratorStage.Spawns => (6, "Spawn points"),
            _ => throw new ArgumentOutOfRangeException(nameof(stage)),
        };
        var status = needsAttention ? StageSelectorStatus.NeedsAttention : mark switch
        {
            StageMark.Done => StageSelectorStatus.Done,
            StageMark.NothingPlaced => StageSelectorStatus.NothingPlaced,
            _ => StageSelectorStatus.NotRun,
        };
        return new(number, label, status);
    }
}
