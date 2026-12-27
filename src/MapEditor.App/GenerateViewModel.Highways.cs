using MapEditor.Core.Generate;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- highways ------------------------------------------------------------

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
    public string HighwayStatus
    {
        get => _state.HighwayStatus;
        set
        {
            if (!SetState(_state.HighwayStatus, value, (state, v) => state.HighwayStatus = v)) return;
            HighwayStatusShort = null;
            OnPropertyChanged(nameof(HighwayStatusLine));
            RefreshDone();
        }
    }

    public bool HasHighways => _settings.PlacedRoads.Count > 0;
    public bool CanRemoveRoads => CanEdit && HasHighways;

    public RoadPlan? PlannedRoads => _state.PlannedRoads;
    public bool HasRoadPlan => PlannedRoads is not null;
    public bool CanEditRoadPlan => CanEdit && HasRoadPlan;

    public string RouteSettingsSummary => GenerateSettingsText.RouteSettings(WigglePercent, CausewayMax, SecondRoad);

    public string? RoadPlanWarningTitle => _state.RoadPlanWarning.Title;
    public string? RoadPlanWarningDetail => _state.RoadPlanWarning.Detail;
    public string? RoadPlanWarning => RoadPlanWarningTitle is { } title ? $"{title}. {RoadPlanWarningDetail}" : null;

    internal void UpdateOpenRoadWarning(IReadOnlyList<(int RoadIndex, RoadPlanPoint End)> openEnds)
    {
        var roads = openEnds.Select(end => end.RoadIndex).Distinct().ToArray();
        HighwayKind? kind = roads.Length == 1 ? PlannedRoads?.Roads[roads[0]].Kind : null;
        var warning = GenerateSettingsText.RoadPlanWarning(PlannedRoads?.Unconnected.Length ?? 0, roads.Length, openEnds.Count, kind);
        SetState(_state.RoadPlanWarning, warning, (state, v) => state.RoadPlanWarning = v,
            [nameof(RoadPlanWarningTitle), nameof(RoadPlanWarningDetail), nameof(HighwaySelector)], nameof(RoadPlanWarning));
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
        OnPropertyChanged(nameof(CanRemoveRoads));
        if (ReferenceEquals(PlannedRoads, _settings.RoadPlan)) return;
        bool hadPlan = PlannedRoads is not null;
        _state.PlannedRoads = _settings.RoadPlan;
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
