using System.Diagnostics;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;

namespace MapEditor.Core.GameLink;

public readonly record struct GameLinkInstallation(bool Installed, string? WrongBuildMessage)
{
    private const string Name = "GnosticGameLink";
    internal const string PackageVersion = "1.6.0";
    private const string LatestReleasePage = UserManual.Repository + "/releases/latest";

    /// <summary>
    /// The release page with the mod for this editor. GitHub's latest release is never a pre-release, so a beta or
    /// release candidate opens its own page: the latest one can have an older mod (#784).
    /// </summary>
    public static string DownloadPage(string editorVersion)
    {
        string version = editorVersion.Split('+', 2)[0].Trim();
        return version.Contains('-') && !version.Contains("-dev", StringComparison.OrdinalIgnoreCase)
            ? $"{UserManual.Repository}/releases/tag/v{version}"
            : LatestReleasePage;
    }

    /// <summary>The installed mod's version, or null if it is not installed or can't be read (#777).</summary>
    public Version? ModVersion { get; init; }

    /// <summary>
    /// Whether the settings for backups and flight protection need a newer mod (#777). The running mod decides; without
    /// one, the installed mod does. With neither version known, the answer is no.
    /// </summary>
    public bool NeedsSettingsUpdate(string? runningModVersion) =>
        runningModVersion is not null ? !GameLinkClient.SupportsBackupAndProtection(runningModVersion)
            : ModVersion is { } installed && installed < GameLinkClient.BackupAndProtectionModVersion;

    public static string PackageName(int gameMajorVersion) =>
        $"{Name}-{PackageVersion}{(gameMajorVersion == 2 ? "-game2" : "")}.zip";

    public static string? NotInstalledNote(GameLinkInstallation gameLink, GameInstall? install) =>
        gameLink.Installed ? null :
            $"Gnostic Game Link is not installed. Download {PackageName(install?.MajorVersion ?? 3)} from the release page and extract it into the Mods folder.";

    public static GameLinkInstallation Find(GameInstall? install) =>
        Find(install, path => FileVersionInfo.GetVersionInfo(path).ProductVersion);

    internal static GameLinkInstallation Find(GameInstall? install, Func<string, string?> readProductVersion)
    {
        var userData = install?.UserData ?? GameUserData.Default;
        string? dll = FindDll(userData.ModsDir);
        if (dll is null && install is not null && !WorldFiles.SameFolder(userData.ModsDir, install.ModsDir))
            dll = FindDll(install.ModsDir);
        if (dll is null) return default;
        if (install is null) return new(true, null);

        string? version;
        try
        {
            version = readProductVersion(dll);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(true, null);
        }

        if (string.IsNullOrEmpty(version)) return new(true, null);
        int metadata = version.IndexOf('+');
        bool game2 = metadata >= 0 && version[(metadata + 1)..].Split('.').Contains("game2", StringComparer.OrdinalIgnoreCase);
        int build = game2 ? 2 : 3;
        return new(true, build == install.MajorVersion ? null :
            $"The installed Gnostic Game Link is for game {build}.x. Install {PackageName(install.MajorVersion)} for game {install.MajorVersion}.x.")
        {
            ModVersion = Version.TryParse(metadata < 0 ? version : version[..metadata], out var parsed) ? parsed : null,
        };
    }

    private static string? FindDll(string modsDir)
    {
        string folder = Path.Combine(modsDir, Name);
        string dll = Path.Combine(folder, Name + ".dll");
        return File.Exists(dll) && File.Exists(Path.Combine(folder, "ModInfo.xml")) ? dll : null;
    }
}
