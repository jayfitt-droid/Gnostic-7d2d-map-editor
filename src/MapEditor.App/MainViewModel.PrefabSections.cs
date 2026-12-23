using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.GameData;

namespace MapEditor.App;

public partial class MainViewModel
{
    [ObservableProperty] private ListCollectionView _prefabResults = new(Array.Empty<PrefabInfo>());

    private readonly PrefabSectionStates _prefabSectionStates = new();

    private ListCollectionView CreatePrefabResultsView(Func<PrefabInfo, bool> matches)
    {
        var library = _generatorPrefabs;
        var headings = new Dictionary<PrefabSection, PrefabSectionHeading>();
        PrefabSectionHeading HeadingFor(string name)
        {
            var section = library.SectionFor(name);
            if (!headings.TryGetValue(section, out var heading))
                headings[section] = heading = new PrefabSectionHeading(section, _prefabSectionStates);
            return heading;
        }

        var view = new ListCollectionView(library.BrowserResults(matches));
        view.GroupDescriptions.Add(new PrefabSectionGrouping(HeadingFor));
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

    private sealed class PrefabSectionGrouping(Func<string, PrefabSectionHeading> headingFor) : GroupDescription
    {
        public override object GroupNameFromItem(object item, int level, CultureInfo culture) =>
            headingFor(((PrefabInfo)item).Name);
    }
}
