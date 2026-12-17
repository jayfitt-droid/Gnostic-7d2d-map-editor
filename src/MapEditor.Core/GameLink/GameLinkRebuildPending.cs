using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MapEditor.Core.GameLink;

/// <summary>
/// The chunks that exports changed since the last rebuild, as read from the list kept for an export folder.
/// <see cref="WholeMap"/> is set when the list can't be read: then the editor no longer knows which chunks changed.
/// </summary>
public sealed record GameLinkPendingChunks(bool WholeMap, IReadOnlyCollection<(int X, int Z)> Chunks)
{
    public static GameLinkPendingChunks None { get; } = new(false, []);

    public bool IsEmpty => !WholeMap && Chunks.Count == 0;

    /// <summary>The pending chunks inside <paramref name="world"/>: all of its chunks when the list was lost.</summary>
    public IEnumerable<(int X, int Z)> In(GameLinkRebuildArea.Footprint world) =>
        WholeMap ? GameLinkRebuildArea.ChunksOf(world, world) : Chunks;
}

/// <summary>
/// Keeps, per export folder, the chunks that exports changed since the last rebuild finished (#311). The game keeps
/// its stored chunks until they are rebuilt, also after it leaves the world, so the list is kept until a rebuild
/// finishes. One small text file per folder, named from a hash of the folder's full path.
/// </summary>
public sealed class GameLinkRebuildPending(string folder)
{
    private const string Header = "gnostic-rebuild-pending 1";

    /// <summary>
    /// Adds <paramref name="chunks"/> to the list and returns only the new entries. A damaged list stays the whole
    /// map. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> if the list can't be read
    /// or written.
    /// </summary>
    public IReadOnlyCollection<(int X, int Z)> Add(string exportFolder, IReadOnlyCollection<(int X, int Z)> chunks)
    {
        if (chunks.Count == 0) return [];
        var pending = Load(exportFolder);
        if (pending.WholeMap) return [];
        var all = new HashSet<(int X, int Z)>(pending.Chunks);
        var added = new List<(int X, int Z)>();
        foreach (var chunk in chunks)
            if (all.Add(chunk)) added.Add(chunk);
        if (added.Count != 0) Save(exportFolder, all);
        return added;
    }

    /// <summary>
    /// Removes the chunks that a finished rebuild reset. Chunks that later exports added stay on the list. A damaged
    /// list is dropped, because the rebuild then reset the whole map. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> if the list can't be read or written.
    /// </summary>
    public void Remove(string exportFolder, IReadOnlyCollection<(int X, int Z)> rebuilt) =>
        Remove(exportFolder, rebuilt, clearWholeMap: true);

    /// <summary>Removes entries from a rolled-back export. No chunks were rebuilt, so a damaged list stays.</summary>
    internal void UndoAdd(string exportFolder, IReadOnlyCollection<(int X, int Z)> added) =>
        Remove(exportFolder, added, clearWholeMap: false);

    private void Remove(string exportFolder, IReadOnlyCollection<(int X, int Z)> chunks, bool clearWholeMap)
    {
        var pending = Load(exportFolder);
        if (pending.WholeMap)
        {
            if (clearWholeMap) File.Delete(PathFor(exportFolder));
            return;
        }
        if (pending.IsEmpty) return;
        var left = new HashSet<(int X, int Z)>(pending.Chunks);
        left.ExceptWith(chunks);
        if (left.Count == 0) File.Delete(PathFor(exportFolder));
        else if (left.Count != pending.Chunks.Count) Save(exportFolder, left);
    }

    /// <summary>
    /// The pending chunks: none if no list is kept, or <see cref="GameLinkPendingChunks.WholeMap"/> if the list can't
    /// be read.
    /// </summary>
    public GameLinkPendingChunks Read(string exportFolder)
    {
        try { return Load(exportFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new(true, []); }
    }

    /// <summary>The list as stored: <see cref="GameLinkPendingChunks.WholeMap"/> if it is damaged. Throws if it can't be read.</summary>
    private GameLinkPendingChunks Load(string exportFolder)
    {
        StreamReader reader;
        try { reader = new StreamReader(PathFor(exportFolder), new UTF8Encoding(false, true), false); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return GameLinkPendingChunks.None; }
        using (reader)
        {
            try
            {
                string? count = reader.ReadLine() == Header ? reader.ReadLine() : null;
                if (int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                    GameLinkRebuildArea.TryReadRows(reader, n, out var chunks))
                    return new(false, chunks);
            }
            catch (DecoderFallbackException) { }
            return new(true, []);
        }
    }

    /// <summary>Writes the list to a staged file first, so a failed write never leaves a part of a list.</summary>
    private void Save(string exportFolder, HashSet<(int X, int Z)> chunks)
    {
        string path = PathFor(exportFolder);
        Directory.CreateDirectory(folder);
        string staged = path + $".{Guid.NewGuid():N}.pending";
        try
        {
            using (var writer = new StreamWriter(staged, false, new UTF8Encoding(false)))
            {
                writer.WriteLine(Header);
                writer.WriteLine(chunks.Count.ToString(CultureInfo.InvariantCulture));
                GameLinkRebuildArea.WriteRows(writer, chunks);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private string PathFor(string exportFolder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exportFolder)).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32];
        return Path.Combine(folder, hash + ".txt");
    }
}
