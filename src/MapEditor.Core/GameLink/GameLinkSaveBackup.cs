using System.Globalization;

namespace MapEditor.Core.GameLink;

/// <summary>
/// Copies a save folder before a rebuild and keeps the newest copies of each save (#290). Shared with the game mod,
/// which makes the copy at the main menu, when the save files are closed.
/// </summary>
internal static class GameLinkSaveBackup
{
    /// <summary>The number of backups kept for each save, unless the editor's setting says otherwise (#777).</summary>
    public const int DefaultKeep = 3;
    public const int MinimumKeep = 1;
    public const int MaximumKeep = 10;

    /// <summary>A number to keep that is safe to use: below the range gives the default, above it the maximum.</summary>
    public static int NormalizeKeep(int keep) => keep < MinimumKeep ? DefaultKeep : Math.Min(keep, MaximumKeep);

    private const string StampFormat = "yyyy-MM-dd HHmmss";
    private const string PartialSuffix = ".partial";

    /// <summary>The folder that holds a world's backups in the game's user data root.</summary>
    public static string WorldDirectory(string userDataRoot, string world) =>
        Path.Combine(Path.GetFullPath(userDataRoot), "GnosticGameLink", "Backups", world);

    /// <summary>The name of a backup folder: the save name and the local time, for example "My Save 2026-11-29 142530".</summary>
    public static string FolderName(string save, DateTime time) =>
        save + " " + time.ToString(StampFormat, CultureInfo.InvariantCulture);

    /// <summary>
    /// Copies <paramref name="saveDirectory"/> to a new backup folder in <paramref name="worldDirectory"/> and returns its path.
    /// The copy goes to a temporary name first, so an incomplete copy never counts as a backup.
    /// </summary>
    /// <param name="cancel">
    /// Stops the backup before it starts, before the next file, or after the last file. The incomplete copy is then
    /// deleted, so a cancel never makes a backup.
    /// </param>
    /// <param name="copied">Called after each file is copied, with the file's path in the save folder.</param>
    /// <exception cref="IOException">The save folder is missing, the disk is too full, or the copy failed.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancel"/> stopped the backup.</exception>
    public static string Create(string saveDirectory, string worldDirectory, string save, DateTime time,
        CancellationToken cancel = default, Action<string>? copied = null)
    {
        cancel.ThrowIfCancellationRequested();
        if (!Directory.Exists(saveDirectory))
            throw new DirectoryNotFoundException($"The save folder '{saveDirectory}' does not exist.");

        Directory.CreateDirectory(worldDirectory);
        string backup = Path.Combine(worldDirectory, FolderName(save, time));
        if (Directory.Exists(backup) || File.Exists(backup))
            throw new IOException($"The backup folder '{backup}' already exists.");

        long size = Directory.GetFiles(saveDirectory, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
        if (FreeSpace(worldDirectory) is { } free && free < size)
            throw new IOException(FormattableString.Invariant(
                $"There is not enough free disk space for the backup: it needs {Megabytes(size)} MB and {Megabytes(free)} MB are free."));

        string partial = backup + PartialSuffix;
        if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        try
        {
            Copy(saveDirectory, partial, cancel, copied);
            cancel.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            DeletePartial(partial);
            throw;
        }
        Directory.Move(partial, backup);
        return backup;
    }

    /// <summary>Deletes the backups of <paramref name="save"/> that <see cref="ToRemove"/> selects. Returns a message for each folder it could not delete.</summary>
    /// <param name="keep">The number of backups to keep.</param>
    /// <param name="made">The folder name of the backup that was just made, which always stays, or null.</param>
    public static List<string> RemoveOld(string worldDirectory, string save, int keep, string? made = null)
    {
        var problems = new List<string>();
        foreach (string name in ToRemove(Directory.GetDirectories(worldDirectory).Select(path => Path.GetFileName(path)), save, keep, made))
        {
            try
            {
                Directory.Delete(Path.Combine(worldDirectory, name), recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                problems.Add($"Could not delete the old backup '{name}': {ex.Message}");
            }
        }
        return problems;
    }

    /// <summary>
    /// Selects the folders to delete from the names in a world's backup folder: the backups of <paramref name="save"/>
    /// older than the newest <paramref name="keep"/>, and its copies that never completed. Names that do not match are ignored.
    /// The backup named <paramref name="made"/> always stays and counts as one of them, also when the
    /// other backups have later times (for example after the clock was set back).
    /// </summary>
    public static IReadOnlyList<string> ToRemove(IEnumerable<string?> names, string save, int keep, string? made = null)
    {
        keep = NormalizeKeep(keep);
        var backups = new List<(string Name, DateTime Time)>();
        var remove = new List<string>();
        bool keepMade = false;
        foreach (string? name in names)
        {
            if (name is null) continue;
            bool partial = name.EndsWith(PartialSuffix, StringComparison.OrdinalIgnoreCase);
            string folder = partial ? name.Substring(0, name.Length - PartialSuffix.Length) : name;
            if (!TryTime(folder, save, out var time)) continue;
            if (partial) remove.Add(name);
            else if (made is not null && string.Equals(name, made, StringComparison.OrdinalIgnoreCase)) keepMade = true;
            else backups.Add((name, time));
        }
        remove.AddRange(backups
            .OrderByDescending(backup => backup.Time).ThenByDescending(backup => backup.Name, StringComparer.Ordinal)
            .Skip(keepMade ? keep - 1 : keep).Select(backup => backup.Name));
        return remove;
    }

    private static bool TryTime(string folder, string save, out DateTime time)
    {
        time = default;
        int length = save.Length + 1 + StampFormat.Length;
        return folder.Length == length && folder.StartsWith(save + " ", StringComparison.OrdinalIgnoreCase) &&
            DateTime.TryParseExact(folder.Substring(save.Length + 1), StampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out time);
    }

    private static void Copy(string source, string destination, CancellationToken cancel, Action<string>? copied)
    {
        Directory.CreateDirectory(destination);
        foreach (string file in Directory.GetFiles(source))
        {
            cancel.ThrowIfCancellationRequested();
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            copied?.Invoke(file);
        }
        foreach (string directory in Directory.GetDirectories(source))
            Copy(directory, Path.Combine(destination, Path.GetFileName(directory)), cancel, copied);
    }

    /// <summary>Deletes a cancelled copy. If that fails, <see cref="RemoveOld"/> deletes it after the next backup.</summary>
    private static void DeletePartial(string partial)
    {
        try
        {
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The free space on the backup folder's drive, or null if it is not known (for example on a network share).</summary>
    private static long? FreeSpace(string directory)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(directory));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static long Megabytes(long bytes) => (bytes + 1024 * 1024 - 1) / (1024 * 1024);
}
