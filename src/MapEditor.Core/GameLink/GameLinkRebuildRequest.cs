using System.Globalization;
using System.Text;

namespace MapEditor.Core.GameLink;

/// <summary>The exact save, player position and chunks captured for a single rebuild.</summary>
internal sealed class GameLinkRebuildRequest(string world, string save, float x, float z,
    IReadOnlyCollection<(int X, int Z)> chunks)
{
    // A whole 10 km map is about 10 KB; a checkerboard of single chunks on it is about 2 MB.
    private const int MaxBytes = 16 << 20;
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

    public string World { get; } = world;
    public string Save { get; } = save;

    /// <summary>The player's position, where the game puts the player back after the rebuild.</summary>
    public float X { get; } = x;
    public float Z { get; } = z;

    /// <summary>The chunks to rebuild, before the game adds the POIs it has loaded.</summary>
    public IReadOnlyCollection<(int X, int Z)> Chunks { get; } = chunks;

    public string Write(string directory, DateTimeOffset now)
    {
        if (!GameLinkOpenRequest.IsFolderName(World) || !GameLinkOpenRequest.IsFolderName(Save) ||
            !GameLinkRebuildArea.IsValidPosition(X) || !GameLinkRebuildArea.IsValidPosition(Z) || Chunks.Count == 0 ||
            Chunks.Any(chunk => Math.Abs((long)chunk.X) > GameLinkRebuildArea.MaxChunkCoordinate ||
                Math.Abs((long)chunk.Z) > GameLinkRebuildArea.MaxChunkCoordinate))
            throw new ArgumentException("Invalid rebuild target.");

        string id = GameLinkProtocol.CreateOperationId();
        Directory.CreateDirectory(directory);
        using var file = new FileStream(RequestPath(directory, id), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(file, Utf8);
        writer.WriteLine(now.Add(Lifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        writer.WriteLine(World);
        writer.WriteLine(Save);
        writer.WriteLine(FormattableString.Invariant($"{X:R} {Z:R}"));
        writer.WriteLine(Chunks.Count.ToString(CultureInfo.InvariantCulture));
        GameLinkRebuildArea.WriteRows(writer, Chunks);
        return id;
    }

    /// <summary>Claims and deletes the request file before returning its contents.</summary>
    public static string? Take(string directory, string id, DateTimeOffset now, out GameLinkRebuildRequest? request)
    {
        request = null;
        if (!GameLinkProtocol.IsOperationId(id)) return "bad_request";
        try
        {
            using var file = new FileStream(RequestPath(directory, id), FileMode.Open, FileAccess.Read, FileShare.None,
                bufferSize: 1 << 16, FileOptions.DeleteOnClose);
            if (file.Length > MaxBytes) return "bad_request";
            using var reader = new StreamReader(file, Utf8, detectEncodingFromByteOrderMarks: false);
            string? expires = reader.ReadLine();
            string? world = reader.ReadLine();
            string? save = reader.ReadLine();
            string[]? position = reader.ReadLine()?.Split(' ');
            string? count = reader.ReadLine();
            var culture = CultureInfo.InvariantCulture;
            if (!long.TryParse(expires, NumberStyles.None, culture, out long expiry) ||
                world is null || save is null || !GameLinkOpenRequest.IsFolderName(world) ||
                !GameLinkOpenRequest.IsFolderName(save) || position?.Length != 2 ||
                !float.TryParse(position[0], NumberStyles.Float, culture, out float x) ||
                !float.TryParse(position[1], NumberStyles.Float, culture, out float z) ||
                !GameLinkRebuildArea.IsValidPosition(x) || !GameLinkRebuildArea.IsValidPosition(z) ||
                !int.TryParse(count, NumberStyles.None, culture, out int chunkCount) || chunkCount < 1 ||
                chunkCount > GameLinkRebuildArea.MaxChunkCount)
                return "bad_request";
            // Before the chunk list is read, so an old or stray file costs no more than its first lines.
            if (expiry <= now.ToUnixTimeSeconds() || expiry > now.Add(Lifetime).ToUnixTimeSeconds())
                return "expired";
            if (!GameLinkRebuildArea.TryReadRows(reader, chunkCount, out var chunks))
                return "bad_request";

            request = new(world, save, x, z, chunks);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return "bad_request";
        }
    }

    public static string RequestPath(string directory, string id) => Path.Combine(directory, "rebuild-" + id + ".txt");
}
