using System.Globalization;
using MapEditor.Core.Messages;

namespace MapEditor.Core.Tests;

public sealed class MessageLogTests
{
    private DateTime _now = new(2026, 11, 27, 14, 5, 0);

    private MessageLog NewLog() => new(() => _now);

    [Fact]
    public void AddsLinesOldestFirstWithTimeAndKind()
    {
        var log = NewLog();
        log.Add("Opened the world.");
        _now = _now.AddMinutes(1);
        log.Add("Autosave failed: disk full", MessageKind.Error);

        Assert.Collection(log.Lines,
            first =>
            {
                Assert.Equal("Opened the world.", first.Text);
                Assert.Equal(MessageKind.Normal, first.Kind);
                Assert.Equal(new DateTime(2026, 11, 27, 14, 5, 0), first.Time);
            },
            second =>
            {
                Assert.Equal("Autosave failed: disk full", second.Text);
                Assert.Equal(MessageKind.Error, second.Kind);
                Assert.Equal("14:06", second.FormatTime(CultureInfo.InvariantCulture));
            });
    }

    [Fact]
    public void EmptyTextAddsNothing()
    {
        var log = NewLog();
        Assert.Null(log.Add(""));
        Assert.Null(log.Add("   ", MessageKind.Error));
        Assert.Empty(log.Lines);
    }

    [Fact]
    public void ProgressFromTheSameSourceUpdatesOneLine()
    {
        var log = NewLog();
        log.Add("Drawing the map image...", MessageKind.Progress, "map image");
        _now = _now.AddSeconds(30);
        log.Add("Drawing the map image... 40%", MessageKind.Progress, "map image");
        log.Add("Drawing the map image... 100%", MessageKind.Progress, "map image");

        var line = Assert.Single(log.Lines);
        Assert.Equal("Drawing the map image... 100%", line.Text);
        Assert.Equal(_now, line.Time);
    }

    [Theory]
    // Progress from another source adds its own line.
    [InlineData("Drawing the map image... 10%", MessageKind.Progress, "map image")]
    // Routine lines do not end a progress line.
    [InlineData("Autosaved at 14:05.", MessageKind.Routine, null)]
    public void ProgressCanUpdateItsLineAfterAnUnrelatedLine(string text, MessageKind kind, string? source)
    {
        var log = NewLog();
        log.Add("Picture 1 of 3...", MessageKind.Progress, "pictures");
        log.Add(text, kind, source);
        log.Add("Picture 2 of 3...", MessageKind.Progress, "pictures");

        Assert.Equal(["Picture 2 of 3...", text], log.Lines.Select(l => l.Text));
    }

    [Fact]
    public void AnOrdinaryLineEndsAProgressLine()
    {
        var log = NewLog();
        log.Add("Drawing the map image... 100%", MessageKind.Progress, "map image");
        log.Add("Map image saved.");
        log.Add("Drawing the map image... 5%", MessageKind.Progress, "map image");

        Assert.Equal(["Drawing the map image... 100%", "Map image saved.", "Drawing the map image... 5%"],
            log.Lines.Select(l => l.Text));
    }

    [Fact]
    public void KeepsOnlyTheLastThousandLines()
    {
        var log = NewLog();
        for (int i = 1; i <= MessageLog.MaxLines + 5; i++) log.Add($"Message {i}");

        Assert.Equal(1000, MessageLog.MaxLines);
        Assert.Equal(MessageLog.MaxLines, log.Lines.Count);
        Assert.Equal("Message 6", log.Lines[0].Text);
        Assert.Equal("Message 1005", log.Lines[^1].Text);
    }

    [Fact]
    public void ClearEmptiesTheLog()
    {
        var log = NewLog();
        log.Add("One");
        log.Add("Two", MessageKind.Warning);
        log.Clear();
        Assert.Empty(log.Lines);
    }

    [Fact]
    public void CountsTrackProgressTrimAndClear()
    {
        var log = NewLog();
        Assert.False(log.HasLines);
        Assert.False(log.HasIssues);
        log.Add("Warning", MessageKind.Warning);
        log.Add("Error", MessageKind.Error);
        log.Add("Another warning", MessageKind.Warning);
        log.Add("Another error", MessageKind.Error);
        Assert.Equal("2 warnings", log.WarningText);
        Assert.Equal("2 errors", log.ErrorText);

        log.Add("Started", MessageKind.Progress);
        log.Add("Halfway", MessageKind.Progress);
        Assert.Equal(5, log.LineCount);
        Assert.True(log.HasLines);
        Assert.True(log.HasIssues);
        Assert.Equal(2, log.WarningCount);
        Assert.Equal(2, log.ErrorCount);

        for (int i = 0; i < MessageLog.MaxLines - 3; i++) log.Add("Normal");
        Assert.Equal(MessageLog.MaxLines, log.LineCount);
        Assert.Equal("1 warning", log.WarningText);
        Assert.Equal("1 error", log.ErrorText);

        log.Clear();
        Assert.Equal(0, log.LineCount);
        Assert.Equal(0, log.WarningCount);
        Assert.Equal(0, log.ErrorCount);
        Assert.False(log.HasLines);
        Assert.False(log.HasIssues);
    }

    [Fact]
    public void PublishesCountChangesAfterTheLogHasBeenUpdated()
    {
        var log = NewLog();
        var changes = new HashSet<string?>();
        log.PropertyChanged += (_, e) =>
        {
            Assert.Equal(log.Lines.Count, log.LineCount);
            Assert.Equal(log.Lines.Count(line => line.Kind == MessageKind.Warning), log.WarningCount);
            Assert.Equal(log.Lines.Count(line => line.Kind == MessageKind.Error), log.ErrorCount);
            changes.Add(e.PropertyName);
        };

        log.Add("Warning", MessageKind.Warning);
        Assert.Subset(changes, new HashSet<string?>([nameof(log.LineCount), nameof(log.WarningCount), nameof(log.WarningText),
            nameof(log.HasLines), nameof(log.HasIssues)]));
        changes.Clear();
        log.Add("Error", MessageKind.Error);
        Assert.Subset(changes, new HashSet<string?>([nameof(log.LineCount), nameof(log.ErrorCount), nameof(log.ErrorText)]));
        changes.Clear();
        log.Clear();
        Assert.Subset(changes, new HashSet<string?>([nameof(log.LineCount), nameof(log.WarningCount), nameof(log.WarningText),
            nameof(log.ErrorCount), nameof(log.ErrorText), nameof(log.HasLines), nameof(log.HasIssues)]));
    }

    [Fact]
    public void ProgressReplacesTheIconAndNamesWithTheLine()
    {
        var log = NewLog();
        log.Add("Opening first", MessageKind.Progress, "open", MessageIcon.Open, ["first"]);
        var names = new[] { "second" };
        log.Add("Opened second", MessageKind.Progress, "open", MessageIcon.Done, names);
        names[0] = "different";

        var line = Assert.Single(log.Lines);
        Assert.Equal(MessageIcon.Done, line.Icon);
        Assert.Equal(["second"], line.Names);
        Assert.Equal([("Opened ", false), ("second", true)], line.TextParts());
    }

    [Fact]
    public void OverlappingAndRepeatedNamesPreserveAllText()
    {
        var log = NewLog();
        const string text = "Missing POIs kept: cabin_04 (2), farm_11 (1), cabin_04 (1)";
        var line = log.Add(text, names: ["farm_11", "cabin", "cabin_04", "bin_04", "cabin_04", "", "absent"])!;

        var parts = line.TextParts().ToArray();
        Assert.Equal(text, string.Concat(parts.Select(part => part.Text)));
        Assert.Equal([("Missing POIs kept: ", false), ("cabin_04", true), (" (2), ", false), ("farm_11", true),
            (" (1), ", false), ("cabin_04", true), (" (1)", false)], parts);
    }

    [Fact]
    public void CopyTextHasTheTimeAndMarksErrorsAndWarnings()
    {
        var log = NewLog();
        log.Add("Saved the project.", icon: MessageIcon.Done, names: ["project"]);
        log.Add("Couldn't save the tour setting.", MessageKind.Warning);
        log.Add("Autosave failed: disk full", MessageKind.Error);
        log.Add("Autosaved at 14:05.", MessageKind.Routine);

        string nl = Environment.NewLine;
        Assert.Equal(
            $"14:05  Saved the project.{nl}14:05  Warning: Couldn't save the tour setting.{nl}"
            + $"14:05  Error: Autosave failed: disk full{nl}14:05  Autosaved at 14:05.{nl}",
            MessageLog.CopyText(log.Lines, CultureInfo.InvariantCulture));
        Assert.Equal($"14:05  Error: Autosave failed: disk full{nl}",
            MessageLog.CopyText([log.Lines[2]], CultureInfo.InvariantCulture));
    }
}
