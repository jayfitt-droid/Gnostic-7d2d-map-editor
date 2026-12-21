using MapEditor.Core.Settings;

namespace MapEditor.Core.Tests;

public sealed class SettingsSearchTests
{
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
    public void BackupFindsAutosaveAndTheWorldBackupFolder()
    {
        Assert.Equal([SettingId.Autosave, SettingId.WorldBackupFolder], SettingsSearch.Find("backup").Select(setting => setting.Id));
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
    public void GameLinkFindsItsThreeSettingsByTheSectionName()
    {
        var found = SettingsSearch.Find("game link");

        Assert.Equal([SettingId.TeleportAfterExport, SettingId.ShowPlayerOnConnect, SettingId.EditorToFrontOnShow],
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
    public void EachGameLinkSettingIsFoundByItsWords(string query, SettingId expected)
    {
        Assert.Equal(expected, Assert.Single(SettingsSearch.Find(query)).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \t ")]
    [InlineData("unmatched")]
    public void QueryCanReturnNoResults(string query)
    {
        Assert.Empty(SettingsSearch.Find(query));
    }
}
