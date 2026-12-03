using MapEditor.Core.Edit;

namespace MapEditor.Core.IO;

/// <summary>Stores one window's recovery copy in a folder reserved for autosaves.</summary>
public sealed class AutosaveStore : IDisposable
{
    private const string AutosaveName = "autosave";
    private const string AutosaveFileName = AutosaveName + ProjectStore.Extension;
    private const string LockFileName = "window.lock";
    private readonly Lock _gate = new();
    private readonly string _fullFolder;
    private readonly string _windowFolder;
    private readonly FileStream _windowLock;
    private long _generation;
    private int _activeWrites;
    private bool _disposed;

    internal string CopyPath => Path.Combine(_windowFolder, AutosaveFileName);

    public AutosaveStore(string folder)
    {
        _fullFolder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        _windowFolder = CreateWindowFolder();
        try { _windowLock = OpenLock(Path.Combine(_windowFolder, LockFileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A concurrent scan can claim an empty folder before this window opens its lock.
            _windowFolder = CreateWindowFolder();
            _windowLock = OpenLock(Path.Combine(_windowFolder, LockFileName));
        }
    }

    private string CreateWindowFolder() =>
        Directory.CreateDirectory(Path.Combine(_fullFolder, Guid.NewGuid().ToString("N"))).FullName;

    /// <summary>True if the path is the recovery folder or is inside it, where the user's own projects must not go.</summary>
    public bool IsRecoveryPath(string path)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return full.Equals(_fullFolder, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(_fullFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Writes unsaved work on a worker. Returns true if the recovery copy is still current when written.</summary>
    public Task<bool> SaveAsync(WorldSnapshot snapshot, ProjectStore.ProjectSettings settings) =>
        SaveAsync(path => Task.Run(() => ProjectStore.Save(snapshot, path, settings)));

    internal async Task<bool> SaveAsync(Func<string, Task> write)
    {
        long generation;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = ++_generation;
            _activeWrites++;
        }

        // Keep the write out of recovery until it is complete and still belongs to the current save point.
        string staged = CopyPath + $".{Guid.NewGuid():N}.pending";
        try
        {
            await write(staged).ConfigureAwait(false);
            lock (_gate)
            {
                if (generation != _generation) return false;
                File.Move(staged, CopyPath, overwrite: true);
                return true;
            }
        }
        finally
        {
            lock (_gate)
            {
                TryDelete(staged);
                TryDelete(staged + ".tmp");
                if (--_activeWrites == 0 && _disposed) ReleaseWindowLock();
            }
        }
    }

    /// <summary>Clears this window's recovery files and invalidates writes in progress.</summary>
    public void Discard(string? recoveredPath = null)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _generation++;
            if (!string.Equals(CopyPath, recoveredPath, StringComparison.OrdinalIgnoreCase)) TryDelete(CopyPath);
            if (_activeWrites == 0) CleanStaging(_windowFolder, DateTime.MaxValue);
        }
    }

    /// <summary>Releases this window's lock once its pending writes finish. Call Discard first on normal exit.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _generation++;
            if (_activeWrites == 0) ReleaseWindowLock();
        }
    }

    private void ReleaseWindowLock()
    {
        _windowLock.Dispose();
        TryRemoveFolder(_windowFolder);
    }

    /// <summary>Claims the newest available copy until the caller opens, discards or releases it.</summary>
    public RecoveryCopy? ClaimRecovery()
    {
        foreach (var file in FindRecoveryFiles())
        {
            bool legacy = string.Equals(file.DirectoryName, _fullFolder, StringComparison.OrdinalIgnoreCase);
            string lockPath = legacy ? file.FullName + ".lock" : Path.Combine(file.DirectoryName!, LockFileName);
            if (TryOpenLock(lockPath) is not { } held) continue;
            if (File.Exists(file.FullName)) return new RecoveryCopy(file, held, legacy);
            held.Dispose();
            if (!legacy) TryRemoveFolder(file.DirectoryName!);
        }
        return null;
    }

    private IEnumerable<FileInfo> FindRecoveryFiles()
    {
        var cutoff = DateTime.UtcNow.AddHours(-1);
        CleanStaging(_fullFolder, cutoff);
        var copies = GetFiles(_fullFolder, "*" + ProjectStore.Extension).Where(file => IsRecoveryFile(file.Name)).ToList();
        DirectoryInfo[] folders;
        try { folders = new DirectoryInfo(_fullFolder).GetDirectories(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return copies.OrderByDescending(file => file.LastWriteTimeUtc); }

        foreach (var folder in folders)
        {
            if (!Guid.TryParseExact(folder.Name, "N", out _) || (folder.Attributes & FileAttributes.ReparsePoint) != 0
                || string.Equals(folder.FullName, _windowFolder, StringComparison.OrdinalIgnoreCase))
                continue;

            bool hasCopy;
            using (var held = TryOpenLock(Path.Combine(folder.FullName, LockFileName)))
            {
                if (held is null) continue;
                CleanStaging(folder.FullName, cutoff);
                var file = new FileInfo(Path.Combine(folder.FullName, AutosaveFileName));
                hasCopy = file.Exists;
                if (hasCopy) copies.Add(file);
            }
            if (!hasCopy) TryRemoveFolder(folder.FullName);
        }
        return copies.OrderByDescending(file => file.LastWriteTimeUtc);
    }

    /// <summary>An exclusive claim on a recovery copy, including a legacy copy in the recovery root.</summary>
    public sealed class RecoveryCopy : IDisposable
    {
        private readonly FileStream _held;
        private readonly bool _legacy;
        private bool _disposed;

        internal RecoveryCopy(FileInfo file, FileStream held, bool legacy)
        {
            File = file;
            _held = held;
            _legacy = legacy;
        }

        public FileInfo File { get; }

        /// <summary>Moves a successfully loaded copy into the recovering window's locked folder.</summary>
        public string MoveTo(AutosaveStore store)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            lock (store._gate)
            {
                ObjectDisposedException.ThrowIf(store._disposed, store);
                System.IO.File.Move(File.FullName, store.CopyPath, overwrite: true);
                store._generation++;
            }
            Finish();
            return store.CopyPath;
        }

        /// <summary>Deletes only the claimed copy.</summary>
        public void Discard()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            TryDelete(File.FullName);
            Finish();
        }

        private void Finish()
        {
            if (!_legacy) CleanStaging(File.DirectoryName!, DateTime.MaxValue);
            Dispose();
            if (!_legacy) TryRemoveFolder(File.DirectoryName!);
        }

        /// <summary>Releases the claim, leaving any remaining recovery copy in place.</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _held.Dispose();
        }
    }

    private static FileStream OpenLock(string path) =>
        new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);

    private static FileStream? TryOpenLock(string path)
    {
        try { return OpenLock(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static void CleanStaging(string folder, DateTime cutoff)
    {
        foreach (var file in GetFiles(folder, AutosaveFileName + ".*"))
            if (file.LastWriteTimeUtc < cutoff && IsStagingFile(file.Name))
                TryDelete(file.FullName);
    }

    private static bool IsRecoveryFile(string name)
    {
        if (name.Equals(AutosaveFileName, StringComparison.OrdinalIgnoreCase)) return true;

        // Also accept numbered recovery copies such as autosave-2.7dmap.
        const string prefix = AutosaveName + "-";
        int digits = name.Length - prefix.Length - ProjectStore.Extension.Length;
        return digits > 0 && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(ProjectStore.Extension, StringComparison.OrdinalIgnoreCase)
            && name.AsSpan(prefix.Length, digits).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static bool IsStagingFile(string name)
    {
        const string prefix = AutosaveFileName + ".";
        if (name.Equals(prefix + "tmp", StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.Length <= prefix.Length + 32) return false;

        var suffix = name.AsSpan(prefix.Length + 32);
        return (suffix.Equals(".pending", StringComparison.OrdinalIgnoreCase) || suffix.Equals(".pending.tmp", StringComparison.OrdinalIgnoreCase))
            && Guid.TryParseExact(name.AsSpan(prefix.Length, 32), "N", out _);
    }

    private static FileInfo[] GetFiles(string folder, string pattern)
    {
        try { return new DirectoryInfo(folder).GetFiles(pattern); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static void TryRemoveFolder(string path)
    {
        try { Directory.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leave a folder that still contains files or is in use.
        }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort if the folder or a file is in use.
        }
    }
}
