using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;

namespace MapEditor.App;

public partial class MainViewModel
{
    [ObservableProperty] private ListCollectionView _prefabResults = new(Array.Empty<PrefabInfo>());

    /// <summary>One heading per section, kept for the session so a closed section stays closed when the list refreshes.</summary>
    private readonly Dictionary<PrefabSection, PrefabSectionHeading> _prefabSections = [];

    private ListCollectionView CreatePrefabResultsView(Func<PrefabInfo, bool> matches)
    {
        var library = _generatorPrefabs;
        var view = new ListCollectionView(library.BrowserResults(matches));
        view.GroupDescriptions.Add(new PrefabSectionGrouping(name => HeadingFor(library.SectionFor(name))));
        return view;
    }

    private PrefabSectionHeading HeadingFor(PrefabSection section)
    {
        if (!_prefabSections.TryGetValue(section, out var heading))
            _prefabSections[section] = heading = new PrefabSectionHeading(section);
        return heading;
    }

    private sealed partial class PrefabSectionHeading(PrefabSection section) : ObservableObject
    {
        public PrefabSection Section { get; } = section;

        [ObservableProperty] private bool _isExpanded = true;
    }

    private sealed class PrefabSectionGrouping(Func<string, PrefabSectionHeading> headingFor) : GroupDescription
    {
        public override object GroupNameFromItem(object item, int level, CultureInfo culture) =>
            headingFor(((PrefabInfo)item).Name);
    }
}
