namespace MapEditor.Core.IO;

public static class RestorePickerText
{
    public static (string Size, string Saves, string Mark) Summarize(RestoreZip zip) =>
        (zip.HasWorld ? WorldBackup.SizeText(zip.WorldBytes) : "saves only",
            BackupPickerText.Saves(zip.Saves, zip.SaveBytes), zip.IsBeforeRestore ? "before restore" : "");

    public static string Confirm(RestoreZip zip, RestoreTarget target, bool includeSaves, string backupFolder, bool open)
    {
        var lines = new List<string> { $"Restore {zip.World} from the backup made on {zip.Time:g}?" };
        if (zip.HasWorld)
            lines.Add(target.HasWorld ? "This replaces the current world." : "The world folder does not exist now. Restore creates it.");
        if (zip.HasSaves && (includeSaves || !zip.HasWorld))
        {
            lines.Add(target.Saves switch
            {
                0 when target.SavesFolder is null => "This restores the saves from the backup.",
                0 => "This replaces the current saves folder.",
                1 => "This replaces the current save.",
                _ => $"This replaces all {BackupPickerText.SaveCount(target.Saves)} of this world.",
            });
        }
        else if (target.Saves > 0)
        {
            lines.Add("The current saves stay and may not match the restored world.");
        }

        lines.Add($"Any current files that will be replaced are first backed up to {backupFolder}.");
        if (open && zip.HasWorld)
            lines.Add("The open map stays as it is. Open the world again to see the restored version. Saving or exporting the open map to this folder replaces the restored world.");

        return string.Join("\n\n", lines);
    }

    public static string Completed(RestoreResult result)
    {
        string message = $"Restored {result.World}.";
        if (result.SafetyZip is { } safetyZip) message += $"\nThe files it replaced are in: {Path.GetFileName(safetyZip)}";
        if (result.LeftoverFolder is { } folder) message += $"\nCouldn't delete the restore folder. Delete it yourself: {folder}";
        return message;
    }
}
