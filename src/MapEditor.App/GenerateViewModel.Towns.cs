using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- town sites ----------------------------------------------------------

    public int TownSeed
    {
        get => _settings.Towns.Seed;
        set
        {
            _settings.Towns.Seed = value;
            Changed();
        }
    }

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

    /// <summary>One row per township in the settings, for the panel's table.</summary>
    public ObservableCollection<TownRowViewModel> TownRows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTownCountAndSize))]
    private bool _showTownSpacing;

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
    }

    [ObservableProperty] private string _townRequestCount = "";
    [ObservableProperty] private string _townRequestArea = "";

    private void RefreshTownEstimate()
    {
        (TownRequestCount, TownRequestArea) = GenerateSettingsText.TownEstimate(_settings.Towns.Rows);
    }

    /// <summary>The towns planned and not yet built, as the map shows them.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlan), nameof(PlanText))]
    private IReadOnlyList<PlannedTown> _planned = [];

    public bool HasPlan => Planned.Count > 0;

    public string PlanText => Planned.Count == 0
        ? "No towns planned."
        : $"{Planned.Count} town{(Planned.Count == 1 ? "" : "s")} planned: {Planned.Sum(t => t.Plan.Tiles.Count)} street tiles, "
          + $"{Planned.Sum(t => t.Plan.PoiCount)} POIs, {Planned.Sum(t => t.Plan.TraderCount)} traders.";

    /// <summary>What the town sites stage did last.</summary>
    [ObservableProperty] private string _townStatus = "Not run yet.";
}
