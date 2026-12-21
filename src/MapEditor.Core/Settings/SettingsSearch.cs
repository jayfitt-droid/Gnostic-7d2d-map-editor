namespace MapEditor.Core.Settings;

public enum SettingId
{
    Autosave, CheckForUpdates, GameFolder, UserDataFolder, ModPrefabs, LocalPrefabs, Theme, Colours, WorldBackupFolder
}

public enum SettingsSection { General, Game, Prefabs, Appearance }

public sealed record SettingMatch(SettingId Id, SettingsSection Section, string Title, string Description);

public static class SettingsSearch
{
    private static readonly (SettingMatch Setting, string Keywords)[] Catalogue =
    [
        (new(SettingId.Autosave, SettingsSection.General, "Autosave every 5 minutes",
            "Keep a recovery copy of unsaved work."), "automatic save backup"),
        (new(SettingId.CheckForUpdates, SettingsSection.General, "Check for updates at start",
            "Show a prompt when a new version is available."), "startup release notification"),
        (new(SettingId.GameFolder, SettingsSection.Game, "Game folder",
            "Choose a recent install or browse for a folder."), "steam 7 days to die"),
        (new(SettingId.UserDataFolder, SettingsSection.Game, "User data folder",
            "Choose where the game stores saves and worlds."), "generated worlds"),
        (new(SettingId.WorldBackupFolder, SettingsSection.Game, "World backup folder",
            "Where Back Up World puts its zip files."), "back up saves worlds zip"),
        (new(SettingId.ModPrefabs, SettingsSection.Prefabs, "Use prefabs from Mods",
            "Include prefabs from the Mods folder."), "mod sources"),
        (new(SettingId.LocalPrefabs, SettingsSection.Prefabs, "Use prefabs from LocalPrefabs",
            "Include prefabs from the LocalPrefabs folder."), "local prefab sources"),
        (new(SettingId.Theme, SettingsSection.Appearance, "Theme",
            "Switch between the Flat and Modern themes."), "restart layout"),
        (new(SettingId.Colours, SettingsSection.Appearance, "Colours",
            "Use System, Light, or Dark colours."), "color colors mode"),
    ];

    public static IReadOnlyList<SettingMatch> Find(string query)
    {
        string[] words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];

        return Catalogue
            .Where(entry => words.All(word => Matches(entry.Setting, entry.Keywords, word)))
            .Select(entry => entry.Setting)
            .ToArray();
    }

    private static bool Matches(SettingMatch setting, string keywords, string word) =>
        setting.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        setting.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        setting.Section.ToString().Contains(word, StringComparison.OrdinalIgnoreCase) ||
        keywords.Contains(word, StringComparison.OrdinalIgnoreCase);
}
