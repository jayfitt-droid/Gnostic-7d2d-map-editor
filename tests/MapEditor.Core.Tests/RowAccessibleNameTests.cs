using System.Text.Json;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Model;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>What a screen reader says for the rows of the Placed and Issues tabs and Export World (#892).</summary>
public sealed class RowAccessibleNameTests
{
    [Fact]
    public void Placed_row_reads_the_name_biome_and_location()
    {
        var prefab = new PrefabInstance { Name = "house_old_01", Position = new Int3(-40, 0, -27) };
        var desert = BiomeTable.Vanilla.FindByColor(0xFFE477);
        Assert.NotNull(desert);
        var row = new PlacedPrefabRow(prefab, null, desert);

        Assert.Equal($"{row.FriendlyName}, Desert, 40 W, 27 S", row.AccessibleName);
        Assert.Equal($"{row.FriendlyName}, Unknown biome, 40 W, 27 S", (row with { BiomeInfo = null }).AccessibleName);
    }

    [Theory]
    [InlineData(IssueSeverity.Error, "Error")]
    [InlineData(IssueSeverity.Warning, "Warning")]
    [InlineData(IssueSeverity.Info, "Info")]
    public void Issue_reads_the_severity_title_and_message(IssueSeverity severity, string word)
    {
        const string message = "The world has no biomes.";
        var issue = new ValidationIssue(severity, message);

        Assert.Equal($"{word}: {message}", issue.AccessibleName);
        Assert.Equal($"{word}: No biome map. {message}", (issue with { Subject = "No biome map" }).AccessibleName);
    }

    [Theory]
    [InlineData("No biome map.", "Warning: No biome map. The world has no biomes.")]
    [InlineData("The world has no biomes.", "Warning: The world has no biomes.")]
    public void Issue_has_no_double_full_stop_or_repeated_message(string subject, string expected) =>
        Assert.Equal(expected, new ValidationIssue(IssueSeverity.Warning, "The world has no biomes.", Subject: subject).AccessibleName);

    [Fact]
    public void Issue_text_is_not_serialized() =>
        Assert.DoesNotContain(nameof(ValidationIssue.AccessibleName),
            JsonSerializer.Serialize(new ValidationIssue(IssueSeverity.Warning, "Message", Subject: "Subject")));

    [Fact]
    public void Tour_stop_reads_the_name_and_detail() =>
        Assert.Equal("Town 1, 3 POIs", new TourStop("Town 1", "3 POIs", 0, 0, (0, 0, null)).AccessibleName);

    [Theory]
    [InlineData("", "Pin")]
    [InlineData("Fix this door", "Fix this door")]
    public void Pin_reads_the_note_and_coordinates(string note, string expected)
    {
        var row = new PinRow(new GameLinkPin(Guid.NewGuid(), -16, 70, 81, 0, "World", "Save", DateTimeOffset.UnixEpoch, note));

        Assert.Equal($"{expected}, X -16, Y 70, Z 81", row.AccessibleName);
    }
}
