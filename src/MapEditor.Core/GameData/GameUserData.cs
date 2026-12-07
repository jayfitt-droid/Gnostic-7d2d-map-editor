namespace MapEditor.Core.GameData;

public enum GameUserDataSource
{
    Default,
    GameLog,
    ModLauncher,
    UserOverride,
}

/// <summary>The data folders used by a game install, including the Undead Legacy layout when installed.</summary>
public sealed record GameUserData(string Root, GameUserDataSource Source, bool HasUndeadLegacy = false)
{
    public static GameUserData Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "7DaysToDie"),
        GameUserDataSource.Default);

    private string WorldsAndSavesRoot => HasUndeadLegacy ? Path.Combine(Root, "UndeadLegacy") : Root;

    public string GeneratedWorldsDir => Path.Combine(WorldsAndSavesRoot, "GeneratedWorlds");
    public string SavesDir => Path.Combine(WorldsAndSavesRoot, "Saves");
    public string ModsDir => Path.Combine(Root, "Mods");
    public string LocalPrefabsDir => Path.Combine(Root, "LocalPrefabs");

    public string SourceText => Source switch
    {
        GameUserDataSource.GameLog => "from the game's log",
        GameUserDataSource.ModLauncher => "Mod Launcher install",
        GameUserDataSource.UserOverride => "set by you",
        _ => "default",
    };
}
