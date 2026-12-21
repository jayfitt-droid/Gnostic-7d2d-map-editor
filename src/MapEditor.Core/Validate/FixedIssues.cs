using System.Collections.Immutable;
using MapEditor.Core.Edit;

namespace MapEditor.Core.Validate;

/// <summary>Fixes recorded for the open world, with the records kept in step with undo and redo.</summary>
public sealed class FixedIssues
{
    public ImmutableArray<FixedIssue> Records { get; private set; } = [];

    public event Action? Changed;

    public void Record(FixedIssue issue, EditSession session)
    {
        if (!session.HasChanges) return;
        session.TouchState(this, () => Records, value => SetRecords((ImmutableArray<FixedIssue>)value!));
        SetRecords(Records.RemoveAll(previous => previous.SameFixAs(issue.Issue.Fix)).Add(issue));
    }

    public void Clear() => SetRecords([]);

    private void SetRecords(ImmutableArray<FixedIssue> records)
    {
        if (Records == records) return;
        Records = records;
        Changed?.Invoke();
    }
}
