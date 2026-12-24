using System.ComponentModel;
using System.Globalization;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using MapEditor.Core.Validate;

namespace MapEditor.App;

public partial class MainWindow
{
    private readonly IssueCategoryStates _issueCategoryStates = new();
    private readonly Dictionary<string, IssueCategoryHeading> _issueCategories = [];

    private void GroupIssuesByCheck()
    {
        // The rows come in check order (ValidationIssue.InCheckOrder): no sort, so the list, the teleport list and the pictures agree.
        CollectionViewSource.GetDefaultView(_vm.Issues).GroupDescriptions.Add(new IssueCategoryGrouping(CategoryOf));
    }

    /// <summary>Fills the Issues list with a new result. The whole result decides which categories start closed, not the rows added so far.</summary>
    private void ShowIssueRows(IReadOnlyList<ValidationIssue> issues)
    {
        _vm.Issues.Clear();
        _issueCategories.Clear();
        _issueCategoryStates.SetResult(issues);
        foreach (var issue in issues) _vm.Issues.Add(issue);
    }

    private void ResetIssueCategories()
    {
        _issueCategories.Clear();
        _issueCategoryStates.Reset();
    }

    private IssueCategoryHeading CategoryOf(ValidationIssue issue)
    {
        if (!_issueCategories.TryGetValue(issue.CheckHeading, out var category))
            _issueCategories[issue.CheckHeading] = category = new IssueCategoryHeading(issue.CheckHeading, _issueCategoryStates);
        return category;
    }

    private sealed class IssueCategoryHeading(string title, IssueCategoryStates states) : ObservableObject
    {
        public string Title { get; } = title;

        public bool IsExpanded
        {
            get => states.IsExpanded(Title);
            set => SetProperty(IsExpanded, value, expanded => states.SetExpanded(Title, expanded));
        }
    }

    private sealed class IssueCategoryGrouping(Func<ValidationIssue, IssueCategoryHeading> categoryOf) : GroupDescription
    {
        public override object GroupNameFromItem(object item, int level, CultureInfo culture) => categoryOf((ValidationIssue)item);
    }
}
