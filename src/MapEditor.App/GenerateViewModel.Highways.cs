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
        }
    }

    public int CausewayMax
    {
        get => _settings.Highways.CausewayMax;
        set
        {
            _settings.Highways.CausewayMax = Math.Clamp(value, 0, 1000);
            Changed();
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

    private string? _openRoadWarning;

    public string? RoadPlanWarning
    {
        get
        {
            string? townWarning = PlannedRoads?.Unconnected.Length switch
            {
                1 => "One town has no road in the plan.",
                > 1 => $"{PlannedRoads.Unconnected.Length} towns have no road in the plan.",
                _ => null,
            };
            if (townWarning is null) return _openRoadWarning;
            return _openRoadWarning is null ? townWarning : $"{townWarning} {_openRoadWarning}";
        }
    }

    internal void UpdateOpenRoadWarning(IReadOnlyList<(int RoadIndex, RoadPlanPoint End)> openEnds)
    {
        var roads = openEnds.Select(end => end.RoadIndex).Distinct().ToArray();
        string? warning = null;
        if (roads.Length == 1)
        {
            string kind = PlannedRoads!.Roads[roads[0]].Kind switch
            {
                HighwayKind.Country => "country road",
                HighwayKind.Ring => "ring road",
                HighwayKind.JoinUp => "join-up road",
                _ => "highway",
            };
            warning = $"A planned {kind} ends in the open.";
        }
        else if (roads.Length > 1)
            warning = $"{roads.Length} planned roads end in the open.";
        if (warning is not null)
        {
            warning += openEnds.Count == 1 ? " Its end is marked on the map." : " The open ends are marked on the map.";
            warning += " To remove a road, select it and press Del. To connect a town, drag from the town to a planned road.";
        }
        if (SetProperty(ref _openRoadWarning, warning, nameof(RoadPlanWarning)))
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
        OnPropertyChanged(nameof(PlannedRoads));
        OnPropertyChanged(nameof(HasRoadPlan));
        OnPropertyChanged(nameof(CanEditRoadPlan));
        OnPropertyChanged(nameof(RoadPlanWarning));
        OnPropertyChanged(nameof(HighwaySelector));
        OnPropertyChanged(nameof(HighwayStatusLine));
    }
}
