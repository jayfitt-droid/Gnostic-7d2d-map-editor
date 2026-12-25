using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;

namespace MapEditor.Core.IO;

public sealed record RestoreZip(string Path, string World, DateTime Time, long WorldBytes, long SaveBytes,
    int Saves, bool HasWorld, bool HasSaves, bool IsBeforeRestore);

public sealed record RestoreTarget(string WorldFolder, bool HasWorld, string? SavesFolder, int Saves);

/// <summary><c>ListError</c> is set when the files were replaced but the list of chunks to rebuild could not be updated.</summary>
public sealed record RestoreResult(string World, string? WorldFolder, string? SafetyZip, string? LeftoverFolder,
    Exception? ListError = null);

public enum RestorePhase { Checking, Comparing, BackingUp, Replacing }

public readonly record struct RestoreProgress(RestorePhase Phase, long BytesDone = 0, long BytesTotal = 0);

/// <summary>The restore could not put all of the original files back.</summary>
public sealed class RestoreRollbackException(string message, Exception inner) : IOException(message, inner)
{
    /// <summary>Why the list of chunks to rebuild could not be updated, or null.</summary>
    public Exception? ListError { get; internal set; }
}

public static partial class WorldRestore
{
    private sealed record Entry(ZipArchiveEntry ZipEntry, string Path, bool IsWorld, bool IsFolder);

    [GeneratedRegex(@" (?<stamp>[0-9]{4}-[0-9]{2}-[0-9]{2} [0-9]{6})(?: \([0-9]+\))?$")]
    private static partial Regex StampPattern();

    public static RestoreZip Read(string zipPath, CancellationToken cancel = default)
    {
        string path = Path.GetFullPath(zipPath);
        using var zip = ZipFile.OpenRead(path);
        return Inspect(zip, path, cancel).Info;
    }

    public static IReadOnlyList<RestoreZip> List(string folder, CancellationToken cancel = default)
    {
        if (!Directory.Exists(folder)) return [];
        var backups = new List<RestoreZip>();
        foreach (string path in Directory.EnumerateFiles(folder, "*.zip"))
        {
            cancel.ThrowIfCancellationRequested();
            try { backups.Add(Read(path, cancel)); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return [.. backups.OrderByDescending(zip => zip.Time).ThenBy(zip => zip.Path, StringComparer.OrdinalIgnoreCase)];
    }

    public static RestoreTarget GetTarget(string world, string worldsDir, string savesDir)
    {
        if (!WorldFiles.IsSafePlainName(world)) throw new ArgumentException("Invalid world name.", nameof(world));
        worldsDir = WorldFiles.NormalizeFolder(worldsDir);
        savesDir = WorldFiles.NormalizeFolder(savesDir);
        string? currentWorld = WorldFiles.FindWorldFolder(worldsDir, world);
        string? currentSaves = WorldFiles.FindWorldFolder(savesDir, world);
        int count = currentSaves is null ? 0 : Directory.EnumerateDirectories(currentSaves).Count();
        return new RestoreTarget(currentWorld ?? Path.Combine(worldsDir, world), currentWorld is not null, currentSaves, count);
    }

    /// <summary>Reads a small preview from the backup itself.</summary>
    public static MemoryStream? ReadThumbnail(RestoreZip backup, CancellationToken cancel)
    {
        if (!backup.HasWorld) return null;
        using var stream = WorldThumbnail.OpenRead(backup.Path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        var entry = FindWorldEntry(zip, backup.World, WorldFiles.Biomes);
        if (entry is null || entry.Length > 16 * 1024 * 1024) return null;
        var image = new MemoryStream((int)entry.Length);
        CopyChecked(entry, image, new byte[64 * 1024], cancel, null);
        image.Position = 0;
        return image;
    }

    internal static ZipArchiveEntry? FindWorldEntry(ZipArchive zip, string world, string file)
    {
        string path = $"{WorldBackup.WorldsEntry}/{world}/{file}";
        return zip.Entries.FirstOrDefault(entry => string.Equals(entry.FullName, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Replaces the world, its saves or both with those in the backup, and sets the world's list of chunks to rebuild
    /// in <paramref name="pending"/> to match (#838). A restore that replaced nothing leaves the list as it was.
    /// </summary>
    public static RestoreResult Restore(RestoreZip backup, string worldsDir, string savesDir, GameLinkRebuildPending pending,
        PrefabLibrary? library, string backupFolder, bool includeSaves, DateTime time, Func<bool> gameRunning,
        Action<RestoreProgress>? progress, CancellationToken cancel) =>
        Restore(backup, worldsDir, savesDir, pending, library, backupFolder, includeSaves, time, gameRunning, progress, cancel,
            WorldBackup.FreeSpace, Directory.Move);

    internal static RestoreResult Restore(RestoreZip backup, string worldsDir, string savesDir, GameLinkRebuildPending pending,
        PrefabLibrary? library, string backupFolder, bool includeSaves, DateTime time, Func<bool> gameRunning,
        Action<RestoreProgress>? progress, CancellationToken cancel,
        Func<string, long?> freeSpace, Action<string, string> move)
    {
        worldsDir = WorldFiles.NormalizeFolder(worldsDir);
        savesDir = WorldFiles.NormalizeFolder(savesDir);
        if (WorldBackup.FolderError(backupFolder, worldsDir, savesDir) is { } error) throw new IOException(error);
        backupFolder = WorldFiles.NormalizeFolder(backupFolder);

        string? staging = null, safetyZip = null;
        RestoreTarget target;
        RestoreZip info;
        bool restoreSaves;
        // The new list of chunks to rebuild. The whole map, unless the backup or a comparison gives a shorter list.
        var chunks = GameLinkPendingChunks.All;
        try
        {
            progress?.Invoke(new(RestorePhase.Checking));
            using (var zip = ZipFile.OpenRead(backup.Path))
            {
                var inspected = Inspect(zip, backup.Path, cancel);
                info = inspected.Info;
                if (info != backup) throw new IOException("The backup changed. Select it again before restoring.");
                RequireGameClosed(gameRunning);
                cancel.ThrowIfCancellationRequested();

                restoreSaves = info.HasSaves && (includeSaves || !info.HasWorld);
                target = GetTarget(info.World, worldsDir, savesDir);
                long bytes = checked(info.WorldBytes + (restoreSaves ? info.SaveBytes : 0));
                string parent = Path.GetDirectoryName(worldsDir)
                    ?? throw new IOException("Couldn't find a folder for the restore files.");
                if (info.HasWorld) RequireSameDrive(worldsDir, new DirectoryInfo(worldsDir).LinkTarget, parent);
                if (restoreSaves) RequireSameDrive(savesDir, new DirectoryInfo(savesDir).LinkTarget, parent);
                CheckSpace(parent, backupFolder, bytes, info.HasWorld && target.HasWorld ? target.WorldFolder : null,
                    restoreSaves ? target.SavesFolder : null, freeSpace, cancel);

                staging = Path.Combine(parent, $"GnosticRestore-{Guid.NewGuid():N}");
                Directory.CreateDirectory(staging);
                Extract(inspected.Entries, staging, restoreSaves, bytes, progress, cancel);
                if (info.HasWorld && restoreSaves) chunks = GameLinkRebuildPending.FromZipComment(zip.Comment);
            }

            cancel.ThrowIfCancellationRequested();
            RequireGameClosed(gameRunning);
            bool hadSaves = HasSaves(info.World, savesDir);
            // Without saves, the list is cleared, whatever changed.
            if (info.HasWorld && target.HasWorld && !restoreSaves && hadSaves)
            {
                progress?.Invoke(new(RestorePhase.Comparing));
                var changes = GameLinkMapChanges.Between(target.WorldFolder,
                    Path.Combine(staging, "new", WorldBackup.WorldsEntry, info.World), library, cancel);
                var current = pending.Read(target.WorldFolder);
                if (!changes.WholeMap && !current.WholeMap) chunks = new(false, [.. current.Chunks.Union(changes.Chunks)]);
                cancel.ThrowIfCancellationRequested();
                RequireGameClosed(gameRunning);
            }
            if ((info.HasWorld && target.HasWorld) || (restoreSaves && target.SavesFolder is not null))
            {
                progress?.Invoke(new(RestorePhase.BackingUp));
                var completed = new List<BackupZip>();
                WorldBackup.Write([info.World], worldsDir, savesDir, pending, backupFolder, restoreSaves, time,
                    gameRunning, completed, p => progress?.Invoke(new(RestorePhase.BackingUp, p.BytesDone, p.BytesTotal)),
                    cancel, freeSpace, beforeRestore: true, includeWorld: info.HasWorld);
                safetyZip = completed.Single().Path;
            }

            cancel.ThrowIfCancellationRequested();
            progress?.Invoke(new(RestorePhase.Replacing));
            cancel.ThrowIfCancellationRequested();
            RequireGameClosed(gameRunning);
            try { Swap(staging, worldsDir, savesDir, info, target, restoreSaves, safetyZip, move); }
            catch (RestoreRollbackException e)
            {
                // The current saves can be in the restore folder now, from where the user can put them back.
                e.ListError = SetPending(pending, target.WorldFolder, info.HasWorld,
                    hadSaves || HasSaves(info.World, savesDir) ? GameLinkPendingChunks.All : GameLinkPendingChunks.None);
                throw;
            }
        }
        catch (RestoreRollbackException)
        {
            throw;
        }
        catch (Exception e)
        {
            // Nothing was replaced, so the copy of the current files is not needed.
            if (safetyZip is not null)
            {
                try { File.Delete(safetyZip); }
                catch (Exception inner) when (inner is IOException or UnauthorizedAccessException) { }
            }
            if (staging is not null && !TryDelete(staging))
                throw new IOException($"{e.Message}\nCouldn't delete the restore folder '{staging}'.", e);
            throw;
        }

        // With no save of the world, no old chunks are left to rebuild.
        var listError = SetPending(pending, target.WorldFolder, info.HasWorld,
            HasSaves(info.World, savesDir) ? chunks : GameLinkPendingChunks.None);
        string? leftover = TryDelete(staging) ? null : staging;
        return new RestoreResult(info.World, info.HasWorld ? target.WorldFolder : null, safetyZip, leftover, listError);
    }

    private static bool HasSaves(string world, string savesDir) =>
        GameLinkMapChanges.HasSaves(() => GameInstall.SavedGamesOn(world, savesDir).Count > 0);

    /// <summary>Sets the list, and the "restored" note if the world was replaced. Returns the error if one can't be written.</summary>
    private static Exception? SetPending(GameLinkRebuildPending pending, string worldFolder, bool worldReplaced,
        GameLinkPendingChunks chunks)
    {
        Exception? error = null;
        try { pending.Set(worldFolder, chunks); }
        catch (Exception e) when (FileErrors.IsWriteError(e)) { error = e; }
        try { if (worldReplaced) pending.MarkRestored(worldFolder); }
        catch (Exception e) when (FileErrors.IsWriteError(e)) { error ??= e; }
        return error;
    }

    private static void RequireGameClosed(Func<bool> gameRunning)
    {
        if (gameRunning()) throw new IOException("The game is running. Close the game to restore.");
    }

    /// <summary>The swap renames folders, which Windows can't do from one drive to another.</summary>
    internal static void RequireSameDrive(string root, string? link, string stagingParent)
    {
        if (link is null) return;
        if (!string.Equals(Path.GetPathRoot(Path.GetFullPath(link, Path.GetDirectoryName(root)!)), Path.GetPathRoot(stagingParent), StringComparison.OrdinalIgnoreCase))
            throw new IOException($"The {Path.GetFileName(root)} folder is a link to another drive. Restore can't replace files there.");
    }

    private static void CheckSpace(string stagingParent, string backupFolder, long bytes, string? world, string? saves,
        Func<string, long?> freeSpace, CancellationToken cancel)
    {
        if (freeSpace(stagingParent) is not { } free) return;
        if (string.Equals(Path.GetPathRoot(stagingParent), Path.GetPathRoot(backupFolder), StringComparison.OrdinalIgnoreCase))
        {
            if (world is not null) bytes = checked(bytes + WorldBackup.Size(world, cancel));
            if (saves is not null) bytes = checked(bytes + WorldBackup.Size(saves, cancel));
        }
        if (free < bytes)
            throw new IOException($"There is not enough free disk space for the restore. It needs {WorldBackup.SizeText(bytes)} and {WorldBackup.SizeText(free)} is free.");
    }

    private static (RestoreZip Info, List<Entry> Entries) Inspect(ZipArchive zip, string path, CancellationToken cancel)
    {
        const string invalidPath = "The backup has an unsafe file or folder name.";
        var paths = new Dictionary<string, (string Path, bool Folder)>(StringComparer.OrdinalIgnoreCase);
        var explicitPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var saveNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<Entry>();
        string? world = null;
        bool hasWorld = false, hasSaves = false;
        long worldBytes = 0, saveBytes = 0;
        foreach (var entry in zip.Entries)
        {
            cancel.ThrowIfCancellationRequested();
            bool folder = entry.FullName.EndsWith('/');
            string[] parts = (folder ? entry.FullName[..^1] : entry.FullName).Split('/');
            if (parts.Any(part => !WorldFiles.IsSafePlainName(part))) throw new InvalidDataException(invalidPath);
            bool isWorld = parts[0].Equals(WorldBackup.WorldsEntry, StringComparison.OrdinalIgnoreCase);
            if ((!isWorld && !parts[0].Equals(WorldBackup.SavesEntry, StringComparison.OrdinalIgnoreCase))
                || parts.Length < 2 || (parts.Length == 2 && !folder))
                throw new InvalidDataException("This ZIP does not contain a world or saves from Back Up World.");
            if (folder && (entry.Length != 0 || entry.Crc32 != 0))
                throw new InvalidDataException("A folder in the backup contains file data.");

            world ??= parts[1];
            if (!world.Equals(parts[1], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The backup contains more than one world.");
            parts[0] = isWorld ? WorldBackup.WorldsEntry : WorldBackup.SavesEntry;
            parts[1] = world;

            string relative = "";
            for (int i = 0; i < parts.Length; i++)
            {
                relative = Path.Combine(relative, parts[i]);
                bool isFolder = i < parts.Length - 1 || folder;
                if (paths.TryGetValue(relative, out var existing))
                {
                    if (existing.Folder != isFolder)
                        throw new InvalidDataException("The backup uses the same name for a file and a folder.");
                    relative = existing.Path;
                }
                else paths.Add(relative, (relative, isFolder));
            }
            if (!explicitPaths.Add(relative))
                throw new InvalidDataException("The backup contains the same file or folder more than once.");

            entries.Add(new Entry(entry, relative, isWorld, folder));
            if (isWorld)
            {
                hasWorld = true;
                if (entry.Length > long.MaxValue - worldBytes) throw new InvalidDataException("The backup is too large.");
                worldBytes += entry.Length;
            }
            else
            {
                hasSaves = true;
                if (entry.Length > long.MaxValue - saveBytes) throw new InvalidDataException("The backup is too large.");
                saveBytes += entry.Length;
                if (parts.Length > 3 || (parts.Length == 3 && folder)) saveNames.Add(parts[2]);
            }
        }

        if (world is null) throw new InvalidDataException("The backup is empty.");
        if (worldBytes > long.MaxValue - saveBytes) throw new InvalidDataException("The backup is too large.");
        string name = Path.GetFileNameWithoutExtension(path);
        var stamp = StampPattern().Match(name);
        bool beforeRestore = stamp.Success
            && name[..stamp.Index].Equals(world + WorldBackup.BeforeRestore, StringComparison.OrdinalIgnoreCase);
        DateTime time = stamp.Success && DateTime.TryParseExact(stamp.Groups["stamp"].Value, WorldBackup.StampFormat,
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed : File.GetLastWriteTime(path);
        return (new RestoreZip(path, world, time, worldBytes, saveBytes, saveNames.Count, hasWorld, hasSaves,
            beforeRestore), entries);
    }

    private static void Extract(List<Entry> entries, string staging, bool restoreSaves, long total,
        Action<RestoreProgress>? progress, CancellationToken cancel)
    {
        var folders = new List<(string Path, DateTime Time)>();
        var buffer = new byte[1 << 20];
        long done = 0;
        foreach (var entry in entries)
        {
            cancel.ThrowIfCancellationRequested();
            if (!entry.IsWorld && !restoreSaves) continue;
            string path = Path.Combine(staging, "new", entry.Path);
            DateTime time = entry.ZipEntry.LastWriteTime.LocalDateTime;
            if (entry.IsFolder)
            {
                Directory.CreateDirectory(path);
                folders.Add((path, time));
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                CopyChecked(entry.ZipEntry, output, buffer, cancel, read =>
                {
                    done += read;
                    progress?.Invoke(new(RestorePhase.Checking, done, total));
                });
            File.SetLastWriteTime(path, time);
        }

        foreach (var folder in folders.OrderByDescending(folder => folder.Path.Length))
            Directory.SetLastWriteTime(folder.Path, folder.Time);
    }

    private static void CopyChecked(ZipArchiveEntry entry, Stream output, byte[] buffer, CancellationToken cancel, Action<int>? copied)
    {
        using var input = entry.Open();
        long remaining = entry.Length;
        uint crc = uint.MaxValue;
        while (remaining > 0)
        {
            cancel.ThrowIfCancellationRequested();
            int read = input.Read(buffer, 0, (int)Math.Min(remaining, buffer.Length));
            if (read == 0) break;
            crc = Png.Crc32.Update(crc, buffer.AsSpan(0, read));
            output.Write(buffer, 0, read);
            remaining -= read;
            copied?.Invoke(read);
        }
        if (remaining != 0 || input.ReadByte() != -1 || ~crc != entry.Crc32)
            throw new InvalidDataException($"The backup file '{entry.FullName}' is damaged.");
    }

    private static void Swap(string staging, string worldsDir, string savesDir, RestoreZip info, RestoreTarget target,
        bool restoreSaves, string? safetyZip, Action<string, string> move)
    {
        var undo = new Stack<Action>();
        void Move(string from, string to)
        {
            move(from, to);
            undo.Push(() => move(to, from));
        }

        void Replace(string root, string destination, bool exists, string entry)
        {
            if (!Directory.Exists(root))
            {
                Directory.CreateDirectory(root);
                undo.Push(() => Directory.Delete(root));
            }
            if (exists) Move(destination, Path.Combine(staging, "old", entry));
            Move(Path.Combine(staging, "new", entry, info.World), destination);
        }

        try
        {
            Directory.CreateDirectory(Path.Combine(staging, "old"));
            if (info.HasWorld) Replace(worldsDir, target.WorldFolder, target.HasWorld, WorldBackup.WorldsEntry);
            if (restoreSaves)
                Replace(savesDir, target.SavesFolder ?? Path.Combine(savesDir, info.World),
                    target.SavesFolder is not null, WorldBackup.SavesEntry);
        }
        catch (Exception swapError)
        {
            var errors = new List<Exception> { swapError };
            while (undo.TryPop(out var reverse))
            {
                try { reverse(); }
                catch (Exception undoError) { errors.Add(undoError); }
            }
            if (errors.Count > 1)
                throw new RestoreRollbackException(
                    $"Couldn't put all the current files back. Restore folder: {staging}\nSafety backup: {safetyZip ?? "none"}",
                    new AggregateException(errors));
            throw;
        }
    }

    private static bool TryDelete(string staging)
    {
        try
        {
            if (Directory.Exists(staging)) DeleteTree(new DirectoryInfo(staging));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    private static void DeleteTree(DirectoryInfo folder)
    {
        // A moved junction still points to its original target. Remove the link without walking it.
        if ((folder.Attributes & FileAttributes.ReparsePoint) == 0)
        {
            foreach (var child in folder.EnumerateFileSystemInfos())
            {
                if (child is DirectoryInfo directory) DeleteTree(directory);
                else
                {
                    var attributes = child.Attributes;
                    if ((attributes & (FileAttributes.ReadOnly | FileAttributes.ReparsePoint)) == FileAttributes.ReadOnly)
                        child.Attributes = attributes & ~FileAttributes.ReadOnly;
                    child.Delete();
                }
            }
            if ((folder.Attributes & FileAttributes.ReadOnly) != 0)
                folder.Attributes &= ~FileAttributes.ReadOnly;
        }
        folder.Delete();
    }
}
