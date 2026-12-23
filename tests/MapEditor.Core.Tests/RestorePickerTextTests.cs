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
        string text = RestorePickerText.Confirm(Zip, new("Valley", true, "saves", 4), false, "Backups", true);
        Assert.Contains("Restore Valley", text);
        Assert.Contains(Zip.Time.ToString("g"), text);
        Assert.Contains("replaces the current world", text);
        Assert.Contains("current saves stay and may not match", text);
        Assert.Contains("backed up to Backups", text);
        Assert.Contains("Open the world again", text);
        Assert.Contains("replaces the restored world", text);
    }

    [Fact]
    public void ConfirmsMissingWorldAndAllCurrentSaves()
    {
        string text = RestorePickerText.Confirm(Zip, new("Valley", false, "saves", 4), true, "Backups", false);
        Assert.Contains("world folder does not exist", text);
        Assert.Contains("replaces all 4 saves", text);
        Assert.DoesNotContain("current saves stay", text);
    }

    [Fact]
    public void ReportsSafetyZipAndLeftoverFolderAfterSuccess()
    {
        var result = new RestoreResult("Valley", "Valley", Path.Combine("Backups", "old.zip"), "staging");
        Assert.Equal("Restored Valley.\nThe files it replaced are in: old.zip\nCouldn't delete the restore folder. Delete it yourself: staging",
            RestorePickerText.Completed(result));
    }
}
