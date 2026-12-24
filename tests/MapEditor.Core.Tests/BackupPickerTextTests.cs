using System.Globalization;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class BackupPickerTextTests
{
    [Theory]
    // \s: some versions of the culture data put a narrow no-break space before PM.
    [InlineData("en-US", "12/23/2026", @"^4:18\sPM$")]
    [InlineData("de-DE", "23.12.2026", "^16:18$")]
    public void Dates_follow_the_region_settings(string culture, string date, string time)
    {
        var modified = new DateTime(2026, 12, 23, 16, 18, 0);
        var region = CultureInfo.GetCultureInfo(culture);

        Assert.Equal(date, BackupPickerText.Date(modified, region));
        Assert.Matches(time, BackupPickerText.Time(modified, region));
    }

    private const long MB = 1L << 20;

    [Theory]
    [InlineData(0, 0L, "no saves")]
    [InlineData(1, 31 * MB, "1 save \u00b7 31 MB")]
    [InlineData(2, null, "2 saves \u00b7 size unknown")]
    [InlineData(null, 31 * MB, "saves unknown")]
    public void Shows_each_worlds_save_state(int? saves, long? bytes, string expected) =>
        Assert.Equal(expected, BackupPickerText.Saves(saves, bytes));

    [Theory]
    [InlineData(false, "531 MB before compression", "")]
    [InlineData(true, "591 MB before compression", "2 saves \u00b7 60 MB")]
    public void Adds_save_bytes_to_the_zip_total_only_when_included(bool includeSaves, string beforeCompression, string included) =>
        Assert.Equal(("2 ZIP files", beforeCompression, included),
            BackupPickerText.Summarize([World(267, 31, 1), World(264, 29, 1)], includeSaves));

    [Fact]
    public void Marks_partial_counts_and_sizes_independently()
    {
        Assert.Equal(("2 ZIP files", "at least 37 MB before compression", "at least 1 save \u00b7 7 MB"),
            BackupPickerText.Summarize([World(30, 7, 1), World(null, 0, null)], true));
        Assert.Equal(("2 ZIP files", "at least 35 MB before compression", "2 saves \u00b7 at least 5 MB"),
            BackupPickerText.Summarize([World(20, 5, 1), World(10, null, 1)], true));
        Assert.Equal(("1 ZIP file", "10 MB before compression", ""),
            BackupPickerText.Summarize([World(10, null, null)], false));
    }

    [Fact]
    public void Shows_zero_for_an_empty_selection() =>
        Assert.Equal(("0 ZIP files", "0 KB before compression", "0 saves \u00b7 0 KB"),
            BackupPickerText.Summarize([], true));

    private static BackupWorld World(long? size, long? saveSize, int? saves) =>
        new("World", "", default, size * MB, saveSize * MB, saves);
}
