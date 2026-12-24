namespace MapEditor.Core.Validate;

/// <summary>Which categories (<see cref="ValidationIssue.CheckHeading"/>) of the Issues list are open (#873).</summary>
public sealed class IssueCategoryStates
{
    /// <summary>A category with more rows than this starts closed, so the categories after it stay easy to reach.</summary>
    public const int MaxRowsOpen = 100;

    private readonly Dictionary<string, bool> _choices = [];
    private HashSet<string> _long = [];

    /// <summary>Takes a new result, all its rows at once. Categories opened or closed before stay that way.</summary>
    public void SetResult(IEnumerable<ValidationIssue> issues) =>
        _long = issues.CountBy(i => i.CheckHeading).Where(c => c.Value > MaxRowsOpen).Select(c => c.Key).ToHashSet();

    public bool IsExpanded(string category) => _choices.GetValueOrDefault(category, !_long.Contains(category));

    /// <summary>Opens or closes a category, by the user or for a jump to one of its rows, until <see cref="Reset"/>.</summary>
    public void SetExpanded(string category, bool expanded) => _choices[category] = expanded;

    /// <summary>Forgets the result and the choices, for another world.</summary>
    public void Reset()
    {
        _choices.Clear();
        _long = [];
    }
}
