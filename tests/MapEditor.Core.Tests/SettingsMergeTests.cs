using System.Text.Json;
using System.Text.Json.Nodes;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class SettingsMergeTests
{
    private static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Merge(string baseline, string mine, string latest,
        string[]? opened = null, string[]? removed = null) =>
        SettingsMerge.Merge(Parse(baseline), Parse(mine), Parse(latest), maxRecentFiles: 10,
            new HashSet<string>(opened ?? [], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(removed ?? [], StringComparer.OrdinalIgnoreCase));

    private static string[] Recent(JsonObject merged) => [.. merged["RecentFiles"]!.AsArray().Select(p => p!.GetValue<string>())];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoEditorsMergeTheStartupTipSwitchAndIndex(bool toggleFirst)
    {
        const string baseline = """{"ShowTipsAtStart":true,"NextTip":22}""";
        const string toggled = """{"ShowTipsAtStart":false,"NextTip":22}""";
        const string advanced = """{"ShowTipsAtStart":true,"NextTip":0}""";
        var merged = Merge(baseline, toggleFirst ? advanced : toggled, toggleFirst ? toggled : advanced);

        Assert.False(merged["ShowTipsAtStart"]!.GetValue<bool>());
        Assert.Equal(0, merged["NextTip"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnotherEditorKeepsTheSeenWhatsNewEdition(bool seenFirst)
    {
        const string baseline = """{"NextTip":3,"WhatsNewSeen":0}""";
        const string seen = """{"NextTip":3,"WhatsNewSeen":1}""";
        const string advanced = """{"NextTip":4,"WhatsNewSeen":0}""";
        var merged = Merge(baseline, seenFirst ? advanced : seen, seenFirst ? seen : advanced);

        Assert.Equal(1, merged["WhatsNewSeen"]!.GetValue<int>());
        Assert.Equal(4, merged["NextTip"]!.GetValue<int>());
    }

    [Fact]
    public void Prefab_source_prompt_uses_the_choice_for_the_normalized_game_folder()
    {
        var choices = new Dictionary<string, PrefabSources>();
        string game = Path.GetFullPath("Game1");
        Assert.True(PrefabSourceSettings.ShouldAsk(choices, game, (1, 0)));
        Assert.True(PrefabSourceSettings.ShouldAsk(choices, game, (0, 1)));
        Assert.False(PrefabSourceSettings.ShouldAsk(choices, game, (0, 0)));
        Assert.False(PrefabSourceSettings.ShouldAsk(choices, null, (1, 0)));
        Assert.False(PrefabSourceSettings.ShouldAsk(choices, "\0", (1, 0)));
        Assert.Null(PrefabSourceSettings.ForFolder(choices, game));

        PrefabSourceSettings.SetForFolder(choices, game + Path.DirectorySeparatorChar, PrefabSources.Game | PrefabSources.Local);
        Assert.Equal(game, Assert.Single(choices).Key);
        Assert.Equal(PrefabSources.Game | PrefabSources.Local, PrefabSourceSettings.ForFolder(choices, game.ToUpperInvariant()));
        Assert.False(PrefabSourceSettings.ShouldAsk(choices, game.ToUpperInvariant() + Path.DirectorySeparatorChar, (1, 1)));
        Assert.True(PrefabSourceSettings.ShouldAsk(choices, "Game2", (1, 1)));
        PrefabSourceSettings.SetForFolder(choices, game.ToUpperInvariant(), PrefabSources.All);
        Assert.Single(choices);
        Assert.Equal(PrefabSources.All, PrefabSourceSettings.ForFolder(choices, game));
        Assert.False(PrefabSourceSettings.ShouldAsk(choices, game, (1, 1)));
    }

    [Fact]
    public void Prefab_source_settings_merge_each_game_folders_choice()
    {
        const string key = "PrefabSourcesByGameFolder";
        var merged = Merge("""{"PrefabSourcesByGameFolder":{}}""",
            """{"PrefabSourcesByGameFolder":{"Game1/":1}}""",
            """{"PrefabSourcesByGameFolder":{"Game2":3}}""");
        var choices = merged[key]!.Deserialize<Dictionary<string, PrefabSources>>()!;
        Assert.Equal(PrefabSources.Game, PrefabSourceSettings.ForFolder(choices, "Game1"));
        Assert.Equal(PrefabSources.Game | PrefabSources.Mods, PrefabSourceSettings.ForFolder(choices, "Game2"));

        var changed = SettingsMerge.Merge(merged, Parse("""{"PrefabSourcesByGameFolder":{"GAME1":7,"Game2":3}}"""),
            Parse("""{"PrefabSourcesByGameFolder":{"game1":1,"game2/":5}}"""), maxRecentFiles: 10);
        choices = changed[key]!.Deserialize<Dictionary<string, PrefabSources>>()!;
        Assert.Equal(2, choices.Count);
        Assert.Equal(PrefabSources.All, PrefabSourceSettings.ForFolder(choices, "Game1"));
        Assert.Equal(PrefabSources.Game | PrefabSources.Local, PrefabSourceSettings.ForFolder(choices, "Game2"));
    }

    [Fact]
    public void Selecting_a_game_folder_moves_it_to_the_top_without_losing_other_windows_folders()
    {
        var baseline = Parse("""{"RecentGameFolders":["Game2","Game1"]}""");
        var latest = Parse("""{"RecentGameFolders":["Game3","game2","Game1","A","B","C","D","E"]}""");

        var merged = SettingsMerge.Merge(baseline, baseline, latest, maxRecentFiles: 10,
            openedGameFolders: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game2" });

        Assert.Equal(["Game2", "Game3", "Game1", "A", "B", "C", "D", "E"], merged["RecentGameFolders"]!.Deserialize<string[]>()!);
    }

    [Fact]
    public void Game_folders_this_window_dropped_stay_out_of_the_merged_list()
    {
        var baseline = Parse("""{"RecentGameFolders":["Game1","Gone"]}""");
        var mine = Parse("""{"RecentGameFolders":["Game2","Game1"]}""");
        var latest = Parse("""{"RecentGameFolders":["Game1","Gone"]}""");

        var merged = SettingsMerge.Merge(baseline, mine, latest, maxRecentFiles: 10,
            openedGameFolders: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Game2" },
            removedGameFolders: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Gone" });

        Assert.Equal(["Game2", "Game1"], merged["RecentGameFolders"]!.Deserialize<string[]>()!);
    }

    [Fact]
    public void Recent_game_folders_match_full_paths_ignoring_case_and_trailing_separators()
    {
        var baseline = Parse("""{"RecentGameFolders":["Game1","Game2/"]}""");
        var latest = Parse("""{"RecentGameFolders":["Game3/","game3","./GAME2","game2/","Game1"]}""");
        var merged = SettingsMerge.Merge(baseline, baseline, latest, maxRecentFiles: 10,
            openedGameFolders: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath("game2") });

        Assert.Equal(["Game2/", "Game3/", "Game1"], merged["RecentGameFolders"]!.Deserialize<string[]>()!);

        merged = SettingsMerge.Merge(baseline, baseline, latest, maxRecentFiles: 10);

        Assert.Equal(["Game3/", "./GAME2", "Game1"], merged["RecentGameFolders"]!.Deserialize<string[]>()!);
    }

    [Fact]
    public void User_data_folder_choices_merge_per_install_and_keep_unknown_settings()
    {
        var merged = Merge(
            """{"UserDataFolders":{"Game2":"old"}}""",
            """{"UserDataFolders":{"Game3":"new"}}""",
            """{"UserDataFolders":{"game2":"old","Other":"other"},"UnknownSetting":true}""");

        Assert.True(JsonNode.DeepEquals(Parse("""{"Game3":"new","Other":"other"}"""), merged["UserDataFolders"]));
        Assert.True(merged["UnknownSetting"]!.GetValue<bool>());
    }

    [Fact]
    public void User_data_folder_keys_merge_across_case_and_trailing_separators()
    {
        var merged = Merge(
            """{"UserDataFolders":{"Game2/":"first","game2":"duplicate","Game3/":"original"}}""",
            """{"UserDataFolders":{"Game2":"updated","New":"added"}}""",
            """{"UserDataFolders":{"GAME2/":"first","game2":"duplicate","GAME3":"original","Other/":"other","other":"duplicate"}}""");

        Assert.True(JsonNode.DeepEquals(Parse("""{"GAME2":"updated","New":"added","Other":"other"}"""),
            merged["UserDataFolders"]));
    }

    private static JsonObject MigrateSavedPresets(JsonObject settings)
    {
        var presets = settings["GeneratorPresets"]!.Deserialize<List<GeneratorPreset>>()!;
        var preferences = settings["NewWorld"]?.Deserialize<NewWorldPreferences>();
        preferences = BuiltInPresets.MigrateSavedPresetNames(presets, preferences);
        var migrated = (JsonObject)settings.DeepClone();
        migrated["GeneratorPresets"] = JsonSerializer.SerializeToNode(presets);
        migrated["NewWorld"] = JsonSerializer.SerializeToNode(preferences);
        return migrated;
    }

    [Fact]
    public void Renaming_a_saved_generator_preset_replaces_the_old_name_on_save()
    {
        var preset = new GeneratorPreset { Name = "Hardcore", Highways = new() { Wiggle = 0.4f } };
        var oldFile = new JsonObject
        {
            ["GeneratorPresets"] = JsonSerializer.SerializeToNode(new[] { preset, new GeneratorPreset { Name = "Other" } }),
            ["NewWorld"] = JsonSerializer.SerializeToNode(new NewWorldPreferences { PresetName = "HARDCORE" }),
        };
        var baseline = MigrateSavedPresets(oldFile);

        var merged = SettingsMerge.Merge(baseline, baseline, MigrateSavedPresets(oldFile), maxRecentFiles: 10);

        var stored = merged["GeneratorPresets"]!.Deserialize<List<GeneratorPreset>>()!;
        Assert.Equal(new[] { "Hardcore (saved)", "Other" }, stored.Select(p => p.Name));
        Assert.Equal(0.4f, stored[0].Highways.Wiggle);
        Assert.Equal("Hardcore (saved)", merged["NewWorld"]!["PresetName"]!.GetValue<string>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Stale_migrated_window_keeps_other_windows_preset_and_new_world_changes(bool deletePreset)
    {
        var oldFile = Parse("""{"GeneratorPresets":[{"Name":"Hardcore"}],"NewWorld":{"PresetName":"Hardcore"}}""");
        var baseline = MigrateSavedPresets(oldFile);
        var otherWindow = MigrateSavedPresets(oldFile);
        var presets = otherWindow["GeneratorPresets"]!.AsArray();
        var renamed = Assert.Single(presets, p => p!["Name"]!.GetValue<string>() == "Hardcore (saved)");
        if (deletePreset)
            presets.Remove(renamed);
        else
            renamed!["Highways"]!["Wiggle"] = 0.75f;
        otherWindow["NewWorld"] = JsonSerializer.SerializeToNode(new NewWorldPreferences
        {
            Size = 8192,
            Shape = LandShapeKind.Archipelago,
            PresetName = "Road trip",
        });
        var latest = SettingsMerge.Merge(baseline, otherWindow, MigrateSavedPresets(oldFile), maxRecentFiles: 10);

        var merged = SettingsMerge.Merge(baseline, baseline, MigrateSavedPresets(latest), maxRecentFiles: 10);

        Assert.True(JsonNode.DeepEquals(otherWindow["GeneratorPresets"], merged["GeneratorPresets"]));
        Assert.True(JsonNode.DeepEquals(otherWindow["NewWorld"], merged["NewWorld"]));
    }

    [Fact]
    public void Saving_migrates_a_clashing_name_written_after_load_by_an_older_window()
    {
        var baseline = MigrateSavedPresets(Parse("""{"GeneratorPresets":[{"Name":"Hardcore (saved)"}]}"""));
        var latest = Parse("""
            {"GeneratorPresets":[{"Name":"Hardcore (saved)"},{"Name":"Hardcore"}],"NewWorld":{"PresetName":"Hardcore"}}
            """);

        var merged = SettingsMerge.Merge(baseline, baseline, MigrateSavedPresets(latest), maxRecentFiles: 10);

        var stored = merged["GeneratorPresets"]!.Deserialize<List<GeneratorPreset>>()!;
        Assert.Equal(new[] { "Hardcore (saved)", "Hardcore (saved 2)" }, stored.Select(p => p.Name));
        Assert.Equal("Hardcore (saved 2)", merged["NewWorld"]!["PresetName"]!.GetValue<string>());
    }

    [Fact]
    public void New_world_settings_round_trip_and_merge_with_other_window_changes()
    {
        var baseline = Parse("""{"WindowWidth":900,"NewWorld":null}""");
        var mine = (JsonObject)baseline.DeepClone();
        mine["NewWorld"] = JsonSerializer.SerializeToNode(new NewWorldPreferences
        {
            Size = 8192,
            PresetName = "Frontier",
            BiomeShares = new() { ["pine_forest"] = 30 },
        });
        var latest = Parse("""{"WindowWidth":1000}""");

        var merged = SettingsMerge.Merge(baseline, mine, latest, maxRecentFiles: 10);
        var staleSave = SettingsMerge.Merge(baseline, baseline, merged, maxRecentFiles: 10);
        var saved = staleSave["NewWorld"]!.Deserialize<NewWorldPreferences>()!;

        Assert.Equal(1000, staleSave["WindowWidth"]!.GetValue<int>());
        Assert.Equal(8192, saved.Size);
        Assert.Equal("Frontier", saved.PresetName);
        Assert.Equal(30, saved.BiomeShares["pine_forest"]);
    }

    [Fact]
    public void Closing_a_stale_window_keeps_a_town_preset_saved_by_another_window()
    {
        var merged = Merge(
            """{"WindowWidth":900,"TownPresets":[]}""",
            """{"WindowWidth":1000,"TownPresets":[]}""",
            """{"WindowWidth":900,"TownPresets":[{"Name":"My Town"}]}""");

        Assert.Equal(1000, merged["WindowWidth"]!.GetValue<int>());
        Assert.Equal("My Town", Assert.Single(merged["TownPresets"]!.AsArray())!["Name"]!.GetValue<string>());
    }

    [Fact]
    public void Closing_a_stale_window_does_not_restore_a_deleted_starter()
    {
        const string baseline = """{"TownPresets":[{"Name":"Starter"}],"OfferedTownPresets":["Starter"]}""";
        var merged = Merge(baseline, baseline, """{"TownPresets":[],"OfferedTownPresets":["Starter"]}""");

        Assert.Empty(merged["TownPresets"]!.AsArray());
        Assert.Equal("Starter", Assert.Single(merged["OfferedTownPresets"]!.AsArray())!.GetValue<string>());
    }

    [Theory]
    [InlineData("TownPresets")]
    [InlineData("GeneratorPresets")]
    public void Different_preset_additions_are_both_kept(string list)
    {
        var merged = Merge(
            $$"""{"{{list}}":[]}""",
            $$"""{"{{list}}":[{"Name":"Mine"}]}""",
            $$"""{"{{list}}":[{"Name":"Theirs"}]}""");

        Assert.Equal(new[] { "Theirs", "Mine" }, merged[list]!.AsArray().Select(p => p!["Name"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("TownPresets")]
    [InlineData("GeneratorPresets")]
    public void Last_edit_wins_for_the_same_preset_ignoring_case(string list)
    {
        var merged = Merge(
            $$"""{"{{list}}":[{"Name":"Shared","Value":1}]}""",
            $$"""{"{{list}}":[{"Name":"SHARED","Value":3}]}""",
            $$"""{"{{list}}":[{"Name":"shared","Value":2},{"Name":"Other","Value":4}]}""");

        var presets = merged[list]!.AsArray();
        Assert.Equal(new[] { "SHARED", "Other" }, presets.Select(p => p!["Name"]!.GetValue<string>()));
        Assert.Equal(3, presets[0]!["Value"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("FavouritePrefabs")]
    [InlineData("OfferedTownPresets")]
    public void Sets_apply_local_additions_and_removals_ignoring_case(string list)
    {
        var merged = Merge(
            $$"""{"{{list}}":["Remove","Keep","Deleted elsewhere"]}""",
            $$"""{"{{list}}":["KEEP","Deleted elsewhere","Mine"]}""",
            $$"""{"{{list}}":["REMOVE","Keep","Theirs"]}""");

        Assert.Equal(new[] { "Keep", "Theirs", "Mine" }, merged[list]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Fact]
    public void Pins_added_in_two_windows_stay_in_pin_order()
    {
        var merged = Merge(
            """{"PinnedFiles":[]}""",
            """{"PinnedFiles":["B"]}""",
            """{"PinnedFiles":["A"]}""");

        Assert.Equal(new[] { "A", "B" }, merged["PinnedFiles"]!.AsArray().Select(p => p!.GetValue<string>()));
    }

    [Fact]
    public void Unpinning_removes_the_pin_from_the_latest_settings()
    {
        var merged = Merge(
            """{"PinnedFiles":["A"]}""",
            """{"PinnedFiles":[]}""",
            """{"PinnedFiles":["a","B"]}""");

        Assert.Equal("B", Assert.Single(merged["PinnedFiles"]!.AsArray())!.GetValue<string>());
    }

    public static TheoryData<string, string, string, string[], string[], string[]> RecentFileMerges => new()
    {
        // Local opens are promoted in order, with the latest other entries kept up to the limit.
        {
            """{"RecentFiles":["1","2","3","4","5","6","7","8","9","10"]}""",
            """{"RecentFiles":["Mine","2","1","3","4","5","6","7","8","9"]}""",
            """{"RecentFiles":["Theirs","mine","1","3","4","5","6","7","8","9"]}""",
            ["2", "Mine"], [], ["Mine", "2", "Theirs", "1", "3", "4", "5", "6", "7", "8"]
        },
        // Removing one entry from a full list keeps the others.
        {
            """{"RecentFiles":["1","2","3","4","5","6","7","8","9","10"]}""",
            """{"RecentFiles":["1","2","4","5","6","7","8","9","10"]}""",
            """{"RecentFiles":["Theirs","1","2","3","4","5","6","7","8","9"]}""",
            [], ["3"], ["Theirs", "1", "2", "4", "5", "6", "7", "8", "9"]
        },
        // Adding to a full list does not remove the entry that fell off: with a full latest list, the limit drops it.
        {
            """{"RecentFiles":["1","2","3","4","5","6","7","8","9","10"]}""",
            """{"RecentFiles":["Mine","1","2","3","4","5","6","7","8","9"]}""",
            """{"RecentFiles":["1","2","3","4","5","6","7","8","9","10"]}""",
            ["Mine"], [], ["Mine", "1", "2", "3", "4", "5", "6", "7", "8", "9"]
        },
        // The entry that fell off this window's list stays when the latest list still has room for it.
        {
            """{"RecentFiles":["1","2","3","4","5","6","7","8","9","10"]}""",
            """{"RecentFiles":["Mine","1","2","3","4","5","6","7","8","9"]}""",
            """{"RecentFiles":["10"]}""",
            ["Mine"], [], ["Mine", "10"]
        },
        // Clearing while another window adds keeps its entry.
        {
            """{"RecentFiles":["One","Two"]}""",
            """{"RecentFiles":[]}""",
            """{"RecentFiles":["Theirs","One","Two"]}""",
            [], ["One", "Two"], ["Theirs"]
        },
        // Reopening One after a failed clear moves it to the top even after another window cleared and added New.
        {
            """{"RecentFiles":["One","Two"]}""",
            """{"RecentFiles":["One"]}""",
            """{"RecentFiles":["New"]}""",
            ["One"], ["Two"], ["One", "New"]
        },
        // Reopening the top entry moves it above another window's newer entry.
        {
            """{"RecentFiles":["One","Two"]}""",
            """{"RecentFiles":["One","Two"]}""",
            """{"RecentFiles":["Theirs","One","Two"]}""",
            ["One"], [], ["One", "Theirs", "Two"]
        },
    };

    [Theory]
    [MemberData(nameof(RecentFileMerges))]
    public void Recent_files_merge_local_opens_and_removals_with_the_latest_list(
        string baseline, string mine, string latest, string[] opened, string[] removed, string[] expected)
    {
        var merged = Merge(baseline, mine, latest, opened, removed);

        Assert.Equal(expected, Recent(merged));
    }

    [Fact]
    public void Clearing_recents_keeps_entries_the_window_did_not_know()
    {
        var merged = Merge(
            """{"RecentFiles":["One","Two"]}""",
            """{"RecentFiles":[]}""",
            """{"RecentFiles":["New","ONE","Two"]}""",
            removed: ["One", "Two"]);

        Assert.Equal("New", Assert.Single(Recent(merged)));
    }

    [Fact]
    public void Local_scalar_changes_win_and_other_settings_come_from_the_latest_file()
    {
        var merged = Merge(
            """{"WindowWidth":900,"Theme":"Flat","OpenInGameAfterExport":true,"FutureOption":1}""",
            """{"WindowWidth":1000,"Theme":"Flat","FutureOption":1}""",
            """{"WindowWidth":1100,"Theme":"Modern","OpenInGameAfterExport":true,"FutureOption":2,"NewOption":{"On":true}}""");

        Assert.Equal(1000, merged["WindowWidth"]!.GetValue<int>());
        Assert.Equal("Modern", merged["Theme"]!.GetValue<string>());
        Assert.False(merged.ContainsKey("OpenInGameAfterExport"));
        Assert.Equal(2, merged["FutureOption"]!.GetValue<int>());
        Assert.True(merged["NewOption"]!["On"]!.GetValue<bool>());
    }
}
