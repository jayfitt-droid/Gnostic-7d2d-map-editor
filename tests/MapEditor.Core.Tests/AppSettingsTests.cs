using System.Text.Json;
using System.Text.Json.Nodes;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;

namespace MapEditor.Core.Tests;

/// <summary>Loads, migrates, merges and saves settings.json with real files in a temporary folder (#1002).</summary>
public sealed class AppSettingsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-settings-").FullName;
    private readonly List<string> _log = [];

    private string FilePath => Path.Combine(_dir, "settings.json");

    public void Dispose()
    {
        if (File.Exists(FilePath)) File.SetAttributes(FilePath, FileAttributes.Normal);
        Directory.Delete(_dir, recursive: true);
    }

    /// <summary>Loads the test's file. The game folder search finds nothing unless a test gives one, so no test depends on this PC's games.</summary>
    private AppSettings Load(Func<IEnumerable<string>>? findGameFolders = null) =>
        AppSettings.Load(FilePath, error => _log.Add($"error: {error.GetType().Name}"), note => _log.Add($"note: {note}"),
            findGameFolders ?? (() => []));

    private void Save(AppSettings settings)
    {
        Assert.True(settings.Save(), string.Join("\n", _log));
        Assert.Empty(_log);
    }

    private JsonObject Saved() => JsonNode.Parse(File.ReadAllText(FilePath))!.AsObject();

    private string[] BadCopies() => Directory.GetFiles(_dir, "*.bad");

    private string PathOf(string name) => Path.Combine(_dir, name);

    private string MakeGame(string name)
    {
        string config = Path.Combine(PathOf(name), "Data", "Config");
        Directory.CreateDirectory(config);
        File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes />");
        File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer />");
        return PathOf(name);
    }

    // Names, order, formats and defaults

    [Fact]
    public void A_new_file_keeps_every_name_order_format_and_default()
    {
        // Older and newer versions read this file: a rename or another format loses the user's setting.
        const string expected = """
            {
              "GameFolder": null,
              "RecentGameFolders": [],
              "UserDataFolders": {},
              "PrefabSourcesByGameFolder": {},
              "LastWorldFolder": null,
              "WorldBackupFolder": null,
              "NewWorld": null,
              "AfterExport": 0,
              "Autosave": true,
              "TeleportAfterExport": true,
              "ShowPlayerOnConnect": false,
              "EditorToFrontOnShow": false,
              "SaveBackupsToKeep": 3,
              "ProtectPlayerInFlight": false,
              "TourOfferDismissed": false,
              "SidePanelWidth": 0,
              "ShowSidePanel": true,
              "SideBarOnRight": false,
              "FlatSidePanelOnLeft": false,
              "ToolPanelOnRight": false,
              "MapCardCollapsed": false,
              "ShowMiniMap": true,
              "ShowMapCard": true,
              "ShowDeadEnds": false,
              "ShowTownDistricts": false,
              "ShowPoiTiers": false,
              "ShowRepeatPois": false,
              "ShowMessages": false,
              "MessagesHeight": 0,
              "RecentFiles": [],
              "PinnedFiles": [],
              "FavouritePrefabs": [],
              "Theme": "Flat",
              "Language": "System",
              "ColourMode": "System",
              "GeneratorPresets": [],
              "TownPresets": [],
              "OfferedTownPresets": [],
              "CheckForUpdatesAtStart": true,
              "ShowTipsAtStart": true,
              "NextTip": 0,
              "WhatsNewSeen": 0,
              "UpdateUrl": null,
              "WindowWidth": 0,
              "WindowHeight": 0,
              "WindowMaximized": false,
              "WindowLeft": null,
              "WindowTop": null
            }
            """;
        var settings = Load();
        Save(settings);
        // The starter presets have their own tests; without them the whole file is short enough to compare as text.
        settings.TownPresets.Clear();
        settings.OfferedTownPresets.Clear();
        Save(settings);

        Assert.Equal(expected.ReplaceLineEndings("\n"), File.ReadAllText(FilePath).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Enums_are_saved_as_numbers()
    {
        var settings = Load();
        settings.AfterExport = AfterExportAction.NewPlaytest;
        settings.PrefabSourcesByGameFolder[PathOf("game")] = PrefabSources.Game | PrefabSources.Local;
        Save(settings);

        Assert.Equal(3, Saved()["AfterExport"]!.GetValue<int>());
        Assert.Equal((int)(PrefabSources.Game | PrefabSources.Local),
            Saved()["PrefabSourcesByGameFolder"]![PathOf("game")]!.GetValue<int>());
    }

    [Fact]
    public void OldSettingsUseTheWindowsLanguage()
    {
        File.WriteAllText(FilePath, """{"Theme":"Modern"}""");

        Assert.Equal("System", Load().Language);
    }

    [Fact]
    public void AnUnknownLanguageSurvivesSavingOtherSettings()
    {
        File.WriteAllText(FilePath, """{"Language":"future-language","Theme":"Flat"}""");
        var settings = Load();
        settings.Theme = AppSettings.ModernTheme;
        Save(settings);

        Assert.Equal("future-language", Load().Language);
        Assert.Equal("future-language", JsonNode.Parse(File.ReadAllText(FilePath))!["Language"]!.GetValue<string>());
    }

    // Every setting survives. Lists that merge only what the window opened are changed the way the editor changes them.
    private Dictionary<string, Action<AppSettings>> Samples() => new()
    {
        [nameof(AppSettings.GameFolder)] = s => s.GameFolder = MakeGame("game"),
        [nameof(AppSettings.RecentGameFolders)] = s => s.RememberGameFolder(MakeGame("game")),
        [nameof(AppSettings.UserDataFolders)] = s => s.SetUserDataFolder(PathOf("game"), PathOf("data")),
        [nameof(AppSettings.PrefabSourcesByGameFolder)] = s => s.PrefabSourcesByGameFolder[PathOf("game")] = PrefabSources.Mods,
        [nameof(AppSettings.LastWorldFolder)] = s => s.LastWorldFolder = PathOf("world"),
        [nameof(AppSettings.WorldBackupFolder)] = s => s.WorldBackupFolder = PathOf("backups"),
        [nameof(AppSettings.NewWorld)] = s => s.NewWorld = new() { Size = 8192, BiomeShares = new() { ["snow"] = 30 } },
        [nameof(AppSettings.AfterExport)] = s => s.AfterExport = AfterExportAction.Rebuild,
        [nameof(AppSettings.Autosave)] = s => s.Autosave = false,
        [nameof(AppSettings.TeleportAfterExport)] = s => s.TeleportAfterExport = false,
        [nameof(AppSettings.ShowPlayerOnConnect)] = s => s.ShowPlayerOnConnect = true,
        [nameof(AppSettings.EditorToFrontOnShow)] = s => s.EditorToFrontOnShow = true,
        [nameof(AppSettings.SaveBackupsToKeep)] = s => s.SaveBackupsToKeep = 7,
        [nameof(AppSettings.ProtectPlayerInFlight)] = s => s.ProtectPlayerInFlight = true,
        [nameof(AppSettings.TourOfferDismissed)] = s => s.TourOfferDismissed = true,
        [nameof(AppSettings.SidePanelWidth)] = s => s.SidePanelWidth = 312.5,
        [nameof(AppSettings.ShowSidePanel)] = s => s.ShowSidePanel = false,
        [nameof(AppSettings.SideBarOnRight)] = s => s.SideBarOnRight = true,
        [nameof(AppSettings.FlatSidePanelOnLeft)] = s => s.FlatSidePanelOnLeft = true,
        [nameof(AppSettings.ToolPanelOnRight)] = s => s.ToolPanelOnRight = true,
        [nameof(AppSettings.MapCardCollapsed)] = s => s.MapCardCollapsed = true,
        [nameof(AppSettings.ShowMiniMap)] = s => s.ShowMiniMap = false,
        [nameof(AppSettings.ShowMapCard)] = s => s.ShowMapCard = false,
        [nameof(AppSettings.ShowDeadEnds)] = s => s.ShowDeadEnds = true,
        [nameof(AppSettings.ShowTownDistricts)] = s => s.ShowTownDistricts = true,
        [nameof(AppSettings.ShowPoiTiers)] = s => s.ShowPoiTiers = true,
        [nameof(AppSettings.ShowRepeatPois)] = s => s.ShowRepeatPois = true,
        [nameof(AppSettings.ShowMessages)] = s => s.ShowMessages = true,
        [nameof(AppSettings.MessagesHeight)] = s => s.MessagesHeight = 180.25,
        [nameof(AppSettings.RecentFiles)] = s => s.AddRecent(PathOf("recent.7dmap")),
        [nameof(AppSettings.PinnedFiles)] = s => s.PinRecent(PathOf("pinned.7dmap")),
        [nameof(AppSettings.FavouritePrefabs)] = s => s.FavouritePrefabs.Add("house_01"),
        [nameof(AppSettings.Theme)] = s => s.Theme = AppSettings.ModernTheme,
        [nameof(AppSettings.Language)] = s => s.Language = "qps-Ploc",
        [nameof(AppSettings.ColourMode)] = s => s.ColourMode = "Dark",
        [nameof(AppSettings.GeneratorPresets)] = s => s.GeneratorPresets.Add(new() { Name = "Mine", Highways = new() { Wiggle = 0.4f } }),
        [nameof(AppSettings.TownPresets)] = s => s.TownPresets.Add(new() { Name = "My towns", EdgeMargin = 0.2f, Organic = true, AvoidRepeats = true }),
        [nameof(AppSettings.OfferedTownPresets)] = s => s.OfferedTownPresets.Add("A later starter"),
        [nameof(AppSettings.CheckForUpdatesAtStart)] = s => s.CheckForUpdatesAtStart = false,
        [nameof(AppSettings.ShowTipsAtStart)] = s => s.ShowTipsAtStart = false,
        [nameof(AppSettings.NextTip)] = s => s.NextTip = 5,
        [nameof(AppSettings.WhatsNewSeen)] = s => s.WhatsNewSeen = 2,
        [nameof(AppSettings.UpdateUrl)] = s => s.UpdateUrl = "https://example.com/feed",
        [nameof(AppSettings.WindowWidth)] = s => s.WindowWidth = 1280.5,
        [nameof(AppSettings.WindowHeight)] = s => s.WindowHeight = 720.5,
        [nameof(AppSettings.WindowMaximized)] = s => s.WindowMaximized = true,
        [nameof(AppSettings.WindowLeft)] = s => s.WindowLeft = -1920,
        [nameof(AppSettings.WindowTop)] = s => s.WindowTop = 0,
    };

    [Fact]
    public void Every_setting_survives_a_save_and_a_load()
    {
        var samples = Samples();
        // A new setting needs a sample. The two left out have their own tests.
        Assert.Equal(typeof(AppSettings).GetProperties().Where(p => p.CanWrite).Select(p => p.Name)
                .Except([nameof(AppSettings.UnknownSettings), nameof(AppSettings.OpenInGameAfterExport)]).Order(),
            samples.Keys.Order());

        var settings = Load();
        var defaults = JsonSerializer.SerializeToNode(settings)!;
        foreach (var change in samples.Values) change(settings);
        var changed = JsonSerializer.SerializeToNode(settings)!;
        foreach (string name in samples.Keys)
            Assert.False(JsonNode.DeepEquals(defaults[name], changed[name]), $"The sample for {name} is its default.");

        Save(settings);
        var loaded = Load();
        AssertSame(changed, JsonSerializer.SerializeToNode(loaded)!);
        // Saving with no edits must not lose anything either.
        Save(loaded);
        AssertSame(changed, JsonSerializer.SerializeToNode(Load())!);
        Assert.Empty(_log);

        void AssertSame(JsonNode expected, JsonNode actual)
        {
            foreach (string name in samples.Keys)
                Assert.True(JsonNode.DeepEquals(expected[name], actual[name]), $"{name}: {expected[name]} became {actual[name]}");
        }
    }

    // Files from older and later versions

    [Fact]
    public void A_file_from_an_old_version_is_migrated_and_stays_migrated()
    {
        string game = MakeGame("game"), world = PathOf("Old World");
        Directory.CreateDirectory(world);
        File.WriteAllText(FilePath, new JsonObject
        {
            ["GameFolder"] = game,
            ["LastWorldFolder"] = world,
            ["OpenInGameAfterExport"] = true,
            ["Autosave"] = false,
            ["SidePanelWidth"] = 300,
            ["RibbonMode"] = "Compact",
            ["RebuildRadius"] = 96,
            ["NewWorld"] = new JsonObject { ["Size"] = 4096, ["PresetName"] = "Hardcore" },
            ["GeneratorPresets"] = new JsonArray(
                new JsonObject { ["Name"] = "Hardcore", ["Highways"] = new JsonObject { ["Wiggle"] = 0.4 } }),
            ["WindowWidth"] = 1200,
            ["WindowHeight"] = 800,
        }.ToJsonString());

        var settings = Load();
        AssertMigrated(settings);
        Save(settings);
        AssertMigrated(Load());

        var saved = Saved();
        Assert.False(saved.ContainsKey("OpenInGameAfterExport"));
        Assert.Equal((int)AfterExportAction.Playtest, saved["AfterExport"]!.GetValue<int>());
        // Settings that later versions dropped stay for an older version that shares the file.
        Assert.Equal("Compact", saved["RibbonMode"]!.GetValue<string>());
        Assert.Equal(96, saved["RebuildRadius"]!.GetValue<int>());
        Assert.Empty(_log);

        void AssertMigrated(AppSettings s)
        {
            Assert.Equal(game, s.GameFolder);
            Assert.Equal(world, s.LastWorldFolder);
            Assert.Equal([world], s.RecentFiles);
            Assert.Equal(AfterExportAction.Playtest, s.AfterExport);
            Assert.Null(s.OpenInGameAfterExport);
            var preset = Assert.Single(s.GeneratorPresets);
            Assert.Equal("Hardcore (saved)", preset.Name);
            Assert.Equal(0.4f, preset.Highways.Wiggle);
            Assert.False(preset.Highways.Bridges);
            Assert.Equal(4096, s.NewWorld!.Size);
            Assert.False(s.Autosave);
            Assert.Equal(300, s.SidePanelWidth);
            Assert.Equal((1200, 800), (s.WindowWidth, s.WindowHeight));
            // Settings the old version didn't have use their defaults.
            Assert.True(s.ShowMapCard);
            Assert.Equal(AppSettings.FlatTheme, s.Theme);
            Assert.Equal(StarterTownPresets.Create().Count, s.TownPresets.Count);
        }
    }

    [Theory]
    [InlineData("""{"OpenInGameAfterExport":true}""", AfterExportAction.Playtest)]
    [InlineData("""{"OpenInGameAfterExport":false}""", AfterExportAction.None)]
    [InlineData("""{"OpenInGameAfterExport":true,"AfterExport":2}""", AfterExportAction.Rebuild)]
    [InlineData("{}", AfterExportAction.None)]
    public void The_old_open_in_game_setting_becomes_the_after_export_choice(string json, AfterExportAction expected)
    {
        File.WriteAllText(FilePath, json);

        var settings = Load();
        Assert.Equal(expected, settings.AfterExport);
        Save(settings);

        Assert.Equal(expected, Load().AfterExport);
        Assert.False(Saved().ContainsKey("OpenInGameAfterExport"));
    }

    [Fact]
    public void The_last_world_joins_the_recent_list_only_when_it_exists_and_the_file_has_no_list()
    {
        string world = PathOf("World");
        File.WriteAllText(FilePath, new JsonObject { ["LastWorldFolder"] = world }.ToJsonString());
        Assert.Empty(Load().RecentFiles);

        Directory.CreateDirectory(world);
        Assert.Equal([world], Load().RecentFiles);

        // The user cleared the list: it must stay empty.
        File.WriteAllText(FilePath, new JsonObject { ["LastWorldFolder"] = world, ["RecentFiles"] = new JsonArray() }.ToJsonString());
        Assert.Empty(Load().RecentFiles);
    }

    [Fact]
    public void Saving_migrates_a_preset_name_that_an_older_window_wrote_after_the_load()
    {
        var settings = Load();
        File.WriteAllText(FilePath, """{"GeneratorPresets":[{"Name":"Hardcore"}],"NewWorld":{"PresetName":"Hardcore","Size":4096}}""");
        Save(settings);

        Assert.Equal("Hardcore (saved)", Assert.Single(settings.GeneratorPresets).Name);
        var newWorld = Saved()["NewWorld"]!.AsObject();
        Assert.Equal(4096, newWorld["Size"]!.GetValue<int>());
        Assert.False(newWorld.ContainsKey("PresetName"));
    }

    [Fact]
    public void Saving_keeps_the_last_world_that_an_older_window_wrote_after_the_load()
    {
        string first = Directory.CreateDirectory(PathOf("First")).FullName, second = Directory.CreateDirectory(PathOf("Second")).FullName;
        File.WriteAllText(FilePath, new JsonObject { ["LastWorldFolder"] = first }.ToJsonString());
        var settings = Load();
        File.WriteAllText(FilePath, new JsonObject { ["LastWorldFolder"] = second }.ToJsonString());
        Save(settings);

        Assert.Equal([first, second], Load().RecentFiles);
    }

    [Fact]
    public void Settings_from_a_later_version_stay_in_the_file()
    {
        File.WriteAllText(FilePath, """{"Future":{"On":true,"List":[1,null]},"Theme":"Modern","FutureText":"x"}""");
        var settings = Load();
        settings.Theme = AppSettings.FlatTheme;
        Save(settings);
        Save(Load());

        var saved = Saved();
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{"On":true,"List":[1,null]}"""), saved["Future"]));
        Assert.Equal("x", saved["FutureText"]!.GetValue<string>());
        Assert.Equal("Flat", saved["Theme"]!.GetValue<string>());
    }

    // Files that can't be read in full, or aren't there

    [Fact]
    public void A_bad_value_resets_only_itself_with_a_note_and_a_copy_of_the_file()
    {
        const string text = """{"WindowWidth":"wide","WindowHeight":700,"Theme":"Modern"}""";
        File.WriteAllText(FilePath, text);

        var settings = Load();

        Assert.Equal(0, settings.WindowWidth);
        Assert.Equal(700, settings.WindowHeight);
        Assert.Equal("Modern", settings.Theme);
        string copy = Assert.Single(BadCopies());
        Assert.Equal(text, File.ReadAllText(copy));
        Assert.Equal(
        [
            "note: settings.json: WindowWidth can't be read from \"wide\", so it uses its default.",
            $"note: settings.json: 1 value(s) were reset. A copy of the file as it was is in {copy}.",
        ], _log);

        // The save reads the same file again, and then writes a good one.
        _log.Clear();
        Assert.True(settings.Save());
        Assert.All(_log, line => Assert.StartsWith("note: ", line));
        _log.Clear();
        Assert.Equal(700, Load().WindowHeight);
        Assert.Empty(_log);
    }

    [Fact]
    public void A_file_that_is_not_json_loads_as_defaults_and_is_never_written_over()
    {
        const string text = "{ not json";
        File.WriteAllText(FilePath, text);

        var settings = Load();
        Assert.Equal(AppSettings.FlatTheme, settings.Theme);
        Assert.True(settings.Autosave);
        Assert.StartsWith("note: settings.json can't be read, so all its values use their defaults: ", Assert.Single(_log));
        Assert.NotEmpty(BadCopies());

        _log.Clear();
        settings.Theme = AppSettings.ModernTheme;
        Assert.False(settings.Save());

        Assert.Equal(text, File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".tmp"));
        // The error comes first, then the note about the file.
        Assert.Equal(2, _log.Count);
        Assert.StartsWith("error: Json", _log[0]);
        Assert.StartsWith("note: settings.json can't be read: ", _log[1]);
    }

    [Fact]
    public void A_file_in_use_loads_as_defaults_and_logs_the_error()
    {
        File.WriteAllText(FilePath, """{"Theme":"Modern"}""");
        using (new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Equal(AppSettings.FlatTheme, Load().Theme);

        Assert.Equal(["error: IOException"], _log);
        Assert.Equal(AppSettings.ModernTheme, Load().Theme);
    }

    [Fact]
    public void A_missing_folder_gives_defaults_and_the_save_creates_it()
    {
        string path = Path.Combine(_dir, "new", "folder", "settings.json");
        AppSettings LoadNew() => AppSettings.Load(path, error => _log.Add(error.Message), _log.Add, () => []);

        var settings = LoadNew();
        Assert.True(settings.Autosave);
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));

        settings.Autosave = false;
        Save(settings);
        Assert.False(LoadNew().Autosave);
        Assert.Empty(_log);
    }

    // Two editor windows on one file

    [Fact]
    public void Different_edits_from_two_windows_both_survive()
    {
        var first = Load();
        var second = Load();
        first.WindowWidth = 1111;
        first.FavouritePrefabs.Add("house_01");
        second.ShowMiniMap = false;
        second.FavouritePrefabs.Add("house_02");
        Save(first);
        Save(second);

        var loaded = Load();
        Assert.Equal(1111, loaded.WindowWidth);
        Assert.False(loaded.ShowMiniMap);
        Assert.Equal(["house_01", "house_02"], loaded.FavouritePrefabs);
        // The second window took over the first one's changes.
        Assert.Equal(1111, second.WindowWidth);
    }

    [Fact]
    public void Recent_files_from_two_windows_merge_and_a_removed_one_stays_removed()
    {
        string a = PathOf("a.7dmap"), b = PathOf("b.7dmap");
        var first = Load();
        var second = Load();
        first.AddRecent(a);
        second.AddRecent(b);
        Save(first);
        int raised = 0;
        second.RecentFilesChanged += (_, _) => raised++;
        Save(second);

        Assert.Equal([b, a], second.RecentFiles);
        Assert.Equal(1, raised);

        first.RemoveRecent(a);
        Save(first);
        Assert.Equal([b], first.RecentFiles);
        // The second window still lists the removed file, but didn't open it again.
        Save(second);

        Assert.Equal([b], second.RecentFiles);
        Assert.Equal([b], Load().RecentFiles);
        Assert.Equal(2, raised);
        Save(second);
        Assert.Equal(2, raised);
    }

    [Fact]
    public void A_saved_change_to_the_recent_files_does_not_undo_a_later_one_from_another_window()
    {
        string a = PathOf("a.7dmap"), b = PathOf("b.7dmap");
        var first = Load();
        first.AddRecent(a);
        first.AddRecent(b);
        Save(first);

        // The first window opened the file, but the second removed it later.
        var second = Load();
        second.RemoveRecent(a);
        Save(second);
        Save(first);
        Assert.Equal([b], Load().RecentFiles);

        // The first window removes a file, but the second opens it again later.
        first.RemoveRecent(b);
        Save(first);
        second.AddRecent(b);
        Save(second);
        Save(first);
        Assert.Equal([b], Load().RecentFiles);
    }

    [Fact]
    public void A_saved_change_to_the_game_folders_does_not_undo_a_later_one_from_another_window()
    {
        string one = MakeGame("one"), two = MakeGame("two");
        var first = Load();
        first.RememberGameFolder(one);
        first.RememberGameFolder(two);

        // The first window remembered the game, but the second found it gone later.
        string config = Path.Combine(one, "Data"), moved = PathOf("moved");
        var second = Load();
        Directory.Move(config, moved);
        second.RememberGameFolder(two);
        Save(first);
        Assert.Equal([two], Load().RecentGameFolders);

        // The first window finds a game gone, but the second remembers it later, when it is back.
        Directory.Move(moved, config);
        first.RememberGameFolder(one);
        Directory.Move(config, moved);
        first.RememberGameFolder(two);
        Directory.Move(moved, config);
        second.RememberGameFolder(one);
        Save(first);
        Assert.Contains(one, Load().RecentGameFolders);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_new_preset_is_refused_when_another_window_has_just_saved_its_name(bool town)
    {
        var first = Load();
        var second = Load();
        Add(first, "Mine", 0.3f);
        Assert.True(first.SaveNewPreset("Mine", town, out var refusal));
        Assert.Equal(PresetNameRefusal.None, refusal);
        string before = File.ReadAllText(FilePath);

        Add(second, "MINE", 0.4f);
        Assert.False(second.SaveNewPreset("MINE", town, out refusal));

        Assert.Equal(PresetNameRefusal.AlreadySaved, refusal);
        Assert.Equal(before, File.ReadAllText(FilePath));
        Assert.Empty(_log);

        void Add(AppSettings settings, string name, float value)
        {
            if (town) settings.TownPresets.Add(new() { Name = name, EdgeMargin = value });
            else settings.GeneratorPresets.Add(new() { Name = name, Highways = new() { Wiggle = value } });
        }
    }

    // Starter town presets

    [Fact]
    public void Starter_town_presets_are_added_once_and_a_deleted_one_stays_deleted()
    {
        string[] starters = [.. StarterTownPresets.Create().Select(p => p.Name)];
        var first = Load();
        var second = Load();
        Assert.Equal(starters, first.TownPresets.Select(p => p.Name));
        Save(first);
        Assert.Equal(starters, Load().TownPresets.Select(p => p.Name));

        first.TownPresets.RemoveAll(p => p.Name == starters[0]);
        Save(first);
        // This window offered the starters to a file that didn't have them yet.
        Save(second);

        Assert.Equal(starters[1..], second.TownPresets.Select(p => p.Name));
        var loaded = Load();
        Assert.Equal(starters[1..], loaded.TownPresets.Select(p => p.Name));
        Assert.Equal(starters, loaded.OfferedTownPresets);
    }

    // Failed saves

    [Fact]
    public void A_held_lock_fails_the_save_and_the_next_one_works()
    {
        var settings = Load();
        settings.WindowWidth = 900;
        using (new FileStream(FilePath + ".lock", FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            Assert.False(settings.Save());

        Assert.Equal(["error: IOException"], _log);
        Assert.False(File.Exists(FilePath));
        _log.Clear();
        Save(settings);
        Assert.Equal(900, Load().WindowWidth);
    }

    [Fact]
    public void The_lock_is_held_until_the_file_is_written()
    {
        var first = Load();
        var second = Load();
        first.AddRecent(PathOf("a.7dmap"));
        Save(first);
        // The event comes at the end of the save, after the write.
        int raised = 0;
        second.RecentFilesChanged += (_, _) =>
        {
            raised++;
            Assert.Throws<IOException>(() => new FileStream(FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose());
        };
        Save(second);

        Assert.Equal(1, raised);
        new FileStream(FilePath + ".lock", FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
    }

    [Fact]
    public void A_failed_write_leaves_the_file_and_no_temporary_file_and_keeps_the_edit()
    {
        File.WriteAllText(FilePath, """{"WindowWidth":800}""");
        var settings = Load();
        settings.WindowWidth = 900;
        settings.AddRecent(PathOf("a.7dmap"));
        // The file can still be read, but not replaced.
        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.False(settings.Save());

        Assert.StartsWith("error: ", Assert.Single(_log));
        Assert.Equal("""{"WindowWidth":800}""", File.ReadAllText(FilePath));
        Assert.False(File.Exists(FilePath + ".tmp"));

        _log.Clear();
        Save(settings);
        var loaded = Load();
        Assert.Equal(900, loaded.WindowWidth);
        Assert.Equal([PathOf("a.7dmap")], loaded.RecentFiles);
    }

    [Fact]
    public void Settings_that_were_not_loaded_can_not_be_saved()
    {
        // No file is named anywhere, so nothing may be written, and never the user's real file.
        Assert.Throws<InvalidOperationException>(() => new AppSettings().Save());
        Assert.Throws<InvalidOperationException>(() => new AppSettings().SaveNewPreset("Mine", town: true, out _));
        Assert.Throws<InvalidOperationException>(() => new AppSettings().RememberGameFolder(MakeGame("game")));
        Assert.Throws<InvalidOperationException>(() => JsonSerializer.Deserialize<AppSettings>("{}")!.Save());

        Assert.Empty(Directory.GetFiles(_dir));
        Assert.Empty(Directory.GetFiles(Environment.CurrentDirectory, "settings.json*"));
    }

    // Game folders

    [Fact]
    public void The_game_search_runs_only_without_a_valid_saved_folder()
    {
        string game = MakeGame("game"), found = MakeGame("found");
        int searches = 0;
        IEnumerable<string> Find()
        {
            searches++;
            return [found, game];
        }

        var settings = Load(Find);
        Assert.Equal((found, 1), (settings.GameFolder, searches));
        settings.GameFolder = game;
        Save(settings);
        Assert.Equal((game, 1), (Load(Find).GameFolder, searches));

        Directory.Delete(game, recursive: true);
        Assert.Equal((found, 2), (Load(Find).GameFolder, searches));
        Assert.Null(Load().GameFolder);
    }

    [Fact]
    public void Remembering_a_game_folder_saves_it_first_without_duplicates_or_missing_folders()
    {
        string one = MakeGame("one"), two = MakeGame("two"), gone = MakeGame("gone");
        var settings = Load();
        settings.RememberGameFolder(gone);
        settings.RememberGameFolder(one);
        settings.RememberGameFolder(two + Path.DirectorySeparatorChar);
        Assert.Equal([two, one, gone], Load().RecentGameFolders);

        Directory.Delete(gone, recursive: true);
        settings.RememberGameFolder(one.ToUpperInvariant() + Path.DirectorySeparatorChar);

        Assert.Equal([one.ToUpperInvariant(), two], settings.RecentGameFolders);
        Assert.Equal([one.ToUpperInvariant(), two], Load().RecentGameFolders);
        Assert.Empty(_log);
    }

    [Fact]
    public void User_data_folders_match_their_game_ignoring_case_and_a_trailing_separator()
    {
        string game = PathOf("Game"), other = PathOf("Other"), alias = game.ToUpperInvariant() + Path.DirectorySeparatorChar;
        File.WriteAllText(FilePath, new JsonObject { ["UserDataFolders"] = new JsonObject { [alias] = "first" } }.ToJsonString());
        var settings = Load();
        Assert.Equal("first", settings.UserDataFolderFor(game));
        Assert.Null(settings.UserDataFolderFor(other));

        settings.SetUserDataFolder(game, "second");
        settings.SetUserDataFolder(other + Path.DirectorySeparatorChar, "third");
        Save(settings);
        settings = Load();
        Assert.Equal(2, settings.UserDataFolders.Count);
        Assert.Equal("second", settings.UserDataFolderFor(alias));
        Assert.Equal("third", settings.UserDataFolderFor(other));

        settings.SetUserDataFolder(alias, null);
        Save(settings);
        Assert.Equal(other, Assert.Single(Load().UserDataFolders).Key);
    }

    // Recent and pinned files

    [Fact]
    public void Recent_files_are_newest_first_without_duplicates_up_to_the_limit()
    {
        var settings = Load();
        int raised = 0;
        settings.RecentFilesChanged += (_, _) => raised++;
        for (int i = 0; i <= AppSettings.MaxRecentFiles; i++) settings.AddRecent(PathOf($"{i}.7dmap"));
        Assert.Equal(AppSettings.MaxRecentFiles, settings.RecentFiles.Count);
        Assert.DoesNotContain(PathOf("0.7dmap"), settings.RecentFiles);

        settings.AddRecent(PathOf("5.7DMAP"));

        Assert.Equal(new[] { "5.7DMAP", "10.7dmap", "9.7dmap", "8.7dmap", "7.7dmap", "6.7dmap", "4.7dmap", "3.7dmap", "2.7dmap", "1.7dmap" }
            .Select(PathOf), settings.RecentFiles);
        Assert.Equal(AppSettings.MaxRecentFiles + 2, raised);
        Save(settings);
        Assert.Equal(settings.RecentFiles, Load().RecentFiles);
        // Saving this window's own list changes nothing.
        Assert.Equal(AppSettings.MaxRecentFiles + 2, raised);
    }

    [Fact]
    public void Pins_keep_their_order_and_an_unpinned_file_goes_to_the_top_of_the_recent_list()
    {
        string a = PathOf("a.7dmap"), b = PathOf("b.7dmap"), c = PathOf("c.7dmap");
        var settings = Load();
        foreach (string path in new[] { a, b, c }) settings.AddRecent(path);
        int raised = 0;
        settings.RecentFilesChanged += (_, _) => raised++;

        settings.PinRecent(b);
        settings.PinRecent(a);
        settings.PinRecent(b.ToUpperInvariant());
        Assert.Equal([b, a], settings.PinnedFiles);
        Assert.True(settings.IsPinned(a.ToUpperInvariant()));
        Assert.Equal(2, raised);

        settings.UnpinRecent(c);
        Assert.Equal(2, raised);
        settings.UnpinRecent(a);
        Assert.Equal(3, raised);
        Save(settings);

        var loaded = Load();
        Assert.Equal([b], loaded.PinnedFiles);
        Assert.Equal([a, c, b], loaded.RecentFiles);
    }

    [Fact]
    public void Removing_a_file_takes_its_pin_too_and_clearing_keeps_the_pinned_files()
    {
        string a = PathOf("a.7dmap"), b = PathOf("b.7dmap"), c = PathOf("c.7dmap"), old = PathOf("old.7dmap");
        var settings = Load();
        foreach (string path in new[] { a, b, c }) settings.AddRecent(path);
        settings.PinRecent(a);
        settings.PinRecent(b);
        // A pinned file can have fallen off the recent list.
        settings.PinRecent(old);
        Save(settings);
        int raised = 0;
        settings.RecentFilesChanged += (_, _) => raised++;

        settings.RemoveRecent(a.ToUpperInvariant());
        settings.RemoveRecent(old);
        Assert.Equal(2, raised);
        settings.RemoveRecent(old);
        Assert.Equal(2, raised);
        Assert.Equal([b], settings.PinnedFiles);

        settings.ClearRecent();
        Assert.Equal(3, raised);
        settings.ClearRecent();
        Assert.Equal(3, raised);
        Assert.Equal([b], settings.RecentFiles);

        Save(settings);
        var loaded = Load();
        Assert.Equal([b], loaded.RecentFiles);
        Assert.Equal([b], loaded.PinnedFiles);
    }
}
