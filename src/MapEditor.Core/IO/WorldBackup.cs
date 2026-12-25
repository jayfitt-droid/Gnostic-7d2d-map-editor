using System.Globalization;
using System.IO.Compression;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.IO;

/// <summary>A world in GeneratedWorlds. A size or count is null when something in the folder can't be read.</summary>
public sealed record BackupWorld(string Name, string Path, DateTime Modified, long? Bytes, long? SaveBytes, int? Saves);

/// <summary>One complete backup zip.</summary>
public sealed record BackupZip(string World, string Path);

/// <summary>The bytes done and to do over all the chosen worlds, and the world being written.</summary>
public readonly record struct BackupProgress(long BytesDone, long BytesTotal, string World);

/// <summary>
/// Zips worlds, and optionally their saves, for File > Back Up World. It only reads GeneratedWorlds and Saves, and it
/// never replaces or deletes a file it did not make.
/// </summary>
public static class WorldBackup
{
    public const string FolderName = "Gnostic World Backups";

    internal const string WorldsEntry = "GeneratedWorlds";
    internal const string SavesEntry = "Saves";
    internal const string StampFormat = "yyyy-MM-dd HHmmss";
    internal const string BeforeRestore = " before restore";
    private const string PartialSuffix = ".partial";
    private const string GameRunningError = "The game is running. Close the game to include saves in a backup.";

    private static readonly string[] WorldMarkers = [WorldFiles.Height, WorldFiles.MapInfo, WorldFiles.Prefabs, WorldFiles.Level];

    // The range of times a zip entry can hold.
    private static readonly DateTime FirstZipTime = new(1980, 1, 1);
    private static readonly DateTime LastZipTime = new(2107, 12, 31, 23, 59, 58);

    private sealed record Item(string Source, string Entry, long Length, bool IsFolder);

    public static string DefaultFolder() => DefaultFolder(Environment.GetFolderPath);

    internal static string DefaultFolder(Func<Environment.SpecialFolder, string> folderPath)
    {
        string documents = folderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) documents = folderPath(Environment.SpecialFolder.UserProfile);
        return System.IO.Path.Combine(documents, FolderName);
    }

    /// <summary>The worlds in <paramref name="worldsDir"/>, newest first.</summary>
    public static IReadOnlyList<BackupWorld> List(string worldsDir, string savesDir, CancellationToken cancel = default)
    {
        if (!Directory.Exists(worldsDir)) return [];
        var worlds = new List<BackupWorld>();
        foreach (string folder in Directory.EnumerateDirectories(worldsDir))
        {
            cancel.ThrowIfCancellationRequested();
            if (!WorldMarkers.Any(file => File.Exists(System.IO.Path.Combine(folder, file)))) continue;
            string name = System.IO.Path.GetFileName(folder);
            string saves = System.IO.Path.Combine(savesDir, name);
            bool hasSaves = Directory.Exists(saves);
            worlds.Add(new BackupWorld(name, folder, Directory.GetLastWriteTime(folder),
                Readable(() => Size(folder, cancel)),
                hasSaves ? Readable(() => Size(saves, cancel)) : 0,
                hasSaves ? (int?)Readable(() => Directory.EnumerateDirectories(saves).Count()) : 0));
        }
        return [.. worlds.OrderByDescending(world => world.Modified)];
    }

    /// <summary>Why backups can't go to this folder, or null.</summary>
    public static string? FolderError(string? folder, string worldsDir, string savesDir)
    {
        if (string.IsNullOrWhiteSpace(folder)) return "No backup folder is set.";
        string invalid = "The backup folder is not a valid path: " + folder;
        string full;
        try
        {
            if (!System.IO.Path.IsPathFullyQualified(folder)) return "The backup folder must be a full path, for example one that starts with a drive letter.";
            full = WorldFiles.NormalizeFolder(folder);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return invalid;
        }
        string rest = full[(System.IO.Path.GetPathRoot(full)?.Length ?? 0)..];
        if (rest.IndexOfAny(['<', '>', ':', '"', '|', '?', '*']) >= 0 || rest.Any(char.IsControl)) return invalid;
        foreach (string source in new[] { worldsDir, savesDir })
            if (WorldFiles.SameFolder(full, source) || WorldFiles.IsInside(full, source))
                return $"The backup folder can't be in the game's {System.IO.Path.GetFileName(WorldFiles.NormalizeFolder(source))} folder. Choose another folder.";
        return null;
    }

    /// <summary>
    /// Writes one zip for each world, one after the other, and adds each complete one to <paramref name="completed"/>.
    /// Those stay when a later world fails or is cancelled; the incomplete zip is deleted. A zip with a world and its
    /// saves also holds the world's list of chunks to rebuild from <paramref name="pending"/>, as the zip comment:
    /// older editors refuse a zip with any other entry (#838).
    /// </summary>
    /// <exception cref="IOException">A file can't be read or written, the disk is too full, or the game is running.</exception>
    /// <exception cref="ArgumentException">The backup folder or a world name can't be used.</exception>
    public static void Write(IReadOnlyList<string> worlds, string worldsDir, string savesDir, GameLinkRebuildPending pending, string backupFolder,
        bool includeSaves, DateTime time, Func<bool> gameRunning, ICollection<BackupZip> completed,
        Action<BackupProgress>? progress, CancellationToken cancel) =>
        Write(worlds, worldsDir, savesDir, pending, backupFolder, includeSaves, time, gameRunning, completed, progress, cancel, FreeSpace);

    internal static void Write(IReadOnlyList<string> worlds, string worldsDir, string savesDir, GameLinkRebuildPending pending, string backupFolder,
        bool includeSaves, DateTime time, Func<bool> gameRunning, ICollection<BackupZip> completed,
        Action<BackupProgress>? progress, CancellationToken cancel, Func<string, long?> freeSpace,
        bool beforeRestore = false, bool includeWorld = true)
    {
        if (FolderError(backupFolder, worldsDir, savesDir) is { } error) throw new ArgumentException(error, nameof(backupFolder));
        foreach (string world in worlds)
            if (world is "" or "." or ".." || world != System.IO.Path.GetFileName(world))
                throw new ArgumentException($"'{world}' is not a world name.", nameof(worlds));
        void RequireGameClosed()
        {
            if (includeSaves && gameRunning()) throw new IOException(GameRunningError);
        }
        RequireGameClosed();

        List<Item> Scan(string world)
        {
            var items = new List<Item>();
            string? worldPath = beforeRestore ? WorldFiles.FindWorldFolder(worldsDir, world) : System.IO.Path.Combine(worldsDir, world);
            if (includeWorld && Directory.Exists(worldPath))
                AddTree(items, new DirectoryInfo(worldPath!), $"{WorldsEntry}/{world}/", cancel);
            else if (!beforeRestore)
                throw new DirectoryNotFoundException($"The world folder '{worldPath}' does not exist.");
            string? savesPath = beforeRestore ? WorldFiles.FindWorldFolder(savesDir, world) : System.IO.Path.Combine(savesDir, world);
            if (includeSaves && Directory.Exists(savesPath))
                AddTree(items, new DirectoryInfo(savesPath!), $"{SavesEntry}/{world}/", cancel);
            if (beforeRestore && items.Count == 0) throw new IOException("The current files could not be found for backup.");
            return items;
        }

        long[] sizes = [.. worlds.Select(world => Scan(world).Sum(item => item.Length))];
        long total = sizes.Sum();
        if (freeSpace(backupFolder) is { } free && free < total)
            throw new IOException($"There is not enough free disk space for the backup: it needs {SizeText(total)} and {SizeText(free)} is free.");

        Directory.CreateDirectory(backupFolder);
        long done = 0;
        var buffer = new byte[1 << 20];
        for (int i = 0; i < worlds.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            RequireGameClosed();
            string world = worlds[i];
            // Read the folder again: it can have changed while the earlier worlds were written.
            var items = Scan(world);
            total += items.Sum(item => item.Length) - sizes[i];
            string zipPath = FreeName(backupFolder, beforeRestore ? world + BeforeRestore : world, time);
            string partial = zipPath + PartialSuffix;
            bool made = false;
            try
            {
                using (var stream = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    made = true;
                    using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
                    if (items.Any(item => item.Entry.StartsWith(WorldsEntry + "/", StringComparison.Ordinal))
                        && items.Any(item => item.Entry.StartsWith(SavesEntry + "/", StringComparison.Ordinal))
                        && pending.ToZipComment(System.IO.Path.Combine(worldsDir, world)) is { } list)
                        zip.Comment = list;
                    foreach (var item in items)
                    {
                        cancel.ThrowIfCancellationRequested();
                        var entry = zip.CreateEntry(item.Entry, CompressionLevel.Fastest);
                        entry.LastWriteTime = ZipTime(File.GetLastWriteTime(item.Source));
                        if (item.IsFolder) continue;
                        using var input = new FileStream(item.Source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                        using var output = entry.Open();
                        int read;
                        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            output.Write(buffer, 0, read);
                            done += read;
                            progress?.Invoke(new BackupProgress(done, Math.Max(total, done), world));
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                RequireGameClosed();
                File.Move(partial, zipPath, overwrite: false);
            }
            catch when (made)
            {
                try { File.Delete(partial); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                throw;
            }
            completed.Add(new BackupZip(world, zipPath));
        }
    }

    public static string SizeText(long bytes) =>
        bytes >= 1L << 30 ? string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 30):0.0} GB")
        : bytes >= 1L << 20 ? string.Create(CultureInfo.CurrentCulture, $"{bytes / (double)(1L << 20):0} MB")
        : string.Create(CultureInfo.CurrentCulture, $"{(bytes + 1023) / 1024} KB");

    internal static DateTimeOffset ZipTime(DateTime time) =>
        new(time < FirstZipTime ? FirstZipTime : time > LastZipTime ? LastZipTime : time);

    private static string FreeName(string folder, string world, DateTime time)
    {
        string stem = world + " " + time.ToString(StampFormat, CultureInfo.InvariantCulture);
        for (int number = 1; ; number++)
        {
            string path = System.IO.Path.Combine(folder, number == 1 ? stem + ".zip" : $"{stem} ({number}).zip");
            // A partial file left by a crash is not this run's file, so its name is taken too.
            if (!System.IO.Path.Exists(path) && !System.IO.Path.Exists(path + PartialSuffix)) return path;
        }
    }

    /// <summary>Adds every file and every empty folder, hidden ones too.</summary>
    private static void AddTree(List<Item> items, DirectoryInfo folder, string entryRoot, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        bool empty = true;
        foreach (var child in folder.EnumerateFileSystemInfos())
        {
            empty = false;
            if (child is DirectoryInfo directory) AddTree(items, directory, entryRoot + directory.Name + "/", cancel);
            else items.Add(new Item(child.FullName, entryRoot + child.Name, ((FileInfo)child).Length, IsFolder: false));
        }
        if (empty) items.Add(new Item(folder.FullName, entryRoot, 0, IsFolder: true));
    }

    internal static long Size(string folder, CancellationToken cancel)
    {
        var items = new List<Item>();
        AddTree(items, new DirectoryInfo(folder), "", cancel);
        return items.Sum(item => item.Length);
    }

    private static long? Readable(Func<long> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The free space on the folder's drive, or null if it is not known (for example on a network share).</summary>
    internal static long? FreeSpace(string folder)
    {
        try
        {
            string? root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(folder));
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
