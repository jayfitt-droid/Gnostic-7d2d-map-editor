using MapEditor.Core.Settings;
using MapEditor.Core.Theming;

namespace MapEditor.Core.Tests;

public sealed class SettingsSearchTests
{
    [Theory]
    [InlineData("tips at startup")]
    [InlineData("quick tip")]
    [InlineData("hints")]
    public void FindsTheStartupTipsSwitchInGeneral(string query)
    {
        var setting = Assert.Single(SettingsSearch.Find(query));
        Assert.Equal(SettingId.ShowTipsAtStart, setting.Id);
        Assert.Equal(SettingsSection.General, setting.Section);
        Assert.Equal("Show tips at startup", setting.Title);
    }

    [Theory]
    [InlineData("folder")]
    [InlineData("  FOLDER  ")]
    public void FolderFindsTheFiveFolderSettingsInOrder(string query)
    {
        Assert.Equal(
            [SettingId.GameFolder, SettingId.UserDataFolder, SettingId.WorldBackupFolder, SettingId.ModPrefabs, SettingId.LocalPrefabs],
            SettingsSearch.Find(query).Select(setting => setting.Id));
    }

    [Fact]
    public void BackupFindsAutosaveTheWorldBackupFolderAndTheSaveBackups()
    {
        Assert.Equal([SettingId.Autosave, SettingId.WorldBackupFolder, SettingId.SaveBackupsToKeep],
            SettingsSearch.Find("backup").Select(setting => setting.Id));
        Assert.Equal(SettingId.WorldBackupFolder, Assert.Single(SettingsSearch.Find("back up zip")).Id);
    }

    [Fact]
    public void EveryWordMustMatchAcrossSettingFields()
    {
        Assert.Equal(SettingId.GameFolder, Assert.Single(SettingsSearch.Find("  STEAM \t folder Game  ")).Id);
        Assert.Empty(SettingsSearch.Find("folder autosave"));
    }

    [Fact]
    public void AmericanSpellingFindsColours()
    {
        Assert.Equal(SettingId.Colours, Assert.Single(SettingsSearch.Find("color")).Id);
    }

    [Fact]
    public void GameLinkFindsItsFiveSettingsByTheSectionName()
    {
        var found = SettingsSearch.Find("game link");

        Assert.Equal([SettingId.TeleportAfterExport, SettingId.ShowPlayerOnConnect, SettingId.EditorToFrontOnShow,
            SettingId.SaveBackupsToKeep, SettingId.ProtectPlayerInFlight],
            found.Select(setting => setting.Id));
        Assert.All(found, setting => Assert.Equal("Game Link", setting.SectionName));
    }

    [Theory]
    [InlineData("teleport", SettingId.TeleportAfterExport)]
    [InlineData("playtest export", SettingId.TeleportAfterExport)]
    [InlineData("player marker", SettingId.ShowPlayerOnConnect)]
    [InlineData("connect", SettingId.ShowPlayerOnConnect)]
    [InlineData("focus", SettingId.EditorToFrontOnShow)]
    [InlineData("front window", SettingId.EditorToFrontOnShow)]
    [InlineData("taskbar", SettingId.EditorToFrontOnShow)]
    [InlineData("console", SettingId.EditorToFrontOnShow)]
    [InlineData("backups keep", SettingId.SaveBackupsToKeep)]
    [InlineData("rebuild", SettingId.SaveBackupsToKeep)]
    [InlineData("flight", SettingId.ProtectPlayerInFlight)]
    [InlineData("god mode", SettingId.ProtectPlayerInFlight)]
    [InlineData("enemies", SettingId.ProtectPlayerInFlight)]
    public void EachGameLinkSettingIsFoundByItsWords(string query, SettingId expected)
    {
        Assert.Equal(expected, Assert.Single(SettingsSearch.Find(query)).Id);
    }

    [Theory]
    [InlineData("language")]
    [InlineData("translation locale")]
    public void FindsLanguageInAppearance(string query)
    {
        var setting = Assert.Single(SettingsSearch.Find(query));
        Assert.Equal(SettingId.Language, setting.Id);
        Assert.Equal(SettingsSection.Appearance, setting.Section);
        Assert.Equal("Appearance", setting.SectionName);
        Assert.Equal("Language", setting.Title);
    }

    [Theory]
    [InlineData("theme", "Modern", "Modern")]
    [InlineData("FLAT theme", "Modern", "Flat")]
    [InlineData("flat modern", "Flat", "Modern")]
    public void ThemeTargetUsesQueryThenSelection(string query, string selected, string expected) =>
        Assert.Equal(expected, SettingsSearch.ThemeTarget(query, selected));

    [Theory]
    [InlineData("colours", ColourMode.Light, ColourMode.Light)]
    [InlineData("LIGHT", ColourMode.Dark, ColourMode.Light)]
    [InlineData("system light dark", ColourMode.System, ColourMode.Dark)]
    [InlineData("system", ColourMode.Dark, ColourMode.System)]
    public void ColourTargetUsesQueryThenSelection(string query, ColourMode selected, ColourMode expected) =>
        Assert.Equal(expected, SettingsSearch.ColourTarget(query, selected));

    [Theory]
    [InlineData("")]
    [InlineData("  \t ")]
    [InlineData("unmatched")]
    public void QueryCanReturnNoResults(string query)
    {
        Assert.Empty(SettingsSearch.Find(query));
    }
}
