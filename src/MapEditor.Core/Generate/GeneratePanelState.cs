using MapEditor.Core.Edit;
using MapEditor.Core.GameData;

namespace MapEditor.Core.Generate;

/// <summary>
/// What the Generate panel keeps for one world and the project does not save. The panel makes a new one for each world
/// it shows, so the values here are what a newly shown world starts with.
/// </summary>
public sealed class GeneratePanelState
{
    private const string NotRun = "Not run yet.";

    /// <summary>The selected stage, from 1 to 6.</summary>
    public int OpenStage { get; set; } = 1;

    /// <summary>The world preset in the box; null when the editor doesn't know which one the world uses.</summary>
    public GeneratorPreset? SelectedPreset { get; set; }
    public TownPreset? SelectedTownPreset { get; set; }

    /// <summary>The row that asks for a new preset's name is open.</summary>
    public bool IsNamingPreset { get; set; }
    public bool IsNamingTownPreset { get; set; }
    public string PresetName { get; set; } = "";
    public string TownPresetName { get; set; } = "";

    public bool WholeMap { get; set; } = true;
    public GridRect? Area { get; set; }
    public TerrainType[]? LastPlan { get; set; }

    public bool ShowTownSpacing { get; set; }
    public IReadOnlyList<PlannedTown> Planned { get; set; } = [];
    public IReadOnlyList<GroupSite> PlannedGroups { get; set; } = [];
    public string? SteepBanksWarning { get; set; }

    public FeatureKind PlaceKind { get; set; } = FeatureKind.Lake;
    public Feature? SelectedFeature { get; set; }

    public RoadPlan? PlannedRoads { get; set; }
    public (string? Title, string? Detail) RoadPlanWarning { get; set; }

    public string TerrainStatus { get; set; } = NotRun;
    public string TownStatus { get; set; } = NotRun;
    public string FeatureStatus { get; set; } = NotRun;
    public string HighwayStatus { get; set; } = NotRun;
    public string WildernessStatus { get; set; } = NotRun;
    public string SpawnStatus { get; set; } = NotRun;

    public string? TerrainStatusShort { get; set; }
    public string? TownStatusShort { get; set; }
    public string? FeatureStatusShort { get; set; }
    public string? HighwayStatusShort { get; set; }
    public string? WildernessStatusShort { get; set; }
    public string? SpawnStatusShort { get; set; }
}
