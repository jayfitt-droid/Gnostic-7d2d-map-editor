using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class PoiCompatibilityTests
{
    private static PrefabInfo Poi(string name, int x = 12, int y = 19, int z = 8, int north = 1, int tier = 2) =>
        new(name, "Prefabs", new(x, y, z), -3, north, tier, [], null) { Zoning = ["rural", "commercial"] };

    private static World WithPrefabs(params string[] names)
    {
        var world = new World { Name = "Test", Size = 256, Height = new Grid<ushort>(256, 256) };
        world.Prefabs.AddRange(names.Select(name => new PrefabInstance { Name = name, Position = new(-20, 30, -10) }));
        return world;
    }

    private static List<StoredPrefabInfo> Capture(World world, params PrefabInfo[] prefabs) =>
        PoiCompatibility.Capture(world, PrefabLibrary.Of(prefabs), []);

    [Fact]
    public void Saving_refreshes_known_facts_keeps_missing_facts_and_drops_removed_names()
    {
        var world = WithPrefabs("Known", "known", "absent", "unknown");
        var previous = Capture(WithPrefabs("known", "Absent", "removed"), Poi("known"), Poi("Absent"), Poi("removed"));
        var known = Poi("known", 15, 22, 11, north: 3, tier: 0) with
        {
            YOffset = 2, HasDifficultyTier = false, Tags = ["part"], Zoning = ["industrial"],
        };

        var stored = PoiCompatibility.Capture(world, PrefabLibrary.Of([known]), previous);

        Assert.Collection(stored, facts =>
        {
            Assert.Equal("Known", facts.Name);
            Assert.Equal(new Int3(15, 22, 11), facts.Size);
            Assert.Equal((2, 3, 0, false, true, false), (facts.YOffset, facts.RotationToFaceNorth,
                facts.DifficultyTier, facts.HasDifficultyTier, facts.IsPart, facts.IsStreetTile));
            Assert.Equal(["industrial"], facts.Zoning);
        }, facts => Assert.Equal(previous[1], facts));
    }

    [Fact]
    public void Project_save_copies_and_round_trips_the_game_and_facts()
    {
        var tile = Poi("rwg_tile_country");
        var bridge = Poi("bridge_navezgane");
        var trader = Poi("outpost") with { TraderArea = true };
        var world = WithPrefabs(tile.Name, bridge.Name, trader.Name);
        var settings = new ProjectStore.ProjectSettings
        {
            GameFolder = @"C:\Games\7 Days to Die", GameVersion = "3.0 b15", PrefabFacts = Capture(world, tile, bridge, trader),
        };
        var copy = settings.Clone();
        settings.PrefabFacts.Clear();
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "test.7dmap");
            ProjectStore.Save(world, path, copy);
            var loadedWorld = ProjectStore.Load(path, out var loaded);

            Assert.Empty(WorldComparer.Compare(world, loadedWorld));
            Assert.Equal(settings.GameFolder, loaded.GameFolder);
            Assert.Equal(settings.GameVersion, loaded.GameVersion);
            Assert.Equal(3, loaded.PrefabFacts.Count);
            Assert.True(loaded.PrefabFacts[0].IsStreetTile);
            Assert.True(loaded.PrefabFacts[1].IsBridge);
            Assert.True(loaded.PrefabFacts[2].IsTrader);
            foreach (var (expected, actual) in copy.PrefabFacts.Zip(loaded.PrefabFacts))
            {
                Assert.Equal(expected.Zoning, actual.Zoning);
                Assert.Equal(expected, actual with { Zoning = expected.Zoning });
            }
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Missing_detection_groups_case_insensitively_and_reports_each_name_without_a_match()
    {
        var world = WithPrefabs("Missing", "missing", "Unknown", "known", "rwg_tile_country", "part_a", "oversize");
        var stored = Capture(world, Poi("Missing"), Poi("rwg_tile_country"), Poi("part_a") with { Tags = ["part"] },
            Poi("oversize", x: 1, z: 1));
        // The street tile name guards older or incomplete facts too.
        stored[1] = stored[1] with { IsStreetTile = false };
        var known = Poi("Known");

        var missing = PoiCompatibility.FindMissing(world, PrefabLibrary.Of([known]), stored);

        Assert.Equal(["Missing", "oversize", "part_a", "rwg_tile_country", "Unknown"], missing.Select(p => p.Name));
        Assert.Equal([2, 1, 1, 1, 1], missing.Select(p => p.Count));
        Assert.Same(known, missing[0].Replacement);
        Assert.Same(stored[0], missing[0].Original);
        Assert.All(missing.Skip(1), p => Assert.Null(p.Replacement));
        Assert.Null(missing[^1].Original);
    }

    [Fact]
    public void Similar_POIs_match_tier_and_zoning_and_maximise_area_then_height_then_name()
    {
        var world = WithPrefabs("old", "OLD");
        world.Prefabs[1].Rotation = 1;
        var original = Poi("old"); // Facing north, 8 x 12.
        var best = Poi("alpha", x: 8, y: 20, z: 10, north: 0) with { Zoning = ["COMMERCIAL", "RURAL", "rural"] };
        PrefabInfo[] options =
        [
            Poi("wrong_zone") with { Zoning = ["rural"] },
            Poi("wrong_tier", tier: 3),
            Poi("wrong_rotation", north: 0),
            Poi("too_deep", x: 13, z: 7),
            Poi("rwg_tile_match"),
            Poi("part") with { Tags = ["part"] },
            Poi("internal") with { Tags = ["testonly"] },
            Poi("small", x: 10, z: 7),
            Poi("aardvark", x: 10, y: 16),
            Poi("Zulu", x: 10, y: 18),
            best,
        ];

        var missing = Assert.Single(PoiCompatibility.FindMissing(world, PrefabLibrary.Of(options), Capture(world, original)));

        Assert.Same(best, missing.Replacement);
        Assert.Equal(2, missing.Count);
    }

    [Fact]
    public void An_ordinary_POI_skips_larger_traders_by_name_and_by_TraderArea()
    {
        var original = Poi("old");
        var world = WithPrefabs(original.Name);
        var best = Poi("new", x: 10);
        var library = PrefabLibrary.Of([Poi("trader_new"), Poi("outpost", x: 11) with { TraderArea = true }, best]);

        var missing = Assert.Single(PoiCompatibility.FindMissing(world, library, Capture(world, original)));

        Assert.Same(best, missing.Replacement);
        Assert.False(missing.IsTrader);
    }

    [Fact]
    public void A_missing_TraderArea_POI_gets_the_closest_fitting_trader()
    {
        var original = Poi("old_outpost") with { TraderArea = true };
        var world = WithPrefabs(original.Name);
        var best = Poi("new_outpost", x: 11) with { TraderArea = true };
        var library = PrefabLibrary.Of([Poi("ordinary"), Poi("trader_too_big", x: 13), Poi("trader_small", x: 10), best]);

        var missing = Assert.Single(PoiCompatibility.FindMissing(world, library, Capture(world, original)));

        Assert.Same(best, missing.Replacement);
        Assert.True(missing.IsTrader);
    }

    [Fact]
    public void An_old_trader_name_is_recognized_without_a_saved_flag_and_kept_when_no_trader_fits()
    {
        var world = WithPrefabs("TRADER_old");
        // Older projects have no IsTrader field.
        StoredPrefabInfo original = new("trader_old", new(12, 19, 8), -3, 1, ["rural", "commercial"], 2, true, false, false);
        var ordinary = Poi("ordinary");
        var trader = Poi("trader_new", x: 11);
        var library = PrefabLibrary.Of([ordinary, trader]);

        var matched = Assert.Single(PoiCompatibility.FindMissing(world, library, [original]));
        Assert.Same(trader, matched.Replacement);
        Assert.True(matched.IsTrader);

        var withoutFit = PrefabLibrary.Of([ordinary, Poi("trader_too_big", x: 13)]);
        var kept = Assert.Single(PoiCompatibility.FindMissing(world, withoutFit, [original]));
        Assert.Null(kept.Replacement);
        Assert.True(kept.IsTrader);
    }

    [Fact]
    public void A_missing_trader_without_saved_facts_is_reported_as_a_trader()
    {
        var world = WithPrefabs("trader_old");
        var library = PrefabLibrary.Of([Poi("trader_new")]);

        var missing = Assert.Single(PoiCompatibility.FindMissing(world, library, []));

        Assert.Null(missing.Replacement);
        Assert.True(missing.IsTrader);
    }

    [Fact]
    public void Missing_bridges_are_kept_and_available_bridges_are_never_picked()
    {
        var world = WithPrefabs("RWG_BRIDGE_old", "bridge_navezgane", "old");
        var stored = Capture(world, Poi("RWG_BRIDGE_old"), Poi("bridge_navezgane"), Poi("old"));
        var replacement = Poi("new", x: 11);
        var library = PrefabLibrary.Of([Poi("bridge_new"), replacement]);

        Assert.Collection(PoiCompatibility.FindMissing(world, library, stored),
            poi => Assert.Null(poi.Replacement),
            poi => Assert.Same(replacement, poi.Replacement),
            poi => Assert.Null(poi.Replacement));
    }

    [Theory]
    [InlineData("bridge_wood1", true)]
    [InlineData("bridge_concrete_1", true)]
    [InlineData("departure_bridge_01", true)]
    [InlineData("perishton_bridge", true)]
    [InlineData("rwg_bridge_tile_01", true)]
    [InlineData("rwg_bridge_end_01", true)]
    [InlineData("RWG_BRIDGE_old", true)]
    [InlineData("pgz_canyon_bridge_concrete_01", true)]
    [InlineData("xcpv_Monkey_Bridge_Morfitall", true)]
    [InlineData("old-bridge 2", true)]
    [InlineData("2bridge2", true)]
    [InlineData("StBridgets_bridge", true)]
    [InlineData("StBridgets_Pub_Fluffy_Panda", false)]
    [InlineData("BridgeHouse_by_MPLogue", false)]
    [InlineData("xcpv_Bridgeside_Apartments_Batman", false)]
    [InlineData("rwg_tile_gateway_straight_xcpv_bridge_01", false)]
    [InlineData("part_pedestrian_bridge", false)]
    [InlineData("house", false)]
    public void Only_a_whole_word_bridge_in_the_name_makes_a_bridge(string name, bool bridge)
    {
        var info = Poi(name) with { Tags = name.StartsWith("part_") ? ["part"] : [] };
        Assert.Equal(bridge, info.IsBridge);
        Assert.Equal(bridge, PoiCompatibility.FactsFor(info).IsBridge);

        // A standing prefab that is in the library, that only has saved facts, and that has neither.
        var shop = Poi("shop");
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new("shop", new(0, 30, 0), 0)]), PrefabLibrary.Of([shop]));
        var world = WithPrefabs(name);
        world.Prefabs[0].Position = new(0, 30, 0);
        foreach (var placer in new[]
                 {
                     new PoiGroupPlacer(world, PrefabLibrary.Of([shop, info])),
                     new PoiGroupPlacer(world, PrefabLibrary.Of([shop]), [PoiCompatibility.FactsFor(info)]),
                     new PoiGroupPlacer(world, PrefabLibrary.Of([shop])),
                 })
            Assert.Equal(bridge, placer.Plan(group, 128, 128, 0).Blocked == "The group would overlap a bridge.");
    }

    [Fact]
    public void Old_saves_with_a_wrong_or_missing_bridge_flag_give_the_right_answer()
    {
        PrefabInfo pub = Poi("StBridgets_Pub_Fluffy_Panda"), wooden = Poi("bridge_wood1"), concrete = Poi("bridge_concrete_1");
        PrefabInfo[] lost = [pub, wooden, concrete];
        var world = WithPrefabs([.. lost.Select(p => p.Name)]);
        var group = new PlacedPoiGroup(Guid.NewGuid(), "Village", 30, [], PlacedGroupSites.Facts(lost));
        world.Prefabs.AddRange(lost.Select(p => new PrefabInstance { Name = p.Name, Position = new(20, 30, 20), Group = group }));
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(dir.FullName, "old.7dmap");
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { PrefabFacts = Capture(world, lost) });
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("project.json")!;
                JsonObject manifest;
                using (var input = entry.Open()) manifest = JsonNode.Parse(input)!.AsObject();
                var facts = manifest["Settings"]!["PrefabFacts"]!.AsArray();
                var members = manifest["Groups"]![0]!["Facts"]!;
                foreach (var info in lost.SelectMany((p, i) => new[] { facts[i]!, members[p.Name]! }).Select(n => n.AsObject()))
                {
                    string name = (string)info["Name"]!;
                    // Older versions still read the flag, so it is written.
                    Assert.Equal(name != pub.Name, (bool)info["IsBridge"]!);
                    if (name == pub.Name) info["IsBridge"] = true;
                    else if (name == wooden.Name) info["IsBridge"] = false;
                    else info.Remove("IsBridge");
                }
                entry.Delete();
                using var output = zip.CreateEntry("project.json").Open();
                JsonSerializer.Serialize(output, manifest);
            }

            var loaded = ProjectStore.Load(path, out var settings);

            Assert.Empty(loaded.Warnings);
            var saved = Assert.IsType<PlacedPoiGroup>(loaded.Prefabs[^1].Group);
            Assert.Equal([false, true, true], settings.PrefabFacts.Select(p => p.IsBridge));
            Assert.Equal([false, true, true], lost.Select(p => saved.Facts![p.Name].IsBridge));

            var inn = Poi("inn");
            var library = PrefabLibrary.Of([inn]);
            string?[] expected = [null, null, inn.Name];
            Assert.Equal(expected, PoiCompatibility.FindMissing(loaded, library, settings.PrefabFacts).Select(p => p.Replacement?.Name));
            var missing = MissingGroupPieces.Find(saved, loaded.Prefabs.Where(p => p.Group == saved), library, library, []);
            Assert.Equal(expected, missing.Select(p => p.Replacement?.Name));
            Assert.Equal([1, 1, 2], MissingGroupPieces.Rows(missing, library).Select(row => row.Choices.Count));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Tier_zero_matches_only_when_both_prefabs_declare_it_or_both_omit_it(bool hasTier)
    {
        var world = WithPrefabs("old");
        var stored = Capture(world, Poi("old", tier: 0) with { HasDifficultyTier = hasTier });
        var larger = Poi("larger", tier: 0) with { HasDifficultyTier = !hasTier };
        var matching = Poi("matching", x: 11, tier: 0) with { HasDifficultyTier = hasTier };

        var missing = Assert.Single(PoiCompatibility.FindMissing(world, PrefabLibrary.Of([larger, matching]), stored));

        Assert.Same(matching, missing.Replacement);
    }

    [Theory]
    [InlineData(false, null, 30, 33)]
    [InlineData(true, null, 33, 33)]
    [InlineData(true, -5, 30, 35)]
    public void Replacement_preserves_front_centre_and_ground(bool groundLevel, int? convertedOffset, int y, int groundY)
    {
        var world = WithPrefabs("old");
        var old = world.Prefabs[0];
        old.Position = old.Position with { Y = y };
        old.GroundLevel = groundLevel;
        old.GroundLevelOffset = convertedOffset;
        var original = Assert.Single(Capture(world, Poi("old")));
        var newInfo = Poi("new", x: 4, z: 8, north: 0) with { YOffset = 2 };
        var library = PrefabLibrary.Of([newInfo]);

        var placed = PoiCompatibility.BuildReplacement(old, original, newInfo);
        world.Prefabs[0] = placed;

        Assert.Equal("new", placed.Name);
        Assert.Equal(3, placed.Rotation);
        Assert.Equal(new Int3(-18, groundY + 2, -8), placed.Position);
        Assert.True(placed.GroundLevel);
        Assert.Equal(2, placed.GroundLevelOffset);
        Assert.Equal((groundY, true), GroundLevel.ForFile(placed, library));
        Assert.Equal(0, GroundLevel.Resolve(world, library));
    }

    [Fact]
    public void Replacement_removes_contained_parts_and_one_undo_restores_every_instance_in_order()
    {
        var world = WithPrefabs("old", "part", "unknown", "OLD", "part", "part");
        world.Prefabs[1].Position = new(-18, 30, -8);
        world.Prefabs[3].Position = new(0, 30, 0);
        world.Prefabs[3].GroundLevel = true;
        world.Prefabs[3].Rotation = 1;
        world.Prefabs[4].Position = new(6, 30, 10);
        world.Prefabs[5].Position = new(-9, 30, -5); // Overlaps the first POI but extends past its east edge.
        world.Prefabs[0].Type = "custom";
        world.Prefabs[0].ExtraAttributes.Add(new("custom", "value"));
        var old = world.Prefabs.Select(p => p.Clone()).ToList();
        var stored = Capture(world, Poi("old"));
        var library = PrefabLibrary.Of([Poi("new"), Poi("part", x: 2, z: 2) with { Tags = ["part"] }]);
        var missing = PoiCompatibility.FindMissing(world, library, stored);
        var undo = new UndoStack();

        Assert.True(PoiCompatibility.Replace(world, library, new EditRunner(undo), missing));
        Assert.Equal(["new", "unknown", "new", "part"], world.Prefabs.Select(p => p.Name));
        Assert.Equal(old[5].Position, world.Prefabs[3].Position);
        Assert.NotNull(undo.Undo());
        Assert.Null(undo.Undo());
        Assert.Equal(old.Count, world.Prefabs.Count);
        for (int i = 0; i < old.Count; i++)
        {
            var (a, b) = (old[i], world.Prefabs[i]);
            Assert.Equal((a.Name, a.Position, a.Rotation, a.Type, a.GroundLevel, a.GroundLevelOffset),
                (b.Name, b.Position, b.Rotation, b.Type, b.GroundLevel, b.GroundLevelOffset));
            Assert.Equal(a.ExtraAttributes, b.ExtraAttributes);
        }
    }

    [Fact]
    public void Missing_poi_texts_name_the_replacement_or_say_that_there_is_none()
    {
        var match = new MissingPoi("house_old_03", 4, null, Poi("house_old_02"), IsTrader: false);
        var trader = new MissingPoi("trader_river", 1, null, null, IsTrader: true);

        Assert.Equal("house_old_02", match.ReplacementText);
        Assert.Equal("house_old_03 (4) -> house_old_02", match.ToText());
        Assert.Equal("house_old_03, count 4, suggested replacement house_old_02", match.AccessibleName);
        Assert.Equal("No similar trader", trader.ReplacementText);
        Assert.Equal("trader_river (1) - no similar trader", trader.ToText());
        Assert.Equal("No similar POI", (trader with { IsTrader = false }).ReplacementText);
        Assert.Equal("trader_river, count 1, No similar trader", trader.AccessibleName);
    }
}
