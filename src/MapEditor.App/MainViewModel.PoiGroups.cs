using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.App.Map;
using MapEditor.Core.Ops;

namespace MapEditor.App;

public partial class MainViewModel
{
    private IReadOnlyList<PoiGroupRow> _groupRows = [];
    private bool _modGroupsOff;
    [ObservableProperty] private IReadOnlyList<PoiGroupRow> _groupResults = [];
    [ObservableProperty] private string _groupResultsText = "";
    [ObservableProperty] private string _groupEmptyText = "";
    [ObservableProperty] private PoiGroupRow? _selectedGroup;
    [ObservableProperty] private PoiGroupPlan? _groupPlan;

    public bool BrowsingGroups => PrefabCategory == "Groups";
    public bool BrowsingPrefabs => !BrowsingGroups;
    public string PrefabSearchHint => BrowsingGroups ? "Search by name, mod or trader" : "Search by name, tag or zone";
    public bool ShowPrefabFlatten => SelectedGroup is null;
    public bool ShowPrefabAddParts => IsPrefabsTool && SelectedGroup is null;
    public bool ShowGroupPreview => SelectedGroup is not null;

    internal void ShowStatusHint(string text) => SetProperty(ref _status, text, nameof(Status));

    public void SetGroupRows(IReadOnlyList<PoiGroupRow> rows, bool modsOff)
    {
        _modGroupsOff = modsOff;
        SelectedGroup = null;
        _groupRows = rows;
        RefreshGroupResults();
    }

    public void AddGroupRow(PoiGroupRow row)
    {
        _groupRows = [.. _groupRows, row];
        RefreshGroupResults();
    }

    private void RefreshGroupResults()
    {
        var words = PrefabSearch.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        GroupResults = _groupRows.Where(row => words.All(word =>
            new[] { row.Name, row.FileName, row.Mod }.Concat(row.Group.Traders)
                .Any(value => value.Contains(word, StringComparison.OrdinalIgnoreCase))))
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase).ToArray();
        if (SelectedGroup is not null && !GroupResults.Contains(SelectedGroup)) SelectedGroup = null;

        int files = _groupRows.Count(row => row.FromFile);
        int mods = _groupRows.Where(row => !row.FromFile).Select(row => row.Mod).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var sources = new List<string>();
        if (mods > 0) sources.Add($"{mods:N0} {(mods == 1 ? "mod" : "mods")}");
        if (files > 0) sources.Add($"{files:N0} {(files == 1 ? "file" : "files")}");
        string count = GroupResults.Count == _groupRows.Count ? $"{GroupResults.Count:N0}" : $"{GroupResults.Count:N0} of {_groupRows.Count:N0}";
        GroupResultsText = $"{count} {(_groupRows.Count == 1 ? "group" : "groups")}" +
            (sources.Count > 0 ? " from " + string.Join(" and ", sources) : "");
        GroupEmptyText = GroupResults.Count > 0 ? "" : _groupRows.Count == 0
            ? (_modGroupsOff ? "Use prefabs from Mods is off in Settings, so groups from mods are hidden." : "No installed mod has groups.")
              + " Use Load group from file... to open one."
            : "No groups match the search.";
    }

    partial void OnSelectedGroupChanged(PoiGroupRow? value)
    {
        GroupPlan = null;
        if (value is not null)
        {
            EndReplacement();
            SelectedPrefabInfo = null;
            SelectedTool = EditorTool.Prefab;
        }
        OnPropertyChanged(nameof(ShowPrefabFlatten));
        OnPropertyChanged(nameof(ShowPrefabAddParts));
        OnPropertyChanged(nameof(ShowGroupPreview));
        UpdateGroupCard();
    }

    partial void OnGroupPlanChanged(PoiGroupPlan? value) => UpdateGroupCard();

    private void UpdateGroupCard()
    {
        OnPropertyChanged(nameof(CardInstruction));
        OnPropertyChanged(nameof(CardFactLines));
        OnPropertyChanged(nameof(CardFacts));
    }
}
