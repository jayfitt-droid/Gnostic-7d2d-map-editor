using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MapEditor.Core.GameData;

namespace MapEditor.Core.IO;

/// <summary>
/// main.ttw handling. The file starts with "ttw\0", a format version and the game version string.
/// Generated worlds end with a world GUID written as a length-prefixed 32-character hex string.
/// The editor clones a template or writes an empty format-22 file for game 2.x.
/// </summary>
public static partial class LevelFile
{
    public const int Game2MaxFormat = 22;

    public sealed record Candidate(string Path, int FormatVersion, string GameVersion, DateTime Modified);

    /// <summary>Reads the header of a main.ttw, or null if it is not one.</summary>
    public static Candidate? ReadHeader(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> bytes = stackalloc byte[9 + 127];
            int count = stream.ReadAtLeast(bytes, bytes.Length, false);
            if (count < 9 || ReadFormat(bytes[..count]) is not int version) return null;
            int len = bytes[8]; // short strings: a single 7-bit length byte
            string gameVersion = len < 128 && 9 + len <= count ? Encoding.UTF8.GetString(bytes.Slice(9, len)) : "";
            return new Candidate(path, version, gameVersion, File.GetLastWriteTimeUtc(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static int? ReadFormat(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 8 && bytes[..4].SequenceEqual("ttw\0"u8)
            ? BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) : null;

    public static bool NeedsCompatibleTemplate(byte[]? level, GameInstall? install) =>
        install?.MajorVersion == 2 && ReadFormat(level) > Game2MaxFormat;

    /// <summary>
    /// Picks the best compatible template: the newest format version, then the most recently written file.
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
            return file.Exists && file.Length < 4096 ? ReadHeader(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Loads a compatible template or creates an empty format-22 level for game 2.x.</summary>
    public static byte[]? LoadTemplate(GameInstall? install) => LoadTemplate(install, out _);

    /// <summary>Loads or creates a template and reports the source file when one was used.</summary>
    public static byte[]? LoadTemplate(GameInstall? install, out Candidate? source)
    {
        source = FindTemplate(install);
        if (source is not null) return File.ReadAllBytes(source.Path);
        return install is { MajorVersion: 2 } ? CreateGame2Level(install.VersionText) : null;
    }

    private static byte[] CreateGame2Level(string? loggedVersion)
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
        writer.Write(4); // Provider ID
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
    public static byte[] WithNewGuid(byte[] template)
    {
        var copy = (byte[])template.Clone();
        if (!EndsWithGuid(copy)) return copy;
        var guid = Encoding.ASCII.GetBytes(NewGuid());
        guid.CopyTo(copy, copy.Length - 32);
        return copy;
    }

    internal static bool EndsWithGuid(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 33 || bytes[^33] != 32) return false;
        foreach (byte b in bytes[^32..])
            if (!char.IsAsciiHexDigitUpper((char)b) && !char.IsAsciiDigit((char)b)) return false;
        return true;
    }
}
