using System.Text.Json;
using MapEditor.Core.GameData;
using MapEditor.Core.Model;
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

    [Fact]
    public void A_varied_world_gives_each_row_a_title_and_each_check_one_value_name()
    {
        var world = TestWorlds.Flat(128, 30, water: true);
        world.Water![64, 64] = 32;
        world.Spawns.Add(new SpawnPoint { X = 0, Y = 31, Z = 0 });
        world.Spawns.Add(new SpawnPoint { X = 100, Y = 31, Z = 0 });
        world.Prefabs.Add(new PrefabInstance { Name = "missing_house", Position = new Int3(0, 30, 0) });
        world.Prefabs.Add(new PrefabInstance { Name = "missing_house", Position = new Int3(10, 30, 0) });
        var library = PrefabLibrary.Of([new PrefabInfo("house", "POIs", new Int3(2, 2, 2), -1, 0, 1, [], null)]);

        var issues = WorldValidator.Validate(world, library, hasLevelTemplate: false);

        Assert.Contains(issues, issue => issue.CheckHeading == "Level file");
        var spawns = issues.Where(issue => issue.CheckHeading == "Spawn points").ToArray();
        Assert.Equal(2, spawns.Length);
        Assert.Equal(["Under water", "Outside"], spawns.Select(issue => issue.Value));
        var missing = Assert.Single(issues, issue => issue.CheckHeading == "Missing prefabs");
        Assert.Equal(("missing_house", "2\u00D7", "Count"), (missing.Title, missing.Value, missing.ValueName));
        Assert.All(issues, issue =>
        {
            Assert.False(string.IsNullOrWhiteSpace(issue.Subject));
            Assert.Equal(issue.Subject, issue.Title);
        });
        Assert.All(issues.GroupBy(issue => issue.CheckHeading), group =>
            Assert.Single(group.Select(issue => issue.ValueName).Distinct()));
    }

    [Fact]
    public void Row_metadata_does_not_change_issue_json()
    {
        var original = Row("Full message");
        var issue = new ValidationIssue(original.Severity, original.Message, Subject: "Short title", Value: "2 m", ValueName: "Depth");

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(issue));
        Assert.Equal("Full message", original.Title);
        Assert.Equal("Full message", json.RootElement.GetProperty(nameof(ValidationIssue.Message)).GetString());
        foreach (string name in new[] { nameof(ValidationIssue.Subject), nameof(ValidationIssue.Value), nameof(ValidationIssue.ValueName), nameof(ValidationIssue.Title) })
            Assert.False(json.RootElement.TryGetProperty(name, out _), $"{name} is row metadata and should not be serialized.");
        Assert.Equal("Short title", issue.Title);
    }
}
