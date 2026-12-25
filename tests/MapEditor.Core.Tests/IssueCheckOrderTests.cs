using System.Text.Json;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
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
        world.ExtraFiles[WorldFiles.Level] = TestWorlds.Level(14, provider: 7);
        var library = PrefabLibrary.Of([new PrefabInfo("house", "POIs", new Int3(2, 2, 2), -1, 0, 1, [], null)]);

        var issues = WorldValidator.Validate(world, library);

        Assert.Contains(issues, issue => issue.CheckHeading == "Level file");
        var spawns = issues.Where(issue => issue.CheckHeading == "Spawn points").ToArray();
        Assert.Equal(2, spawns.Length);
        Assert.Equal(["Under water", "Outside"], spawns.Select(issue => issue.Value));
        var missing = issues.Where(issue => issue.CheckHeading == "Missing prefabs").ToArray();
        Assert.Equal(["(0, 0)", "(10, 0)"], missing.Select(issue => issue.Value));
        Assert.All(missing, issue => Assert.Equal(("missing_house", "Position"), (issue.Title, issue.ValueName)));
        Assert.All(issues, issue =>
        {
            Assert.False(string.IsNullOrWhiteSpace(issue.Subject));
            Assert.Equal(issue.Subject, issue.Title);
        });
        Assert.All(issues.GroupBy(issue => issue.CheckHeading), group =>
            Assert.Single(group.Select(issue => issue.ValueName).Distinct()));
    }

    [Fact]
    public void Missing_copies_have_their_own_rows_and_teleport_stops_in_name_then_world_order()
    {
        var world = TestWorlds.Flat(128);
        world.Prefabs.AddRange([
            new() { Name = "aardvark", Position = new Int3(-80, 40, 70) },
            new() { Name = "Barn", Position = new Int3(3, 40, 2) },
            new() { Name = "barn", Position = new Int3(0, 40, 0) },
            new() { Name = "Zoo", Position = new Int3(20, 40, 20) },
        ]);
        var library = PrefabLibrary.Of([new PrefabInfo("house", "POIs", new Int3(2, 2, 2), -1, 0, 1, [], null)]);

        var rows = WorldValidator.Validate(world, library).Where(i => i.CheckHeading == "Missing prefabs").ToArray();

        Assert.Equal(["aardvark", "Barn", "barn", "Zoo"], rows.Select(i => i.Subject));
        Assert.Equal([(0, 127), (71, 70), (68, 68), (88, 88)], rows.Select(i => (i.X!.Value, i.Z!.Value)));
        Assert.Equal(["(-80, 70)", "(3, 2)", "(0, 0)", "(20, 20)"], rows.Select(i => i.Value));
        Assert.All(rows, row =>
        {
            Assert.Equal(IssueSeverity.Warning, row.Severity);
            Assert.Equal("Position", row.ValueName);
            Assert.Equal($"{row.Subject} at {row.Value} is not in the game folder; the game will skip it.", row.Message);
        });
        // The two barns are less than 5 m apart, so they share a stop.
        var stops = TeleportList.Build(world, rows, library);
        Assert.Equal([1, 2, 1], stops.Select(stop => stop.Issues.Count));
        Assert.Equal(rows, stops.SelectMany(stop => stop.Issues));
        Assert.All(stops, stop => Assert.StartsWith("teleport ", stop.Command));
    }

    [Fact]
    public void Missing_prefab_rows_have_their_own_cap_and_count_unlisted_copies()
    {
        var world = TestWorlds.Flat(128);
        var library = PrefabLibrary.Of([new PrefabInfo("house", "POIs", new Int3(2, 2, 2), -1, 0, 1, [], null)]);
        for (int i = 0; i < WorldValidator.MaxIssues + 2; i++)
        {
            world.Prefabs.Add(new() { Name = "missing", Position = new Int3(i, 40, 0) });
            world.Prefabs.Add(new() { Name = "house", Position = new Int3(i + 100, 40, 0) });
        }

        var issues = WorldValidator.Validate(world, library);
        var rows = issues.Where(i => i.CheckHeading == "Missing prefabs").ToArray();

        Assert.Equal(WorldValidator.MaxIssues, issues.Count(i => i.CheckHeading == "Prefab bounds"));
        Assert.Equal(WorldValidator.MaxIssues + 1, rows.Length);
        Assert.All(rows[..^1], row => Assert.Equal(IssueSeverity.Warning, row.Severity));
        Assert.Equal(FormattableString.Invariant($"({WorldValidator.MaxIssues - 1}, 0)"), rows[^2].Value);
        var summary = rows[^1];
        Assert.Equal(IssueSeverity.Info, summary.Severity);
        Assert.Equal("… and 2 more missing prefabs.", summary.Message);
        Assert.Equal("2 more not listed", summary.Subject);
        Assert.Equal("Position", summary.ValueName);
        Assert.False(summary.HasLocation);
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
