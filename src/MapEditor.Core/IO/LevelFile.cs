using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MapEditor.Core.GameData;

namespace MapEditor.Core.IO;

/// <summary>
/// main.ttw handling. The file starts with "ttw\0", a format version and the game version string.
/// Generated worlds end with a world GUID written as a length-prefixed 32-character hex string.
/// The editor clones a template or writes an empty format-22 file, which game 3.x loads too.
/// </summary>
public static partial class LevelFile
{
    public const int Game2MaxFormat = 22;
    // The newest format whose provider position is known (game 3.x).
    private const int NewestKnownFormat = 23;
    /// <summary>The chunk provider that loads dtm.raw. With another one, such as 7 (flat world), the game shows no ground.</summary>
    private const int HeightmapProvider = 4;
    // Up to and with the provider, after the longest version string.
    private const int MaxHeaderBytes = 9 + 127 + 52;
    private const int GuidBytes = 32;

    public sealed record Candidate(string Path, int FormatVersion, string GameVersion, int? Provider, DateTime Modified);

    /// <summary>Reads the header of a main.ttw, or null if it is not one.</summary>
    public static Candidate? ReadHeader(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> bytes = stackalloc byte[MaxHeaderBytes];
            int count = stream.ReadAtLeast(bytes, bytes.Length, false);
            if (count < 9 || ReadFormat(bytes[..count]) is not int version) return null;
            string gameVersion = Encoding.UTF8.GetString(ReadGameVersion(bytes[..count]));
            return new Candidate(path, version, gameVersion, ReadProvider(bytes[..count]), File.GetLastWriteTimeUtc(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ReadFormat(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[..4].SequenceEqual("ttw\0"u8)
            ? BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) : null;

    // Short strings use a single 7-bit length byte.
    private static ReadOnlySpan<byte> ReadGameVersion(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 9 && bytes[8] < 128 && 9 + bytes[8] <= bytes.Length ? bytes.Slice(9, bytes[8]) : default;

    /// <summary>Reads the chunk provider, or null if the format is too old or not known yet, or the level is too short or not a level.</summary>
    private static int? ReadProvider(ReadOnlySpan<byte> bytes)
    {
        if (ReadFormat(bytes) is not (>= 12 and <= NewestKnownFormat and var format) || bytes.Length < 9 || bytes[8] >= 128) return null;
        int offset = 9 + bytes[8] + (format > 14 ? 48 : 32);
        return bytes.Length >= offset + 4 ? BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]) : null;
    }

    /// <summary>Whether the game shows no ground with this level. False for a level that can't be read.</summary>
    public static bool ShowsNoGround(ReadOnlySpan<byte> level) => ReadProvider(level) is int provider && provider != HeightmapProvider;

    private static bool SameGameVersion(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second) =>
        ReadFormat(first) is int format && ReadFormat(second) == format
        && ReadGameVersion(first) is { IsEmpty: false } version && version.SequenceEqual(ReadGameVersion(second));

    public static bool NeedsCompatibleTemplate(byte[]? level, GameInstall? install) =>
        install?.MajorVersion == 2 && ReadFormat(level) > Game2MaxFormat;

    /// <summary>
    /// Picks the best compatible template that shows the ground: the newest format version, then the most recently written file.
    /// Game 2.x uses only small files in its user-data GeneratedWorlds folder, up to format 22.
    /// Other installs also consider small files in their built-in Worlds folder.
    /// </summary>
    public static Candidate? FindTemplate(GameInstall? install)
    {
        var folders = new List<string>();
        string generated = (install?.UserData ?? GameUserData.Default).GeneratedWorldsDir;
        if (Directory.Exists(generated)) folders.AddRange(Directory.EnumerateDirectories(generated));
        if (install is { MajorVersion: not 2 } && Directory.Exists(install.WorldsDir))
            folders.AddRange(Directory.EnumerateDirectories(install.WorldsDir));

        return folders
            .Select(ReadTemplate)
            .OfType<Candidate>()
            .Where(c => install?.MajorVersion != 2 || c.FormatVersion <= Game2MaxFormat)
            .OrderByDescending(c => c.FormatVersion)
            .ThenByDescending(c => c.Modified)
            .FirstOrDefault();
    }

    private static Candidate? ReadTemplate(string folder)
    {
        string path = Path.Combine(folder, WorldFiles.Level);
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length < 4096 && ReadHeader(path) is { Provider: HeightmapProvider } level ? level : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Loads a compatible template or creates an empty format-22 level.</summary>
    public static byte[] LoadTemplate(GameInstall? install) => LoadTemplate(install, out _);

    /// <summary>Loads or creates a template and reports the source file when one was used.</summary>
    public static byte[] LoadTemplate(GameInstall? install, out Candidate? source)
    {
        source = FindTemplate(install);
        if (source is not null) return File.ReadAllBytes(source.Path);
        return CreateLevel(install is { MajorVersion: 2 } ? install.VersionText : null);
    }

    /// <summary>
    /// Creates an empty format-22 level. Game 3.x reads older formats and takes only the provider from the file, so
    /// this one works there too.
    /// </summary>
    /// <param name="loggedVersion">The version of a game 2.x install; null for the default 2.6 version.</param>
    private static byte[] CreateLevel(string? loggedVersion)
    {
        string version = "2.6 (b14)";
        int major = 2, minor = 6, build = 14;
        if (loggedVersion is not null && GameVersion().Match(loggedVersion) is { Success: true } match &&
            loggedVersion.Length + 2 < 128 &&
            int.TryParse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out int loggedMajor) &&
            int.TryParse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture, out int loggedMinor) &&
            int.TryParse(match.Groups[3].ValueSpan, CultureInfo.InvariantCulture, out int loggedBuild))
        {
            version = loggedVersion;
            (major, minor, build) = (loggedMajor, loggedMinor, loggedBuild);
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write("ttw\0"u8);
        writer.Write((uint)Game2MaxFormat);
        writer.Write("V " + version);
        writer.Write(1); // Release type
        writer.Write(major);
        writer.Write(minor);
        writer.Write(build);
        writer.Write(0u); // Reserved
        writer.Write(0); // Game mode
        writer.Write(0u); // Reserved
        writer.Write(62.88f); // Water level
        writer.Write(16); // Chunk size X
        writer.Write(16); // Chunk size Z
        writer.Write(16); // Chunk size Y
        writer.Write(0); // Chunk count
        writer.Write(HeightmapProvider);
        writer.Write(0); // Seed
        writer.Write(0ul); // World time
        writer.Write(0ul); // Time in ticks
        writer.Write((byte)0); // Spawn list version
        writer.Write(0); // Spawn count
        writer.Write(0); // Next entity ID
        writer.Write(-1L); // Save data limit
        writer.Write(0); // Dynamic spawner state length
        writer.Write(0); // AI director state length
        writer.Write(0); // Sleeper volume state length
        writer.Write(0); // Trigger volume state length
        writer.Write(0); // Wall volume state length
        writer.Write(4); // Weather section length, including this field
        writer.Write(NewGuid());
        return stream.ToArray();
    }

    [GeneratedRegex(@"\A([0-9]+)\.([0-9]+)(?:\.[0-9]+)? \(b([0-9]+)\)\z")]
    private static partial Regex GameVersion();

    private static string NewGuid() => Guid.NewGuid().ToString("N").ToUpperInvariant();

    /// <summary>Returns a copy of <paramref name="template"/> with a new world GUID, if it ends with one.</summary>
    public static byte[] WithNewGuid(byte[] template) =>
        EndsWithGuid(template) ? WithGuid(template, NewGuid()) : (byte[])template.Clone();

    private static byte[] WithGuid(byte[] level, string guid)
    {
        var copy = (byte[])level.Clone();
        Encoding.ASCII.GetBytes(guid, copy.AsSpan(copy.Length - GuidBytes));
        return copy;
    }

    /// <summary>Returns the world GUID at the end of a level, if present.</summary>
    public static string? GetWorldGuid(ReadOnlySpan<byte> level) =>
        EndsWithGuid(level) ? Encoding.ASCII.GetString(level[^GuidBytes..]) : null;

    internal static bool EqualsIgnoringWorldId(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        if (EndsWithGuid(a) && EndsWithGuid(b))
            return a[..^GuidBytes].SequenceEqual(b[..^GuidBytes]);
        return a.SequenceEqual(b);
    }

    /// <summary>
    /// Reads the world folder's GUID if its level matches the game version and format of <paramref name="level"/>. A
    /// folder level that shows no ground doesn't have to match, because an export replaces it.
    /// </summary>
    public static string? ReadWorldGuid(string folder, ReadOnlySpan<byte> level)
    {
        if (!EndsWithGuid(level)) return null;
        string path = Path.Combine(WorldFiles.NormalizeFolder(folder), WorldFiles.Level);
        if (!File.Exists(path)) return null;

        try
        {
            using var stream = File.OpenRead(path);
            long headerLimit = stream.Length - (GuidBytes + 1);
            if (headerLimit < 9) return null;
            Span<byte> header = stackalloc byte[(int)Math.Min(headerLimit, MaxHeaderBytes)];
            stream.ReadExactly(header);
            if (!SameGameVersion(header, level[..^(GuidBytes + 1)]) && !ShowsNoGround(header)) return null;

            Span<byte> tail = stackalloc byte[GuidBytes + 1];
            stream.Seek(-tail.Length, SeekOrigin.End);
            stream.ReadExactly(tail);
            return GetWorldGuid(tail);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// As <see cref="ReadWorldGuid(string, ReadOnlySpan{byte})"/>, for a level that replaces
    /// <paramref name="wrongLevel"/>: the folder's level may match that one instead.
    /// </summary>
    internal static string? ReadWorldGuid(string folder, ReadOnlySpan<byte> level, ReadOnlySpan<byte> wrongLevel) =>
        ReadWorldGuid(folder, level) ?? ReadWorldGuid(folder, wrongLevel);

    internal static byte[] WithFolderGuid(byte[] level, string folder) => WithGuidIfAny(level, ReadWorldGuid(folder, level));

    /// <summary>Returns the level with <paramref name="guid"/>, or as it is when there is no GUID or no place for it.</summary>
    internal static byte[] WithGuidIfAny(byte[] level, string? guid) =>
        guid is not null && EndsWithGuid(level) && guid != GetWorldGuid(level) ? WithGuid(level, guid) : level;

    internal static bool EndsWithGuid(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length <= GuidBytes || bytes[^(GuidBytes + 1)] != GuidBytes) return false;
        foreach (byte b in bytes[^GuidBytes..])
            if (!char.IsAsciiHexDigitUpper((char)b) && !char.IsAsciiDigit((char)b)) return false;
        return true;
    }
}
