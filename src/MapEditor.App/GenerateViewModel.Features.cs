using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;

namespace MapEditor.App;

public sealed partial class GenerateViewModel
{
    // ---- features ------------------------------------------------------------

    public int FeatureSeed
    {
        get => _settings.Features.Seed;
        set
        {
            _settings.Features.Seed = value;
            Changed();
        }
    }

    public bool MountainLakes
    {
        get => _settings.Features.MountainLakes;
        set
        {
            _settings.Features.MountainLakes = value;
            Changed();
            OnPropertyChanged(nameof(LakesAndRiversSummary));
        }
    }

    public bool LongRivers
    {
        get => _settings.Features.LongRivers;
        set
        {
            _settings.Features.LongRivers = value;
            Changed();
            OnPropertyChanged(nameof(LakesAndRiversSummary));
        }
    }

    /// <summary>The most river stamps in one long river.</summary>
    public int RiverSegments
    {
        get => _settings.Features.RiverSegments;
        set
        {
            _settings.Features.RiverSegments = Math.Clamp(value, 1, 40);
            Changed();
            OnPropertyChanged(nameof(LakesAndRiversSummary));
        }
    }

    /// <summary>One row per feature kind, for the panel's table.</summary>
    public ObservableCollection<FeatureRowViewModel> FeatureRows { get; } = [];

    public string LakesAndRiversSummary => GenerateSettingsText.LakesAndRivers(MountainLakes, LongRivers, RiverSegments);

    public string? SharedFeatureGameCounts { get; private set; }
    public bool ShowFeatureGameNotes => SharedFeatureGameCounts is null;

    /// <summary>
    /// Rebuilds the feature table, filling any kind the settings lack from rwgmixer (once rwgmixer is read, the rows
    /// are kept in the settings so edits stick).
    /// </summary>
    public void RefreshFeatureRows(RwgMixer mixer)
    {
        if (mixer.Townships.Count > 0 || _settings.Features.Rows.Count > 0)
            _settings.Features.Rows = FeatureStage.RowsFor(_settings.Features, mixer);
        FeatureRows.Clear();
        foreach (var row in FeatureStage.RowsFor(_settings.Features, mixer))
        {
            var vm = new FeatureRowViewModel(row, mixer.FeatureRule(FeatureStage.Plural(row.Kind)).Counts);
            vm.Edited += (_, _) => NoteEdit();
            FeatureRows.Add(vm);
        }
        SharedFeatureGameCounts = GenerateSettingsText.SharedFeatureGameCounts(FeatureRows.Select(row => row.GameCounts));
        OnPropertyChanged(nameof(SharedFeatureGameCounts));
        OnPropertyChanged(nameof(ShowFeatureGameNotes));
        RefreshGenerateAll();
    }

    public IReadOnlyList<FeatureKind> FeatureKinds { get; } = FeatureStage.Order;

    /// <summary>What a click on empty ground places with the Place features tool.</summary>
    [ObservableProperty] private FeatureKind _placeKind = FeatureKind.Lake;

    /// <summary>What the features stage did last.</summary>
    [ObservableProperty] private string _featureStatus = "Not run yet.";

    /// <summary>The feature picked on the map.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedFeature), nameof(SelectedFeatureText))]
    private Feature? _selectedFeature;

    public bool HasSelectedFeature => SelectedFeature is not null;

    public string SelectedFeatureText => SelectedFeature is { } f
        ? $"{FeatureRowViewModel.NameOf(f.Kind)}{(f.Chain != 0 ? $" (long river, {_settings.PlacedFeatures.Count(e => e.Chain == f.Chain)} stamps)" : "")}, "
          + $"{f.Size:0} m{(f.WaterLevel > 0 ? $", water at {f.WaterLevel} m" : ", dry")}"
        : "";

    public int FeatureCount => StagePlacementCounts.DrawnFeatureStamps(_settings.PlacedFeatures);

    public void RefreshFeatures()
    {
        if (SelectedFeature is { } f && (!f.Drawn || !_settings.PlacedFeatures.Contains(f))) SelectedFeature = null;
        OnPropertyChanged(nameof(FeatureCount));
        OnPropertyChanged(nameof(SelectedFeatureText));
    }
}
