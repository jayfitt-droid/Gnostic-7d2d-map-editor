using System.Text.RegularExpressions;
using Microsoft.Win32;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Messages;

namespace MapEditor.Core.GameData;

/// <summary>A 7 Days to Die install. The editor reads stamps, prefabs and config from its Data folder.</summary>
public sealed partial class GameInstall
{
    private GameInstall(string root, string? userDataOverride)
    {
        Root = root;
        MajorVersion = !File.Exists(Path.Combine(ConfigDir, "Localization.csv")) &&
            File.Exists(Path.Combine(ConfigDir, "Localization.txt")) ? 2 : 3;
        var (version, loggedFolder) = ReadLog(root);
        VersionText = version?.StartsWith($"{MajorVersion}.", StringComparison.Ordinal) == true ? version : null;

        bool undeadLegacy = File.Exists(Path.Combine(ModsDir, "UndeadLegacy", "ModInfo.xml"));
        if (loggedFolder is not null)
            DetectedUserData = new(loggedFolder, GameUserDataSource.GameLog, undeadLegacy);
        else if (File.Exists(Path.Combine(root, "ModLauncher.cfg")))
            DetectedUserData = new(root, GameUserDataSource.ModLauncher, undeadLegacy);
        else
            DetectedUserData = GameUserData.Default with { HasUndeadLegacy = undeadLegacy };

        UserData = string.IsNullOrWhiteSpace(userDataOverride) ? DetectedUserData
            : new(Path.GetFullPath(userDataOverride), GameUserDataSource.UserOverride, undeadLegacy);
        // Worked out here, off the UI thread: the check reads the disk for each parent folder.
        SavedUserDataFolderWarning = UserData.Source == GameUserDataSource.UserOverride &&
            UserDataFolderWarningReason(UserData.Root) is { } reason
            ? $"Check this folder: {reason} Edit > Settings... > Game can change it."
            : null;
    }

    public string Root { get; }
    public string DataDir => Path.Combine(Root, "Data");
    public string ConfigDir => Path.Combine(DataDir, "Config");
    public string StampsDir => Path.Combine(DataDir, "Stamps");
    public string PrefabsDir => Path.Combine(DataDir, "Prefabs");
    public string WorldsDir => Path.Combine(DataDir, "Worlds");

    /// <summary>Game major version inferred from the localization file. Defaults to 3 if neither file exists.</summary>
    public int MajorVersion { get; }

    /// <summary>The exact version from the newest install log, when it matches the detected major version.</summary>
    public string? VersionText { get; }
    public string VersionLabel => VersionText ?? $"{MajorVersion}.x";
    /// <summary>The automatically detected folders, before any override.</summary>
    public GameUserData DetectedUserData { get; }
    public GameUserData UserData { get; }

    /// <summary>Asks for confirmation when a selected user data folder looks wrong.</summary>
    public MessageBoxContent? UserDataFolderWarning(string? folder)
    {
        if (UserDataFolderWarningReason(folder) is not { } reason) return null;

        string detected = $"\"{DetectedUserData.Root}\"";
        string source = DetectedUserData.Source switch
        {
            GameUserDataSource.GameLog => $"The game's log reports {detected} as the user data folder for this install.",
            GameUserDataSource.ModLauncher => $"The Mod Launcher uses the game folder {detected} for user data.",
            _ => $"The default user data folder is {detected}.",
        };
        return new("Use this folder anyway?", "It doesn't look like a user data folder.")
        {
            BoxTitle = reason,
            Box = source,
        };
    }

    /// <summary>Describes a suspicious saved override for the World tab.</summary>
    public string? SavedUserDataFolderWarning { get; }

    private string? UserDataFolderWarningReason(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try { folder = WorldFiles.NormalizeFolder(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }

        if (WorldFiles.SameFolder(folder, DetectedUserData.Root)) return null;
        if (string.Equals(Path.GetFileName(folder), "Mods", StringComparison.OrdinalIgnoreCase))
            return $"\"{folder}\" is a Mods folder, not a user data folder.";

        if (WorldFiles.SameFolder(folder, Root)) return $"\"{folder}\" is the game folder.";
        if (WorldFiles.IsInside(folder, Root)) return $"\"{folder}\" is inside the game folder \"{Root}\".";

        for (string? ancestor = folder; ancestor is not null; ancestor = Path.GetDirectoryName(ancestor))
        {
            if (!IsValid(ancestor)) continue;
            return ancestor == folder ? $"\"{folder}\" is another game's folder."
                : $"\"{folder}\" is inside the game folder \"{ancestor}\".";
        }
        return null;
    }

    /// <summary>The game's own Mods folder.</summary>
    public string ModsDir => Path.Combine(Root, "Mods");

    /// <summary>Mod folders, in the order the game loads them.</summary>
    public IEnumerable<string> ModFolders(string? userModsDir = null)
    {
        foreach (string root in new[] { ModsDir, userModsDir ?? UserData.ModsDir }
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p))).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            foreach (string folder in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
                if (File.Exists(Path.Combine(folder, "ModInfo.xml"))) yield return folder;
        }
    }

    /// <summary>Where Gnostic Game Link writes its pictures for the current user.</summary>
    public static string GameLinkPicturesDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "7DaysToDie", "GnosticGameLink", "Pictures");

    /// <summary>Where Gnostic Game Link writes the current game's session token.</summary>
    public static string GameLinkSessionTokenPath => GameLinkProtocol.SessionTokenPath;

    /// <summary>
    /// Names of saved games on the world with folder name <paramref name="worldName"/>. Chunks those games
    /// have already generated are stored in the save and are not rebuilt when the world files change.
    /// </summary>
    public static IReadOnlyList<string> SavedGamesOn(string worldName, string? savesDir = null)
    {
        string dir = Path.Combine(savesDir ?? GameUserData.Default.SavesDir, worldName);
        if (worldName.Length == 0 || !Directory.Exists(dir)) return [];
        return [.. Directory.EnumerateDirectories(dir)
            .Where(game => Directory.Exists(Path.Combine(game, "Region")))
            .Select(game => Path.GetFileName(game))
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>True if the folder looks like a game install (has the config this editor needs).</summary>
    public static bool IsValid(string root) =>
        File.Exists(Path.Combine(root, "Data", "Config", "biomes.xml")) &&
        File.Exists(Path.Combine(root, "Data", "Config", "rwgmixer.xml"));

    public static GameInstall Open(string root, string? userDataOverride = null)
    {
        if (!IsValid(root)) throw new DirectoryNotFoundException($"'{root}' is not a 7 Days to Die install (Data/Config is missing).");
        return new GameInstall(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), userDataOverride);
    }

    private static (string? Version, string? Folder) ReadLog(string root)
    {
        string data = Path.Combine(root, "7DaysToDie_Data");
        string? version = null, argumentFolder = null, reportedFolder = null;
        try
        {
            if (!Directory.Exists(data)) return (null, null);
            var log = new DirectoryInfo(data).EnumerateFiles("output_log*.txt")
                .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
            if (log is null) return (null, null);
            using var stream = log.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            for (int linesRead = 0; linesRead < 500 && reader.ReadLine() is { } line; linesRead++)
            {
                if (version is null && LogVersion().Match(line) is { Success: true } match)
                    version = match.Groups[1].Value;
                if (argumentFolder is null && line.Contains("INF Command line arguments:", StringComparison.Ordinal) &&
                    UserDataArgument().Match(line) is { Success: true } argument)
                    argumentFolder = LogPath(argument.Groups["path"].Value, root);
                const string prefix = "INF UserDataFolder:";
                int start = line.IndexOf(prefix, StringComparison.Ordinal);
                if (reportedFolder is null && start >= 0) reportedFolder = LogPath(line[(start + prefix.Length)..], root);
                if (version is not null && (argumentFolder is not null || reportedFolder is not null)) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A log is optional and the game can replace it while the editor starts.
        }
        return (version, argumentFolder ?? reportedFolder);
    }

    private static string? LogPath(string value, string root)
    {
        value = value.Trim().Trim('"');
        if (value.Length == 0) return null;
        try { return Path.GetFullPath(value, root); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return null; }
    }

    [GeneratedRegex(@"INF Version:\s*V\s+(\d+(?:\.\d+)+(?:\s+\(b\d+\))?)")]
    private static partial Regex LogVersion();

    [GeneratedRegex("""(?:^|\s)(?:-userdatafolder="(?<path>[^"]+)"|"-userdatafolder=(?<path>[^"]+)"|-userdatafolder=(?<path>[^"]+?)(?=\s+"?-[a-z]|$))""", RegexOptions.IgnoreCase)]
    private static partial Regex UserDataArgument();

    /// <summary>Finds installs from Steam's library folders. The user can always pick a folder instead.</summary>
    public static IReadOnlyList<string> FindCandidates()
    {
        var found = new List<string>();
        foreach (var library in SteamLibraries())
        {
            string path = Path.Combine(library, "steamapps", "common", "7 Days To Die");
            if (IsValid(path) && !found.Contains(path, StringComparer.OrdinalIgnoreCase)) found.Add(path);
        }
        return found;
    }

    /// <summary>
    /// Steam's library folders, from the registry and libraryfolders.vdf. This runs at startup, so a registry key or
    /// VDF file that can't be read is skipped rather than stopping the editor opening (#17).
    /// </summary>
    private static IEnumerable<string> SteamLibraries()
    {
        var roots = new List<string>();
        try
        {
            if (OperatingSystem.IsWindows() &&
                Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string steamPath)
                roots.Add(steamPath.Replace('/', Path.DirectorySeparatorChar));
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            // No registry entry to go on; Program Files below may still find Steam.
        }
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));

        var libraries = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root)) continue;
            libraries.Add(root);
            string vdf = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(vdf)) continue;
            string text;
            try
            {
                text = File.ReadAllText(vdf);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (Match m in VdfPath().Matches(text))
                libraries.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }
        return libraries.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex VdfPath();
}
