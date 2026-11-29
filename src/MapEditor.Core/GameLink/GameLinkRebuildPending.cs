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

    /// <summary>Adds <paramref name="chunks"/> to the list kept for <paramref name="exportFolder"/>.</summary>
    public void Add(string exportFolder, IReadOnlyCollection<(int X, int Z)> chunks)
    {
        if (chunks.Count == 0) return;
        var pending = Read(exportFolder);
        if (pending.WholeMap) return;
        var all = new HashSet<(int X, int Z)>(pending.Chunks);
        int before = all.Count;
        all.UnionWith(chunks);
        if (all.Count == before && File.Exists(PathFor(exportFolder))) return;

        string path = PathFor(exportFolder);
        Directory.CreateDirectory(folder);
        string staged = path + $".{Guid.NewGuid():N}.pending";
        try
        {
            using (var writer = new StreamWriter(staged, false, new UTF8Encoding(false)))
            {
                writer.WriteLine(Header);
                writer.WriteLine(all.Count.ToString(CultureInfo.InvariantCulture));
                GameLinkRebuildArea.WriteRows(writer, all);
            }
            File.Move(staged, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// The pending chunks: none if no list is kept, or <see cref="GameLinkPendingChunks.WholeMap"/> if the list can't
    /// be read.
    /// </summary>
    public GameLinkPendingChunks Read(string exportFolder)
    {
        try
        {
            using var reader = new StreamReader(PathFor(exportFolder), new UTF8Encoding(false, true), false);
            string? count = reader.ReadLine() == Header ? reader.ReadLine() : null;
            if (int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int n) &&
                GameLinkRebuildArea.TryReadRows(reader, n, out var chunks))
                return new(false, chunks);
            return new(true, []);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return GameLinkPendingChunks.None; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return new(true, []);
        }
    }

    /// <summary>Drops the list kept for <paramref name="exportFolder"/>, after a rebuild that finished.</summary>
    public void Clear(string exportFolder)
    {
        try { File.Delete(PathFor(exportFolder)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private string PathFor(string exportFolder)
    {
        string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(exportFolder)).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full)))[..32];
        return Path.Combine(folder, hash + ".txt");
    }
}
