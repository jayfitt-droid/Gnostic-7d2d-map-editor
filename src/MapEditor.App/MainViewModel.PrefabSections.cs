using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.App;

public partial class MainViewModel
{
    [ObservableProperty] private ListCollectionView _prefabResults = new(Array.Empty<PrefabInfo>());

    private readonly PrefabSectionStates _prefabSectionStates = new();

    [ObservableProperty] private ListCollectionView _placedResults = new(Array.Empty<PlacedPrefabRow>());

    private readonly PrefabSectionStates _placedSectionStates = new();

    /// <summary>Whether a Placed row is selected and its section is open.</summary>
    public bool SelectedPlacedInOpenSection => SelectedPlaced is { } row && _placedSectionStates.IsExpanded(row.Section);

    private ListCollectionView CreatePrefabResultsView(Func<PrefabInfo, bool> matches)
    {
        var library = _generatorPrefabs;
        var view = new ListCollectionView(library.BrowserResults(matches));
        view.GroupDescriptions.Add(new PrefabSectionGrouping(p => library.SectionFor(((PrefabInfo)p).Name), _prefabSectionStates));
        return view;
    }

    private ListCollectionView CreatePlacedResultsView(List<PlacedPrefabRow> rows)
    {
        var view = new ListCollectionView(rows);
        using (view.DeferRefresh())
        {
            view.GroupDescriptions.Add(new PrefabSectionGrouping(row => ((PlacedPrefabRow)row).Section, _placedSectionStates));
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(PlacedPrefabRow.Name), null, StringComparison.OrdinalIgnoreCase));
        }
        return view;
    }

    private sealed class PrefabSectionHeading(PrefabSection section, PrefabSectionStates states) : ObservableObject
    {
        public PrefabSection Section { get; } = section;

        public bool IsExpanded
        {
            get => states.IsExpanded(Section);
            set => SetProperty(IsExpanded, value, expanded => states.SetExpanded(Section, expanded));
        }
    }

    private sealed class PrefabSectionGrouping(Func<object, PrefabSection> sectionOf, PrefabSectionStates states) : GroupDescription
    {
        private readonly Dictionary<PrefabSection, PrefabSectionHeading> _headings = [];

        public override object GroupNameFromItem(object item, int level, CultureInfo culture)
        {
            var section = sectionOf(item);
            if (!_headings.TryGetValue(section, out var heading))
                _headings[section] = heading = new PrefabSectionHeading(section, states);
            return heading;
        }
    }
}
