using System.Diagnostics;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;

namespace MapEditor.Core.GameLink;

public readonly record struct GameLinkInstallation(bool Installed, string? WrongBuildMessage)
{
    private const string Name = "GnosticGameLink";
    internal const string PackageVersion = "1.5.0";

    public static string PackageName(int gameMajorVersion) =>
        $"{Name}-{PackageVersion}{(gameMajorVersion == 2 ? "-game2" : "")}.zip";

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
            $"The installed Gnostic Game Link is for game {build}.x. Install {PackageName(install.MajorVersion)} for game {install.MajorVersion}.x.");
    }

    private static string? FindDll(string modsDir)
    {
        string folder = Path.Combine(modsDir, Name);
        string dll = Path.Combine(folder, Name + ".dll");
        return File.Exists(dll) && File.Exists(Path.Combine(folder, "ModInfo.xml")) ? dll : null;
    }
}
