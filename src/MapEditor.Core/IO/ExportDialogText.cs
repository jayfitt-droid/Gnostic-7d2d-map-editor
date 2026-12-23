namespace MapEditor.Core.IO;

public static class ExportDialogText
{
    public enum DestinationKind { Neutral, Warning, Error }

    public readonly record struct DestinationMessage(
        DestinationKind Kind, string BeforeName, string? Name = null, string? AfterName = null);

    public static DestinationMessage Destination(string? folder, ExportFolderState state)
    {
        if (folder is null)
            return new(DestinationKind.Neutral, "Enter a name that can be used as a folder name, and a location.");

        string name = Path.GetFileName(folder);
        return state switch
        {
            ExportFolderState.HasWorld => new(DestinationKind.Warning,
                "A world named ", name, " already exists here. Exporting will replace it."),
            ExportFolderState.HasOtherFiles => new(DestinationKind.Warning,
                $"'{name}' already has files in it. The world files will be added alongside them."),
            ExportFolderState.CannotRead => new(DestinationKind.Error,
                $"Cannot read the folder '{name}'. Choose another location or name."),
            _ => new(DestinationKind.Neutral, $"Exports to {folder}"),
        };
    }

    public static string NewPlaytestNote(string save, bool saveExists) => saveExists
        ? $"Gnostic backs up \u201c{save}\u201d and deletes the old save. " +
          "The game creates a new save with the same name from the exported world. Your player starts fresh."
        : $"The game creates \u201c{save}\u201d from the exported world.";

    public static (string Errors, string Warnings) ValidationCounts(int errors, int warnings) =>
        (Plural(errors, "error"), Plural(warnings, "warning"));

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
