using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace MapEditor.Core.GameLink;

/// <summary>
/// The chunks that exports changed since the last rebuild, as read from the list kept for an export folder.
/// <see cref="WholeMap"/> is set when the list can't be read, or when a restore replaced files that the editor can't
/// compare (#838): then the editor doesn't know which chunks changed.
/// </summary>
public sealed record GameLinkPendingChunks(bool WholeMap, IReadOnlyCollection<(int X, int Z)> Chunks)
{
    public static GameLinkPendingChunks None { get; } = new(false, []);

    /// <summary>Every chunk of the map, whatever its size.</summary>
    public static GameLinkPendingChunks All { get; } = new(true, []);

    public bool IsEmpty => !WholeMap && Chunks.Count == 0;

    /// <summary>The pending chunks inside <paramref name="world"/>: all of its chunks for <see cref="WholeMap"/>.</summary>
    public IEnumerable<(int X, int Z)> In(GameLinkRebuildArea.Footprint world) =>
        WholeMap ? GameLinkRebuildArea.ChunksOf(world, world) : Chunks;
}

/// <summary>
/// Keeps, per export folder, the chunks that exports changed since the last rebuild finished (#311). The game keeps
/// its stored chunks until they are rebuilt, also after it leaves the world, so the list is kept until a rebuild
/// finishes. One small text file per folder, named from a hash of the folder's full path. A second, empty file marks a
/// folder that a restore replaced and the editor has not written since (#838).
/// </summary>
public sealed class GameLinkRebuildPending(string folder)
{
    private const string Header = "gnostic-rebuild-pending 1";

    /// <summary>Stands in the place of the chunk count. Editors before #838 read it as a damaged list: the whole map too.</summary>
    private const string WholeMapLine = "whole map";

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
        if (added.Count != 0) Save(exportFolder, new(false, all));
        return added;
    }

    /// <summary>
    /// Replaces the list. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> if it can't be
    /// written.
    /// </summary>
    public void Set(string exportFolder, GameLinkPendingChunks pending)
    {
        if (!pending.IsEmpty) Save(exportFolder, pending);
        else if (File.Exists(PathFor(exportFolder))) File.Delete(PathFor(exportFolder));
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
        else if (left.Count != pending.Chunks.Count) Save(exportFolder, new(false, left));
    }

    /// <summary>
    /// The pending chunks: none if no list is kept, or <see cref="GameLinkPendingChunks.WholeMap"/> if the list can't
    /// be read.
    /// </summary>
    public GameLinkPendingChunks Read(string exportFolder)
    {
        try { return Load(exportFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return GameLinkPendingChunks.All; }
    }

    /// <summary>
    /// Notes that a restore replaced the world in <paramref name="exportFolder"/>, so no project's "no changes since the
    /// last export" is true for it. The next export to the folder removes the note.
    /// </summary>
    public void MarkRestored(string exportFolder)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(RestoredPathFor(exportFolder), []);
    }

    /// <summary>Whether a restore replaced the world in the folder, and the editor has not written the folder since.</summary>
    public bool IsRestored(string exportFolder)
    {
        try { return File.Exists(RestoredPathFor(exportFolder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    internal void ForgetRestored(string exportFolder)
    {
        if (IsRestored(exportFolder)) File.Delete(RestoredPathFor(exportFolder));
    }

    /// <summary>
    /// Whether a rebuild can be necessary with no new edit since the last export to the folder: chunks are on the list,
    /// or a restore replaced the world.
    /// </summary>
    public bool CanNeedRebuild(string exportFolder) => IsRestored(exportFolder) || !Read(exportFolder).IsEmpty;

    /// <summary>The list as the comment of a backup zip, or null if it can't be read or is too long for one.</summary>
    internal string? ToZipComment(string exportFolder)
    {
        GameLinkPendingChunks pending;
        try { pending = Load(exportFolder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        using var writer = new StringWriter { NewLine = "\n" };
        Write(writer, pending);
        string text = writer.ToString();
        return Encoding.UTF8.GetByteCount(text) <= ushort.MaxValue ? text : null;
    }

    /// <summary>The list in the comment of a backup zip: the whole map if it holds none.</summary>
    internal static GameLinkPendingChunks FromZipComment(string comment) => Parse(new StringReader(comment));

    /// <summary>The list as stored: <see cref="GameLinkPendingChunks.WholeMap"/> if it is damaged. Throws if it can't be read.</summary>
    private GameLinkPendingChunks Load(string exportFolder)
    {
        StreamReader reader;
        try { reader = new StreamReader(PathFor(exportFolder), new UTF8Encoding(false, true), false); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return GameLinkPendingChunks.None; }
        using (reader)
        {
            try { return Parse(reader); }
            catch (DecoderFallbackException) { return GameLinkPendingChunks.All; }
        }
    }

    /// <summary>Reads what <see cref="Write"/> wrote. Any other text is the whole map.</summary>
    private static GameLinkPendingChunks Parse(TextReader reader)
    {
        string? count = reader.ReadLine() == Header ? reader.ReadLine() : null;
        return int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
            GameLinkRebuildArea.TryReadRows(reader, n, out var chunks) ? new(false, chunks) : GameLinkPendingChunks.All;
    }

    private static void Write(TextWriter writer, GameLinkPendingChunks pending)
    {
        writer.WriteLine(Header);
        writer.WriteLine(pending.WholeMap ? WholeMapLine : pending.Chunks.Count.ToString(CultureInfo.InvariantCulture));
        if (!pending.WholeMap) GameLinkRebuildArea.WriteRows(writer, pending.Chunks);
    }

    /// <summary>Writes the list to a staged file first, so a failed write never leaves a part of a list.</summary>
    private void Save(string exportFolder, GameLinkPendingChunks pending)
    {
        string path = PathFor(exportFolder);
        Directory.CreateDirectory(folder);
        string staged = path + $".{Guid.NewGuid():N}.pending";
        try
        {
            using (var writer = new StreamWriter(staged, false, new UTF8Encoding(false)))
                Write(writer, pending);
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private string RestoredPathFor(string exportFolder) => Path.ChangeExtension(PathFor(exportFolder), ".restored");

    private string PathFor(string exportFolder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exportFolder)).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32];
        return Path.Combine(folder, hash + ".txt");
    }
}
