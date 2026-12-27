using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class GeneratorRunnerTests : IDisposable
{
    private const int Size = 2048;
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-runner-").FullName;
    private readonly GeneratorData _data;

    public GeneratorRunnerTests()
    {
        // Game-like terrain stamps: a constant height in a round alpha falloff.
        foreach (var name in new[] { "plains_01", "hills_01", "mountains_01" })
        {
            const int s = 128;
            var bytes = new byte[s * s * 6];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float d = MathF.Sqrt(MathF.Pow(x - s / 2f, 2) + MathF.Pow(y - s / 2f, 2)) / (s / 2f);
                    int o = (x + y * s) * 6;
                    BitConverter.TryWriteBytes(bytes.AsSpan(o), (ushort)65535);
                    BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(Math.Clamp(1 - d, 0, 1) * 0.2f * 65535));
                }
            File.WriteAllBytes(Path.Combine(_dir, name + ".raw"), bytes);
        }
        var mixer = RwgMixer.Parse(XDocument.Parse("""
            <rwgmixer><world name="any"><property name="world_size" value="0,99999"/>
              <property class="plains"><property name="clusters" value="2, .5, .5"/></property>
              <property class="hills"><property name="clusters" value="2, .3, 1"/></property>
              <property class="mountains"><property name="clusters" value="3, .5, .76"/></property>
            </world></rwgmixer>
            """), Size);
        _data = new GeneratorData(StampLibrary.Load(_dir), mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData(0, "no roads (seed 5)")]
    [InlineData(1, "1 highway, 1 ring road, 1 country road, 1 join-up road, 1 bridge, 5 km (seed 5)")]
    [InlineData(2, "2 highways, 2 ring roads, 2 country roads, 2 join-up roads, 2 bridges, 10 km (seed 5)")]
    public void Highway_summary_preserves_cli_wording(int roadsPerKind, string expected)
    {
        List<HighwayRoad> roads = [];
        foreach (var kind in Enum.GetValues<HighwayKind>().Reverse())
            for (int i = 0; i < roadsPerKind; i++)
                roads.Add(new HighwayRoad { Kind = kind, Points = [[0, 0], [1000, 0]] });

        Assert.Equal(expected, GeneratorRunner.Highways(new HighwayResult(roads, [], 0), seed: 5));
        Assert.Equal(expected + ". Note one. Note two.",
            GeneratorRunner.Highways(new HighwayResult(roads, ["Note one.", "Note two."], 0), seed: 5));
    }

    [Fact]
    public void Running_highways_again_takes_down_later_stages_and_rebuilds_the_tool_bridge()
    {
        var (world, settings, bridges, _) = WithCompletedStages();
        Assert.Single(settings.PlacedWilderness).ByHand = false;
        var bridge = Assert.Single(bridges);

        var report = Assert.Single(GeneratorRunner.RunAgain(world, settings, _data with { Prefabs = StageLibrary },
            bridges, [GeneratorStage.Highways], seed: 5, cancel: TestContext.Current.CancellationToken));

        Assert.Equal(GeneratorStage.Highways, report.Stage);
        Assert.Equal(5, settings.Highways.Seed);
        Assert.Contains("(seed 5)", report.Summary);
        Assert.Equal(new StageChanges(Highways: 1, Wilderness: 1, Spawns: 1, BridgesRebuilt: 1), report.Changes);
        Assert.DoesNotContain(GeneratorStage.Wilderness, settings.Done);
        Assert.DoesNotContain(GeneratorStage.Spawns, settings.Done);
        Assert.Empty(settings.PlacedWilderness);
        Assert.Empty(settings.PlacedSpawns);
        var rebuilt = Assert.Single(bridges);
        Assert.NotSame(bridge, rebuilt);
        Assert.Equal(bridge.Where, rebuilt.Where);
        Assert.All(rebuilt.Prefabs, p => Assert.Contains(world.Prefabs, p.Matches));
    }

    [Fact]
    public void Running_towns_again_replans_and_builds_when_a_town_is_built()
    {
        var (world, settings, bridges, _) = WithCompletedStages();
        var oldSite = Assert.Single(settings.Sites);
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[4, 2]], Exact = true });
        settings.Towns.Rows = [new TownRow { Township = "town", Count = 1 }];
        int seed = settings.Towns.Seed;
        var mixer = RwgMixer.Parse(XDocument.Parse("""
            <rwgmixer>
              <township name="town"><property name="spawn_gateway" value="false"/></township>
              <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
            </rwgmixer>
            """), Size);

        var report = Assert.Single(GeneratorRunner.RunAgain(world, settings, _data with { Mixer = mixer, Prefabs = StageLibrary },
            bridges, [GeneratorStage.TownSites], cancel: TestContext.Current.CancellationToken));

        var site = Assert.Single(settings.Sites);
        Assert.NotSame(oldSite, site);
        Assert.False(site.Exact);
        Assert.True(site.Built);
        Assert.Equal(seed, settings.Towns.Seed);
        Assert.Equal(new StageChanges(Towns: 1, Features: 1, Highways: 1, Wilderness: 1, Spawns: 1, BridgesRebuilt: 1),
            report.Changes);
        Assert.Single(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        Assert.Single(bridges);
    }

    [Fact]
    public void Running_towns_again_with_no_town_rows_marks_the_stage_as_run_empty()
    {
        var (world, settings, bridges, _) = WithCompletedStages();
        Assert.True(Assert.Single(settings.Sites).Built);
        settings.Towns.Rows = [new TownRow { Township = "town", Count = 0 }];

        var report = Assert.Single(GeneratorRunner.RunAgain(world, settings, _data with { Prefabs = StageLibrary },
            bridges, [GeneratorStage.TownSites], cancel: TestContext.Current.CancellationToken));

        Assert.Empty(settings.Sites);
        Assert.Equal(1, report.Changes.Towns);
        Assert.DoesNotContain(GeneratorStage.TownSites, settings.Done);
        Assert.Contains(GeneratorStage.TownSites, settings.RanEmpty);
    }

    [Fact]
    public void Running_terrain_again_requires_a_biome_map_and_any_selected_land_drawing()
    {
        var world = Forest();
        var settings = NewSettings();
        var biomes = world.Biomes;
        var cancel = TestContext.Current.CancellationToken;
        world.Biomes = null;

        var noBiomes = Assert.Throws<EditRefusedException>(() =>
            GeneratorRunner.RunAgain(world, settings, _data, [], [GeneratorStage.Terrain], cancel: cancel));
        Assert.Contains("no biome map", noBiomes.Message);

        world.Biomes = biomes;
        settings.Terrain.Shape.Kind = LandShapeKind.Drawn;
        var noDrawing = Assert.Throws<EditRefusedException>(() =>
            GeneratorRunner.RunAgain(world, settings, _data, [], [GeneratorStage.Terrain], cancel: cancel));
        Assert.Contains("no land drawing", noDrawing.Message);
    }

    [Fact]
    public void Running_several_stages_again_refuses_a_seed_override()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            GeneratorRunner.RunAgain(Forest(), NewSettings(), _data, [], [GeneratorStage.Highways, GeneratorStage.Spawns],
                seed: 5, cancel: TestContext.Current.CancellationToken));

        Assert.Contains("exactly one stage", error.Message);
    }

    private static World Forest()
    {
        var world = new World { Name = "R", Size = Size, Height = new Grid<ushort>(Size, Size) };
        Array.Fill(world.Height.Data, TerrainBrush.ToRaw(35));
        world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        world.Roads = new Grid<byte>(Size, Size);
        world.Water = new Grid<byte>(Size, Size);
        return world;
    }

    private static GeneratorSettings NewSettings() =>
        GeneratorSettings.ForNewWorld(4, [EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land, EdgeStyle.Land], 35);

    [Theory]
    [InlineData(false, false, StageMark.NotRun)]
    [InlineData(true, false, StageMark.Done)]
    [InlineData(false, true, StageMark.NothingPlaced)]
    [InlineData(true, true, StageMark.Done)]
    public void Stage_mark_reflects_completion_sets(bool done, bool ranEmpty, StageMark expected)
    {
        var settings = NewSettings();
        const GeneratorStage stage = GeneratorStage.Highways;
        if (done) settings.Done.Add(stage);
        if (ranEmpty) settings.RanEmpty.Add(stage);

        Assert.Equal(expected, GeneratorPlan.Mark(settings, stage));
    }

    [Fact]
    public void Highways_with_no_towns_are_marked_nothing_placed()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));

        Assert.Empty(settings.PlacedRoads);
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
    }

    [Fact]
    public void Features_keeps_empty_highways_out_of_remaining_when_there_are_no_towns()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.True(edits.Run(world, "Features", s => stages.Features(s)));

        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.DoesNotContain(GeneratorStage.Highways, GeneratorPlan.Remaining(settings, _data.Mixer));
    }

    [Fact]
    public void Towns_keeps_empty_highways_when_no_sites_are_planned()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.True(edits.Run(world, "Towns", s => Assert.Empty(stages.Towns(s).Result.Towns)));

        Assert.Empty(settings.Sites);
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
    }

    [Fact]
    public void Features_clears_empty_highways_when_there_is_a_town_without_a_site()
    {
        var world = Forest();
        var settings = NewSettings();
        var data = _data with { Prefabs = StageLibrary };
        var stages = new GeneratorStages(world, settings, data);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.True(edits.Run(world, "Features before town placement", s => stages.Features(s)));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.True(edits.Run(world, "Place town tile", s =>
        {
            s.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(-724, 35, -724) });
        }));
        Assert.Single(HighwayStage.ReadTowns(world, data.Prefabs, data.Mixer, settings.Sites));
        Assert.Empty(settings.Sites);

        Assert.True(edits.Run(world, "Features after town placement", s => stages.Features(s)));

        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.Contains(GeneratorStage.Highways, GeneratorPlan.Remaining(settings, data.Mixer));
    }

    [Theory]
    [InlineData(false, StageMark.NothingPlaced)]
    [InlineData(true, StageMark.NotRun)]
    public void Terrain_keeps_empty_highways_without_towns_unless_building_the_world(bool buildWorld, StageMark expected)
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());
        var cancel = TestContext.Current.CancellationToken;

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
        Assert.True(edits.Run(world, "Terrain", s => stages.Terrain(s, buildingWorld: buildWorld, cancel: cancel)));

        Assert.Equal(expected, GeneratorPlan.Mark(settings, GeneratorStage.Highways));
    }

    [Fact]
    public void Features_undo_and_redo_restore_stage_marks_with_empty_highways()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);

        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.Equal([GeneratorStage.Highways], settings.RanEmpty);
        Assert.True(edits.Run(world, "Features", s => stages.Features(s)));
        Assert.Contains(GeneratorStage.Features, settings.Done);

        Assert.NotNull(undo.Undo());
        Assert.Empty(settings.Done);
        Assert.Equal([GeneratorStage.Highways], settings.RanEmpty);

        Assert.NotNull(undo.Redo());
        Assert.Equal([GeneratorStage.Features], settings.Done);
        Assert.Equal([GeneratorStage.Highways], settings.RanEmpty);
    }

    [Fact]
    public void Remaining_stages_skip_only_disabled_or_completed_stages()
    {
        var settings = NewSettings();
        var mixer = RwgMixer.Parse(XDocument.Parse("""
            <rwgmixer><world name="any"><property name="world_size" value="0,99999"/>
              <property class="lakes"><property name="count" value="1,2,3"/></property>
            </world></rwgmixer>
            """), Size);
        settings.Towns.Rows = [new TownRow { Count = 1 }];
        Assert.Equal(GeneratorRunner.Order, GeneratorPlan.Remaining(settings, mixer));

        settings.Towns.Rows[0].Count = 0;
        // Omitted rows use mixer defaults. An explicit zero overrides the lake count.
        Assert.False(GeneratorPlan.IsOff(settings, mixer, GeneratorStage.Features));
        settings.Features.Rows = [new FeatureRow { Kind = FeatureKind.Lake, Count = 0 }];
        settings.Wilderness.CountScale = 0;
        settings.Spawns.Min = 0;
        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.Highways, GeneratorStage.Spawns],
            GeneratorPlan.Remaining(settings, mixer));

        settings.Done.Add(GeneratorStage.Terrain);
        settings.RanEmpty.Add(GeneratorStage.Highways);
        Assert.Equal([GeneratorStage.Spawns], GeneratorPlan.Remaining(settings, mixer));
    }

    [Fact]
    public void Empty_runs_replacing_previous_output_are_saved_and_undoable()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);

        settings.Spawns.Min = 1;
        Assert.True(edits.Run(world, "Place spawns", s => stages.Spawns(s)));
        Assert.Contains(GeneratorStage.Spawns, settings.Done);
        Assert.Empty(settings.RanEmpty);

        settings.Spawns.Min = 0;
        Assert.True(edits.Run(world, "Run spawns again", s => stages.Spawns(s)));
        Assert.Empty(settings.Done);
        Assert.Equal([GeneratorStage.Spawns], settings.RanEmpty);
        Assert.Empty(world.Spawns);

        Assert.NotNull(undo.Undo());
        Assert.Contains(GeneratorStage.Spawns, settings.Done);
        Assert.Empty(settings.RanEmpty);
        Assert.Single(world.Spawns);
        Assert.NotNull(undo.Redo());
        Assert.Empty(settings.Done);
        Assert.Equal([GeneratorStage.Spawns], settings.RanEmpty);
        Assert.Empty(world.Spawns);

        settings.Spawns.Min = 1;
        Assert.True(edits.Run(world, "Place spawns again", s => stages.Spawns(s)));
        Assert.Contains(GeneratorStage.Spawns, settings.Done);
        Assert.Empty(settings.RanEmpty);
    }

    [Fact]
    public void Take_down_makes_wilderness_and_spawns_remaining_again()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        Assert.True(edits.Run(world, "Wilderness", s => stages.Wilderness(s)));
        Assert.True(edits.Run(world, "Spawns", s => stages.Spawns(s)));
        Assert.Equal([GeneratorStage.Highways, GeneratorStage.Wilderness], settings.RanEmpty.Order());
        Assert.Contains(GeneratorStage.Spawns, settings.Done);
        Assert.Equal([GeneratorStage.Terrain], GeneratorPlan.Remaining(settings, _data.Mixer));

        Assert.True(edits.Run(world, "Features", s => stages.Features(s)));
        Assert.Equal([GeneratorStage.Highways], settings.RanEmpty);
        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.Wilderness, GeneratorStage.Spawns],
            GeneratorPlan.Remaining(settings, _data.Mixer));

        Assert.True(edits.Run(world, "Remove highways", s => stages.Remove(GeneratorStage.Highways, s)));
        Assert.Empty(settings.RanEmpty);
    }

    [Fact]
    public void A_stage_commits_when_the_undo_budget_drops_an_earlier_stage()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack(maxBytes: 1);
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        settings.Spawns.Min = 1;
        Assert.True(edits.Run(world, "Spawns", s => stages.Spawns(s)));
        Assert.Single(world.Spawns);
        Assert.Equal("Spawns", undo.UndoName);
        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Contains(GeneratorStage.Highways, settings.RanEmpty);
    }

    [Fact]
    public void A_town_plan_with_no_sites_counts_as_complete_until_terrain_changes()
    {
        var world = Forest();
        var settings = NewSettings();
        settings.Towns.Rows = [new TownRow { Count = 1, Township = "town" }];
        var stages = new GeneratorStages(world, settings, _data);
        var cells = TownCells.Build(world, _data.Biomes, _data.Prefabs, settings.TerrainPlan);
        var plan = stages.PlanTownSites(cells, settings.Towns, [], TestContext.Current.CancellationToken);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Plan towns", s => stages.ApplyTownPlan(s, plan.SitePlan, settings.Towns.Seed)));
        Assert.Empty(settings.Sites);
        Assert.Contains(GeneratorStage.TownSites, settings.RanEmpty);
        Assert.DoesNotContain(GeneratorStage.TownSites, GeneratorPlan.Remaining(settings, _data.Mixer));

        Assert.True(edits.Run(world, "Terrain", s => stages.Terrain(s)));
        Assert.Contains(GeneratorStage.TownSites, GeneratorPlan.Remaining(settings, _data.Mixer));
    }

    [Fact]
    public void Planned_towns_not_built_keep_town_sites_remaining()
    {
        var settings = NewSettings();
        settings.Towns.Rows = [new TownRow { Count = 1 }];
        settings.Done.Add(GeneratorStage.Terrain);
        settings.Done.Add(GeneratorStage.TownSites);
        settings.Sites.Add(new TownSite { Built = true });
        Assert.DoesNotContain(GeneratorStage.TownSites, GeneratorPlan.Remaining(settings, _data.Mixer));

        settings.Sites.Add(new TownSite());
        Assert.Contains(GeneratorStage.TownSites, GeneratorPlan.Remaining(settings, _data.Mixer));
    }

    [Fact]
    public void A_features_run_that_placed_nothing_is_remaining_again_after_new_terrain()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());

        Assert.True(edits.Run(world, "Features", s => stages.Features(s)));
        Assert.DoesNotContain(settings.PlacedFeatures, f => f.Drawn);
        Assert.Contains(GeneratorStage.Features, settings.Done);
        Assert.DoesNotContain(GeneratorStage.Features, GeneratorPlan.Remaining(settings, _data.Mixer));

        Assert.True(edits.Run(world, "Terrain", s => stages.Terrain(s)));
        Assert.DoesNotContain(GeneratorStage.Features, settings.Done);
    }

    [Fact]
    public async Task Cancelling_before_commit_rolls_back_only_the_current_stage()
    {
        var world = Forest();
        var settings = NewSettings();
        var stages = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        Assert.True(edits.Run(world, "Highways", s => stages.Highways(s)));
        settings.Spawns.Min = 1;

        Assert.False(await edits.RunInBackgroundAsync(world, "Spawns", s =>
        {
            stages.Spawns(s, cancel.Token);
            cancel.Cancel();
        }, cancel: cancel.Token));
        Assert.Empty(world.Spawns);
        Assert.Empty(settings.Done);
        Assert.Equal([GeneratorStage.Highways], settings.RanEmpty);
        Assert.Equal("Highways", undo.UndoName);
    }

    [Fact]
    public void Stages_run_in_order_whatever_order_they_are_asked_in()
    {
        var world = Forest();
        var settings = NewSettings();
        var reports = GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Features, GeneratorStage.Terrain],
            cancel: TestContext.Current.CancellationToken);

        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.Features], reports.Select(r => r.Stage));
        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.Features], settings.Done.Order());
        Assert.All(reports, r => Assert.False(string.IsNullOrWhiteSpace(r.Summary)));
    }

    [Fact]
    public void Terrain_raises_the_ground_and_keeps_its_plan_for_later_stages()
    {
        var world = Forest();
        var flat = world.Height.Data.ToArray();
        var settings = NewSettings();
        GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Terrain], cancel: TestContext.Current.CancellationToken);

        Assert.NotEqual(flat, world.Height.Data);
        int tiles = Size / TerrainStage.TileSize;
        Assert.Equal(tiles * tiles, settings.TerrainPlan!.Length);
        Assert.Contains(GeneratorStage.Terrain, settings.Done);
    }

    [Fact]
    public void Tile_types_painted_in_an_old_project_are_ignored_as_the_editor_ignores_them()
    {
        var plain = Forest();
        var none = NewSettings();
        GeneratorRunner.Run(plain, none, _data, [GeneratorStage.Terrain], cancel: TestContext.Current.CancellationToken);

        // Tile-type painting was removed (#115), but a project from before then can still hold painted tiles.
        var world = Forest();
        var old = NewSettings();
        int tiles = Size / TerrainStage.TileSize;
        old.PaintedTerrain = Enumerable.Repeat(TerrainType.Mountains, tiles * tiles).ToArray();
        GeneratorRunner.Run(world, old, _data, [GeneratorStage.Terrain], cancel: TestContext.Current.CancellationToken);

        Assert.Equal(none.TerrainPlan, old.TerrainPlan);
        Assert.Equal(plain.Height.Data, world.Height.Data);
    }

    [Fact]
    public void A_stage_that_has_run_or_one_before_it_is_refused()
    {
        var world = Forest();
        var settings = NewSettings();
        var cancel = TestContext.Current.CancellationToken;
        GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Terrain, GeneratorStage.TownSites], cancel: cancel);

        var again = Assert.Throws<EditRefusedException>(() =>
            GeneratorRunner.Run(world, settings, _data, [GeneratorStage.TownSites], cancel: cancel));
        Assert.Contains("towns", again.Message);
        Assert.Throws<EditRefusedException>(() => GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Terrain], cancel: cancel));

        // The next stage on carries on from there.
        var next = GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Features], cancel: cancel);
        Assert.Equal(GeneratorStage.Features, Assert.Single(next).Stage);
    }

    [Fact]
    public void Each_stage_reports_its_start_its_end_and_its_result()
    {
        var world = Forest();
        var seen = new List<(GeneratorStage Stage, double Done)>();
        var finished = new List<GeneratorStage>();
        var progress = new Recorder(seen);
        GeneratorRunner.Run(world, NewSettings(), _data, [GeneratorStage.Terrain, GeneratorStage.TownSites], progress,
            r => finished.Add(r.Stage), TestContext.Current.CancellationToken);

        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.TownSites], finished);
        foreach (var stage in finished)
        {
            var mine = seen.Where(p => p.Stage == stage).Select(p => p.Done).ToList();
            Assert.Equal(0, mine[0]);
            Assert.Equal(1, mine[^1]);
        }
        // Terrain's reports all come before the towns' first.
        Assert.True(seen.FindLastIndex(p => p.Stage == GeneratorStage.Terrain) < seen.FindIndex(p => p.Stage == GeneratorStage.TownSites));
    }

    [Fact]
    public void A_world_without_biomes_is_refused()
    {
        var world = Forest();
        world.Biomes = null;
        Assert.Throws<EditRefusedException>(() =>
            GeneratorRunner.Run(world, NewSettings(), _data, [GeneratorStage.Terrain], cancel: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Asking_for_no_stages_changes_nothing()
    {
        var world = Forest();
        var settings = NewSettings();
        Assert.Empty(GeneratorRunner.Run(world, settings, _data, [], cancel: TestContext.Current.CancellationToken));
        Assert.Empty(settings.Done);
        Assert.Null(settings.TerrainPlan);
    }

    /// <summary>Records reports as they come; a stage may report from several threads.</summary>
    private sealed class Recorder(List<(GeneratorStage, double)> seen) : IProgress<(GeneratorStage Stage, double Done)>
    {
        public void Report((GeneratorStage Stage, double Done) value)
        {
            lock (seen) seen.Add(value);
        }
    }

    // ---- the Bridge tool's bridges when a stage changes the ground ----

    private static readonly PrefabLibrary StageLibrary = PrefabLibrary.Of(
    [
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo("rwg_tile_downtown_cap", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null),
        new PrefabInfo("trader_rekt", "POIs", new Int3(60, 20, 60), -1, 0, 0, ["trader"], null),
    ]);
    private static readonly BridgeKit BridgeKitForStages = BridgeKit.From(StageLibrary)!;

    private static readonly BridgeLine StageBridge = new(false, 1000, 900, 12);

    /// <summary>
    /// Runs <paramref name="stage"/> as the app does with a tool bridge present: bridges down, the stage, bridges up, one
    /// edit. Checks the rebuilt record's ground is right (taking it down gives the world a bridge-less run gives) and that
    /// undo puts back the world and the list as they were.
    /// </summary>
    private void AssertStageKeepsToolBridges(Func<GeneratorStages, EditSession, StageChanges> stage, Action<World, GeneratorSettings>? setup = null)
    {
        var settings = NewSettings();
        var world = Forest();
        setup?.Invoke(world, settings);
        var plain = Forest();
        var plainSettings = NewSettings();
        setup?.Invoke(plain, plainSettings);
        var data = _data with { Prefabs = StageLibrary };
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(plain, "Stage", session => stage(new GeneratorStages(plain, plainSettings, data), session)));

        var bridges = new List<PlacedBridge>();
        AddBridge(world, bridges, edits);
        var heightBefore = world.Height.Data.ToArray();
        var roadsBefore = world.Roads!.Data.ToArray();
        var original = bridges[0];
        var originalCopy = original.Clone();

        var undo = new UndoStack();
        var generator = new GeneratorStages(world, settings, data, bridges);
        Assert.True(new EditRunner(undo).Run(world, "Stage", session =>
        {
            var changes = stage(generator, session);
            Assert.Equal(1, changes.BridgesRebuilt);
            Assert.Equal(0, changes.BridgesDropped);
        }));

        var rebuilt = Assert.Single(bridges);
        Assert.NotSame(original, rebuilt);
        Assert.Equal(StageBridge, rebuilt.Where);
        Assert.Equal(rebuilt.Pieces, world.Prefabs.Count);
        Assert.Equal(BridgeTool.AutoY(plain, StageBridge), rebuilt.Y);

        // Take the rebuilt bridge down: the ground is what the stage alone gives.
        var undoCheck = new EditSession("Down", world);
        var afterStageWithBridge = world.Height.Data.ToArray();
        BridgeTool.Remove(world, bridges, rebuilt, undoCheck);
        Assert.Equal(plain.Height.Data, world.Height.Data);
        Assert.Equal(plain.Roads!.Data, world.Roads!.Data);
        Assert.Empty(world.Prefabs);
        undoCheck.Rollback();
        Assert.Equal(afterStageWithBridge, world.Height.Data);

        // Undoing the stage gives back the world and the list as they were.
        undo.Undo();
        Assert.Equal(heightBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads!.Data);
        var back = Assert.Single(bridges);
        Assert.Equal((originalCopy.Where, originalCopy.Y), (back.Where, back.Y));
        Assert.Equal(originalCopy.Grounds, back.Grounds);
        Assert.Equal(back.Pieces, world.Prefabs.Count);
    }

    [Fact]
    public void Running_the_terrain_stage_takes_a_tool_bridge_down_for_good_and_undo_puts_it_back()
    {
        var world = Forest();
        var settings = NewSettings();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var bridges = new List<PlacedBridge>();
        AddBridge(world, bridges, edits);
        var original = bridges[0].Clone();
        var heightBefore = world.Height.Data.ToArray();
        var roadsBefore = world.Roads!.Data.ToArray();
        int piecesBefore = world.Prefabs.Count;
        var generator = new GeneratorStages(world, settings, _data with { Prefabs = StageLibrary }, bridges);
        StageRun<TerrainRunResult>? run = null;

        Assert.True(edits.Run(world, "Generate terrain", session => run = generator.Terrain(session, cancel: TestContext.Current.CancellationToken)));

        // A bridge fits the old shores, so new ground takes it down and does not build it again (#302).
        Assert.NotNull(run);
        Assert.Empty(bridges);
        Assert.Empty(world.Prefabs);
        Assert.Equal(1, run.Result.Built.Bridges);
        Assert.Equal(0, run.Changes.BridgesRebuilt);
        Assert.Equal(0, run.Changes.BridgesDropped);
        Assert.False(world.Roads.Data.AsSpan().ContainsAnyExcept((byte)0));

        Assert.Equal("Generate terrain", undo.Undo()?.Name);
        var back = Assert.Single(bridges);
        Assert.Equal((original.Where, original.Y), (back.Where, back.Y));
        Assert.Equal(original.Grounds, back.Grounds);
        Assert.Equal(piecesBefore, world.Prefabs.Count);
        Assert.Equal(heightBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);
    }

    [Fact]
    public void Running_the_features_stage_with_a_tool_bridge_takes_it_down_and_builds_it_again()
    {
        var cancel = TestContext.Current.CancellationToken;
        AssertStageKeepsToolBridges((stages, session) => stages.Features(session, cancel: cancel).Changes,
            (world, settings) => GeneratorRunner.Run(world, settings, _data, [GeneratorStage.Terrain], cancel: cancel));
    }

    [Theory]
    [InlineData(GeneratorStage.Terrain, 1, 1, 1, 1, 1, GeneratorStage.Terrain)]
    [InlineData(GeneratorStage.TownSites, 1, 1, 1, 1, 1, GeneratorStage.Terrain)]
    [InlineData(GeneratorStage.Features, 0, 1, 1, 1, 1, GeneratorStage.Features)]
    [InlineData(GeneratorStage.Highways, 0, 0, 1, 1, 1, GeneratorStage.Highways)]
    [InlineData(GeneratorStage.Wilderness, 0, 0, 0, 1, 1, GeneratorStage.Wilderness)]
    [InlineData(GeneratorStage.Spawns, 0, 0, 0, 0, 1, GeneratorStage.Spawns)]
    public async Task Rerunning_a_stage_takes_down_its_dependents_and_restores_tool_bridges(
        GeneratorStage stage, int towns, int features, int roads, int pois, int spawns, GeneratorStage lastDone)
    {
        var (world, settings, bridges, generator) = WithCompletedStages();
        var bridge = Assert.Single(bridges);
        var cancel = TestContext.Current.CancellationToken;
        var undo = new UndoStack();
        StageChanges? changes = null;
        int added = -1;
        IReadOnlyList<string>? notes = null;
        void Read<T>(StageRun<T> run) => (changes, added, notes) = (run.Changes, run.Added, run.Notes);

        Assert.True(await new EditRunner(undo).RunInBackgroundAsync(world, stage.ToString(), session =>
        {
            switch (stage)
            {
                case GeneratorStage.Terrain: Read(generator.Terrain(session, cancel: cancel)); break;
                case GeneratorStage.TownSites: Read(generator.ReplanTowns(session)); break;
                case GeneratorStage.Features: Read(generator.Features(session, cancel: cancel)); break;
                case GeneratorStage.Highways: Read(generator.Highways(session, cancel: cancel)); break;
                case GeneratorStage.Wilderness: Read(generator.Wilderness(session, cancel: cancel)); break;
                case GeneratorStage.Spawns: Read(generator.Spawns(session)); break;
            }
        }, cancel: cancel));

        // New ground takes the tool bridge down for good (#302); the other stages build it again, and Spawns leaves it.
        int rebuilt = stage is GeneratorStage.Spawns or GeneratorStage.Terrain ? 0 : 1;
        Assert.Equal(new StageChanges(towns, features, roads, pois, spawns, BridgesRebuilt: rebuilt), changes);
        // This fixture has only one town, so a fresh highways run lays no roads.
        var expectedDone = GeneratorRunner.Order.Where(s => s <= lastDone
            && (stage != GeneratorStage.Highways || s != GeneratorStage.Highways));
        Assert.Equal(expectedDone, settings.Done.Order());
        if (stage == GeneratorStage.Highways) Assert.Contains(stage, settings.RanEmpty);
        if (stage == GeneratorStage.Terrain) Assert.Empty(bridges);
        else
        {
            var after = Assert.Single(bridges);
            Assert.Equal(bridge.Where, after.Where);
            if (rebuilt == 0) Assert.Same(bridge, after);
            else Assert.NotSame(bridge, after);
            Assert.All(after.Prefabs, p => Assert.Contains(world.Prefabs, p.Matches));
        }
        Assert.Equal(pois == 0 ? 1 : 0, settings.PlacedWilderness.Count(p => p.Drawn));
        Assert.Equal(roads == 1 ? 0 : 1, settings.PlacedRoads.Count);
        Assert.DoesNotContain(world.Spawns, p => p.X == -700);
        // New ground also takes down the spawn point placed by hand (#302); the other stages keep it.
        if (stage == GeneratorStage.Terrain) Assert.Empty(world.Spawns);
        else Assert.Contains(world.Spawns, p => p.X == 0 && p.Z == 0);
        if (stage == GeneratorStage.Spawns)
        {
            Assert.Equal(2, added);
            Assert.Equal(added, settings.PlacedSpawns.Count);
        }
        if (stage == GeneratorStage.Wilderness) Assert.Contains("The game folder has no wilderness prefabs.", notes!);
    }

    [Fact]
    public void Building_planned_towns_takes_out_features_in_their_way_and_preserves_unrelated_features()
    {
        var (world, settings, bridges, _) = WithCompletedStages();
        var mixer = RwgMixer.Parse(XDocument.Parse("""
             <rwgmixer>
               <township name="town"><property name="spawn_gateway" value="false"/></township>
               <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
             </rwgmixer>
             """), Size);
        var generator = new GeneratorStages(world, settings, _data with { Mixer = mixer, Prefabs = StageLibrary }, bridges);
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[4, 2]], Exact = true });
        var kept = settings.PlacedFeatures.Single();
        var inTheWay = kept.Clone();
        inTheWay.Cells = [[4, 2]];
        settings.PlacedFeatures.Add(inTheWay);
        var undo = new UndoStack();
        StageRun<TownBuildResult>? run = null;
        Assert.True(new EditRunner(undo).Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.NotNull(run);
        Assert.Equal(new StageChanges(Features: 1, Highways: 1, Wilderness: 1, Spawns: 1, BridgesRebuilt: 1), run.Changes);
        Assert.Equal(1, run.Added);
        Assert.True(settings.Sites[1].Built);
        Assert.Equal(1, run.Result.FeaturesInTheWay);
        Assert.Same(kept, Assert.Single(settings.PlacedFeatures));
        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.TownSites, GeneratorStage.Features], settings.Done.Order());
        Assert.All(Assert.Single(bridges).Prefabs, p => Assert.Contains(world.Prefabs, p.Matches));
        Assert.NotNull(undo.Undo());
        Assert.False(settings.Sites[1].Built);
        Assert.Equal(2, settings.PlacedFeatures.Count);
        Assert.Equal(GeneratorRunner.Order, settings.Done.Order());
    }

    /// <summary>
    /// A flat 35 m world with a drawn pit 20 m deep across cell (4, 2), and stages that build towns with the
    /// township's outskirts (none when <paramref name="outskirts"/> is false).
    /// </summary>
    private (World World, GeneratorSettings Settings, GeneratorStages Generator, Feature Pit, EditRunner Edits, UndoStack Undo)
        WithPit(float x, float z, bool outskirts = false)
    {
        // A pit stamp: 15 m ground with full alpha inside 80 % of its radius, fading out to its edge.
        var pitDir = Directory.CreateDirectory(Path.Combine(_dir, "pit")).FullName;
        const int s = 128;
        var bytes = new byte[s * s * 6];
        for (int y = 0; y < s; y++)
            for (int px = 0; px < s; px++)
            {
                float d = MathF.Sqrt(MathF.Pow(px - s / 2f, 2) + MathF.Pow(y - s / 2f, 2)) / (s / 2f);
                int o = (px + y * s) * 6;
                BitConverter.TryWriteBytes(bytes.AsSpan(o), (ushort)(15 / 255f * 65535));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(Math.Clamp((1 - d) / 0.2f, 0, 1) * 65535));
            }
        File.WriteAllBytes(Path.Combine(pitDir, "pit_01.raw"), bytes);
        var mixer = RwgMixer.Parse(XDocument.Parse($"""
             <rwgmixer>
               <township name="town">
                 <property name="spawn_gateway" value="false"/>
                 {(outskirts ? """<property name="outskirt_district" value="rural, 1"/>""" : "")}
               </township>
               <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
               <district name="rural"><property name="spawn_weight" value="0"/><property name="required_township" value="town"/></district>
             </rwgmixer>
             """), Size);
        var data = _data with { Stamps = StampLibrary.Load(pitDir), Mixer = mixer, Prefabs = StageLibrary };

        var world = Forest();
        var settings = NewSettings();
        int tiles = Size / TerrainStage.TileSize;
        settings.TerrainPlan = Enumerable.Repeat(TerrainType.Plains, tiles * tiles).ToArray();
        int cx = (int)x / TownSiteStage.Cell, cz = (int)z / TownSiteStage.Cell;
        var pit = new Feature { Kind = FeatureKind.Crater, Stamp = "pit_01", ByHand = true, X = x, Z = z, Size = 200, Cells = [[cx, cz]] };
        settings.PlacedFeatures.Add(pit);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Draw feature", session =>
            FeatureStage.Run(world, settings.Features, settings.PlacedFeatures, data.Stamps, mixer, data.Prefabs,
                settings.Sites, settings.TerrainPlan, 35, session, cancel: TestContext.Current.CancellationToken)));
        Assert.True(pit.Drawn);
        Assert.Same(pit, Assert.Single(settings.PlacedFeatures));
        Assert.InRange(World.HeightToMetres(world.Height[(int)x, (int)z]), 14, 16);
        return (world, settings, new GeneratorStages(world, settings, data), pit, edits, undo);
    }

    [Fact]
    public void A_town_built_over_a_drawn_crater_stands_at_the_ground_around_it_and_undo_brings_the_crater_back()
    {
        // Cell (4, 2) is 600 to 750 m east and 300 to 450 m north; its middle is in the pit's floor.
        var (world, settings, generator, pit, edits, undo) = WithPit(675, 375);
        var carved = world.Height.Data.ToArray();
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[4, 2]], Exact = true });
        StageRun<TownBuildResult>? run = null;

        Assert.True(edits.Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.NotNull(run);
        Assert.Equal(1, run.Result.FeaturesInTheWay);
        Assert.Equal(1, run.Changes.Features);
        Assert.Empty(settings.PlacedFeatures);
        Assert.True(settings.Sites[0].Built);
        // The ground round the site is still 35 m: the town is planned there (RWG's ground is the average plus 3).
        var town = Assert.Single(run.Result.Towns);
        Assert.Equal(38, town.Plan.Ground);
        Assert.Equal(35, World.HeightToMetres(world.Height[500, 375]), 0.5f);
        Assert.InRange(World.HeightToMetres(world.Height[675, 375]), 34, 39);

        Assert.NotNull(undo.Undo());
        var back = Assert.Single(settings.PlacedFeatures);
        Assert.True(back.Drawn);
        Assert.Equal((pit.X, pit.Z, pit.Stamp), (back.X, back.Z, back.Stamp));
        Assert.False(settings.Sites[0].Built);
        Assert.Equal(carved, world.Height.Data);
    }

    [Fact]
    public void Building_towns_takes_out_a_feature_under_outskirts_that_planning_adds()
    {
        // The pit is in cell (5, 2) only, which the saved site doesn't hold; its outskirts take every cell round it.
        var (world, settings, generator, _, edits, _) = WithPit(825, 375, outskirts: true);
        var site = new TownSite { Township = "town", Cells = [[4, 2]] };
        settings.Sites.Add(site);
        StageRun<TownBuildResult>? run = null;

        Assert.True(edits.Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.NotNull(run);
        Assert.Contains(site.Reserve, c => c[0] == 5 && c[1] == 2);
        Assert.Equal(1, run.Result.FeaturesInTheWay);
        Assert.Equal(1, run.Changes.Features);
        Assert.Empty(settings.PlacedFeatures);
        Assert.Equal(38, Assert.Single(run.Result.Towns).Plan.Ground);
    }

    /// <summary>Takes the pit out as new terrain does, so that it waits for the next features run (#953).</summary>
    private static void LeaveWaiting(World world, GeneratorSettings settings, GeneratorStages generator, EditRunner edits)
    {
        settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];
        Assert.True(edits.Run(world, "Terrain", session =>
            generator.Terrain(session, new TerrainOptions { Seed = 1 }, cancel: TestContext.Current.CancellationToken)));
        Assert.All(settings.PlacedFeatures, f => Assert.False(f.Drawn));
        Assert.NotEmpty(settings.PlacedFeatures);
        // Even, dry land again: the town must find a site on it.
        world.Height.Data.AsSpan().Fill(World.MetresToHeight(35));
        if (world.Water is { } water) water.Data.AsSpan().Clear();
        settings.TerrainPlan = [.. settings.TerrainPlan!.Select(_ => TerrainType.Plains)];
    }

    private static void GenerateFeatures(World world, GeneratorStages generator, EditRunner edits) =>
        Assert.True(edits.Run(world, "Features", session => generator.Features(session, cancel: TestContext.Current.CancellationToken)));

    [Fact]
    public void A_crater_that_waits_does_not_come_back_through_a_town_built_there_since()
    {
        var (world, settings, generator, pit, edits, undo) = WithPit(675, 375);
        LeaveWaiting(world, settings, generator, edits);
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[4, 2]], Exact = true });
        var before = world.Height.Data.ToArray();
        StageRun<TownBuildResult>? run = null;

        Assert.True(edits.Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.True(settings.Sites[0].Built);
        var town = world.Height.Data.ToArray();
        GenerateFeatures(world, generator, edits);
        Assert.Equal(town, world.Height.Data);
        Assert.Empty(settings.PlacedFeatures);
        Assert.Equal(1, run!.Result.FeaturesInTheWay);
        // It was not on the map, so nothing came off it.
        Assert.Equal(0, run.Changes.Features);
        Assert.NotNull(undo.Undo());

        Assert.NotNull(undo.Undo());
        var back = Assert.Single(settings.PlacedFeatures);
        Assert.False(back.Drawn);
        Assert.Equal((pit.X, pit.Z, pit.Stamp), (back.X, back.Z, back.Stamp));
        Assert.Equal(before, world.Height.Data);
        Assert.NotNull(undo.Redo());
        Assert.Empty(settings.PlacedFeatures);
        Assert.Equal(town, world.Height.Data);
    }

    [Fact]
    public void A_waiting_long_river_goes_as_a_whole_when_planned_outskirts_take_one_of_its_cells()
    {
        // The river's first stamp is in cell (5, 2), which only the planned outskirts hold; its second is far from the town.
        var (world, settings, generator, pit, edits, undo) = WithPit(825, 375, outskirts: true);
        pit.Chain = 1;
        var further = pit.Clone();
        (further.X, further.Z, further.Cells) = (225, 825, [[1, 5]]);
        settings.PlacedFeatures.Add(further);
        // Each is drawn as the same pit, and only the terrain run after this takes them out.
        LeaveWaiting(world, settings, generator, edits);
        Assert.Equal(2, settings.PlacedFeatures.Count);
        var site = new TownSite { Township = "town", Cells = [[4, 2]] };
        settings.Sites.Add(site);
        StageRun<TownBuildResult>? run = null;

        Assert.True(edits.Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.Contains(site.Reserve, c => c[0] == 5 && c[1] == 2);
        Assert.Equal(1, run!.Result.FeaturesInTheWay);
        Assert.Empty(settings.PlacedFeatures);
        Assert.NotNull(undo.Undo());
        Assert.Equal(2, settings.PlacedFeatures.Count);
    }

    [Fact]
    public void A_waiting_crater_away_from_a_new_town_stays_and_comes_back()
    {
        var (world, settings, generator, _, edits, _) = WithPit(225, 825);
        LeaveWaiting(world, settings, generator, edits);
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[4, 2]], Exact = true });
        StageRun<TownBuildResult>? run = null;

        Assert.True(edits.Run(world, "Build towns", session => run = generator.Towns(session)));

        Assert.Equal(0, run!.Result.FeaturesInTheWay);
        Assert.False(Assert.Single(settings.PlacedFeatures).Drawn);
        GenerateFeatures(world, generator, edits);
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.InRange(World.HeightToMetres(world.Height[225, 825]), 14, 16);
    }

    [Theory]
    [InlineData(GeneratorStage.Features, 1, 0, 0, 0)]
    [InlineData(GeneratorStage.Highways, 0, 1, 1, 1)]
    [InlineData(GeneratorStage.Wilderness, 0, 0, 1, 1)]
    [InlineData(GeneratorStage.Spawns, 0, 0, 0, 1)]
    public void Remove_takes_down_only_the_stages_the_panel_removed(
        GeneratorStage stage, int features, int roads, int pois, int spawns)
    {
        var (world, settings, bridges, generator) = WithCompletedStages();
        var bridge = Assert.Single(bridges);
        StageChanges? changes = null;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Remove", session => changes = generator.Remove(stage, session)));

        Assert.Equal(new StageChanges(Features: features, Highways: roads, Wilderness: pois, Spawns: spawns), changes);
        var expectedDone = GeneratorRunner.Order.Where(s => stage == GeneratorStage.Features ? s != stage : s < stage);
        Assert.Equal(expectedDone, settings.Done.Order());
        Assert.Same(bridge, Assert.Single(bridges));
        Assert.Equal(roads == 1 ? 0 : 1, settings.PlacedRoads.Count);
        Assert.Equal(features == 1 ? 0 : 1, settings.PlacedFeatures.Count);
        Assert.Equal(spawns == 1 ? 0 : 1, settings.PlacedSpawns.Count);
        Assert.Equal(pois == 0 ? 9 : roads == 0 ? 7 : 0, world.Roads![600, 600]);
        if (stage == GeneratorStage.Wilderness) Assert.Empty(settings.PlacedWilderness);
        if (stage == GeneratorStage.Highways) Assert.False(Assert.Single(settings.PlacedWilderness).Drawn);
    }

    [Fact]
    public async Task Undo_and_redo_of_a_terrain_rerun_restore_the_world_plan_seeds_and_generator_lists()
    {
        var (world, settings, bridges, generator) = WithCompletedStages();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var originalHeight = world.Height.Data.ToArray();
        var originalRoads = world.Roads!.Data.ToArray();
        var originalPrefabs = world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)).ToArray();
        int oldSeed = settings.Terrain.Seed;
        var oldPlan = settings.TerrainPlan!.ToArray();
        var cancel = TestContext.Current.CancellationToken;

        Assert.True(await edits.RunInBackgroundAsync(world, "Re-roll terrain", session => generator.Terrain(session, cancel: cancel),
            session =>
            {
                GeneratorEditState.Touch(session, settings);
                settings.Terrain.Seed = oldSeed + 1;
            }, cancel));

        var newPlan = settings.TerrainPlan!.ToArray();
        var newHeight = world.Height.Data.ToArray();
        Assert.Empty(settings.Sites);
        Assert.Empty(settings.PlacedFeatures);
        Assert.Empty(settings.PlacedRoads);
        Assert.False(Assert.Single(settings.PlacedWilderness).Drawn);
        Assert.Empty(settings.PlacedSpawns);
        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Equal(originalHeight, world.Height.Data);
        Assert.Equal(originalRoads, world.Roads.Data);
        Assert.Equal(originalPrefabs, world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        Assert.Equal(oldSeed, settings.Terrain.Seed);
        Assert.Equal(oldPlan, settings.TerrainPlan);
        Assert.Equal(GeneratorRunner.Order, settings.Done.Order());
        Assert.True(Assert.Single(settings.Sites).Built);
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.Single(settings.PlacedRoads);
        Assert.True(Assert.Single(settings.PlacedWilderness).Drawn);
        Assert.Contains(world.Spawns, Assert.Single(settings.PlacedSpawns).Matches);
        Assert.Equal(StageBridge, Assert.Single(bridges).Where);

        Assert.NotNull(undo.Redo());
        Assert.Equal(newHeight, world.Height.Data);
        Assert.Equal(oldSeed + 1, settings.Terrain.Seed);
        Assert.Equal(newPlan, settings.TerrainPlan);
        Assert.Equal([GeneratorStage.Terrain], settings.Done);
        Assert.Empty(settings.Sites);
        Assert.Empty(settings.PlacedSpawns);
    }

    [Fact]
    public void Planning_towns_records_one_edit_and_undo_restores_the_sites_and_seed()
    {
        var world = Forest();
        var settings = NewSettings();
        var generator = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var sites = settings.Sites;
        sites.Add(new TownSite { Township = "town", Seed = 10, Cells = [[2, 2]] });
        var plan = new TownSiteResult([new TownSite { Township = "town", Seed = 20, Cells = [[4, 4]] }], []);
        int oldSeed = settings.Towns.Seed;
        int newSeed = oldSeed + 1;
        var height = world.Height.Data.ToArray();

        Assert.True(edits.Run(world, "Plan towns", session => generator.ApplyTownPlan(session, plan, newSeed)));
        Assert.Equal("Plan towns", undo.UndoName);
        Assert.Same(sites, settings.Sites);
        Assert.Equal((4, 4), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal(newSeed, settings.Towns.Seed);
        Assert.Equal(height, world.Height.Data);

        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Equal((2, 2), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal(oldSeed, settings.Towns.Seed);

        Assert.NotNull(undo.Redo());
        Assert.Equal((4, 4), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal(newSeed, settings.Towns.Seed);
        Assert.Equal(height, world.Height.Data);
    }

    [Fact]
    public void Clearing_the_town_plan_is_one_undo_step_that_keeps_built_sites()
    {
        var world = Forest();
        var settings = NewSettings();
        var generator = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var built = new TownSite { Township = "town", Seed = 10, Cells = [[2, 2]] };
        var plan = new TownSiteResult([built, new TownSite { Township = "town", Seed = 20, Cells = [[4, 4]] }], []);
        Assert.True(edits.Run(world, "Plan towns", session => generator.ApplyTownPlan(session, plan, settings.Towns.Seed)));
        Assert.Equal(2, settings.Sites.Count);
        built.Built = true;

        Assert.True(edits.Run(world, "Clear town plan", generator.ClearTownPlan));
        Assert.Equal("Clear town plan", undo.UndoName);
        Assert.Equal((2, 2), Assert.Single(Assert.Single(settings.Sites).Core));

        Assert.Equal("Clear town plan", undo.Undo()?.Name);
        Assert.Equal(2, settings.Sites.Count);
        Assert.Contains(settings.Sites, s => s.Core.Contains((4, 4)));

        Assert.Equal("Clear town plan", undo.Redo()?.Name);
        Assert.Equal((2, 2), Assert.Single(Assert.Single(settings.Sites).Core));
    }

    [Fact]
    public void Undoing_and_redoing_around_a_cleared_town_plan_loses_nothing()
    {
        var world = Forest();
        var settings = NewSettings();
        var generator = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var plan = new TownSiteResult([new TownSite { Township = "town", Seed = 20, Cells = [[4, 4]] }], []);
        Assert.True(edits.Run(world, "Plan towns", session => generator.ApplyTownPlan(session, plan, settings.Towns.Seed)));
        Assert.True(edits.Run(world, "Clear town plan", generator.ClearTownPlan));
        Assert.Empty(settings.Sites);

        Assert.Equal("Clear town plan", undo.Undo()?.Name);
        Assert.Equal((4, 4), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal("Plan towns", undo.Undo()?.Name);
        Assert.Empty(settings.Sites);
        Assert.Equal("Plan towns", undo.Redo()?.Name);
        Assert.Equal((4, 4), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal("Clear town plan", undo.Redo()?.Name);
        Assert.Empty(settings.Sites);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Undo_and_redo_restore_each_town_plan_with_its_terrain(bool buildWorld)
    {
        var world = Forest();
        var settings = NewSettings();
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[2, 2]] });
        var generator = new GeneratorStages(world, settings, _data);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var originalHeight = world.Height.Data.ToArray();
        var cancel = TestContext.Current.CancellationToken;
        string terrainEdit = buildWorld ? "Build World" : "Generate terrain";
        Assert.True(edits.Run(world, terrainEdit, session => generator.Terrain(session, buildingWorld: buildWorld, cancel: cancel)));
        Assert.Empty(settings.Sites);
        var newHeight = world.Height.Data.ToArray();
        Assert.False(originalHeight.AsSpan().SequenceEqual(newHeight));

        var plan = new TownSiteResult([new TownSite { Township = "town", Cells = [[4, 4]] }], []);
        Assert.True(edits.Run(world, "Plan towns", session => generator.ApplyTownPlan(session, plan, settings.Towns.Seed)));

        Assert.Equal("Plan towns", undo.Undo()?.Name);
        Assert.Empty(settings.Sites);
        Assert.Equal(newHeight, world.Height.Data);
        Assert.Equal(terrainEdit, undo.Undo()?.Name);
        Assert.Equal((2, 2), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal(originalHeight, world.Height.Data);

        Assert.Equal(terrainEdit, undo.Redo()?.Name);
        Assert.Empty(settings.Sites);
        Assert.Equal(newHeight, world.Height.Data);
        Assert.Equal("Plan towns", undo.Redo()?.Name);
        Assert.Equal((4, 4), Assert.Single(Assert.Single(settings.Sites).Core));
        Assert.Equal(newHeight, world.Height.Data);
    }

    [Fact]
    public void An_area_terrain_run_drops_the_towns_in_the_area_and_its_blend_band_and_undo_puts_them_back()
    {
        var (world, settings, _, generator) = WithCompletedStages();
        settings.Terrain.Weights = new TerrainWeights(1, 0, 0);
        var inBand = Assert.Single(settings.Sites);
        var area = new GridRect(0, 1, 1, 2);
        Assert.InRange(inBand.Bounds.X0 - area.Scale(TerrainStage.TileSize).X1, 1, TerrainStage.Feather - 1);
        // A built town and a planned one in the area, and a built and a planned town far from it.
        var inArea = new TownSite { Township = "city", Built = true, Cells = [[0, 2]] };
        var planned = new TownSite { Township = "countrytown", Cells = [[1, 3]] };
        var farBuilt = new TownSite { Township = "town", Built = true, Cells = [[7, 7]] };
        var farPlanned = new TownSite { Township = "town", Cells = [[11, 4]] };
        settings.Sites.AddRange([inArea, planned, farBuilt, farPlanned]);
        var before = Sites(settings);
        Assert.Contains(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        var undo = new UndoStack();
        StageRun<TerrainRunResult>? run = null;

        Assert.True(new EditRunner(undo).Run(world, "Generate area", session =>
            run = generator.Terrain(session, area: area, cancel: TestContext.Current.CancellationToken)));

        Assert.Equal([farBuilt, farPlanned], settings.Sites);
        Assert.True(farBuilt.Built);
        Assert.DoesNotContain(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        Assert.NotNull(run);
        Assert.Equal(2, run.Changes.Towns);
        Assert.Equal(1, run.Result.SitesCleared);
        Assert.Equal(0, run.Result.SitesUnusable);
        Assert.Contains(GeneratorStage.TownSites, settings.Done);
        var after = Sites(settings);

        Assert.Equal("Generate area", undo.Undo()?.Name);
        Assert.Equal(before, Sites(settings));
        Assert.Contains(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        Assert.Equal("Generate area", undo.Redo()?.Name);
        Assert.Equal(after, Sites(settings));
        Assert.DoesNotContain(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");

        static List<(string, bool, int, int)> Sites(GeneratorSettings settings) =>
            [.. settings.Sites.Select(s => (s.Township, s.Built, s.Cells[0][0], s.Cells[0][1]))];
    }

    [Fact]
    public void An_area_terrain_run_that_takes_down_the_last_built_town_clears_the_town_sites_mark()
    {
        var (world, settings, _, generator) = WithCompletedStages();
        settings.Terrain.Weights = new TerrainWeights(1, 0, 0);
        StageRun<TerrainRunResult>? run = null;

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Generate area", session =>
            run = generator.Terrain(session, area: new GridRect(0, 1, 1, 2), cancel: TestContext.Current.CancellationToken)));

        Assert.NotNull(run);
        Assert.Empty(settings.Sites);
        Assert.DoesNotContain(GeneratorStage.TownSites, settings.Done);
    }

    [Fact]
    public void The_sites_under_an_area_run_are_the_built_and_planned_ones_that_overlap_its_region()
    {
        // The region is 128 to 640 m on both axes; one cell is 150 m.
        var region = TerrainStage.RunRegion(new GridRect(1, 1, 2, 2), Size);
        var corner = new TownSite { Built = true, Cells = [[0, 0]] };
        var edge = new TownSite { Cells = [[4, 4]] };
        var outside = new TownSite { Built = true, Cells = [[5, 5]] };
        var reaching = new TownSite { Cells = [[5, 5]], Reserve = [[4, 4]] };

        Assert.Equal([corner, edge, reaching], TownSiteStage.UnderNewGround([corner, edge, outside, reaching], region));
    }

    [Fact]
    public void An_area_terrain_run_takes_out_a_drawn_feature_in_the_blend_band()
    {
        var world = Forest();
        var settings = NewSettings();
        var generator = new GeneratorStages(world, settings, _data);
        var edits = new EditRunner(new UndoStack());
        var feature = new Feature { Kind = FeatureKind.Crater, Stamp = "plains_01", ByHand = true, X = 585, Z = 375, Size = 60, Cells = [[3, 2]] };
        settings.PlacedFeatures.Add(feature);
        var area = new GridRect(1, 1, 2, 2);
        Assert.InRange(feature.Reach(world.Size).X0 - area.Scale(TerrainStage.TileSize).X1, 1, TerrainStage.Feather - 1);
        var cancel = TestContext.Current.CancellationToken;
        Assert.True(edits.Run(world, "Draw feature", session =>
            FeatureStage.Run(world, settings.Features, settings.PlacedFeatures, _data.Stamps, _data.Mixer, _data.Prefabs,
                settings.Sites, null, 35, session, cancel: cancel)));
        Assert.True(feature.Drawn);
        StageRun<TerrainRunResult>? run = null;

        Assert.True(edits.Run(world, "Generate area", session =>
            run = generator.Terrain(session, area: area, cancel: cancel)));

        Assert.False(feature.Drawn);
        Assert.Same(feature, Assert.Single(settings.PlacedFeatures));
        Assert.NotNull(run);
        Assert.Equal(1, run.Changes.Features);
    }

    [Fact]
    public void An_area_terrain_run_preserves_towns_and_features_beyond_the_blend_band_and_keeps_outside_plan_tiles()
    {
        var (world, settings, _, generator) = WithCompletedStages();
        settings.TerrainPlan![0] = TerrainType.Mountains;
        settings.Terrain.Weights = new TerrainWeights(1, 0, 0);
        var outsideTown = new TownSite { Township = "town", Built = true, Cells = [[7, 7]] };
        settings.Sites.Add(outsideTown);
        var outsideFeature = settings.PlacedFeatures.Single().Clone();
        outsideFeature.X = outsideFeature.Z = 1125;
        outsideFeature.Cells = [[7, 7]];
        settings.PlacedFeatures.Add(outsideFeature);
        StageRun<TerrainRunResult>? run = null;
        var cancel = TestContext.Current.CancellationToken;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Generate area", session =>
            run = generator.Terrain(session, area: new GridRect(1, 1, 2, 2), cancel: cancel)));

        Assert.NotNull(run);
        Assert.Equal(new StageChanges(1, 1, 1, 1, 1, BridgesRebuilt: 1), run.Changes);
        Assert.True(outsideTown.Built);
        Assert.Contains(outsideTown, settings.Sites);
        Assert.True(outsideFeature.Drawn);
        Assert.Same(outsideFeature, Assert.Single(settings.PlacedFeatures));
        Assert.Equal(TerrainType.Mountains, settings.TerrainPlan[0]);
        Assert.Equal([GeneratorStage.Terrain, GeneratorStage.TownSites, GeneratorStage.Features], settings.Done.Order());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_ground_takes_down_everything_built_and_undo_puts_it_back(bool buildWorld)
    {
        var (world, _, bridges, generator) = WithCompletedStages();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var cancel = TestContext.Current.CancellationToken;
        // A town from the Town tool or from RWG has no saved site, and a POI, a road and a spawn point placed by hand.
        Assert.True(edits.Run(world, "Place by hand", session =>
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            session.TouchList(world.Spawns, p => p.Clone(), new GridRect(0, 0, Size, Size));
            session.Touch(world.Roads!, new GridRect(1500, 1500, 1510, 1501));
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(400, 35, -600) });
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(550, 35, -600) });
            world.Prefabs.Add(new PrefabInstance { Name = "unknown_poi", Position = new Int3(-300, 35, 600) });
            world.Roads!.Row(1500)[1500..1510].Fill(1);
            world.Spawns.Add(new SpawnPoint { X = 500, Y = 35, Z = 500 });
        }));
        var prefabsBefore = world.Prefabs.Select(p => (p.Name, p.Position)).ToArray();
        var roadsBefore = world.Roads!.Data.ToArray();
        int spawnsBefore = world.Spawns.Count;
        Assert.True(TerrainStage.HasBuilt(world, StageLibrary, TerrainStage.RunRegion(null, Size)));
        StageRun<TerrainRunResult>? run = null;

        string name = buildWorld ? "Build World" : "Generate terrain";
        Assert.True(edits.Run(world, name, session => run = generator.Terrain(session, buildingWorld: buildWorld, cancel: cancel)));

        Assert.NotNull(run);
        // Nothing built is left, the tool bridge included.
        Assert.Empty(world.Prefabs);
        Assert.Empty(bridges);
        Assert.Empty(world.Spawns);
        Assert.False(world.Roads.Data.AsSpan().ContainsAnyExcept((byte)0));
        Assert.Equal(new BuiltTakenDown(4, 2, true, 1), run.Result.Built);
        Assert.Equal(1, run.Changes.Towns);
        Assert.Equal(0, run.Changes.BridgesRebuilt);

        Assert.Equal(name, undo.Undo()?.Name);
        Assert.Equal(prefabsBefore, world.Prefabs.Select(p => (p.Name, p.Position)));
        Assert.Equal(roadsBefore, world.Roads.Data);
        Assert.Equal(spawnsBefore, world.Spawns.Count);
        Assert.Single(bridges);
    }

    [Fact]
    public void An_area_terrain_run_takes_down_only_what_is_built_in_or_near_the_area()
    {
        var world = Forest();
        var settings = NewSettings();
        int tiles = Size / TerrainStage.TileSize;
        settings.TerrainPlan = Enumerable.Repeat(TerrainType.Plains, tiles * tiles).ToArray();
        settings.Done.Add(GeneratorStage.Terrain);
        var bridges = new List<PlacedBridge>();
        var generator = new GeneratorStages(world, settings, _data with { Prefabs = StageLibrary }, bridges);
        var edits = new EditRunner(new UndoStack());
        var area = new GridRect(1, 1, 2, 2);
        var region = TerrainStage.RunRegion(area, Size);
        Assert.Equal(new GridRect(256 - TerrainStage.Feather, 256 - TerrainStage.Feather, 512 + TerrainStage.Feather, 512 + TerrainStage.Feather), region);
        Assert.False(TerrainStage.HasBuilt(world, StageLibrary, region));

        Assert.True(edits.Run(world, "Place by hand", session =>
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            session.TouchList(world.Spawns, p => p.Clone(), new GridRect(0, 0, Size, Size));
            session.Touch(world.Roads!, new GridRect(0, 0, Size, Size));
            // In the blend band (the tile's west edge is 10 m inside it), and one tile clear of it.
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(world.GridToWorld(region.X1 - 10), 35, world.GridToWorld(300)) });
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(world.GridToWorld(region.X1 + 1), 35, world.GridToWorld(300)) });
            world.Spawns.Add(new SpawnPoint { X = world.GridToWorld(300), Y = 35, Z = world.GridToWorld(300) });
            world.Spawns.Add(new SpawnPoint { X = world.GridToWorld(1500), Y = 35, Z = world.GridToWorld(1500) });
            world.Roads![300, 300] = 1;
            world.Roads[1500, 1500] = 1;
        }));
        Assert.True(TerrainStage.HasBuilt(world, StageLibrary, region));
        var near = new BridgeLine(false, 400, 300, 4);
        Assert.True(edits.Run(world, "Bridge", session =>
            BridgeTool.Add(world, BridgeKitForStages, bridges, near, BridgeTool.AutoY(world, near), session)));
        AddBridge(world, bridges, edits);
        Assert.True(BridgeTool.Near(bridges[0], region, Size));
        Assert.False(BridgeTool.Near(bridges[1], region, Size));
        StageRun<TerrainRunResult>? run = null;

        Assert.True(edits.Run(world, "Generate area", session =>
            run = generator.Terrain(session, area: area, cancel: TestContext.Current.CancellationToken)));

        Assert.NotNull(run);
        Assert.Equal(new BuiltTakenDown(1, 1, true, 1), run.Result.Built);
        Assert.Equal(1, run.Changes.BridgesRebuilt);
        var far = Assert.Single(bridges);
        Assert.Equal(StageBridge, far.Where);
        Assert.Equal(world.GridToWorld(region.X1 + 1), Assert.Single(world.Prefabs, p => !far.Prefabs.Any(b => b.Matches(p))).Position.X);
        Assert.Equal(world.GridToWorld(1500), Assert.Single(world.Spawns).X);
        Assert.Equal(0, world.Roads![300, 300]);
        Assert.Equal(1, world.Roads[1500, 1500]);
    }

    // ---- what lies on a prefab an area run takes down ----

    private static readonly PrefabLibrary ContentsLibrary = PrefabLibrary.Of(
    [
        new PrefabInfo("rwg_tile_residential_cap", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null),
        new PrefabInfo("house_01", "POIs", new Int3(60, 20, 60), -1, 0, 0, [], null),
        new PrefabInfo("part_car", "Parts", new Int3(3, 2, 5), 0, 0, 0, ["part"], null),
    ]);

    private static readonly GridRect TakeDownRegion = new(500, 500, 700, 700);

    /// <summary>Places <paramref name="placed"/> (name, grid X, grid Z) by hand, then takes down what is built in <see cref="TakeDownRegion"/> as one edit.</summary>
    private static (World World, UndoStack Undo, BuiltTakenDown Built) TakeDown(params (string Name, int X, int Z)[] placed)
    {
        var world = Forest();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Place by hand", session =>
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            foreach (var (name, x, z) in placed)
                world.Prefabs.Add(new PrefabInstance { Name = name, Position = new Int3(world.GridToWorld(x), 35, world.GridToWorld(z)) });
        }));
        BuiltTakenDown? built = null;
        Assert.True(edits.Run(world, "Generate area", session =>
            built = TerrainStage.TakeDownBuilt(world, ContentsLibrary, TakeDownRegion, session)));
        return (world, undo, built!);
    }

    private static (string, int, int)[] Placed(World world) =>
        world.Prefabs.Select(p => (p.Name, world.WorldToGrid(p.Position.X), world.WorldToGrid(p.Position.Z))).ToArray();

    [Fact]
    public void An_area_run_takes_down_the_parts_on_a_poi_it_removes_also_outside_the_area()
    {
        (string, int, int)[] placed =
        [
            ("house_01", 680, 600),   // across the region's east edge
            ("part_car", 720, 610),   // on that house, wholly outside the region
        ];
        var (world, undo, built) = TakeDown(placed);

        Assert.Empty(world.Prefabs);
        Assert.Equal(2, built.Prefabs);

        Assert.Equal("Generate area", undo.Undo()?.Name);
        Assert.Equal(placed, Placed(world));
    }

    [Fact]
    public void An_area_run_takes_down_the_pois_and_parts_on_a_street_tile_it_removes()
    {
        var (world, undo, built) = TakeDown(
            ("rwg_tile_residential_cap", 650, 500),  // across the region's east edge
            ("house_01", 720, 550),                  // on that tile, outside the region
            ("part_car", 730, 560),                  // on that house
            ("rwg_tile_residential_cap", 800, 500),  // the next tile, clear of the region
            ("part_car", 810, 520));                 // on the next tile

        Assert.Equal(3, built.Prefabs);
        Assert.Equal([("rwg_tile_residential_cap", 800, 500), ("part_car", 810, 520)], Placed(world));

        undo.Undo();
        Assert.Equal(5, world.Prefabs.Count);
    }

    [Fact]
    public void An_area_run_keeps_a_part_outside_the_area_on_a_poi_it_keeps()
    {
        var (world, _, built) = TakeDown(
            ("house_01", 600, 600),   // wholly inside the region
            ("part_car", 610, 610),   // on it
            ("house_01", 720, 600),   // clear of the region
            ("part_car", 730, 610));  // on it, outside the region

        Assert.Equal(2, built.Prefabs);
        Assert.Equal([("house_01", 720, 600), ("part_car", 730, 610)], Placed(world));
    }

    [Fact]
    public void Building_the_world_from_land_clears_even_done_marks_with_no_output()
    {
        var world = Forest();
        var settings = NewSettings();
        settings.Done.UnionWith(GeneratorRunner.Order);
        var generator = new GeneratorStages(world, settings, _data);
        var cancel = TestContext.Current.CancellationToken;
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Build World", session =>
            generator.Terrain(session, buildingWorld: true, cancel: cancel)));

        Assert.Equal([GeneratorStage.Terrain], settings.Done);
    }

    [Fact]
    public void Replanning_takes_down_a_built_town_from_an_old_save_and_keeps_a_feature_placed_by_hand()
    {
        var (world, settings, _, generator) = WithCompletedStages();
        settings.Sites[0] = JsonSerializer.Deserialize<TownSite>("""
            { "Township": "town", "Built": true, "Cells": [[2, 2]], "Pinned": true }
            """)!;
        var placed = JsonSerializer.Deserialize<Feature>("""
            { "Stamp": "plains_01", "Drawn": true, "X": 825, "Z": 825, "Size": 60, "Pinned": true }
            """)!;
        settings.PlacedFeatures.Add(placed);
        StageRun<TownPlanResult>? run = null;

        Assert.True(new EditRunner(new UndoStack()).Run(world, "Replan towns", session => run = generator.ReplanTowns(session)));

        Assert.Equal(1, run!.Changes.Towns);
        Assert.Equal(1, run.Changes.Features);
        Assert.Empty(settings.Sites);
        Assert.DoesNotContain(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        Assert.DoesNotContain(GeneratorStage.TownSites, settings.Done);
        Assert.Same(placed, Assert.Single(settings.PlacedFeatures));
        Assert.True(placed.Drawn);
        Assert.Contains(GeneratorStage.Features, settings.Done);
    }

    [Fact]
    public void Undoing_a_town_replan_restores_every_stage_and_the_old_plan()
    {
        var (world, settings, _, generator) = WithCompletedStages();
        var undo = new UndoStack();
        var originalHeight = world.Height.Data.ToArray();
        var originalRoads = world.Roads!.Data.ToArray();
        var originalPrefabs = world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)).ToArray();
        var originalSpawns = world.Spawns.Select(p => (p.X, p.Y, p.Z, p.RotationY)).ToArray();
        int originalSeed = settings.Towns.Seed;
        settings.Sites.Add(new TownSite { Township = "town", Cells = [[6, 5]], Seed = 27 });

        Assert.True(new EditRunner(undo).Run(world, "Re-roll towns", session =>
        {
            GeneratorEditState.Touch(session, settings);
            settings.Towns.Seed++;
            generator.ReplanTowns(session);
        }));
        Assert.Empty(settings.PlacedFeatures);
        Assert.Empty(settings.PlacedRoads);
        Assert.Empty(settings.PlacedSpawns);
        Assert.False(Assert.Single(settings.PlacedWilderness).Drawn);
        Assert.DoesNotContain(world.Prefabs, p => p.Name == "rwg_tile_downtown_cap");
        Assert.Equal([GeneratorStage.Terrain], settings.Done);

        Assert.NotNull(undo.Undo());
        Assert.False(undo.CanUndo);
        Assert.Equal(originalHeight, world.Height.Data);
        Assert.Equal(originalRoads, world.Roads.Data);
        Assert.Equal(originalPrefabs, world.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        Assert.Equal(originalSpawns, world.Spawns.Select(p => (p.X, p.Y, p.Z, p.RotationY)));
        Assert.Equal(originalSeed, settings.Towns.Seed);
        Assert.Collection(settings.Sites,
            built =>
            {
                Assert.True(built.Built);
                Assert.Equal([(2, 2)], built.Core);
            },
            planned =>
            {
                Assert.False(planned.Built);
                Assert.Equal(27, planned.Seed);
                Assert.Equal([(6, 5)], planned.Core);
            });
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.Single(settings.PlacedRoads);
        Assert.True(Assert.Single(settings.PlacedWilderness).Drawn);
        Assert.Contains(world.Spawns, Assert.Single(settings.PlacedSpawns).Matches);
        Assert.Equal(GeneratorRunner.Order, settings.Done.Order());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(GeneratorStage.TownSites)]
    [InlineData(GeneratorStage.Features)]
    [InlineData(GeneratorStage.Highways)]
    [InlineData(GeneratorStage.Wilderness)]
    [InlineData(GeneratorStage.Spawns)]
    public void Town_reroll_checks_for_output_that_would_come_out(GeneratorStage? output)
    {
        var settings = NewSettings();
        Assert.False(GeneratorStages.TownRerollNeedsTakeDown(settings, TestWorlds.Flat(64)));
        settings.Done.UnionWith(GeneratorRunner.Order);
        settings.Sites.Add(new TownSite());
        settings.PlacedFeatures.Add(new Feature { Drawn = true, ByHand = true });
        settings.PlacedFeatures.Add(new Feature());
        settings.PlacedWilderness.Add(new WildernessPoi { ByHand = true });
        switch (output)
        {
            case GeneratorStage.TownSites: settings.Sites[0].Built = true; break;
            case GeneratorStage.Features: settings.PlacedFeatures[1].Drawn = true; break;
            case GeneratorStage.Highways: settings.PlacedRoads.Add(new HighwayRoad()); break;
            case GeneratorStage.Wilderness: settings.PlacedWilderness[0].Drawn = true; break;
            case GeneratorStage.Spawns: settings.PlacedSpawns.Add(new PlacedSpawn()); break;
        }

        Assert.Equal(output is not null, GeneratorStages.TownRerollNeedsTakeDown(settings, TestWorlds.Flat(64)));
    }

    [Fact]
    public async Task Cancelling_after_take_down_restores_the_generated_items_and_bridges()
    {
        var (world, settings, bridges, generator) = WithCompletedStages();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        var originalHeight = world.Height.Data.ToArray();
        var originalRoads = world.Roads!.Data.ToArray();
        var originalPrefabs = world.Prefabs.Select(p => (p.Name, p.Position)).ToArray();
        edits.Failed += (_, failure) => Assert.IsAssignableFrom<OperationCanceledException>(failure.Error);

        Assert.False(await edits.RunInBackgroundAsync(world, "Cancel terrain", session =>
            generator.Terrain(session, cancel: new CancellationToken(canceled: true)), cancel: TestContext.Current.CancellationToken));

        Assert.False(undo.CanUndo);
        Assert.Equal(originalHeight, world.Height.Data);
        Assert.Equal(originalRoads, world.Roads.Data);
        Assert.Equal(originalPrefabs, world.Prefabs.Select(p => (p.Name, p.Position)));
        Assert.Equal(GeneratorRunner.Order, settings.Done.Order());
        Assert.True(Assert.Single(settings.Sites).Built);
        Assert.True(Assert.Single(settings.PlacedFeatures).Drawn);
        Assert.Single(settings.PlacedRoads);
        Assert.True(Assert.Single(settings.PlacedWilderness).Drawn);
        Assert.Contains(world.Spawns, Assert.Single(settings.PlacedSpawns).Matches);
        Assert.All(Assert.Single(bridges).Prefabs, p => Assert.Contains(world.Prefabs, p.Matches));
    }

    [Fact]
    public void A_bridge_that_cannot_be_rebuilt_is_reported_and_undo_restores_it()
    {
        var (world, settings, bridges, _) = WithCompletedStages();
        var undo = new UndoStack();
        var generator = new GeneratorStages(world, settings, _data, bridges);
        StageRun<FeatureResult>? run = null;
        Assert.True(new EditRunner(undo).Run(world, "Features", session => run = generator.Features(session)));

        Assert.NotNull(run);
        Assert.Equal(0, run.Changes.BridgesRebuilt);
        Assert.Equal(1, run.Changes.BridgesDropped);
        Assert.Empty(bridges);
        Assert.DoesNotContain(world.Prefabs, p => p.Name == BridgeOp.Tile);
        Assert.NotNull(undo.Undo());
        Assert.All(Assert.Single(bridges).Prefabs, p => Assert.Contains(world.Prefabs, p.Matches));
    }

    private (World World, GeneratorSettings Settings, List<PlacedBridge> Bridges, GeneratorStages Generator) WithCompletedStages()
    {
        var world = Forest();
        var settings = NewSettings();
        settings.Done.UnionWith(GeneratorRunner.Order);
        settings.Spawns.Min = 3;
        int tiles = Size / TerrainStage.TileSize;
        settings.TerrainPlan = Enumerable.Repeat(TerrainType.Plains, tiles * tiles).ToArray();
        var bridges = new List<PlacedBridge>();
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Place generated items", session =>
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            session.TouchList(world.Spawns, p => p.Clone(), new GridRect(0, 0, Size, Size));
            world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_downtown_cap", Position = new Int3(-724, 35, -724) });
            settings.Sites.Add(new TownSite { Township = "town", Built = true, Cells = [[2, 2]] });
            world.Prefabs.Add(new PrefabInstance { Name = "trader_rekt", Position = new Int3(350, 35, 350) });
            settings.PlacedFeatures.Add(new Feature { Stamp = "plains_01", Drawn = true, X = 375, Z = 375, Size = 60, Cells = [[2, 2]] });
            // Stage 5 put pixels on top of stage 4's, so reversing the take-down order leaves the wrong road pixels.
            var overlap = new GridRect(600, 600, 601, 601);
            var roadGrid = world.Roads!;
            session.Touch(roadGrid, overlap);
            var highwayGround = GroundRecord.Capture(world, [overlap], () => roadGrid[600, 600] = 7);
            settings.PlacedRoads.Add(new HighwayRoad { Ground = highwayGround });
            var poiGround = GroundRecord.Capture(world, [overlap], () => roadGrid[600, 600] = 9);
            settings.PlacedWilderness.Add(new WildernessPoi { Name = "camp_01", Ground = poiGround, ByHand = true, Drawn = true });
            world.Spawns.Add(new SpawnPoint { X = -700, Y = 35, Z = -700 });
            world.Spawns.Add(new SpawnPoint { X = 0, Y = 35, Z = 0 });
            settings.PlacedSpawns.Add(new PlacedSpawn { X = -700, Y = 35, Z = -700 });
        }));
        AddBridge(world, bridges, edits);
        return (world, settings, bridges, new GeneratorStages(world, settings, _data with { Prefabs = StageLibrary }, bridges));
    }

    private static void AddBridge(World world, List<PlacedBridge> bridges, EditRunner edits) =>
        Assert.True(edits.Run(world, "Bridge", session =>
            BridgeTool.Add(world, BridgeKitForStages, bridges, StageBridge, BridgeTool.AutoY(world, StageBridge), session)));
}
