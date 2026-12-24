using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

public sealed class IssueCategoryStatesTests
{
    private const string Missing = "Missing prefabs", Steps = "Road steps";

    private static IEnumerable<ValidationIssue> Rows(string check, int count) =>
        Enumerable.Range(0, count).Select(i => new ValidationIssue(IssueSeverity.Warning, $"{check} {i}", Check: check));

    private static IssueCategoryStates With(params IEnumerable<ValidationIssue>[] rows)
    {
        var states = new IssueCategoryStates();
        states.SetResult(rows.SelectMany(r => r));
        return states;
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(100, true)]
    [InlineData(101, false)]
    public void A_category_starts_open_up_to_100_rows(int count, bool open) =>
        Assert.Equal(open, With(Rows(Missing, count)).IsExpanded(Missing));

    [Fact]
    public void Each_category_counts_its_own_rows()
    {
        var states = With(Rows(Steps, 60), Rows(Missing, 312), Rows("Spawn points", 60));

        Assert.False(states.IsExpanded(Missing));
        Assert.True(states.IsExpanded(Steps));
        Assert.True(states.IsExpanded("Spawn points"));
    }

    [Fact]
    public void Without_a_choice_the_default_follows_the_new_result()
    {
        var states = With(Rows(Missing, 101));

        states.SetResult(Rows(Missing, 100));
        Assert.True(states.IsExpanded(Missing));
        states.SetResult(Rows(Missing, 101));
        Assert.False(states.IsExpanded(Missing));
    }

    [Fact]
    public void The_users_choice_wins_and_survives_new_results()
    {
        var states = With(Rows(Missing, 312), Rows(Steps, 3));
        states.SetExpanded(Missing, true);
        states.SetExpanded(Steps, false);
        Assert.True(states.IsExpanded(Missing));
        Assert.False(states.IsExpanded(Steps));

        states.SetResult([]);
        states.SetResult(Rows(Missing, 311).Concat(Rows(Steps, 2)));
        Assert.True(states.IsExpanded(Missing));
        Assert.False(states.IsExpanded(Steps));
    }

    [Fact]
    public void Opening_a_category_for_a_jump_leaves_the_others_and_lasts()
    {
        var states = With(Rows(Missing, 312), Rows(Steps, 200));
        states.SetExpanded(Steps, false);

        states.SetExpanded(Steps, true);
        Assert.True(states.IsExpanded(Steps));
        Assert.False(states.IsExpanded(Missing));

        states.SetResult(Rows(Missing, 312).Concat(Rows(Steps, 199)));
        Assert.True(states.IsExpanded(Steps));
    }

    [Fact]
    public void Reset_forgets_the_choices_and_the_result()
    {
        var states = With(Rows(Missing, 312), Rows(Steps, 3));
        states.SetExpanded(Steps, false);

        states.Reset();
        Assert.True(states.IsExpanded(Steps));
        Assert.True(states.IsExpanded(Missing));

        states.SetResult(Rows(Missing, 312).Concat(Rows(Steps, 3)));
        Assert.False(states.IsExpanded(Missing));
        Assert.True(states.IsExpanded(Steps));
    }
}
