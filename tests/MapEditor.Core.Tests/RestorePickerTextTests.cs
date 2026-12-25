using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

public sealed class RestorePickerTextTests
{
    private static readonly RestoreZip Zip = new("backup.zip", "Valley", new DateTime(2026, 3, 4, 5, 6, 8),
        2048, 1024, 1, HasWorld: true, HasSaves: true, IsBeforeRestore: false);

    [Fact]
    public void MarksSavesOnlyAndBeforeRestore()
    {
        var summary = RestorePickerText.Summarize(Zip with { HasWorld = false, IsBeforeRestore = true });
        Assert.Equal(("saves only", "1 save \u00b7 1 KB", "before restore"), summary);
    }

    [Fact]
    public void ConfirmsWorldOnlyWithCurrentSavesAndAnOpenMap()
    {
        var text = RestorePickerText.Confirm(Zip, new("Valley", true, "saves", 4), false, "Backups", true);
        Assert.Equal("Valley", text.Name);
        Assert.Equal($"The backup of Valley was made on {Zip.Time:g}.", text.Line);
        Assert.Equal("This replaces the current world.", text.BoxTitle);
        Assert.Contains("current saves stay and may not match", text.Box);
        Assert.Contains("replaces the restored world", text.Box);
        Assert.Contains("backed up to Backups", text.Body);
        Assert.Contains("Open the world again", text.Body);
    }

    [Fact]
    public void ConfirmsMissingWorldAndAllCurrentSaves()
    {
        var text = RestorePickerText.Confirm(Zip, new("Valley", false, "saves", 4), true, "Backups", false);
        Assert.Contains("world folder doesn't exist", text.Body);
        Assert.Equal("This replaces all 4 saves of this world.", text.BoxTitle);
        Assert.DoesNotContain("current saves stay", text.ToText());
    }

    [Fact]
    public void ConfirmsTheWorldAndTheSavesItReplaces()
    {
        Assert.Equal("This replaces the current world.\nThis replaces the current save.",
            RestorePickerText.Confirm(Zip, new("Valley", true, "saves", 1), true, "Backups", false).BoxTitle);
        Assert.Equal("This replaces the current world.\nThis replaces the current saves folder.",
            RestorePickerText.Confirm(Zip, new("Valley", true, "saves", 0), true, "Backups", false).BoxTitle);
        var nothingReplaced = RestorePickerText.Confirm(Zip, new("Valley", false, null, 0), true, "Backups", false);
        Assert.Equal("", nothingReplaced.BoxTitle + nothingReplaced.Box);
        Assert.Contains("This restores the saves from the backup.", nothingReplaced.Body);
    }

    [Fact]
    public void ReportsSafetyZipAndLeftoverFolderAfterSuccess()
    {
        var result = new RestoreResult("Valley", "Valley", Path.Combine("Backups", "old.zip"), "staging");
        Assert.Equal("Restored Valley.\nThe files it replaced are in: old.zip\nCouldn't delete the restore folder. Delete it yourself: staging",
            RestorePickerText.Completed(result));
    }
}
