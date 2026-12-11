namespace MapEditor.Core.IO;

/// <summary>File names inside a game world folder.</summary>
public static class WorldFiles
{
    public const string Height = "dtm.raw";
    public const string Biomes = "biomes.png";
    public const string Roads = "splat3.png";
    public const string Water = "splat4.png";
    public const string Radiation = "radiation.png";
    public const string Prefabs = "prefabs.xml";
    public const string Spawns = "spawnpoints.xml";
    public const string MapInfo = "map_info.xml";
    public const string Level = "main.ttw";

    public static string NormalizeFolder(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    /// <summary>Compares world folder paths using Windows path casing, without requiring the folders to exist.</summary>
    public static bool SameFolder(string folder, string? otherFolder) =>
        !string.IsNullOrEmpty(otherFolder) && string.Equals(NormalizeFolder(folder), NormalizeFolder(otherFolder),
            StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the path is inside <paramref name="folder"/> (not the folder itself), using Windows path casing.</summary>
    public static bool IsInside(string path, string? folder) =>
        folder is not null && Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)).StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a coarse layer (biomes.png, radiation.png) of this size can be laid over a <paramref name="worldSize"/>
    /// world: square, and dividing the world evenly so each cell covers a whole number of metres. Every reader of
    /// these layers assumes that; one that doesn't fit is kept as its original image instead (#16).
    /// </summary>
    public static bool CoarseLayerFits(int worldSize, int width, int height) =>
        width > 0 && width == height && width <= worldSize && worldSize % width == 0;

    /// <summary>The warning for a coarse layer that doesn't fit, kept as it was.</summary>
    public static string CoarseLayerKept(string file, int worldSize, int width, int height) =>
        $"{file} is {width}×{height}, which doesn't fit a {worldSize} m world (it must be square and divide the world size evenly). "
        + "It is kept as it was: the editor doesn't show or paint it, and export writes it back unchanged.";

    /// <summary>Files this editor models and rewrites itself.</summary>
    public static readonly IReadOnlySet<string> Modelled = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        Height, Biomes, Roads, Water, Radiation, Prefabs, Spawns, MapInfo,
    };

    /// <summary>
    /// Caches the game rebuilds on first load (ChunkProviderGenerateWorldFromRaw.processFiles), plus
    /// previews that would be stale after an edit. The writer removes these files when overwriting a world.
    /// </summary>
    public static readonly IReadOnlySet<string> Derived = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "dtm_processed.raw", "splat3_processed.png", "splat4_processed.png",
        "splat3_half.png", "splat4_half.png", "checksums.txt", "preview.jpg", "main.ttw.bak",
    };

    public static bool IsDerived(string fileName) => Derived.Contains(fileName);

    /// <summary>Whether a derived file or a user backup is left out when collecting or writing extra files.</summary>
    public static bool IsExcludedFromExtras(string fileName) =>
        IsDerived(fileName) || fileName.EndsWith(".bak", StringComparison.OrdinalIgnoreCase);

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// Whether <paramref name="name"/> can be written as an extra file inside a world folder: a plain file name (no
    /// folders, drive or parent references, no Windows device name). Excludes modelled files, derived files and backups.
    /// Names come from project files, which may have been made by someone else.
    /// </summary>
    public static bool IsSafeExtraName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return false;
        if (name != Path.GetFileName(name) || Path.IsPathRooted(name)) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains(':')) return false;
        if (name is "." or ".." || name.EndsWith('.') || name.EndsWith(' ')) return false;
        if (DeviceNames.Contains(Path.GetFileNameWithoutExtension(name))) return false;
        return !Modelled.Contains(name) && !IsExcludedFromExtras(name);
    }
}
