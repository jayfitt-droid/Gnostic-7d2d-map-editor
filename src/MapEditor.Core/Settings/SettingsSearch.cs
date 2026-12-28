using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Theming;

namespace MapEditor.Core.Settings;

public enum SettingId
{
    Autosave, CheckForUpdates, GameFolder, UserDataFolder, ModPrefabs, LocalPrefabs, Theme, Colours, WorldBackupFolder,
    TeleportAfterExport, ShowPlayerOnConnect, EditorToFrontOnShow, SaveBackupsToKeep, ProtectPlayerInFlight, ShowTipsAtStart, Language
}

public enum SettingsSection { General, Game, GameLink, Prefabs, Appearance }

public sealed record SettingMatch(SettingId Id, SettingsSection Section, string Title, string Description)
{
    /// <summary>The section's name as the Settings window shows it.</summary>
    public string SectionName => Section switch
    {
        SettingsSection.General => "General",
        SettingsSection.Game => "Game",
        SettingsSection.GameLink => "Game Link",
        SettingsSection.Prefabs => "Prefabs",
        SettingsSection.Appearance => "Appearance",
        _ => throw new ArgumentOutOfRangeException(nameof(Section)),
    };
}

public static class SettingsSearch
{
    private static readonly (SettingMatch Setting, string Keywords)[] Catalogue =
    [
        (new(SettingId.Autosave, SettingsSection.General, "Autosave every 5 minutes",
            "Keep a recovery copy of unsaved work."), "automatic save backup"),
        (new(SettingId.CheckForUpdates, SettingsSection.General, "Check for updates at start",
            "Show a prompt when a new version is available."), "startup release notification"),
        (new(SettingId.ShowTipsAtStart, SettingsSection.General, "Show tips at startup",
            "Show a quick tip when the editor starts on the start screen."), "help hints"),
        (new(SettingId.GameFolder, SettingsSection.Game, "Game folder",
            "Choose a recent install or browse for a folder."), "steam 7 days to die"),
        (new(SettingId.UserDataFolder, SettingsSection.Game, "User data folder",
            "Choose where the game stores saves and worlds."), "generated worlds"),
        (new(SettingId.WorldBackupFolder, SettingsSection.Game, "World backup folder",
            "Where Back Up World puts its zip files."), "back up saves worlds zip"),
        (new(SettingId.TeleportAfterExport, SettingsSection.GameLink, "Teleport to the map view after export",
            "After a playtest export, the game moves the player to the centre of the map view."), "playtest move player"),
        (new(SettingId.ShowPlayerOnConnect, SettingsSection.GameLink, "Show the player when the game connects",
            "Show player turns on by itself when the game has this world open."), "marker position arrow connect connection"),
        (new(SettingId.EditorToFrontOnShow, SettingsSection.GameLink, "Bring the editor to the front when I type \"editor\" in the game",
            "If this is off, the taskbar button of the editor flashes."), "focus front window taskbar flash console command"),
        (new(SettingId.SaveBackupsToKeep, SettingsSection.GameLink, "Save backups to keep",
            "Backups of each save that stay. A lower number removes old backups only when the next backup is made."),
            "rebuild playtest number count"),
        (new(SettingId.ProtectPlayerInFlight, SettingsSection.GameLink, "Protect the player during camera flights",
            "Enemies cannot hurt the player while the camera flies. The protection ends with the flight."),
            "god mode invincible damage zombies path safe"),
        (new(SettingId.ModPrefabs, SettingsSection.Prefabs, "Use prefabs from Mods",
            "Include prefabs from the Mods folder."), "mod sources"),
        (new(SettingId.LocalPrefabs, SettingsSection.Prefabs, "Use prefabs from LocalPrefabs",
            "Include prefabs from the LocalPrefabs folder."), "local prefab sources"),
        (new(SettingId.Language, SettingsSection.Appearance, LocalizedText.Shared.Get("Settings_Language"),
            LocalizedText.Shared.Get("Settings_LanguageRestart")), "language translation locale"),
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

    public static string ThemeTarget(string query, string selected) =>
        Contains(query, "modern") ? AppSettings.ModernTheme :
        Contains(query, "flat") ? AppSettings.FlatTheme : selected;

    public static ColourMode ColourTarget(string query, ColourMode selected) =>
        Contains(query, "dark") ? ColourMode.Dark :
        Contains(query, "light") ? ColourMode.Light :
        Contains(query, "system") ? ColourMode.System : selected;

    private static bool Contains(string text, string word) => text.Contains(word, StringComparison.OrdinalIgnoreCase);

    private static bool Matches(SettingMatch setting, string keywords, string word) =>
        setting.Title.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        setting.Description.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        setting.SectionName.Contains(word, StringComparison.OrdinalIgnoreCase) ||
        keywords.Contains(word, StringComparison.OrdinalIgnoreCase);
}
