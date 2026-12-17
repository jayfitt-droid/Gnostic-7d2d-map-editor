using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>The Issues tab groups rows by check (#686); the teleport list and pictures must use the same order.</summary>
public sealed class IssueCheckOrderTests
{
    private static ValidationIssue Row(string message, string? check = null, string? kind = null) =>
        new(IssueSeverity.Warning, message, Kind: kind, Check: check);

    [Fact]
    public void Each_checks_rows_come_together_in_the_order_the_checks_first_come()
    {
        var issues = new[]
        {
            Row("a1", "Road steps"),
            Row("b1", "Overlapping prefabs"),
            Row("a2", "Road steps"),
            Row("c1"),
            Row("b2", "Overlapping prefabs"),
            Row("a3", "Road steps"),
        };

        var ordered = ValidationIssue.InCheckOrder(issues);

        Assert.Equal(["a1", "a2", "a3", "b1", "b2", "c1"], ordered.Select(i => i.Message));
    }

    [Fact]
    public void A_bridge_kind_gives_its_heading_and_a_row_without_a_check_goes_under_General()
    {
        Assert.All(BridgeIssue.All, kind => Assert.NotEqual("General", Row("x", kind: kind).CheckHeading));
        Assert.Equal(BridgeIssue.All.Length, BridgeIssue.All.Select(k => Row("x", kind: k).CheckHeading).Distinct().Count());
        Assert.Equal("General", Row("x").CheckHeading);
        Assert.Equal("Road steps", Row("x", "Road steps", BridgeIssue.Footing).CheckHeading);
    }
}
