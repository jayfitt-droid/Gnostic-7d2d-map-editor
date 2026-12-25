using MapEditor.Core.Messages;

namespace MapEditor.Core.IO;

public static class RestorePickerText
{
    public static (string Size, string Saves, string Mark) Summarize(RestoreZip zip) =>
        (zip.HasWorld ? WorldBackup.SizeText(zip.WorldBytes) : "saves only",
            BackupPickerText.Saves(zip.Saves, zip.SaveBytes), zip.IsBeforeRestore ? "before restore" : "");

    public static MessageBoxContent Confirm(RestoreZip zip, RestoreTarget target, bool includeSaves, string backupFolder, bool open)
    {
        List<string> replaced = [], cautions = [], notes = [];
        if (zip.HasWorld)
        {
            if (target.HasWorld) replaced.Add("This replaces the current world.");
            else notes.Add("The world folder doesn't exist now. Restore creates it.");
        }
        if (zip.HasSaves && (includeSaves || !zip.HasWorld))
        {
            if (target.Saves == 0 && target.SavesFolder is null) notes.Add("This restores the saves from the backup.");
            else
                replaced.Add(target.Saves switch
                {
                    0 => "This replaces the current saves folder.",
                    1 => "This replaces the current save.",
                    _ => $"This replaces all {BackupPickerText.SaveCount(target.Saves)} of this world.",
                });
        }
        else if (target.Saves > 0)
        {
            cautions.Add("The current saves stay and may not match the restored world.");
        }

        notes.Add($"Any current files that will be replaced are first backed up to {backupFolder}.");
        if (open && zip.HasWorld)
        {
            cautions.Add("Saving or exporting the open map to this folder replaces the restored world.");
            notes.Add("The open map stays as it is. Open the world again to see the restored version.");
        }

        return new("Restore this backup?", "The backup of ", zip.World, $" was made on {zip.Time:g}.")
        {
            BoxTitle = string.Join("\n", replaced),
            Box = string.Join("\n", cautions),
            Body = string.Join("\n\n", notes),
        };
    }

    public const string ListWarning = "Couldn't update the list of changed chunks, so a later rebuild can miss them.";

    public static string Completed(RestoreResult result)
    {
        string message = $"Restored {result.World}.";
        if (result.SafetyZip is { } safetyZip) message += $"\nThe files it replaced are in: {Path.GetFileName(safetyZip)}";
        if (result.LeftoverFolder is { } folder) message += $"\nCouldn't delete the restore folder. Delete it yourself: {folder}";
        if (result.ListError is not null) message += "\n" + ListWarning;
        return message;
    }
}
