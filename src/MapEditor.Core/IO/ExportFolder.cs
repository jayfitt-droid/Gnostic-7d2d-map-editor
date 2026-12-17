namespace MapEditor.Core.IO;

public enum ExportFolderState { EmptyOrMissing, HasWorld, HasOtherFiles, CannotRead }

/// <summary>Checks the destination shown in the Export World dialog.</summary>
public static class ExportFolder
{
    /// <summary>Checks a full destination path without changing its contents.</summary>
    public static ExportFolderState Check(string folder)
    {
        try
        {
            if (File.Exists(Path.Combine(folder, WorldFiles.Height)))
                return ExportFolderState.HasWorld;
            if ((File.GetAttributes(folder) & FileAttributes.Directory) == 0)
                return ExportFolderState.EmptyOrMissing;
            return Directory.EnumerateFileSystemEntries(folder).Any()
                ? ExportFolderState.HasOtherFiles
                : ExportFolderState.EmptyOrMissing;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return ExportFolderState.EmptyOrMissing;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return ExportFolderState.CannotRead;
        }
    }
}
