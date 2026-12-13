using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- highways ------------------------------------------------------------

    public int HighwaySeed
    {
        get => _settings.Highways.Seed;
        set
        {
            _settings.Highways.Seed = value;
            Changed();
        }
    }

    /// <summary>How much the seed bends routes, as a percentage of the route cost (0 for RWG's exact routes).</summary>
    public int WigglePercent
    {
        get => (int)MathF.Round(_settings.Highways.Wiggle * 100);
        set
        {
            _settings.Highways.Wiggle = Math.Clamp(value, 0, 200) / 100f;
            Changed();
            OnPropertyChanged(nameof(RouteSettingsSummary));
        }
    }

    public int CausewayMax
    {
        get => _settings.Highways.CausewayMax;
        set
        {
            _settings.Highways.CausewayMax = Math.Clamp(value, 0, 1000);
            Changed();
            OnPropertyChanged(nameof(RouteSettingsSummary));
        }
    }

    public bool JoinUp
    {
        get => _settings.Highways.JoinUp;
        set
        {
            _settings.Highways.JoinUp = value;
            Changed();
        }
    }

    public bool SecondRoad
    {
        get => _settings.Highways.SecondRoad;
        set
        {
            _settings.Highways.SecondRoad = value;
            Changed();
            OnPropertyChanged(nameof(RouteSettingsSummary));
        }
    }

    public bool Bridges
    {
        get => _settings.Highways.Bridges;
        set
        {
            _settings.Highways.Bridges = value;
            Changed();
        }
    }

    public bool DeckWrecks
    {
        get => _settings.Highways.DeckWrecks;
        set
        {
            _settings.Highways.DeckWrecks = value;
            Changed();
        }
    }

    public bool BridgeShortcuts
    {
        get => _settings.Highways.BridgeShortcuts;
        set
        {
            _settings.Highways.BridgeShortcuts = value;
            Changed();
        }
    }

    public int BridgeMax
    {
        get => _settings.Highways.BridgeMax;
        set
        {
            _settings.Highways.BridgeMax = Math.Clamp(value, 20, 4000);
            Changed();
        }
    }

    /// <summary>What the highways stage did last.</summary>
    [ObservableProperty] private string _highwayStatus = "Not run yet.";

    public bool HasHighways => _settings.PlacedRoads.Count > 0;

    public RoadPlan? PlannedRoads { get; private set; }
    public bool HasRoadPlan => PlannedRoads is not null;
    public bool CanEditRoadPlan => CanEdit && !EditorBusy && PlannedRoads is not null;

    public string RouteSettingsSummary => GenerateSettingsText.RouteSettings(WigglePercent, CausewayMax, SecondRoad);

    private (string? Title, string? Detail) _roadPlanWarning;
    public string? RoadPlanWarningTitle => _roadPlanWarning.Title;
    public string? RoadPlanWarningDetail => _roadPlanWarning.Detail;
    public string? RoadPlanWarning => RoadPlanWarningTitle is { } title ? $"{title}. {RoadPlanWarningDetail}" : null;

    internal void UpdateOpenRoadWarning(IReadOnlyList<(int RoadIndex, RoadPlanPoint End)> openEnds)
    {
        var roads = openEnds.Select(end => end.RoadIndex).Distinct().ToArray();
        HighwayKind? kind = roads.Length == 1 ? PlannedRoads?.Roads[roads[0]].Kind : null;
        var warning = GenerateSettingsText.RoadPlanWarning(PlannedRoads?.Unconnected.Length ?? 0, roads.Length, openEnds.Count, kind);
        if (!SetProperty(ref _roadPlanWarning, warning, nameof(RoadPlanWarning))) return;
        OnPropertyChanged(nameof(RoadPlanWarningTitle));
        OnPropertyChanged(nameof(RoadPlanWarningDetail));
        OnPropertyChanged(nameof(HighwaySelector));
    }

    public string RoadPlanSummary
    {
        get
        {
            int count = PlannedRoads?.Roads.Count(r => !r.Removed) ?? 0;
            return $"Planned {count} road{(count == 1 ? "" : "s")}, not built yet";
        }
    }

    public void RefreshHighways()
    {
        OnPropertyChanged(nameof(HasHighways));
        OnPropertyChanged(nameof(HighwaySeed));
        if (ReferenceEquals(PlannedRoads, _settings.RoadPlan)) return;
        bool hadPlan = PlannedRoads is not null;
        PlannedRoads = _settings.RoadPlan;
        if (PlannedRoads is { } plan)
            HighwayStatus = RoadPlanSummary + "." + (plan.Notes.IsEmpty ? "" : " " + string.Join(" ", plan.Notes));
        else if (hadPlan)
            HighwayStatus = HasHighways ? $"{_settings.PlacedRoads.Count} roads laid." : "No road plan. Plan roads joins built towns.";
        UpdateOpenRoadWarning([]);
        OnPropertyChanged(nameof(PlannedRoads));
        OnPropertyChanged(nameof(HasRoadPlan));
        OnPropertyChanged(nameof(CanEditRoadPlan));
        OnPropertyChanged(nameof(HighwaySelector));
        OnPropertyChanged(nameof(HighwayStatusLine));
    }
}
