namespace MapEditor.Core.GameData;

/// <summary>Session expansion choices and temporary overrides for the current prefab search.</summary>
public sealed class PrefabSectionStates
{
    private readonly Dictionary<PrefabSection, bool> _session = [];
    private readonly HashSet<PrefabSection> _closedDuringSearch = [];
    private string[] _searchWords = [];

    public IReadOnlyList<string> SearchWords => _searchWords;

    public void SetSearch(string search)
    {
        string[] words = search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (_searchWords.SequenceEqual(words, StringComparer.OrdinalIgnoreCase)) return;

        _searchWords = words;
        _closedDuringSearch.Clear();
    }

    public bool IsExpanded(PrefabSection section) => _searchWords.Length > 0
        ? !_closedDuringSearch.Contains(section)
        : _session.GetValueOrDefault(section, section.Source == PrefabSources.Game);

    public void SetExpanded(PrefabSection section, bool expanded)
    {
        if (_searchWords.Length == 0) _session[section] = expanded;
        else if (expanded) _closedDuringSearch.Remove(section);
        else _closedDuringSearch.Add(section);
    }
}
