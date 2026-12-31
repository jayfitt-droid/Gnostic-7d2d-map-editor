using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- town sites ----------------------------------------------------------

    /// <summary>The share of the map's width kept clear of towns at each edge, as a percentage.</summary>
    public int EdgeMarginPercent
    {
        get => (int)MathF.Round(_settings.Towns.EdgeMargin * 100);
        set
        {
            _settings.Towns.EdgeMargin = Math.Clamp(value, 0, 40) / 100f;
            Changed();
        }
    }

    /// <summary>Every town gets a trader, rather than RWG's 2 to 4 of each biome's own trader.</summary>
    public bool OneTraderPerTown
    {
        get => _settings.Towns.Traders == TraderMode.OnePerTown;
        set
        {
            _settings.Towns.Traders = value ? TraderMode.OnePerTown : TraderMode.RwgCaps;
            Changed();
        }
    }

    /// <summary>Towns may take cells with more than one biome, so they can straddle a border.</summary>
    public bool TownsCrossBorders
    {
        get => _settings.Towns.CrossBorders;
        set
        {
            _settings.Towns.CrossBorders = value;
            Changed();
        }
    }

    /// <summary>Each town has an even chance to get streets and POIs round its street tiles (#699).</summary>
    public bool OrganicTowns
    {
        get => _settings.Towns.Organic;
        set
        {
            _settings.Towns.Organic = value;
            Changed();
        }
    }

    /// <summary>A POI is used again in the same town only when no other fits (#1061).</summary>
    public bool TownsAvoidRepeats
    {
        get => _settings.Towns.AvoidRepeats;
        set
        {
            _settings.Towns.AvoidRepeats = value;
            Changed();
        }
    }

    /// <summary>One row per township in the settings, for the panel's table.</summary>
    public ObservableCollection<TownRowViewModel> TownRows { get; } = [];

    public bool ShowTownSpacing
    {
        get => _state.ShowTownSpacing;
        set => SetState(_state.ShowTownSpacing, value, (state, v) => state.ShowTownSpacing = v, [nameof(ShowTownCountAndSize)]);
    }

    public bool ShowTownCountAndSize
    {
        get => !ShowTownSpacing;
        set => ShowTownSpacing = !value;
    }

    /// <summary>Rebuilds the table after the rows were replaced (new world, preset, defaults).</summary>
    public void RefreshTownRows()
    {
        TownRows.Clear();
        foreach (var row in _settings.Towns.Rows)
        {
            var vm = new TownRowViewModel(row);
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(TownRowViewModel.Count) or nameof(TownRowViewModel.MinTiles)
                    or nameof(TownRowViewModel.MaxTiles)) RefreshTownEstimate();
            };
            vm.Edited += (_, _) => NoteEdit();
            TownRows.Add(vm);
        }
        RefreshGroupRows();
        RefreshTownEstimate();
        RefreshGenerateAll();
    }

    /// <summary>Updates the town sites controls after applying a town preset.</summary>
    public void RefreshTownSettings()
    {
        RefreshTownRows();
        OnPropertyChanged(nameof(EdgeMarginPercent));
        OnPropertyChanged(nameof(OneTraderPerTown));
        OnPropertyChanged(nameof(TownsCrossBorders));
        OnPropertyChanged(nameof(OrganicTowns));
        OnPropertyChanged(nameof(TownsAvoidRepeats));
    }

    [ObservableProperty] private string _townRequestCount = "";
    [ObservableProperty] private string _townRequestArea = "";

    private void RefreshTownEstimate()
    {
        (TownRequestCount, TownRequestArea) = GenerateSettingsText.TownEstimate(_settings.Towns.Rows, _settings.Towns.Groups);
        OnPropertyChanged(nameof(PoiGroupsSummary));
    }

    /// <summary>The groups from installed mods; null until the first scan ends.</summary>
    private IReadOnlyList<PoiGroupRow>? _installedGroups;

    /// <summary>The groups the town sites stage can place.</summary>
    internal IReadOnlyList<PoiGroup> InstalledGroups => _installedGroups is null ? [] : [.. _installedGroups.Select(r => r.Group)];

    internal PoiGroupRow? InstalledGroup(string key) =>
        _installedGroups is { } rows && PoiGroupRequest.Find(key, [.. rows.Select(r => r.Group.File.Key)]) is >= 0 and var i ? rows[i] : null;

    public string PoiGroupsSummary => GenerateSettingsText.PoiGroupList(_settings.Towns.Groups);

    /// <summary>The POI groups list: the installed groups, and saved ones whose mod is missing.</summary>
    public ObservableCollection<GroupCountRow> GroupRows { get; } = [];

    public bool HasNoGroupRows => GroupRows.Count == 0;

    internal void SetInstalledGroups(IReadOnlyList<PoiGroupRow> groups)
    {
        _installedGroups = groups;
        RefreshGroupRows();
    }

    private void RefreshGroupRows()
    {
        GroupRows.Clear();
        foreach (var (request, installed) in PoiGroupRequest.Rows(_settings.Towns.Groups, [.. InstalledGroups.Select(g => g.File)]))
        {
            var row = new GroupCountRow(request, installed < 0 ? null : _installedGroups![installed], scanned: _installedGroups is not null,
                installed < 0 ? "" : GenerateSettingsText.GroupBiomeList(GroupBiomes.Of(_installedGroups![installed].Group, Mixer ?? RwgMixer.Empty)));
            row.Edited += (_, _) =>
            {
                _settings.Towns.Groups = PoiGroupRequest.Save(GroupRows.Select(r => r.Request));
                RefreshTownEstimate();
                NoteEdit();
            };
            GroupRows.Add(row);
        }
        OnPropertyChanged(nameof(HasNoGroupRows));
        OnPropertyChanged(nameof(PoiGroupsSummary));
    }

    /// <summary>The towns planned and not yet built, as the map shows them.</summary>
    public IReadOnlyList<PlannedTown> Planned
    {
        get => _state.Planned;
        set => SetState(_state.Planned, value, (state, v) => state.Planned = v, [nameof(HasPlan), nameof(CanEditTownPlan), nameof(PlanText)]);
    }

    /// <summary>The POI groups planned and not yet built, as the map shows them.</summary>
    public IReadOnlyList<GroupSite> PlannedGroups
    {
        get => _state.PlannedGroups;
        set => SetState(_state.PlannedGroups, value, (state, v) => state.PlannedGroups = v, [nameof(HasPlan), nameof(CanEditTownPlan), nameof(PlanText)]);
    }

    /// <summary>Shows a town plan with the saved sites of its groups.</summary>
    internal void ShowPlan(IReadOnlyList<PlannedTown> towns)
    {
        // Planned again on the same tiles, an organic town keeps its streets on the map until the new ones are ready.
        foreach (var town in towns.Where(t => t.Site.Land is not null))
            if (Planned.FirstOrDefault(t => ReferenceEquals(t.Site, town.Site)) is { } old
                && old.Plan.Tiles.Select(t => t.Cells).SequenceEqual(town.Plan.Tiles.Select(t => t.Cells)))
                town.Plan.Outskirts ??= old.Plan.Outskirts;
        Planned = towns;
        PlannedGroups = [.. _settings.GroupSites];
    }

    /// <summary>Adds the streets and POIs round an organic town's tiles to the plan.</summary>
    internal void ShowOutskirts(PlannedTown town, OutskirtPlan outskirts)
    {
        town.Plan.Outskirts = outskirts;
        OnPropertyChanged(nameof(PlanText));
    }

    internal void HidePlan()
    {
        Planned = [];
        PlannedGroups = [];
    }

    public bool HasPlan => Planned.Count > 0 || PlannedGroups.Count > 0;
    public bool CanEditTownPlan => CanEdit && HasPlan;

    public string PlanText => GenerateSettingsText.TownPlan(Planned.Count, Planned.Sum(t => t.Plan.Tiles.Count),
        Planned.Sum(t => t.Plan.PoiCount + (t.Plan.Outskirts?.Lots.Count ?? 0)), Planned.Sum(t => t.Plan.TraderCount), PlannedGroups, Repeats);

    /// <summary>The POIs that stay too close to the planned towns, for the world as it is now. Null for none.</summary>
    public string? SteepBanksWarning
    {
        get => _state.SteepBanksWarning;
        internal set => SetState(_state.SteepBanksWarning, value, (state, v) => state.SteepBanksWarning = v, [nameof(HasSteepBanksWarning)]);
    }

    public bool HasSteepBanksWarning => SteepBanksWarning is not null;

    /// <summary>How many POIs repeat in the planned towns, or null when they were planned without that option.</summary>
    private int? Repeats => Planned.Any(t => t.Plan.AvoidRepeats) ? Planned.Sum(t => t.Plan.CountRepeats(Prefabs, t.Plan.Outskirts)) : null;

    /// <summary>The game's prefabs, to tell the POIs of a planned town from its tiles and parts.</summary>
    internal PrefabLibrary Prefabs { get; set; } = PrefabLibrary.Empty;

    /// <summary>What the town sites stage did last.</summary>
    public string TownStatus
    {
        get => _state.TownStatus;
        set
        {
            if (!SetState(_state.TownStatus, value, (state, v) => state.TownStatus = v)) return;
            TownStatusShort = null;
            OnPropertyChanged(nameof(TownStatusLine));
            RefreshDone();
        }
    }
}
