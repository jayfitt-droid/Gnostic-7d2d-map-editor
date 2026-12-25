using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class GameInstallCompatibilityTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mapeditor-install-").FullName;
    private string Game => Path.Combine(_root, "game");
    private string Config => Path.Combine(Game, "Data", "Config");
    private string Profile => Path.Combine(_root, "player data - test");
    private const string VanillaNames = "Key,File,Type,UsedInMainMenu,NoTranslate,english\n" +
        "apartments_01,prefabs,POIName,,,Good Life Apartments\n";

    public GameInstallCompatibilityTests()
    {
        Write(Path.Combine(Config, "biomes.xml"), "<biomes />");
        Write(Path.Combine(Config, "rwgmixer.xml"), "<rwgmixer />");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Recent_game_folders_include_the_current_install_when_the_recent_list_is_full()
    {
        string[] recent = Enumerable.Range(0, SettingsMerge.MaxRecentGameFolders)
            .Select(i => Path.Combine(_root, $"recent-{i}")).ToArray();
        foreach (string folder in recent)
        {
            Write(Path.Combine(folder, "Data", "Config", "biomes.xml"), "<biomes />");
            Write(Path.Combine(folder, "Data", "Config", "rwgmixer.xml"), "<rwgmixer />");
        }

        string alias = recent[0] + Path.DirectorySeparatorChar;
        var displayed = RecentGameFolder.ForDisplay(["", "\0", Profile, alias, .. recent], Game);

        Assert.Equal(SettingsMerge.MaxRecentGameFolders, displayed.Count);
        Assert.Equal(new RecentGameFolder(Game, true), displayed[0]);
        Assert.Equal(recent[..^1], displayed.Skip(1).Select(entry => entry.Path));
        Assert.Single(displayed, entry => entry.IsCurrent);
    }

    [Theory]
    [InlineData("txt", 2)]
    [InlineData("csv", 3)]
    public void Localization_file_identifies_the_game_major_version(string extension, int major)
    {
        Write(Path.Combine(Config, $"Localization.{extension}"), VanillaNames);
        var install = GameInstall.Open(Game);
        Assert.Equal(major, install.MajorVersion);
        Assert.Equal($"{major}.x", install.VersionLabel);
    }

    [Theory]
    [InlineData("txt", 2)]
    [InlineData("csv", 3)]
    public void Mixer_load_uses_the_selected_install_version(string extension, int major)
    {
        Write(Path.Combine(Config, $"Localization.{extension}"), VanillaNames);
        Assert.Equal(major, RwgMixer.Load(GameInstall.Open(Game), 2048).GameMajorVersion);
    }

    [Theory]
    [InlineData("INF Command line arguments: game -userdatafolder={0} -skipintro")]
    [InlineData("INF Command line arguments: game -userdatafolder={0} \"-logfile=My Logs/output_log.txt\"")]
    [InlineData("INF Command line arguments: game -userdatafolder=\"{0}\" -skipintro")]
    [InlineData("INF Command line arguments: game \"-userdatafolder={0}\" -skipintro")]
    [InlineData("INF Command line arguments: game -userdatafolder={0}")]
    [InlineData("INF UserDataFolder: {0}")]
    public void Newest_log_supplies_user_data_and_version(string line)
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        Write(Path.Combine(Game, "ModLauncher.cfg"), "{}");
        var old = Log("output_log-old.txt", "INF UserDataFolder: old");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-1));
        Log("output_log.txt", "2026-01-01 INF Version: V 2.6 (b14) Compatibility Version: V 2.6, Build: test\n" +
            string.Format(System.Globalization.CultureInfo.InvariantCulture, line, Profile));

        var install = GameInstall.Open(Game);
        Assert.Equal("2.6 (b14)", install.VersionText);
        Assert.Equal(new GameUserData(Profile, GameUserDataSource.GameLog), install.UserData);
    }

    [Fact]
    public void Stale_log_version_is_ignored_but_the_user_data_folder_is_kept()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        Log("output_log.txt", $"INF Version: V 3.4.0 (b6)\nINF UserDataFolder: {Profile}");

        var install = GameInstall.Open(Game);

        Assert.Null(install.VersionText);
        Assert.Equal("2.x", install.VersionLabel);
        Assert.Equal(Profile, install.UserData.Root);
        Assert.Equal("V 2.6 (b14)", LevelFile.ReadHeader(Export(TestWorlds.Blank(64, name: "Test"), install, "export"))?.GameVersion);
    }

    [Fact]
    public void Log_reading_stops_after_finding_the_version_and_user_data()
    {
        Log("output_log.txt", $"INF Version: V 3.4 (b6)\nINF UserDataFolder: {Profile}\n" +
            "INF Command line arguments: game -userdatafolder=other");

        var install = GameInstall.Open(Game);

        Assert.Equal("3.4 (b6)", install.VersionText);
        Assert.Equal(Profile, install.UserData.Root);
    }

    [Theory]
    [InlineData(498, true)]
    [InlineData(499, false)]
    public void Log_reading_checks_only_the_first_500_lines(int fillerLines, bool found)
    {
        Log("output_log.txt", "INF Version: V 3.4 (b6)\n" + new string('\n', fillerLines) +
            $"INF UserDataFolder: {Profile}");

        var install = GameInstall.Open(Game);

        Assert.Equal("3.4 (b6)", install.VersionText);
        Assert.Equal(found ? Profile : GameUserData.Default.Root, install.UserData.Root);
    }

    [Fact]
    public void Command_line_user_data_takes_precedence_over_reported_folder()
    {
        Log("output_log.txt", $"INF Command line arguments: game -userdatafolder={Profile}\nINF UserDataFolder: other");
        Assert.Equal(Profile, GameInstall.Open(Game).UserData.Root);
    }

    [Fact]
    public void User_data_falls_back_to_mod_launcher_or_default_and_honors_override()
    {
        Assert.Equal(GameUserData.Default, GameInstall.Open(Game).UserData);
        Write(Path.Combine(Game, "ModLauncher.cfg"), "{}");
        Assert.Equal(new GameUserData(Game, GameUserDataSource.ModLauncher), GameInstall.Open(Game).UserData);
        Log("output_log.txt", "INF UserDataFolder: detected");
        Assert.Equal(new GameUserData(Profile, GameUserDataSource.UserOverride), GameInstall.Open(Game, Profile).UserData);
    }

    [Theory]
    [InlineData("Mods")]
    [InlineData("mOdS")]
    public void User_data_warning_names_the_mods_folder_and_the_folder_from_the_game_log(string name)
    {
        Log("output_log.txt", $"INF UserDataFolder: {Profile}");
        var install = GameInstall.Open(Game);
        string folder = Path.Combine(_root, name);

        string? warning = install.UserDataFolderWarning(folder + Path.DirectorySeparatorChar)?.ToText();

        Assert.NotNull(warning);
        Assert.Contains($"\"{folder}\" is a Mods folder", warning);
        Assert.Contains($"The game's log reports \"{Profile}\"", warning);
    }

    [Fact]
    public void User_data_warning_checks_the_current_game_folder_and_its_children()
    {
        var install = GameInstall.Open(Game);
        string child = Path.Combine(Game.ToUpperInvariant(), "Data", "Saves");

        Assert.Contains($"\"{Game}\" is the game folder", install.UserDataFolderWarning(Game)!.ToText());
        string? warning = install.UserDataFolderWarning(child + Path.DirectorySeparatorChar)?.ToText();
        Assert.NotNull(warning);
        Assert.Contains($"\"{child}\" is inside the game folder \"{Game}\"", warning);
        Assert.Contains($"The default user data folder is \"{GameUserData.Default.Root}\"", warning);
    }

    [Fact]
    public void User_data_warning_allows_the_mod_launcher_game_folder()
    {
        Write(Path.Combine(Game, "ModLauncher.cfg"), "{}");
        var install = GameInstall.Open(Game);

        Assert.Null(install.UserDataFolderWarning(Game));
        Assert.Contains($"The Mod Launcher uses the game folder \"{Game}\"",
            install.UserDataFolderWarning(install.ModsDir)!.ToText());
    }

    [Fact]
    public void User_data_warning_checks_other_game_folders_and_their_children()
    {
        string otherGame = Path.Combine(_root, "other game");
        string otherConfig = Path.Combine(otherGame, "Data", "Config");
        Write(Path.Combine(otherConfig, "biomes.xml"), "<biomes />");
        Write(Path.Combine(otherConfig, "rwgmixer.xml"), "<rwgmixer />");
        var install = GameInstall.Open(Game);

        Assert.Contains($"\"{otherGame}\" is another game's folder", install.UserDataFolderWarning(otherGame)!.ToText());
        Assert.Contains($"inside the game folder \"{otherGame}\"",
            install.UserDataFolderWarning(Path.Combine(otherGame, "player data", "nested"))!.ToText());
    }

    [Fact]
    public void User_data_warning_allows_an_outside_folder_and_the_detected_folder()
    {
        string detected = Path.Combine(Game, "player data");
        Log("output_log.txt", $"INF UserDataFolder: {detected}");
        Directory.CreateDirectory(Profile);
        var install = GameInstall.Open(Game);

        Assert.Null(install.UserDataFolderWarning(Profile));
        Assert.Null(install.UserDataFolderWarning(detected.ToUpperInvariant() + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("bad\0folder")]
    public void User_data_warning_ignores_missing_or_malformed_paths(string? folder)
    {
        Assert.Null(GameInstall.Open(Game).UserDataFolderWarning(folder));
    }

    [Fact]
    public void Saved_user_data_warning_explains_where_to_change_the_override()
    {
        string mods = Path.Combine(Game, "Mods");
        var install = GameInstall.Open(Game, mods);

        Assert.Equal($"Check this folder: \"{mods}\" is a Mods folder, not a user data folder. " +
            "Edit > Settings... > Game can change it.", install.SavedUserDataFolderWarning);
        Assert.Null(GameInstall.Open(Game, Profile).SavedUserDataFolderWarning);

        Log("output_log.txt", $"INF UserDataFolder: {mods}");
        Assert.Null(GameInstall.Open(Game).SavedUserDataFolderWarning);
        Assert.Null(GameInstall.Open(Game, mods).SavedUserDataFolderWarning);
    }

    [Fact]
    public void Undead_legacy_moves_worlds_and_saves_inside_user_data()
    {
        Write(Path.Combine(Game, "Mods", "UndeadLegacy", "ModInfo.xml"), "<xml />");
        var data = GameInstall.Open(Game, Profile).UserData;
        Assert.True(data.HasUndeadLegacy);
        Assert.Equal(Path.Combine(Profile, "UndeadLegacy", "GeneratedWorlds"), data.GeneratedWorldsDir);
        Assert.Equal(Path.Combine(Profile, "UndeadLegacy", "Saves"), data.SavesDir);
        Assert.Equal(Path.Combine(Profile, "Mods"), data.ModsDir);
        Assert.Equal(Path.Combine(Profile, "LocalPrefabs"), data.LocalPrefabsDir);
    }

    [Fact]
    public void Templates_respect_the_install_version_and_user_data()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        Write(Path.Combine(Game, "Mods", "UndeadLegacy", "ModInfo.xml"), "<xml />");
        var game2 = GameInstall.Open(Game, Profile);
        string generated = game2.UserData.GeneratedWorldsDir;
        string old = PutLevel(game2.WorldsDir, "Old", 12);
        string compatible = PutLevel(generated, "Compatible", 22);
        string newer = PutLevel(generated, "Newer", 23);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(1));
        Assert.Equal(compatible, LevelFile.FindTemplate(game2)?.Path);
        Assert.True(GameLinkPlaytest.CanOpen(Path.GetDirectoryName(compatible), game2));

        Write(Path.Combine(Config, "Localization.csv"), VanillaNames);
        var game3 = GameInstall.Open(Game, Profile);
        Assert.Equal(newer, LevelFile.FindTemplate(game3)?.Path);
        Assert.True(GameLinkPlaytest.CanOpen(Path.GetDirectoryName(newer), game3));
    }

    [Theory]
    [InlineData("txt", "1.3.0", "GnosticGameLink-1.6.0-game2.zip")]
    [InlineData("txt", "1.3.1", "GnosticGameLink-1.6.0-game2.zip")]
    [InlineData("txt", "1.3.1+game2", null)]
    [InlineData("txt", "1.3.1+game2.abc123", null)]
    [InlineData("txt", "1.3.1+abc123.GAME2.tail", null)]
    [InlineData("csv", "1.3.1", null)]
    [InlineData("csv", "1.3.1+abc123", null)]
    [InlineData("csv", "1.3.1+abc123.game20", null)]
    [InlineData("csv", "1.3.1+game2", "GnosticGameLink-1.6.0.zip")]
    public void Game_Link_names_the_right_zip_when_the_installed_build_differs(
        string extension, string productVersion, string? expectedZip)
    {
        Write(Path.Combine(Config, $"Localization.{extension}"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        string dll = WriteGameLinkMod(install.ModsDir);

        var mod = GameLinkInstallation.Find(install, path =>
        {
            Assert.Equal(dll, path);
            return productVersion;
        });

        Assert.True(mod.Installed);
        if (expectedZip is null) Assert.Null(mod.WrongBuildMessage);
        else Assert.Contains($"Install {expectedZip} ", mod.WrongBuildMessage);
    }

    [Theory]
    [InlineData("1.5.0", "1.5.0")]
    [InlineData("1.5.0+game2", "1.5.0")]
    [InlineData("1.6.0+abc123.game2", "1.6.0")]
    [InlineData("unreadable", null)]
    [InlineData("+game2", null)]
    [InlineData("", null)]
    public void Game_Link_reads_the_installed_version(string productVersion, string? expected)
    {
        Write(Path.Combine(Config, "Localization.csv"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        WriteGameLinkMod(install.ModsDir);

        var mod = GameLinkInstallation.Find(install, _ => productVersion);

        Assert.True(mod.Installed);
        Assert.Equal(expected, mod.ModVersion?.ToString());
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, "1.5.0", true)]
    [InlineData(null, "1.6.0", false)]
    [InlineData("1.5.0", "1.6.0", true)]
    [InlineData("1.6.0", "1.5.0", false)]
    [InlineData("1.4.0", null, true)]
    public void Game_Link_settings_need_an_update_by_the_running_mod_or_else_the_installed_one(
        string? running, string? installed, bool expected)
    {
        var mod = new GameLinkInstallation(installed is not null, null)
        {
            ModVersion = installed is null ? null : Version.Parse(installed),
        };

        Assert.Equal(expected, mod.NeedsSettingsUpdate(running));
    }

    [Theory]
    [InlineData("2.9.0", "/releases/latest")]
    [InlineData("2.9.0+b2c461c7", "/releases/latest")]
    [InlineData("2.0.0-dev", "/releases/latest")]
    [InlineData("", "/releases/latest")]
    [InlineData("2.9.0-rc.1", "/releases/tag/v2.9.0-rc.1")]
    [InlineData("2.9.0-beta.2+b2c461c7", "/releases/tag/v2.9.0-beta.2")]
    public void Game_Link_download_page_has_the_mod_for_this_editor(string version, string page)
    {
        Assert.Equal(UserManual.Repository + page, GameLinkInstallation.DownloadPage(version));
    }

    [Theory]
    [InlineData("csv", "GnosticGameLink-1.6.0.zip")]
    [InlineData("txt", "GnosticGameLink-1.6.0-game2.zip")]
    [InlineData(null, "GnosticGameLink-1.6.0.zip")]
    public void Game_Link_settings_name_the_download_when_the_mod_is_missing(string? extension, string expectedZip)
    {
        GameInstall? install = null;
        if (extension is not null)
        {
            Write(Path.Combine(Config, $"Localization.{extension}"), VanillaNames);
            install = GameInstall.Open(Game, Profile);
        }

        var missing = install is null ? default : GameLinkInstallation.Find(install);
        Assert.Equal(
            $"Gnostic Game Link is not installed. Download {expectedZip} from the release page and extract it into the Mods folder.",
            GameLinkInstallation.NotInstalledNote(missing, install));

        if (install is not null)
        {
            WriteGameLinkMod(install.ModsDir);
            var installed = GameLinkInstallation.Find(install, _ => null);
            Assert.Null(GameLinkInstallation.NotInstalledNote(installed, install));
        }
    }

    [Fact]
    public void Game_Link_package_version_matches_ModInfo()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "MapEditor.slnx")))
            root = root.Parent;

        Assert.NotNull(root);
        var modInfo = XDocument.Load(Path.Combine(root.FullName, "mod", "GnosticGameLink", "ModInfo.xml"));
        Assert.Equal(GameLinkInstallation.PackageVersion, (string?)modInfo.Root?.Element("Version")?.Attribute("value"));
    }

    [Fact]
    public void Game_Link_reads_the_user_mod_before_the_game_mod()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        Assert.False(GameLinkInstallation.Find(install).Installed);

        string gameDll = WriteGameLinkMod(install.ModsDir);
        File.Copy(typeof(GameInstall).Assembly.Location, gameDll, overwrite: true);
        Assert.Contains("GnosticGameLink-1.6.0-game2.zip", GameLinkInstallation.Find(install).WrongBuildMessage);

        string userDll = WriteGameLinkMod(install.UserData.ModsDir);
        var mod = GameLinkInstallation.Find(install, path => path == userDll ? "1.3.1+game2" : "1.3.1");
        Assert.True(mod.Installed);
        Assert.Null(mod.WrongBuildMessage);
    }

    private static string WriteGameLinkMod(string mods)
    {
        string mod = Path.Combine(mods, "GnosticGameLink");
        Write(Path.Combine(mod, "ModInfo.xml"), "<xml />");
        string dll = Path.Combine(mod, "GnosticGameLink.dll");
        Write(dll, "");
        return dll;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Game_2_export_tracks_rebuild_chunks_for_a_save_in_the_selected_profile(bool undeadLegacy)
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        if (undeadLegacy) Write(Path.Combine(Game, "Mods", "UndeadLegacy", "ModInfo.xml"), "<xml />");
        var install = GameInstall.Open(Game, Profile);
        string folder = Path.Combine(install.UserData.GeneratedWorldsDir, "Island");
        Directory.CreateDirectory(Path.Combine(GameLinkPlaytest.SaveDirectory(install.UserData.SavesDir, "Island"), "Region"));
        Assert.True(GameLinkPlaytest.SaveExists(install.UserData.SavesDir, "Island"));

        var pending = new GameLinkRebuildPending(Path.Combine(_root, "pending"));
        Assert.Null(await GameLinkWorldExport.WriteAsync(folder, TestWorlds.Blank(64, name: "Test"), new() { Install = install }, install, pending, null));
        Assert.False(pending.Read(folder).IsEmpty);
        Assert.True(GameLinkPlaytest.CanOpen(folder + Path.DirectorySeparatorChar, install));
    }

    [Theory]
    [InlineData("txt")]
    [InlineData("csv")]
    public void Templates_ignore_large_bundled_pregens(string localizationExtension)
    {
        Write(Path.Combine(Config, $"Localization.{localizationExtension}"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        PutLevel(install.WorldsDir, "Pregen06k01", 22, stateSize: 5000);
        Assert.Null(LevelFile.FindTemplate(install));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2.6 (b14)")]
    [InlineData("2.6")]
    public void Export_to_game_2_writes_an_empty_format_22_level_without_a_generated_template(string? loggedVersion)
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        if (loggedVersion is not null) Log("output_log.txt", $"INF Version: V {loggedVersion}");
        var install = GameInstall.Open(Game, Profile);
        PutLevel(install.WorldsDir, "Old", 12);
        byte[] expectedPrefix = Convert.FromHexString(
            "7474770016000000" + // Magic and format
            "0B5620322E36202862313429" + // V 2.6 (b14)
            "0100000002000000060000000E000000" + // Release type, major, minor, build
            "000000000000000000000000" + // Reserved, mode, reserved
            "1F857B42100000001000000010000000000000000400000000000000" + // Water, chunks, provider and seed
            "00000000000000000000000000000000" + // World time and ticks
            "0000000000" + // Spawn list version and count
            "00000000FFFFFFFFFFFFFFFF" + // Next entity ID and save data limit
            "0000000000000000000000000000000000000000" + // Five empty state sections
            "0400000020"); // Empty weather section and GUID string length

        var world = TestWorlds.Blank(64, name: "Test");
        string path = Export(world, install, "export");
        var header = LevelFile.ReadHeader(path);
        Assert.Equal(22, header?.FormatVersion);
        Assert.Equal("V 2.6 (b14)", header?.GameVersion);
        var exported = File.ReadAllBytes(path);
        Assert.Equal(expectedPrefix, exported[..^32]);
        Assert.True(LevelFile.EndsWithGuid(exported));
        Assert.Equal(exported, world.ExtraFiles[WorldFiles.Level]);

        var second = File.ReadAllBytes(Export(TestWorlds.Blank(64, name: "Test"), install, "second"));
        Assert.NotEqual(exported[^32..], second[^32..]);
    }

    [Fact]
    public void Export_to_game_2_replaces_a_format_23_level_and_uses_the_logged_version()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        Log("output_log.txt", "INF Version: V 2.5.1 (b37)");
        var install = GameInstall.Open(Game, Profile);
        var world = TestWorlds.Blank(64, name: "Test");
        var original = Level(23);
        world.ExtraFiles[WorldFiles.Level] = original;

        string path = Export(world, install, "export");
        var header = LevelFile.ReadHeader(path);
        Assert.Equal(22, header?.FormatVersion);
        const string version = "V 2.5.1 (b37)";
        Assert.Equal(version, header?.GameVersion);
        var exported = File.ReadAllBytes(path);
        Assert.Equal(Convert.FromHexString("01000000020000000500000025000000"), exported.AsSpan(9 + version.Length, 16).ToArray());
        Assert.True(LevelFile.EndsWithGuid(exported));
        Assert.NotEqual(original[^32..], exported[^32..]);
        Assert.Equal(exported, world.ExtraFiles[WorldFiles.Level]);

        // Re-export the same 3.x source with the compatible template. The folder now has a matching 2.x level.
        world.ExtraFiles[WorldFiles.Level] = original;
        WorldWriter.Write(world, Path.GetDirectoryName(path)!, new WorldWriteOptions { Install = install, Overwrite = true });
        Assert.Equal(exported, File.ReadAllBytes(path));
        Assert.Equal(exported, world.ExtraFiles[WorldFiles.Level]);
    }

    [Fact]
    public void Saving_a_world_folder_with_game_2_selected_keeps_its_format_23_level()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        string path = PutLevel(_root, "world", 23);
        byte[] original = File.ReadAllBytes(path);
        var world = TestWorlds.Blank(64, name: "Test");
        world.ExtraFiles[WorldFiles.Level] = original;

        WorldWriter.Write(world, Path.GetDirectoryName(path)!, new WorldWriteOptions
        {
            Install = install, Overwrite = true, PreserveExistingLevel = true,
        });

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(original, world.ExtraFiles[WorldFiles.Level]);
    }

    [Fact]
    public void Export_to_game_2_prefers_a_small_template_from_generated_worlds()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        var install = GameInstall.Open(Game, Profile);
        string template = PutLevel(install.UserData.GeneratedWorldsDir, "Generated", 22);
        var exported = File.ReadAllBytes(Export(TestWorlds.Blank(64, name: "Test"), install, "export"));
        byte[] original = File.ReadAllBytes(template);
        Assert.Equal(original[..^32], exported[..^32]);
        Assert.NotEqual(original[^32..], exported[^32..]);
    }

    private string Export(World world, GameInstall install, string name)
    {
        string output = Path.Combine(_root, name);
        WorldWriter.Write(world, output, new WorldWriteOptions { Install = install });
        return Path.Combine(output, WorldFiles.Level);
    }

    [Fact]
    public void Export_preparation_writes_one_spawn_and_adds_one_undo_step()
    {
        var world = TestWorlds.Flat(64, water: true);
        Array.Fill(world.Water!.Data, (byte)50);
        world.Water[33, 34] = 0;
        world.ExtraFiles[WorldFiles.Level] = Level(23);
        var undo = new UndoStack();
        object before = undo.Position;

        var preparation = ExportPreparation.Prepare(world, new EditRunner(undo), install: null);

        Assert.Equal(ExportPreparation.Status.Ready, preparation.Outcome);
        var spawn = Assert.Single(world.Spawns);
        Assert.Same(spawn, preparation.AddedSpawn);
        Assert.Equal((1f, 2f), (spawn.X, spawn.Z));
        string output = Path.Combine(_root, "export");
        WorldWriter.Write(world, output);
        var written = Assert.Single(WorldXml.ReadSpawns(Path.Combine(output, WorldFiles.Spawns)));
        Assert.Equal((spawn.X, spawn.Y, spawn.Z), (written.X, written.Y, written.Z));
        Assert.Equal("Add spawn", undo.UndoName);
        Assert.NotSame(before, undo.Position);
        undo.Undo();
        Assert.Empty(world.Spawns);
        Assert.Same(before, undo.Position);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Export_preparation_keeps_existing_spawns()
    {
        var world = TestWorlds.Flat(64);
        world.ExtraFiles[WorldFiles.Level] = Level(23);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        edits.Run(world, "Place spawn", session => SpawnHelper.Add(world, 8, 16, 90, session));
        var existing = Assert.Single(world.Spawns);
        object before = undo.Position;

        var preparation = ExportPreparation.Prepare(world, edits, install: null);

        Assert.Equal(ExportPreparation.Status.Ready, preparation.Outcome);
        Assert.Null(preparation.AddedSpawn);
        Assert.Same(existing, Assert.Single(world.Spawns));
        Assert.Same(before, undo.Position);
    }

    [Fact]
    public void Export_preparation_stops_without_changing_a_world_with_no_dry_ground()
    {
        var world = TestWorlds.Flat(64, metres: 10, water: true);
        Array.Fill(world.Water!.Data, (byte)30);
        byte[] level = Level(23);
        world.ExtraFiles[WorldFiles.Level] = level;
        var undo = new UndoStack();

        var preparation = ExportPreparation.Prepare(world, new EditRunner(undo), install: null);

        Assert.Equal(ExportPreparation.Status.NoDryGround, preparation.Outcome);
        Assert.Null(preparation.AddedSpawn);
        Assert.Empty(world.Spawns);
        Assert.Same(level, world.ExtraFiles[WorldFiles.Level]);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void Export_preparation_checks_for_a_missing_template_before_adding_a_spawn()
    {
        Log("output_log.txt", "INF Version: V 3.0 (b1)");
        var install = GameInstall.Open(Game, Profile);
        var world = TestWorlds.Flat(64);
        var undo = new UndoStack();

        var preparation = ExportPreparation.Prepare(world, new EditRunner(undo), install);

        Assert.Equal(ExportPreparation.Status.NoTemplate, preparation.Outcome);
        Assert.Null(preparation.Template);
        Assert.Empty(world.Spawns);
        Assert.Empty(world.ExtraFiles);
        Assert.False(undo.CanUndo);
    }

    [Theory]
    [InlineData(true, 23)]
    [InlineData(false, 22)]
    public void Export_preparation_replaces_a_game_3_level_for_game_2_unless_preserved(bool preserveLevel, int format)
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames);
        Log("output_log.txt", "INF Version: V 2.6 (b14)");
        var install = GameInstall.Open(Game, Profile);
        var world = TestWorlds.Flat(64);
        byte[] original = Level(23);
        world.ExtraFiles[WorldFiles.Level] = original;

        var preparation = ExportPreparation.Prepare(world, new EditRunner(new UndoStack()), install, preserveLevel);

        Assert.Equal(ExportPreparation.Status.Ready, preparation.Outcome);
        Assert.Equal(!preserveLevel, preparation.ReplacedLevel);
        Assert.Equal(preserveLevel, preparation.Template is null);
        Assert.Same(original, world.ExtraFiles[WorldFiles.Level]);
        string output = Path.Combine(_root, "export");
        WorldWriter.Write(world, output, new WorldWriteOptions
        {
            Install = install, LevelTemplate = preparation.Template, PreserveExistingLevel = preserveLevel,
        });
        Assert.Equal(format, LevelFile.ReadHeader(Path.Combine(output, WorldFiles.Level))?.FormatVersion);
        if (preserveLevel) Assert.Equal(original, world.ExtraFiles[WorldFiles.Level]);
    }

    [Fact]
    public void Names_use_vanilla_txt_and_mods_override_it_in_load_order()
    {
        Write(Path.Combine(Config, "Localization.txt"), VanillaNames +
            "trader_bob,prefabs,POIName,,,Trader Bob\n");
        string ul = Path.Combine(Game, "Mods", "UndeadLegacy");
        Write(Path.Combine(ul, "ModInfo.xml"), "<xml />");
        string english = Path.Combine(ul, "Config", "Localization", "English.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(english)!);
        File.WriteAllText(english, "Key,English\napartments_01,\"Apartment Complex 1, \"\"East\"\"\"\n", new UTF8Encoding(true));
        Write(Path.Combine(Game, "Mods", "z-stray", "Config", "Localization.txt"), VanillaNames);

        var install = GameInstall.Open(Game, Profile);
        var names = GameNames.Load(install);
        Assert.Equal("Trader Bob", names.PoiGameName("trader_bob"));
        Assert.Equal("Apartment Complex 1, \"East\"", names.PoiGameName("apartments_01"));

        string userMod = Path.Combine(install.UserData.ModsDir, "A");
        Write(Path.Combine(userMod, "ModInfo.xml"), "<xml />");
        Write(Path.Combine(userMod, "Config", "Localization.txt"), "Key,Type,english\napartments_01,POIName,User Apartments\n");
        Assert.Equal("User Apartments", GameNames.Load(install).PoiGameName("apartments_01"));
    }

    private string Log(string name, string text)
    {
        string path = Path.Combine(Game, "7DaysToDie_Data", name);
        Write(path, text);
        return path;
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static string PutLevel(string root, string name, int format, int stateSize = 0)
    {
        string folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, WorldFiles.Level);
        File.WriteAllBytes(path, Level(format, stateSize));
        return path;
    }

    private static byte[] Level(int format, int stateSize = 0)
    {
        byte[] level = new byte[9 + stateSize + 33];
        "ttw\0"u8.CopyTo(level);
        BinaryPrimitives.WriteInt32LittleEndian(level.AsSpan(4), format);
        level[^33] = 32;
        level.AsSpan(level.Length - 32).Fill((byte)'A');
        return level;
    }
}
