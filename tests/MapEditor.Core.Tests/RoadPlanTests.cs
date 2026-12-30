using System.Collections.Immutable;
using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class RoadPlanTests
{
    private const int Size = 1024;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(TownGenerator.ShapeNames.Select(shape =>
        new PrefabInfo($"rwg_tile_downtown_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null))
        .Append(new PrefabInfo("rwg_tile_gateway_straight", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null))
        .Concat(new[] { HighwayStage.BridgeTile, HighwayStage.BridgeEnd }.Select(name =>
            new PrefabInfo(name, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null))));
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <township name="town"><property name="spawn_gateway" value="false"/></township>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
        </rwgmixer>
        """), Size);
    private static readonly GeneratorData Data = new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);

    private sealed class Fixture
    {
        public World World { get; } = new()
        {
            Name = "Road plan",
            Size = Size,
            Height = new Grid<ushort>(Size, Size),
            Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]),
        };
        public GeneratorSettings Settings { get; } = new() { Highways = { Seed = 7 } };
        public List<PlacedBridge> Bridges { get; } = [];
        public UndoStack Undo { get; } = new();
        public GeneratorStages Stages { get; }
        private readonly EditRunner _edits;

        public Fixture(bool joinUp = true, bool thirdTown = false, bool gateways = false)
        {
            Stages = new(World, Settings, Data, Bridges);
            _edits = new(Undo);
            Settings.Highways.JoinUp = joinUp;
            World.Height.Data.AsSpan().Fill(TerrainBrush.ToRaw(35));
            Town(1, 3, gateways);
            Town(5, 3, gateways);
            if (thirdTown) Town(3, 1);
        }

        public void Town(int x, int z, bool gateway = false) => World.Prefabs.Add(new PrefabInstance
        {
            Name = gateway ? "rwg_tile_gateway_straight" : "rwg_tile_downtown_intersection",
            Position = new Int3(World.GridToWorld(x * 150), 35, World.GridToWorld(z * 150)),
        });

        public void Edit(string name, Action<EditSession> change) => Assert.True(_edits.Run(World, name, change));

        public RoadPlan Plan(int? seed = null, Action<GridRect>? bridgePreviewRestored = null)
        {
            Edit("Plan roads", s => Stages.PlanRoads(s, seed, cancel: Cancel, bridgePreviewRestored: bridgePreviewRestored));
            return Assert.IsType<RoadPlan>(Settings.RoadPlan);
        }

        public void Build() => Edit("Build roads", s => Stages.Highways(s, cancel: Cancel));

        public void RemoveOnlyPlannedRoad()
        {
            Assert.Single(Settings.RoadPlan!.Roads);
            Edit("Remove planned road", s => Assert.True(Stages.RemovePlannedRoad(s, 0)));
            Assert.Empty(Settings.RoadPlan.Roads);
        }

        public void SplitWithWater()
        {
            World.Water = new Grid<byte>(Size, Size);
            for (int z = 0; z < Size; z++)
            {
                World.Height.Row(z)[425..625].Fill(TerrainBrush.ToRaw(18));
                World.Water.Row(z)[425..625].Fill(StampOp.DefaultWaterLevel);
            }
            Settings.Highways.Bridges = true;
        }
    }

    [Fact]
    public void Planning_leaves_the_world_untouched_and_taking_down_earlier_roads_is_undoable()
    {
        var f = new Fixture();
        var heights = f.World.Height.Data.ToArray();
        var prefabs = f.World.Prefabs.ToArray();
        var plan = f.Plan();
        Assert.Single(plan.Roads);
        Assert.Equal(heights, f.World.Height.Data);
        Assert.Equal(prefabs, f.World.Prefabs);
        Assert.Null(f.World.Roads);
        Assert.Empty(f.Settings.PlacedRoads);
        Assert.DoesNotContain(GeneratorStage.Highways, f.Settings.Done);
        Assert.Equal("Plan roads", f.Undo.Undo()?.Name);
        Assert.Null(f.Settings.RoadPlan);
        Assert.Equal("Plan roads", f.Undo.Redo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);

        f.Build();
        var road = Assert.Single(f.Settings.PlacedRoads);
        var paint = f.World.Roads!.Data.ToArray();
        Assert.Null(f.Settings.RoadPlan);
        Assert.True(GeneratorStages.RoadPlanNeedsTakeDown(f.Settings));
        f.Plan(19);
        Assert.Empty(f.Settings.PlacedRoads);
        Assert.True(f.World.Roads.Data.AsSpan().IndexOfAnyExcept((byte)0) < 0);
        Assert.Equal(heights, f.World.Height.Data);
        Assert.Equal("Plan roads", f.Undo.Undo()?.Name);
        Assert.Null(f.Settings.RoadPlan);
        Assert.Equal(7, f.Settings.Highways.Seed);
        Assert.Equal(road.Ground, Assert.Single(f.Settings.PlacedRoads).Ground);
        Assert.Equal(paint, f.World.Roads.Data);
    }

    [Fact]
    public void Removing_a_planned_road_deletes_it_and_undo_restores_it()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var line = Assert.Single(plan.Roads).Line;
        var hit = HighwayStage.HitRoad(plan, line[line.Length / 2], 1);
        Assert.Equal(0, hit);
        f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, hit!.Value)));
        var removed = f.Settings.RoadPlan!;
        Assert.Empty(removed.Roads);
        Assert.Null(HighwayStage.HitRoad(removed, line[line.Length / 2], 1));
        Assert.Equal(2, removed.Unconnected.Length);
        Assert.Equal("Remove planned road", f.Undo.Undo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Equal("Remove planned road", f.Undo.Redo()?.Name);
        Assert.Same(removed, f.Settings.RoadPlan);
    }

    [Fact]
    public void Removing_a_road_without_a_plan_or_with_a_bad_index_leaves_history_alone()
    {
        var f = new Fixture();
        f.Edit("Remove planned road", s => Assert.False(f.Stages.RemovePlannedRoad(s, 0)));
        Assert.False(f.Undo.CanUndo);

        var plan = f.Plan();
        f.Edit("Remove planned road", s => Assert.False(f.Stages.RemovePlannedRoad(s, -1)));
        f.Edit("Remove planned road", s => Assert.False(f.Stages.RemovePlannedRoad(s, plan.Roads.Length)));
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Equal("Plan roads", f.Undo.UndoName);
    }

    [Fact]
    public void Legacy_removed_roads_can_be_selected_but_do_not_build()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var road = Assert.Single(plan.Roads) with { Removed = true };
        var removed = f.Settings.RoadPlan = HighwayStage.UpdateRoadWarnings(f.World, plan with { Roads = [road] }, f.Stages.ReadRoadTowns());
        Assert.Equal(0, HighwayStage.HitRoad(removed, road.Line[road.Line.Length / 2], 1));
        Assert.Equal(2, removed.Unconnected.Length);
        f.Build();
        Assert.Empty(f.Settings.PlacedRoads);
        Assert.Null(f.World.Roads);
        Assert.Equal("Build roads", f.Undo.Undo()?.Name);
        Assert.Same(removed, f.Settings.RoadPlan);
    }

    [Fact]
    public void Highways_build_the_edited_plan_and_undo_restores_it()
    {
        var f = new Fixture();
        f.Plan();
        f.RemoveOnlyPlannedRoad();
        var edited = Assert.IsType<RoadPlan>(f.Settings.RoadPlan);

        f.Build();

        Assert.Empty(f.Settings.PlacedRoads);
        Assert.Null(f.World.Roads);
        Assert.Null(f.Settings.RoadPlan);
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(f.Settings, GeneratorStage.Highways));
        Assert.Equal("Build roads", f.Undo.Undo()?.Name);
        Assert.Same(edited, f.Settings.RoadPlan);
    }

    [Fact]
    public void Highways_without_a_plan_generate_the_seeded_network()
    {
        var expected = new Fixture();
        expected.Edit("Generate highways", s => expected.Stages.HighwaysIgnoringPlan(s, cancel: Cancel));
        var f = new Fixture();

        f.Edit("Generate highways", s => f.Stages.Highways(s, cancel: Cancel));

        Assert.Single(f.Settings.PlacedRoads);
        Assert.Equal(expected.World.Roads!.Data, f.World.Roads!.Data);
        Assert.Equal(expected.World.Height.Data, f.World.Height.Data);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public void Highways_ignoring_the_plan_generate_a_new_network()
    {
        var f = new Fixture();
        f.Plan();
        f.RemoveOnlyPlannedRoad();

        f.Edit("Generate highways", s => f.Stages.HighwaysIgnoringPlan(s, cancel: Cancel));

        Assert.Single(f.Settings.PlacedRoads);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public async Task Cancelling_a_background_highways_edit_restores_the_plan_and_world()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var heights = f.World.Height.Data.ToArray();
        var prefabs = f.World.Prefabs.ToArray();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var edits = new EditRunner(f.Undo);

        bool committed = await edits.RunInBackgroundAsync(f.World, "Build roads", session =>
        {
            f.Stages.Highways(session, cancel: cancel.Token);
            cancel.Cancel();
        }, cancel: cancel.Token);

        Assert.True(cancel.IsCancellationRequested);
        Assert.False(committed);
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Empty(f.Settings.PlacedRoads);
        Assert.Null(f.World.Roads);
        Assert.Equal(heights, f.World.Height.Data);
        Assert.Equal(prefabs, f.World.Prefabs);
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(f.Settings, GeneratorStage.Highways));
        Assert.Equal("Plan roads", f.Undo.UndoName);
    }

    [Fact]
    public void Running_highways_again_builds_the_edited_plan_with_its_own_seed()
    {
        var f = new Fixture();
        f.Plan(19);
        f.RemoveOnlyPlannedRoad();
        f.Edit("Set highways seed", session =>
        {
            GeneratorEditState.Touch(session, f.Settings);
            f.Settings.Highways.Seed = 7;
        });
        var heights = f.World.Height.Data.ToArray();

        var report = Assert.Single(GeneratorRunner.RunAgain(f.World, f.Settings, Data, f.Bridges,
            [GeneratorStage.Highways], cancel: Cancel));

        Assert.Empty(f.Settings.PlacedRoads);
        Assert.Null(f.World.Roads);
        Assert.Equal(heights, f.World.Height.Data);
        Assert.Contains("(seed 19)", report.Summary);
        Assert.DoesNotContain("Dropped the saved road plan.", report.Summary);
        Assert.Equal(7, f.Settings.Highways.Seed);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public void Running_highways_again_with_a_seed_drops_the_plan_and_generates_the_seeded_network()
    {
        var expected = new Fixture();
        var f = new Fixture();
        f.Plan(19);
        f.RemoveOnlyPlannedRoad();

        var baseline = Assert.Single(GeneratorRunner.RunAgain(expected.World, expected.Settings, Data, expected.Bridges,
            [GeneratorStage.Highways], seed: 5, cancel: Cancel));
        var report = Assert.Single(GeneratorRunner.RunAgain(f.World, f.Settings, Data, f.Bridges,
            [GeneratorStage.Highways], seed: 5, cancel: Cancel));

        Assert.Single(f.Settings.PlacedRoads);
        Assert.Equal(expected.World.Roads!.Data, f.World.Roads!.Data);
        Assert.Equal(expected.World.Height.Data, f.World.Height.Data);
        Assert.Equivalent(expected.World.Prefabs, f.World.Prefabs, strict: true);
        Assert.Equal(baseline.Changes, report.Changes);
        Assert.Contains("(seed 5)", report.Summary);
        Assert.Contains("Dropped the saved road plan.", report.Summary);
        Assert.DoesNotContain("Dropped the saved road plan.", baseline.Summary);
        Assert.Equal(5, f.Settings.Highways.Seed);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public void Add_only_highways_ignore_the_saved_plan()
    {
        var f = new Fixture();
        f.Plan();
        f.RemoveOnlyPlannedRoad();

        var report = Assert.Single(GeneratorRunner.Run(f.World, f.Settings, Data, [GeneratorStage.Highways], cancel: Cancel));

        Assert.Single(f.Settings.PlacedRoads);
        Assert.Null(f.Settings.RoadPlan);
        Assert.DoesNotContain("Dropped the saved road plan.", report.Summary);
    }

    [Fact]
    public void A_built_road_at_an_exit_suppresses_that_towns_warning()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var point = Assert.Single(plan.Roads).Line[0];
        var exit = f.Stages.ReadRoadTowns().SelectMany(t => t.Exits).Single(e => e.Point == point.ToVector());
        var outside = exit.Point + HighwayStage.Outward(exit.Dir);
        f.World.Roads = new Grid<byte>(Size, Size);
        f.World.Roads[(int)outside.X, (int)outside.Y] = (byte)RoadType.Gravel;
        f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, 0)));
        Assert.DoesNotContain(new RoadPlanPoint(exit.Tile.Town.Centre), f.Settings.RoadPlan!.Unconnected);
        Assert.Single(f.Settings.RoadPlan!.Unconnected);
    }

    [Fact]
    public void Towns_are_connected_through_a_pinned_road_with_an_open_end()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var road = Assert.Single(plan.Roads);
        int split = road.Line.Length / 2;
        var junction = road.Line[split];
        var openEnd = junction with { Z = junction.Z + 40 };
        var pinnedLine = road.Line[..(split + 1)].Add(openEnd);
        var joiningLine = road.Line[split..];
        var pinned = road with { Points = pinnedLine, Line = pinnedLine, EndsAtTown = false, Pinned = true };
        var joining = road with { Points = joiningLine, Line = joiningLine, StartsAtTown = false };
        plan = plan with { Roads = [pinned, joining] };

        var updated = HighwayStage.UpdateRoadWarnings(f.World, plan, f.Stages.ReadRoadTowns());

        Assert.Equal((0, openEnd), Assert.Single(HighwayStage.OpenRoadEnds(f.World, updated)));
        Assert.Empty(updated.Unconnected);
    }

    [Fact]
    public void A_town_with_only_a_ring_road_between_its_own_exits_is_connected()
    {
        var f = new Fixture();
        var towns = f.Stages.ReadRoadTowns();
        var town = towns.First(t => t.Exits.Count > 1);
        var a = town.Exits[0].Point;
        var b = town.Exits[1].Point;
        var road = f.Plan().Roads[0];
        ImmutableArray<RoadPlanPoint> line = [new(a), new(a + HighwayStage.Outward(town.Exits[0].Dir) * 40),
            new(b + HighwayStage.Outward(town.Exits[1].Dir) * 40), new(b)];
        var plan = f.Plan() with { Roads = [road with { Points = line, Line = line, StartsAtTown = true, EndsAtTown = true }] };

        var updated = HighwayStage.UpdateRoadWarnings(f.World, plan, towns);

        Assert.Empty(HighwayStage.OpenRoadEnds(f.World, updated));
        Assert.DoesNotContain(new RoadPlanPoint(town.Centre), updated.Unconnected);
        Assert.Single(updated.Unconnected);
    }

    [Fact]
    public void Joining_towns_connects_their_exits_and_dragging_routes_through_the_new_point()
    {
        var f = new Fixture(joinUp: false);
        Assert.Empty(f.Plan().Roads);
        var towns = f.Stages.ReadRoadTowns();
        Assert.Equal(0, HighwayStage.HitTown(towns, new(towns[0].Centre)));
        f.Edit("Join towns", s => Assert.True(f.Stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        var joined = f.Settings.RoadPlan!;
        var road = Assert.Single(joined.Roads);
        Assert.True(road.Pinned);
        Assert.Contains(towns[0].Exits, e => e.Point == road.Line[0].ToVector());
        Assert.Contains(towns[1].Exits, e => e.Point == road.Line[^1].ToVector());
        Assert.Empty(joined.Unconnected);

        var point = new RoadPlanPoint(520, 730);
        f.Edit("Change planned route", s => Assert.True(f.Stages.ChangePlannedRoute(s, 0, point, Cancel)));
        var changed = Assert.Single(f.Settings.RoadPlan!.Roads);
        Assert.Equal(road.Line[0], changed.Line[0]);
        Assert.Equal(road.Line[^1], changed.Line[^1]);
        Assert.Equal(0, HighwayStage.HitRoad(f.Settings.RoadPlan!, point, 2));
        Assert.Equal("Change planned route", f.Undo.Undo()?.Name);
        Assert.Same(joined, f.Settings.RoadPlan);
        Assert.Equal("Change planned route", f.Undo.Redo()?.Name);
        Assert.Same(changed, Assert.Single(f.Settings.RoadPlan!.Roads));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepared_search_matches_the_edit_and_can_search_again(bool bridge)
    {
        var f = new Fixture(joinUp: false);
        if (bridge) f.SplitWithWater();
        var plan = f.Plan();
        using var join = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var joined = Assert.IsType<RoadPlan>(join.JoinTowns(0, 1, Cancel));
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Equivalent(joined.Roads, join.JoinTowns(0, 1, Cancel)!.Roads, strict: true);
        f.Edit("Join towns", s => Assert.True(f.Stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        Assert.Equivalent(joined.Roads, f.Settings.RoadPlan!.Roads, strict: true);

        int index = bridge ? joined.Roads.IndexOf(Assert.Single(joined.Roads, r => r.Bridge is not null)) : 0;
        var point = new RoadPlanPoint(520, bridge ? joined.Roads[index].Bridge!.Line : 730);
        using var move = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(index));
        var preview = Assert.IsType<RoadPlan>(move.ChangeRoute(point, Cancel));
        var water = f.World.Water;
        f.World.Water = null;
        Assert.Null(move.ChangeRoute(new(-1, 0), Cancel));
        Assert.Equivalent(preview.Roads, move.ChangeRoute(point, Cancel)!.Roads, strict: true);
        f.World.Water = water;
        f.Edit("Change planned route", s => Assert.True(f.Stages.ChangePlannedRoute(s, index, point, Cancel)));
        Assert.Equivalent(preview.Roads, f.Settings.RoadPlan!.Roads, strict: true);
        Assert.Equal("Change planned route", f.Undo.Undo()?.Name);
        Assert.Same(move.Source, f.Settings.RoadPlan);
        f.Edit("Change planned route", s => Assert.True(f.Stages.ApplyRoadEdit(s, move, preview)));
        Assert.Equal(preview.Roads, f.Settings.RoadPlan!.Roads);
        f.Edit("Stale result", s => Assert.False(f.Stages.ApplyRoadEdit(s, move, preview)));
        Assert.Equal("Change planned route", f.Undo.UndoName);
    }

    [Fact]
    public void Search_result_is_stale_after_the_pointer_moves_or_leaves_a_town()
    {
        var search = new LatestRoadSearch();
        search.Set(new(500, 700), null);
        var first = Assert.IsType<LatestRoadSearch.Request>(search.Current);
        search.Set(new(550, 700), null);
        Assert.False(search.IsCurrent(first));
        search.Set(new(500, 700), null);
        var latest = Assert.IsType<LatestRoadSearch.Request>(search.Current);
        Assert.False(search.IsCurrent(first));
        Assert.True(search.IsCurrent(latest));
        search.Set(new(500, 700), null);
        Assert.True(search.IsCurrent(latest));

        search.Set(default, 1);
        var town = Assert.IsType<LatestRoadSearch.Request>(search.Current);
        search.Set(new(500, 700), null, 1);
        var road = Assert.IsType<LatestRoadSearch.Request>(search.Current);
        Assert.False(search.IsCurrent(town));
        search.Set(new(550, 700), null, 1);
        Assert.False(search.IsCurrent(road));
        var latestRoad = Assert.IsType<LatestRoadSearch.Request>(search.Current);
        search.Clear();
        Assert.False(search.IsCurrent(latestRoad));
    }

    [Theory]
    [InlineData(HighwayKind.Highway, HighwayKind.JoinUp, RoadType.Asphalt, HighwayStage.HighwayRadius)]
    [InlineData(HighwayKind.Country, HighwayKind.Country, RoadType.Gravel, HighwayStage.CountryRadius)]
    public void Town_to_road_preview_matches_the_pinned_join_and_builds_to_the_target(
        HighwayKind targetKind, HighwayKind joinKind, RoadType type, float radius)
    {
        var f = new Fixture();
        var original = f.Plan();
        var target = Assert.Single(original.Roads) with { Kind = targetKind };
        f.Town(3, 1);
        var towns = f.Stages.ReadRoadTowns();
        var town = towns.Single(t => t.Centre.Y < 450);
        var warning = new RoadPlanPoint(town.Centre);
        f.Settings.RoadPlan = original with { Roads = [target], Unconnected = [warning] };
        var source = f.Settings.RoadPlan;
        var cursor = target.Line[target.Line.Length / 2];
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var preview = Assert.IsType<RoadPlan>(edit.JoinTownToRoad(town.Id, 0, cursor, Cancel));
        var join = preview.Roads[^1];
        Assert.Equal(target with { Pinned = true }, preview.Roads[0]);
        Assert.Equal(joinKind, join.Kind);
        Assert.True(join.Pinned);
        Assert.True(join.StartsAtTown);
        Assert.False(join.EndsAtTown);
        Assert.Contains(town.Exits, e => e.Point == join.Line[0].ToVector());
        Assert.Contains(join.Line[^1], target.Line);
        Assert.InRange(Vector2.Distance(join.Line[^1].ToVector(), cursor.ToVector()), 0, 185);

        f.Edit("Join town to road", s => Assert.True(f.Stages.ApplyRoadEdit(s, edit, preview)));
        Assert.Equal(preview.Roads, f.Settings.RoadPlan!.Roads);
        Assert.DoesNotContain(warning, f.Settings.RoadPlan.Unconnected);
        Assert.Equal("Join town to road", f.Undo.Undo()?.Name);
        Assert.Same(source, f.Settings.RoadPlan);
        Assert.Equal("Join town to road", f.Undo.Redo()?.Name);

        f.Build();
        Assert.Equal(2, f.Settings.PlacedRoads.Count);
        var built = f.Settings.PlacedRoads[^1];
        Assert.Equal(joinKind, built.Kind);
        Assert.Equal(type, built.Type);
        Assert.Equal(radius, built.Radius);
        var paint = f.World.Roads!;
        Assert.All(join.Line, p => Assert.Equal((byte)type, paint[(int)p.X, (int)p.Z]));
        Assert.All(target.Line, p => Assert.Equal((byte)type, paint[(int)p.X, (int)p.Z]));

        Assert.Equal("Build roads", f.Undo.Undo()?.Name);
        Assert.Contains(join, f.Plan(29).Roads);
        Assert.DoesNotContain(warning, f.Settings.RoadPlan!.Unconnected);
    }

    [Fact]
    public void Reroll_keeps_the_target_of_a_town_join_without_adding_a_second_road_to_the_town()
    {
        var f = new Fixture();
        f.Town(1, 1);
        for (int z = 425; z < 625; z++)
            f.World.Height.Row(z)[425..625].Fill(TerrainBrush.ToRaw(100));
        f.Settings.Highways.Wiggle = 2;
        var original = f.Plan();
        Assert.Equal(2, original.Roads.Length);
        var target = original.Roads[1];
        const int newSeed = 8;
        Assert.DoesNotContain(f.Plan(newSeed).Roads, r => r.Line.SequenceEqual(target.Line));
        Assert.Equal("Plan roads", f.Undo.Undo()?.Name);

        f.Town(3, 5);
        var town = f.Stages.ReadRoadTowns().Single(t => t.Centre.Y > 750);
        var warning = new RoadPlanPoint(town.Centre);
        var cursor = target.Line[target.Line.Length / 2];
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var preview = Assert.IsType<RoadPlan>(edit.JoinTownToRoad(town.Id, 1, cursor, Cancel));
        var join = preview.Roads[^1];
        f.Edit("Join town to road", s => Assert.True(f.Stages.ApplyRoadEdit(s, edit, preview)));
        Assert.DoesNotContain(warning, f.Settings.RoadPlan!.Unconnected);

        var rerolled = f.Plan(newSeed);
        Assert.Contains(target with { Pinned = true }, rerolled.Roads);
        Assert.Equal(join, Assert.Single(rerolled.Roads, r => town.Exits.Any(e =>
            e.Point == r.Line[0].ToVector() || e.Point == r.Line[^1].ToVector())));
        Assert.DoesNotContain(warning, rerolled.Unconnected);

        int targetIndex = rerolled.Roads.IndexOf(target with { Pinned = true });
        f.Edit("Remove target road", s => Assert.True(f.Stages.RemovePlannedRoad(s, targetIndex)));
        Assert.Contains(warning, f.Settings.RoadPlan!.Unconnected);
        var withoutTarget = f.Plan(42);
        Assert.Contains(join, withoutTarget.Roads);
        Assert.Contains((withoutTarget.Roads.IndexOf(join), join.Line[^1]),
            HighwayStage.OpenRoadEnds(f.World, withoutTarget));
        Assert.DoesNotContain(withoutTarget.Notes, n => n.Contains("no longer meet another road"));
    }

    [Fact]
    public void Town_join_keeps_its_split_target_and_warns_when_the_target_moves_away()
    {
        var f = new Fixture();
        f.Edit("Paint shared road", s => RoadOp.Draw(f.World,
            new RoadPath([new Vector2(410, 525), new Vector2(650, 525)], RoadType.Asphalt, 4), s));
        var plan = f.Plan();
        var target = Assert.Single(plan.Roads, r => r.StartsAtTown && !r.EndsAtTown);
        int targetIndex = plan.Roads.IndexOf(target);
        f.Town(2, 1);
        var town = f.Stages.ReadRoadTowns().Single(t => t.Centre.Y < 450);
        var warning = new RoadPlanPoint(town.Centre);
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var preview = Assert.IsType<RoadPlan>(edit.JoinTownToRoad(town.Id, targetIndex, target.Line[target.Line.Length / 2], Cancel));
        var join = preview.Roads[^1];
        f.Edit("Join town to split road", s => Assert.True(f.Stages.ApplyRoadEdit(s, edit, preview)));

        var rerolled = f.Plan(42);
        Assert.Contains(target with { Pinned = true }, rerolled.Roads);
        Assert.Contains(join, rerolled.Roads);
        Assert.DoesNotContain(warning, rerolled.Unconnected);

        // Put the other planned roads aside so this check isolates the moved target and its join.
        f.Settings.RoadPlan = rerolled with { Roads = [target with { Pinned = true }, join] };
        f.Edit("Move target road", s => Assert.True(f.Stages.ChangePlannedRoute(s, 0, new(350, 680), Cancel)));
        Assert.Contains(warning, f.Settings.RoadPlan!.Unconnected);
    }

    [Fact]
    public void Town_to_road_join_refuses_removed_roads_and_bridge_decks_and_nearby_approaches()
    {
        var f = new Fixture();
        f.SplitWithWater();
        var plan = f.Plan();
        f.Town(2, 1);
        var town = f.Stages.ReadRoadTowns().Single(t => t.Centre.Y < 450);
        int deck = plan.Roads.IndexOf(Assert.Single(plan.Roads, r => r.Bridge is not null));
        var approach = plan.Roads.First(r => r.Crossing == plan.Roads[deck].Crossing && r.StartsAtTown
            && r.Line[0].X < 425);
        int approachIndex = plan.Roads.IndexOf(approach);
        // Give the west approach a stretch of road well outside the deck's no-join area.
        var joinable = new RoadPlanPoint(380, 355);
        RoadPlanPoint[] points = [joinable, new(380, approach.Line[^1].Z), approach.Line[^1]];
        approach = approach with
        {
            Points = [.. points],
            Line = [.. RoadOp.Centreline([.. points.Select(p => p.ToVector())], 0).Select(p => new RoadPlanPoint(p))],
            StartsAtTown = false,
        };
        f.Settings.RoadPlan = plan with { Roads = plan.Roads.SetItem(approachIndex, approach) };
        using (var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null)))
        {
            var deckLine = plan.Roads[deck].Line;
            Assert.Null(edit.JoinTownToRoad(town.Id, deck, deckLine[deckLine.Length / 2], Cancel));
            Assert.Null(edit.JoinTownToRoad(town.Id, approachIndex, approach.Line[^2], Cancel));
            Assert.NotNull(edit.JoinTownToRoad(town.Id, approachIndex, joinable, Cancel));
        }

        var edited = f.Settings.RoadPlan!;
        var removed = f.Settings.RoadPlan = edited with
        {
            Roads = [.. edited.Roads.Select(r => r.Crossing == approach.Crossing ? r with { Removed = true } : r)],
        };
        Assert.Null(HighwayStage.NearestRoad(removed, approach.Line[^2], 1, includeRemoved: false));
        using var removedEdit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        Assert.Null(removedEdit.JoinTownToRoad(town.Id, approachIndex, approach.Line[^2], Cancel));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Removing_a_crossing_road_deletes_the_whole_crossing_and_undo_restores_it(bool selectBridge)
    {
        var f = new Fixture();
        f.SplitWithWater();
        var plan = f.Plan();
        var bridge = Assert.Single(plan.Roads, r => r.Bridge is not null);
        var approaches = plan.Roads.Where(r => r.Bridge is null && r.Crossing == bridge.Crossing).ToArray();
        Assert.Equal(2, approaches.Length);
        var selected = selectBridge ? bridge : approaches[0];
        f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, plan.Roads.IndexOf(selected))));
        Assert.Empty(f.Settings.RoadPlan!.Roads);
        Assert.Equal("Remove planned road", f.Undo.Undo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);
    }

    [Fact]
    public void Reroll_keeps_added_and_changed_roads_and_forgets_removed_roads()
    {
        var f = new Fixture(thirdTown: true);
        var plan = f.Plan();
        Assert.Equal(2, plan.Roads.Length);
        f.Settings.RoadPlan = plan with { Roads = plan.Roads.SetItem(0, plan.Roads[0] with { Removed = true }) };
        f.Edit("Change planned route", s => Assert.True(f.Stages.ChangePlannedRoute(s, 1, new(485, 690), Cancel)));
        f.Edit("Join towns", s => Assert.True(f.Stages.JoinPlannedTowns(s, 0, 2, Cancel)));
        var before = f.Settings.RoadPlan!;
        var pinned = before.Roads.Where(r => r.Pinned).ToArray();
        Assert.Equal(2, pinned.Length);
        var rerolled = f.Plan(42);
        Assert.Equal(42, rerolled.Seed);
        Assert.Equal(pinned, rerolled.Roads.Where(r => r.Pinned));
        Assert.DoesNotContain(rerolled.Roads, r => r.Removed);
        Assert.Equal("Plan roads", f.Undo.Undo()?.Name);
        Assert.Same(before, f.Settings.RoadPlan);
        Assert.Equal(7, f.Settings.Highways.Seed);
    }

    [Fact]
    public void Moving_a_planned_highway_reports_the_open_country_road_end_and_still_builds_it()
    {
        var f = new Fixture(joinUp: false, thirdTown: true, gateways: true);
        f.Settings.RoadPlan = PlanWithOneSplitRoad(f);
        var country = f.Settings.RoadPlan.Roads[1];
        var end = country.Line[^1];

        f.Edit("Change planned highway", s =>
            Assert.True(f.Stages.ChangePlannedRoute(s, 0, new(520, 730), Cancel)));
        var changed = f.Settings.RoadPlan!;
        Assert.Equal(country, changed.Roads[1]);
        Assert.False(changed.Roads[1].Removed);
        var open = HighwayStage.OpenRoadEnds(f.World, changed);

        f.Build();
        Assert.Equal(changed.Roads.Length, f.Settings.PlacedRoads.Count);
        Assert.Equal((byte)RoadType.Gravel, f.World.Roads![(int)end.X, (int)end.Z]);
        Assert.Equal((1, end), Assert.Single(open));
    }

    [Fact]
    public void Reroll_keeps_a_pinned_country_road_with_an_open_end_and_still_builds_it()
    {
        var f = new Fixture(joinUp: false, thirdTown: true, gateways: true);
        f.Settings.RoadPlan = PlanWithOneSplitRoad(f);
        f.Edit("Change country road", s =>
            Assert.True(f.Stages.ChangePlannedRoute(s, 1, new(545, 350), Cancel)));
        var country = f.Settings.RoadPlan!.Roads[1];
        Assert.True(country.Pinned);
        var end = country.Line[^1];

        f.Edit("Change planned highway", s =>
            Assert.True(f.Stages.ChangePlannedRoute(s, 0, new(520, 730), Cancel)));
        var changed = f.Settings.RoadPlan!;
        Assert.Equal((1, end), Assert.Single(HighwayStage.OpenRoadEnds(f.World, changed)));

        var rerolled = f.Plan(42);
        Assert.Contains(country, rerolled.Roads);
        int index = rerolled.Roads.IndexOf(country);
        Assert.True(rerolled.Roads[index].Pinned);
        Assert.Equal((index, end), Assert.Single(HighwayStage.OpenRoadEnds(f.World, rerolled)));
        Assert.DoesNotContain(rerolled.Notes, n => n.Contains("no longer meet another road"));
        Assert.DoesNotContain(rerolled.Roads, r => !r.Pinned &&
            (r.Line[0] == country.Line[0] || r.Line[^1] == country.Line[0]));
        Assert.Equal("Plan roads", f.Undo.Undo()?.Name);
        Assert.Same(changed, f.Settings.RoadPlan);
        Assert.Equal("Plan roads", f.Undo.Redo()?.Name);
        Assert.Same(rerolled, f.Settings.RoadPlan);

        f.Build();
        Assert.Equal(rerolled.Roads.Length, f.Settings.PlacedRoads.Count);
        Assert.Equal((byte)RoadType.Gravel, f.World.Roads![(int)end.X, (int)end.Z]);
    }

    [Fact]
    public void Removing_a_planned_highway_updates_open_end_indexes_and_town_warnings()
    {
        var f = new Fixture(joinUp: false, thirdTown: true, gateways: true);
        var plan = f.Settings.RoadPlan = PlanWithOneSplitRoad(f);
        var country = plan.Roads[1];
        var end = country.Line[^1];
        var town = f.Stages.ReadRoadTowns().Single(t => t.Exits.Any(e => e.Point == country.Line[0].ToVector()));
        var warning = new RoadPlanPoint(town.Centre);
        Assert.Empty(HighwayStage.OpenRoadEnds(f.World, plan));
        Assert.DoesNotContain(warning, plan.Unconnected);

        f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, 0)));
        var removed = f.Settings.RoadPlan!;
        Assert.Same(country, Assert.Single(removed.Roads));
        Assert.Equal((0, end), Assert.Single(HighwayStage.OpenRoadEnds(f.World, removed)));
        Assert.Contains(warning, removed.Unconnected);

        Assert.Equal("Remove planned road", f.Undo.Undo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Empty(HighwayStage.OpenRoadEnds(f.World, f.Settings.RoadPlan!));
    }

    [Theory]
    [InlineData(7, false, false)]
    [InlineData(19, true, false)]
    [InlineData(42, false, true)]
    public void Fresh_road_plans_have_no_open_ends(int seed, bool split, bool bridge)
    {
        var f = split ? new Fixture(joinUp: false, thirdTown: true, gateways: true) : new Fixture();
        if (bridge) f.SplitWithWater();
        Assert.Empty(HighwayStage.OpenRoadEnds(f.World, f.Plan(seed)));
    }

    [Fact]
    public void Painting_a_road_at_an_open_end_clears_the_warning()
    {
        var f = new Fixture(joinUp: false, thirdTown: true, gateways: true);
        f.Settings.RoadPlan = PlanWithOneSplitRoad(f);
        f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, 0)));
        var removed = f.Settings.RoadPlan!;
        var end = Assert.Single(removed.Roads).Line[^1].ToVector();
        var beforePaint = HighwayStage.OpenRoadEnds(f.World, removed);

        f.Edit("Paint road at the open end", s => RoadOp.Draw(f.World,
            new RoadPath([end - new Vector2(15, 0), end + new Vector2(15, 0)], RoadType.Asphalt, 4), s));
        Assert.Same(removed, f.Settings.RoadPlan);
        Assert.Empty(HighwayStage.OpenRoadEnds(f.World, removed));
        Assert.Equal((0, new RoadPlanPoint(end)), Assert.Single(beforePaint));
    }

    private static RoadPlan PlanWithOneSplitRoad(Fixture f)
    {
        var plan = f.Plan();
        var country = plan.Roads.First(r => r.Kind == HighwayKind.Country && r.StartsAtTown && !r.EndsAtTown);
        var highway = Assert.Single(plan.Roads, r => r.Kind == HighwayKind.Highway && r.Line.Contains(country.Line[^1]));
        return plan with { Roads = [highway, country] };
    }

    [Fact]
    public void Reroll_keeps_a_changed_country_road_and_the_highway_it_ends_on()
    {
        var f = new Fixture(joinUp: false, thirdTown: true, gateways: true);
        var plan = f.Plan();
        var country = plan.Roads.First(r => r.Kind == HighwayKind.Country && r.StartsAtTown && !r.EndsAtTown);
        var highway = Assert.Single(plan.Roads, r => r.Kind == HighwayKind.Highway && r.Line.Contains(country.Line[^1]));
        int index = plan.Roads.IndexOf(country);
        var via = new RoadPlanPoint(545, 350);
        f.Edit("Change country road", s => Assert.True(f.Stages.ChangePlannedRoute(s, index, via, Cancel)));
        var changed = f.Settings.RoadPlan!.Roads[index];
        Assert.False(changed.Line.SequenceEqual(country.Line));
        Assert.Equal(country.Line[^1], changed.Line[^1]);

        var rerolled = f.Plan(42);
        Assert.Contains(changed, rerolled.Roads);
        Assert.Contains(highway with { Pinned = true }, rerolled.Roads);
        // A changed stage road is not a join by hand: the town's other exits still get their country roads.
        Assert.Equal(plan.Roads.Count(r => r.Kind == HighwayKind.Country && r.StartsAtTown),
            rerolled.Roads.Count(r => r.Kind == HighwayKind.Country && r.StartsAtTown));
    }

    [Fact]
    public void Reroll_restores_a_town_join_to_the_middle_piece_of_a_split_road()
    {
        var f = new Fixture();
        var plan = f.Plan();
        var road = Assert.Single(plan.Roads);
        int first = road.Line.Length / 3, last = first * 2;
        var start = road.Line[..(first + 1)];
        var middle = road.Line[first..(last + 1)];
        var end = road.Line[last..];
        var target = road with { Points = middle, Line = middle, StartsAtTown = false, EndsAtTown = false };
        f.Settings.RoadPlan = plan with
        {
            Roads = [road with { Points = start, Line = start, EndsAtTown = false }, target,
                road with { Points = end, Line = end, StartsAtTown = false }],
        };
        f.Town(3, 1);
        var town = f.Stages.ReadRoadTowns().Single(t => t.Centre.Y < 450);
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var preview = Assert.IsType<RoadPlan>(edit.JoinTownToRoad(town.Id, 1, middle[middle.Length / 2], Cancel));
        var join = preview.Roads[^1];
        Assert.All(preview.Roads, r => Assert.True(r.Pinned));
        f.Edit("Join town to middle piece", s => Assert.True(f.Stages.ApplyRoadEdit(s, edit, preview)));

        var rerolled = f.Plan(42);
        Assert.Equal(join, Assert.Single(rerolled.Roads, r => town.Exits.Any(e =>
            e.Point == r.Line[0].ToVector() || e.Point == r.Line[^1].ToVector())));
        Assert.DoesNotContain(new RoadPlanPoint(town.Centre), rerolled.Unconnected);
    }

    [Fact]
    public void Reroll_keeps_a_split_stub_without_counting_it_as_a_link_to_the_far_town()
    {
        var f = new Fixture();
        f.Edit("Paint shared road", s => RoadOp.Draw(f.World,
            new RoadPath([new Vector2(410, 525), new Vector2(650, 525)], RoadType.Asphalt, 4), s));
        var plan = f.Plan();
        var towns = f.Stages.ReadRoadTowns();
        var stub = Assert.Single(plan.Roads, r => towns[0].Exits.Any(e => e.Point == r.Line[0].ToVector()));
        Assert.DoesNotContain(towns.SelectMany(t => t.Exits), e => e.Point == stub.Line[^1].ToVector());
        var via = stub.Line[stub.Line.Length / 2];
        f.Edit("Pin split stub", s => Assert.True(f.Stages.ChangePlannedRoute(s, plan.Roads.IndexOf(stub), via, Cancel)));
        var pinned = Assert.Single(f.Settings.RoadPlan!.Roads, r => r.Pinned);

        var rerolled = f.Plan(42);
        Assert.Equal(pinned, Assert.Single(rerolled.Roads, r => r.Pinned));
        Assert.Contains(rerolled.Roads, r => !r.Pinned
            && towns[1].Exits.Any(e => e.Point == r.Line[0].ToVector() || e.Point == r.Line[^1].ToVector()));
    }

    [Fact]
    public void Reroll_keeps_road_ends_when_town_indices_shift_and_drops_a_cut_off_road()
    {
        var f = new Fixture(joinUp: false);
        f.Plan();
        f.Edit("Join towns", s => Assert.True(f.Stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        var pinned = Assert.Single(f.Settings.RoadPlan!.Roads);
        f.Edit("Add an earlier street tile", s =>
        {
            s.TouchList(f.World.Prefabs, p => p.Clone(), new(450, 150, 600, 300));
            f.Town(3, 1);
        });
        Assert.Equal(pinned, Assert.Single(f.Plan(42).Roads, r => r.Pinned));

        f.Edit("Remove the first road's town", s =>
        {
            s.TouchList(f.World.Prefabs, p => p.Clone(), new(150, 450, 300, 600));
            f.World.Prefabs.RemoveAt(0);
        });
        var rerolled = f.Plan(43);
        Assert.DoesNotContain(rerolled.Roads, r => r.Pinned);
        Assert.Contains(rerolled.Notes, n => n.Contains("no longer meet their town exits"));
    }

    [Fact]
    public void Changing_a_crossing_resolves_its_towns_after_a_street_tile_shifts_their_indices()
    {
        var f = new Fixture();
        f.SplitWithWater();
        var plan = f.Plan();
        var crossing = Assert.Single(plan.Roads, r => r.Bridge is not null);
        var ends = plan.Roads.Where(r => r.Bridge is null).Select(r => r.Line[0]).ToArray();
        f.Edit("Add an earlier street tile", s =>
        {
            s.TouchList(f.World.Prefabs, p => p.Clone(), new(150, 150, 300, 300));
            f.Town(1, 1);
        });
        var via = (crossing.Line[0].ToVector() + crossing.Line[^1].ToVector()) / 2;
        f.Edit("Change crossing", s =>
            Assert.True(f.Stages.ChangePlannedRoute(s, plan.Roads.IndexOf(crossing), new(via), Cancel)));
        Assert.Equal(ends, f.Settings.RoadPlan!.Roads.Where(r => r.Bridge is null).Select(r => r.Line[0]));
    }

    [Fact]
    public void A_changed_road_to_a_bridge_still_runs_straight_onto_it()
    {
        var f = new Fixture();
        f.SplitWithWater();
        var plan = f.Plan();
        var deck = Assert.Single(plan.Roads, r => r.Bridge is not null).Bridge!;
        foreach (int index in Enumerable.Range(0, plan.Roads.Length).Where(i => plan.Roads[i].Bridge is null && plan.Roads[i].Crossing is not null))
        {
            var end = plan.Roads[index].Line[^1].ToVector();
            var outward = (deck.AlongZ ? end.Y : end.X) == deck.Start ? -1 : 1;
            var (ahead, across) = deck.AlongZ ? (new Vector2(0, outward), new Vector2(1, 0)) : (new Vector2(outward, 0), new Vector2(0, 1));
            f.Edit("Change the road", s => Assert.True(f.Stages.ChangePlannedRoute(s, index, new(end + ahead * 40 + across * 60), Cancel)));

            var line = f.Settings.RoadPlan!.Roads[index].Line.Select(p => p.ToVector() - end).ToList();
            Assert.Equal(Vector2.Zero, line[^1]);
            // The straight run that a planned road has too, apart from the rounding of its corner.
            var run = line.Where(p => Vector2.Dot(p, ahead) <= 40 && p.Length() <= 60).ToList();
            Assert.True(run.Count > 5);
            Assert.All(run, p => Assert.InRange(MathF.Abs(Vector2.Dot(p, across)), 0, 1.5f));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Joining_across_water_can_only_reuse_exits_from_removed_roads(bool removed)
    {
        var f = new Fixture();
        f.SplitWithWater();
        var first = f.Plan();
        Assert.Single(first.Roads, r => r.Bridge is not null);
        var towns = f.Stages.ReadRoadTowns();
        var occupied = towns[0].Exits.Select(exit =>
        {
            var start = new RoadPlanPoint(exit.Point);
            var end = new RoadPlanPoint(exit.LeadPoint);
            return new PlannedRoad(HighwayKind.JoinUp, [start, end], [start, end], true, false, Removed: removed);
        });
        f.Settings.RoadPlan = first with { Roads = [.. occupied] };

        f.Edit("Join towns with a new crossing", s => Assert.Equal(removed, f.Stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        Assert.Equal(removed, f.Settings.RoadPlan!.Roads.Any(r => r.Bridge is not null));
    }

    [Fact]
    public void Preparing_a_bridge_search_does_not_copy_the_height_and_water_maps()
    {
        var f = new Fixture(joinUp: false);
        f.SplitWithWater();
        Assert.Empty(f.Plan().Roads);

        long fullGroundBytes = (long)Size * Size * (sizeof(ushort) + sizeof(byte));
        long before = GC.GetAllocatedBytesForCurrentThread();
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.InRange(allocated, 0, fullGroundBytes / 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Prepared_bridge_search_keeps_its_ground_until_disposed(bool raiseWater)
    {
        var f = new Fixture(joinUp: false);
        f.SplitWithWater();
        Assert.Empty(f.Plan().Roads);
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        var before = Assert.IsType<RoadPlan>(edit.JoinTowns(0, 1, Cancel));
        var crossing = Assert.Single(before.Roads, road => road.Bridge is not null).Bridge!;

        var water = f.World.Water!;
        f.Edit("Raise the crossing's ground or water", s =>
        {
            if (raiseWater)
            {
                var channel = new GridRect(425, 0, 625, Size);
                s.Touch(water, channel);
                for (int z = channel.Z0; z < channel.Z1; z++)
                    water.Row(z)[channel.X0..channel.X1].Fill(70);
            }
            else
            {
                var banks = new GridRect(350, 0, 700, Size);
                s.Touch(f.World.Height, banks);
                for (int z = banks.Z0; z < banks.Z1; z++)
                    f.World.Height.Row(z)[banks.X0..banks.X1].Fill(TerrainBrush.ToRaw(60));
            }
        });

        var after = Assert.IsType<RoadPlan>(edit.JoinTowns(0, 1, Cancel));
        Assert.Equal(crossing, Assert.Single(after.Roads, road => road.Bridge is not null).Bridge);

        edit.Dispose();
        // A tile outside the edited area would still allocate on BeforeChange if either watcher were left attached.
        GridRect untouched = new(64, 64, 65, 65);
        long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        f.World.Height.BeforeChange(untouched);
        water.BeforeChange(untouched);
        long allocatedAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(allocatedBefore, allocatedAfter);
    }

    [Fact]
    public void A_prepared_bridge_search_reads_the_ground_under_tool_bridges_bare()
    {
        var f = new Fixture(joinUp: false);
        f.SplitWithWater();
        var bare = f.World.Height.Data.ToArray();
        f.Edit("Build tool bridge", s => BridgeTool.Add(f.World, BridgeKit.From(Library)!, f.Bridges,
            new BridgeLine(false, 525, 485, 8), 41, s, wrecks: false));
        var built = f.World.Height.Data.ToArray();
        var water = f.World.Water!;
        var changed = Enumerable.Range(0, bare.Length)
            .Where(i => bare[i] != built[i] && World.HeightToMetres(bare[i]) > water.Data[i] + 0.5f).ToList();
        Assert.NotEmpty(changed);
        f.Plan();

        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(f.Stages.PrepareRoadEdit(null));
        Assert.Equal(built, f.World.Height.Data);
        Assert.All(changed, i =>
            Assert.Equal(World.HeightToMetres(bare[i]), edit.BridgeGroundAt(new Vector2(i % Size, i / Size))));
    }

    [Fact]
    public void Planning_joining_and_changing_routes_restore_the_same_tool_bridge_ground()
    {
        var f = new Fixture();
        f.Edit("Build tool bridge", s => BridgeTool.Add(f.World, BridgeKit.From(Library)!, f.Bridges,
            new BridgeLine(false, 525, 485, 8), 41, s, wrecks: false));
        var heights = f.World.Height.Data.ToArray();
        var paint = f.World.Roads!.Data.ToArray();
        var prefabs = f.World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)).ToArray();
        var objects = f.World.Prefabs.ToArray();
        GridRect plannedBounds = GridRect.Empty;
        var first = Assert.Single(f.Plan(bridgePreviewRestored: bounds => plannedBounds = bounds).Roads);
        Assert.False(plannedBounds.IsEmpty);
        Assert.Contains((byte)RoadType.Asphalt, paint);

        f.Edit("Clear plan", f.Stages.ClearRoadPlan);
        f.Settings.Highways.JoinUp = false;
        Assert.Empty(f.Plan().Roads);
        GridRect joinedBounds = GridRect.Empty;
        f.Edit("Join towns", s =>
            Assert.True(f.Stages.JoinPlannedTowns(s, 0, 1, Cancel, bounds => joinedBounds = bounds)));
        var joined = Assert.Single(f.Settings.RoadPlan!.Roads);
        Assert.Equal(first.Line.AsEnumerable(), joined.Line.AsEnumerable());
        Assert.Equal(plannedBounds, joinedBounds);

        GridRect changedBounds = GridRect.Empty;
        var via = new RoadPlanPoint(520, 670);
        f.Edit("Change route", s =>
            Assert.True(f.Stages.ChangePlannedRoute(s, 0, via, Cancel, bounds => changedBounds = bounds)));
        Assert.Equal(0, HighwayStage.HitRoad(f.Settings.RoadPlan!, via, 2));
        Assert.Equal(plannedBounds, changedBounds);
        Assert.Equal(heights, f.World.Height.Data);
        Assert.Equal(paint, f.World.Roads!.Data);
        Assert.Equal(prefabs, f.World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        // The same objects, so selections and Validation rows that hold them stay valid.
        Assert.Equal(objects, f.World.Prefabs, ReferenceEqualityComparer.Instance);
    }

    [Theory]
    [InlineData(GeneratorStage.Terrain)]
    [InlineData(GeneratorStage.TownSites)]
    [InlineData(GeneratorStage.Features)]
    public void Earlier_stages_clear_the_plan_and_undo_restores_it(GeneratorStage stage)
    {
        var f = new Fixture();
        var plan = f.Plan();
        if (stage == GeneratorStage.TownSites)
            f.Settings.Sites.Add(new TownSite { Township = "town", Cells = [[3, 1]], Exact = true });
        f.Edit("Earlier stage", s =>
        {
            switch (stage)
            {
                case GeneratorStage.Terrain: f.Stages.Terrain(s, cancel: Cancel); break;
                case GeneratorStage.TownSites: Assert.Equal(1, f.Stages.Towns(s, cancel: Cancel).Added); break;
                case GeneratorStage.Features: f.Stages.Features(s, cancel: Cancel); break;
            }
        });
        Assert.Null(f.Settings.RoadPlan);
        Assert.Equal("Earlier stage", f.Undo.Undo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Equal("Earlier stage", f.Undo.Redo()?.Name);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public void Importing_height_clears_a_planned_bridge_and_undo_restores_the_plan_and_ground()
    {
        var f = new Fixture();
        f.SplitWithWater();
        var plan = f.Plan();
        Assert.Contains(plan.Roads, road => road.Bridge is not null);
        var before = f.World.Height.Clone();
        var imported = new Grid<ushort>(Size, Size);
        Array.Fill(imported.Data, World.MetresToHeight(65));

        f.Edit("Import Heightmap", s => HeightmapFile.ApplyImported(f.World, imported, f.Settings, Library, s));
        Assert.Equal(imported.Data, f.World.Height.Data);
        Assert.Null(f.Settings.RoadPlan);
        Assert.Equal("Import Heightmap", f.Undo.Undo()?.Name);
        Assert.Equal(before.Data, f.World.Height.Data);
        Assert.Same(plan, f.Settings.RoadPlan);
        Assert.Equal("Import Heightmap", f.Undo.Redo()?.Name);
        Assert.Equal(imported.Data, f.World.Height.Data);
        Assert.Null(f.Settings.RoadPlan);
    }

    [Fact]
    public void Clearing_the_road_plan_is_undoable_and_leaves_the_ground_alone()
    {
        var f = new Fixture();
        var plan = f.Plan();
        f.Edit("Clear road plan", f.Stages.ClearRoadPlan);
        Assert.Null(f.Settings.RoadPlan);
        Assert.Null(f.World.Roads);
        Assert.Equal("Clear road plan", f.Undo.Undo()?.Name);
        Assert.Same(plan, f.Settings.RoadPlan);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_project_keeps_its_edited_plan_and_can_build_it_after_reopening(bool legacyRemovedRoad)
    {
        var f = new Fixture(thirdTown: true);
        var original = f.Plan();
        if (legacyRemovedRoad)
            f.Settings.RoadPlan = original with { Roads = original.Roads.SetItem(0, original.Roads[0] with { Removed = true }) };
        else
            f.Edit("Remove planned road", s => Assert.True(f.Stages.RemovePlannedRoad(s, 0)));
        int remaining = legacyRemovedRoad ? 1 : 0;
        f.Edit("Change planned route", s => Assert.True(f.Stages.ChangePlannedRoute(s, remaining, new(485, 690), Cancel)));
        var plan = f.Settings.RoadPlan!;
        var dir = Directory.CreateTempSubdirectory("mapeditor-roadplan-");
        try
        {
            var path = Path.Combine(dir.FullName, "Plan" + ProjectStore.Extension);
            ProjectStore.Save(f.World, path, new ProjectStore.ProjectSettings { Generator = f.Settings });
            var world = ProjectStore.Load(path, out var project);
            var settings = Assert.IsType<GeneratorSettings>(project.Generator);
            var loaded = Assert.IsType<RoadPlan>(settings.RoadPlan);
            Assert.Equivalent(plan, loaded, strict: true);
            var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla));
            var undo = new UndoStack();
            var runner = new EditRunner(undo);
            if (legacyRemovedRoad)
            {
                Assert.True(loaded.Roads[0].Removed);
                Assert.True(runner.Run(world, "Remove planned road", s => Assert.True(stages.RemovePlannedRoad(s, 0))));
                Assert.Same(loaded.Roads[1], Assert.Single(settings.RoadPlan!.Roads));
                Assert.Equal("Remove planned road", undo.Undo()?.Name);
                Assert.Same(loaded, settings.RoadPlan);
            }
            Assert.True(runner.Run(world, "Build roads", s => stages.Highways(s, cancel: Cancel)));
            f.Build();
            Assert.Equal(f.World.Height.Data, world.Height.Data);
            Assert.Equal(f.World.Roads!.Data, world.Roads!.Data);
            Assert.Equivalent(f.Settings.PlacedRoads, settings.PlacedRoads, strict: true);
        }
        finally { dir.Delete(recursive: true); }
    }
}
