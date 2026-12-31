using System.Numerics;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed partial class KeepAreaRoadTests
{
    private static readonly GridRect AroundMiddleTown = new(700, 700, 1250, 1250);

    private static bool IsWaysOpenedNote(string note) => note.Contains("had no road", StringComparison.Ordinal);

    private ((int Opened, int Shut) Count, KeptRegion Region) OpenedStrips()
    {
        var region = Region();
        var count = HighwayStage.OpenWaysOut(_world, Library, _stages.ReadRoadTowns(),
            new(region, _settings.PlacedRoads, _settings.PlacedWilderness), Cancel);
        return (count, region);
    }

    private void AssertAreaUnchanged(GridRect area, State before)
    {
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
            {
                int i = z * Size + x;
                Assert.True((before.Height[i], before.Roads[i], before.Water[i])
                    == (_world.Height[x, z], _world.Roads![x, z], _world.Water![x, z]), $"Cell ({x}, {z}) changed.");
            }
    }

    private RoadPlan PlanThreeTowns()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Keep(AroundMiddleTown);
        return Plan();
    }

    private void AssertBuildMatches(RoadPlan plan)
    {
        StageRun<HighwayResult> result = null!;
        Run(s => result = _stages.Highways(s, cancel: Cancel));
        var roads = plan.Roads.Where(r => !r.Removed).ToList();
        Assert.Equal(roads.Count, result.Result.Added.Count);
        foreach (var road in roads)
            Assert.Contains(result.Result.Added, built => road.Kind == built.Kind
                && road.Points.Select(p => p.ToVector()).SequenceEqual(built.Points.Select(p => new Vector2(p[0], p[1]))));
    }

    [Fact]
    public void Every_blocked_exit_is_planned_and_built_and_reroll_keeps_the_roads_inside()
    {
        var plan = PlanThreeTowns();
        var (count, strips) = OpenedStrips();
        Assert.Equal((1, 0), count);
        var town = _stages.ReadRoadTowns().Single(t => t.Centre == new Vector2(975, 975));
        Assert.Equal(4, town.Exits.Count);
        Assert.All(town.Exits, e =>
        {
            Assert.True(strips.OpenedExit(e.Point));
            Assert.Contains(plan.Roads, r => r.Line[0].ToVector() == e.Point || r.Line[^1].ToVector() == e.Point);
        });
        // Simulate saving and reloading the plan before building it.
        _settings.RoadPlan = JsonSerializer.Deserialize<RoadPlan>(JsonSerializer.Serialize(plan));
        AssertBuildMatches(plan);
        Assert.All(town.Exits, e => Assert.True(Paved(e.Point + e.Direction * 2)));

        var built = Take();
        var region = Region();
        var reroll = Plan(seed: 11);
        Assert.DoesNotContain(reroll.Notes, IsWaysOpenedNote);
        Assert.Equal(0, ChangedIn(region, built));
        AssertBuildMatches(reroll);
        Assert.Equal(0, ChangedIn(region, built));
        Assert.True(TownsJoined((1, 6), (6, 6)) && TownsJoined((6, 6), (11, 6)));
    }

    [Fact]
    public void Editing_a_road_plan_keeps_its_ways_through_the_area()
    {
        var plan = PlanThreeTowns();
        int i = Array.FindIndex(plan.Roads.ToArray(), r => !r.StartsAtTown || !r.EndsAtTown);
        Assert.True(i >= 0);
        Run(s => Assert.True(_stages.RemovePlannedRoad(s, i)));
        using var context = _stages.PrepareRoadEdit(null);
        Assert.NotNull(context);
        Assert.Same(_settings.RoadPlan, context.Source);
        AssertBuildMatches(context.Source);
        Assert.True(TownsJoined((1, 6), (6, 6)) && TownsJoined((6, 6), (11, 6)));
    }

    [Fact]
    public void A_road_through_a_strip_can_be_added_and_rerouted_after_removing_the_plan_roads()
    {
        var plan = PlanThreeTowns();
        for (int i = plan.Roads.Length - 1; i >= 0; i--) Run(s => Assert.True(_stages.RemovePlannedRoad(s, i)));
        Assert.Contains(new RoadPlanPoint(975, 975), _settings.RoadPlan!.Unconnected);
        Run(s => Assert.True(_stages.JoinPlannedTowns(s, 1, 2, Cancel)));
        var road = Assert.Single(_settings.RoadPlan!.Roads);
        Assert.True(road.Pinned);

        var via = new RoadPlanPoint(1380, 1040);
        Run(s => Assert.True(_stages.ChangePlannedRoute(s, 0, via, Cancel)));
        var changed = Assert.Single(_settings.RoadPlan!.Roads);
        Assert.False(road.Line.SequenceEqual(changed.Line));
        AssertBuildMatches(_settings.RoadPlan);
        Assert.True(TownsJoined((6, 6), (11, 6)));
    }

    [Fact]
    public void A_strip_spares_standing_pois_water_towns_and_a_hand_drawn_road()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Town(6, 8);
        Keep(new GridRect(625, 625, 1325, 1410));
        var lake = new GridRect(916, 766, 1025, 848);
        for (int z = lake.Z0; z < lake.Z1; z++) _world.Water!.Row(z)[lake.X0..lake.X1].Fill(40);
        var feature = new Feature { Kind = FeatureKind.Lake, Stamp = "lake", X = 970, Z = 808, Size = 100, Drawn = true, WaterLevel = 40 };
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            _settings.PlacedFeatures.Add(feature);
        });
        var cabin = AddCabin(794, 960);
        var asphalt = new GridRect(1101, 926, 1120, 1029);
        DrawnRoad(Region(), RoadType.Asphalt, 8, new(1110, 926), new(1110, 1028));
        var original = Region();
        var (_, strips) = OpenedStrips();
        var before = Take();
        AssertBuildMatches(Plan());
        Assert.True(ChangedIn(original, before) > 0);
        Assert.Equal(0, ChangedIn(strips, before));
        Assert.Contains(cabin, _world.Prefabs);
        AssertAreaUnchanged(new(794, 960, 826, 992), before);
        AssertAreaUnchanged(lake, before);
        Assert.Contains(feature, _settings.PlacedFeatures);
        AssertAreaUnchanged(Tile(6, 8), before);
        AssertAreaUnchanged(asphalt, before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_strip_crosses_a_wilderness_poi_road_only_if_it_has_no_other_way(bool across)
    {
        Town(6, 6, straight: true);
        Town(3, 11);
        Town(9, 11);
        Keep(AroundMiddleTown);
        for (int z = 696; z < 1256; z++)
        {
            _world.Water!.Row(z)[696..805].Fill(40);
            _world.Water.Row(z)[1145..1256].Fill(40);
            if (z < 895) _world.Water.Row(z)[805..1145].Fill(40);
        }
        var cabin = AddCabin(822, 1190);
        var line = new List<Vector2> { new(838, 1186), new(across ? 1145 : 1010, 1186) };
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            var road = new HighwayRoad
            {
                Kind = HighwayKind.Country, Type = RoadType.Gravel, Radius = 4.5f,
                Points = [.. line.Select(p => new[] { p.X, p.Y })],
            };
            GroundCaptures.Run(captures =>
            {
                var path = new RoadPath(line, RoadType.Gravel, road.Radius);
                var sampled = RoadOp.Centreline(line, 0);
                var layer = new RoadLayer(_world, Library, s, captures, StandingGround.CountFrom(_settings, s));
                layer.Lay(road, path, sampled, RoadOp.GroundWithCauseways(_world, sampled).Heights);
                return true;
            });
            _settings.PlacedWilderness.Add(new()
            {
                Name = cabin.Name, X = cabin.Position.X, Z = cabin.Position.Z, Drawn = true, Road = road,
                Prefabs = [new() { Name = cabin.Name, X = cabin.Position.X, Y = 45, Z = cabin.Position.Z }],
            });
        });
        var (count, strips) = OpenedStrips();
        Assert.Equal((1, 0), count);
        Assert.Equal(across, Enumerable.Range(840, (int)line[^1].X - 840).Any(x => !strips.Contains(x, 1186)));
        var plan = Plan();
        AssertBuildMatches(plan);
        Assert.Contains(cabin, _world.Prefabs);
        Assert.True(TownsJoined((6, 6), (3, 11)) || TownsJoined((6, 6), (9, 11)));
    }

    [Fact]
    public void A_lone_town_can_join_a_kept_highway_elsewhere()
    {
        Town(6, 6);
        Keep(AroundMiddleTown, new GridRect(700, 1400, 1250, 1550));
        DrawnRoad(Region(), RoadType.Asphalt, 8, new(600, 1450), new(1350, 1450));
        Assert.Equal((1, 0), OpenedStrips().Count);
        AssertBuildMatches(Plan());
        Assert.Contains(Enumerable.Range(0, 4).Select(d => ExitOf(6, 6, d)).Where(Paved), end => Joined(end, new(975, 1450)));
    }

    [Fact]
    public void A_town_with_an_open_exit_gets_no_strip()
    {
        Town(6, 6, straight: true);
        Town(6, 11);
        Keep(new GridRect(730, 730, 1210, 1050));
        var before = Take();
        var (count, _) = OpenedStrips();
        Assert.Equal(default, count);
        var plan = Plan();
        Assert.DoesNotContain(plan.Notes, IsWaysOpenedNote);
        AssertBuildMatches(plan);
        Assert.Equal(0, ChangedIn(Region(), before));
    }

    [Fact]
    public void A_town_with_no_way_out_gets_one_keep_area_note_and_changes_no_ground_inside()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Keep(AroundMiddleTown);
        for (int z = 696; z < 1256; z++)
            for (int x = 696; x < 1256; x++)
                if (!Tile(6, 6).Contains(x, z)) _world.Water![x, z] = 40;
        var region = Region();
        var before = Take();
        var plan = Plan();
        Assert.Single(plan.Notes, n => n.Contains("town in a Keep area got no road", StringComparison.Ordinal));
        Assert.DoesNotContain(plan.Notes, n => n.Contains("water, mountains or the edge", StringComparison.Ordinal));
        AssertBuildMatches(plan);
        Assert.Equal(0, ChangedIn(region, before));
    }

    [Fact]
    public void Undo_redo_and_cancellation_restore_the_roads_through_the_area()
    {
        var plan = PlanThreeTowns();
        var before = Take();
        using var cancel = new CancellationTokenSource();
        Assert.False(_edits.Run(_world, "Cancel build", s =>
            _stages.Highways(s, new RoadProgress(_ => cancel.Cancel()), cancel.Token)));
        Assert.IsType<OperationCanceledException>(_error);
        AssertSame(before, Take());

        AssertBuildMatches(plan);
        var after = Take();
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Two_kept_towns_get_roads_in_one_or_two_areas(bool separate)
    {
        Town(3, 6);
        Town(9, 6);
        Town(6, 11);
        if (separate) Keep(new GridRect(300, 720, 750, 1250), new GridRect(1160, 720, 1700, 1250));
        else Keep(new GridRect(300, 720, 1700, 1250));
        Assert.Equal((2, 0), OpenedStrips().Count);
        var plan = Plan();
        AssertBuildMatches(plan);
        Assert.True(TownsJoined((3, 6), (6, 11)));
        Assert.True(TownsJoined((9, 6), (6, 11)));
    }

    [Fact]
    public void Strips_avoid_cliffs_and_use_the_flat_exits()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Keep(AroundMiddleTown);
        for (int z = 700; z < 1250; z++)
            if (z < 897 || z > 1052)
                _world.Height.Row(z)[700..1250].Fill(World.MetresToHeight(85));

        var exits = _stages.ReadRoadTowns().Single(t => t.Centre == new Vector2(975, 975)).Exits;
        var (_, strips) = OpenedStrips();
        Assert.All(exits, e => Assert.Equal(e.Dir is 1 or 3, strips.OpenedExit(e.Point)));
        AssertBuildMatches(Plan());
        Assert.True(TownsJoined((1, 6), (6, 6)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_gateway_with_room_for_only_a_country_road_keeps_its_exit(bool otherHighway)
    {
        Town(1, 6);
        Town(6, 6, gateway: true);
        if (otherHighway) Town(11, 6);
        Keep(AroundMiddleTown);
        var town = _stages.ReadRoadTowns().Single(t => t.Centre == new Vector2(975, 975));
        Assert.All(town.Exits, exit =>
        {
            var side = new Vector2(-exit.Direction.Y, exit.Direction.X);
            var bank = exit.Point + exit.Direction * 8 + side * HighwayStage.HighwayRadius;
            _world.Water![(int)bank.X, (int)bank.Y] = 40;
        });

        var plan = Plan();
        Assert.All(town.Exits, exit => Assert.Contains(plan.Roads, r => r.Kind == HighwayKind.Country
            && (r.Line[0].ToVector() == exit.Point || r.Line[^1].ToVector() == exit.Point)));
        for (int i = plan.Roads.Length - 1; i >= 0; i--) Run(s => Assert.True(_stages.RemovePlannedRoad(s, i)));
        Run(s => Assert.True(_stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        Assert.Equal(HighwayKind.Country, Assert.Single(_settings.RoadPlan!.Roads).Kind);
        _settings.RoadPlan = plan;
        AssertBuildMatches(plan);
    }

    [Fact]
    public void A_gateway_with_room_for_only_a_country_road_can_join_a_highway()
    {
        Town(1, 6);
        Town(6, 6, gateway: true);
        Town(11, 6);
        Keep(AroundMiddleTown);
        var town = _stages.ReadRoadTowns().Single(t => t.Centre == new Vector2(975, 975));
        foreach (var exit in town.Exits)
        {
            var side = new Vector2(-exit.Direction.Y, exit.Direction.X);
            var bank = exit.Point + exit.Direction * 8 + side * HighwayStage.HighwayRadius;
            _world.Water![(int)bank.X, (int)bank.Y] = 40;
        }
        RoadPlanPoint[] line = [new(300, 1500), new(1650, 1500)];
        var highway = new PlannedRoad(HighwayKind.Highway, [.. line], [.. RoadOp.Centreline([.. line.Select(p => p.ToVector())], 0).Select(p => new RoadPlanPoint(p))],
            StartsAtTown: false, EndsAtTown: false);
        _settings.RoadPlan = Plan() with { Roads = [highway] };

        using var context = _stages.PrepareRoadEdit(null)!;
        int from = _stages.ReadRoadTowns().FindIndex(t => t.Centre == town.Centre);
        var result = context.JoinTownToRoad(from, 0, new(975, 1500), Cancel);

        Assert.NotNull(result);
        Assert.Equal(HighwayKind.Country, result.Roads[^1].Kind);
        Run(s => Assert.True(_stages.ApplyRoadEdit(s, context, result)));
    }

    [Fact]
    public void Water_outside_the_area_gets_its_own_note_and_does_not_ask_for_a_new_plan()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Keep(AroundMiddleTown);
        for (int z = 560; z < 1390; z++)
            for (int x = 560; x < 1390; x++)
                if (x is < 620 or >= 1330 || z is < 620 or >= 1330) _world.Water![x, z] = 90;
        _settings.Highways.Bridges = false;

        var plan = Plan();
        Assert.Equal((1, 0), OpenedStrips().Count);
        Assert.Single(plan.Notes, IsOutside);
        Assert.DoesNotContain(plan.Notes, n => n.Contains("something in the area", StringComparison.Ordinal));
        StageRun<HighwayResult> build = null!;
        Run(s => build = _stages.Highways(s, cancel: Cancel));
        Assert.Single(build.Result.Notes, IsOutside);
        Assert.DoesNotContain(build.Result.Notes, n => n.Contains("Make a new road plan", StringComparison.Ordinal));

        static bool IsOutside(string note) => note.Contains("in the way outside the area", StringComparison.Ordinal);
    }

    [Fact]
    public void A_kept_spawn_point_blocks_the_strip()
    {
        PlanThreeTowns();
        var point = ExitOf(6, 6, 0) + new Vector2(0, 110);
        var spawn = new SpawnPoint { X = _world.GridToWorld((int)point.X), Z = _world.GridToWorld((int)point.Y) };
        _world.Spawns.Add(spawn);

        var (_, strips) = OpenedStrips();
        Assert.True(strips.Contains((int)point.X, (int)point.Y));
        var before = Take();
        AssertBuildMatches(Plan());
        Assert.Contains(spawn, _world.Spawns);
        AssertAreaUnchanged(new((int)point.X - 2, (int)point.Y - 2, (int)point.X + 3, (int)point.Y + 3), before);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_old_or_edited_plan_without_a_kept_towns_roads_asks_for_a_new_plan(bool edited)
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        if (edited) Keep(AroundMiddleTown);
        var plan = Plan();
        if (edited)
        {
            for (int i = plan.Roads.Length - 1; i >= 0; i--) Run(s => Assert.True(_stages.RemovePlannedRoad(s, i)));
        }
        else
        {
            // An older planner could save a plan that contained no routes to towns in Keep areas.
            Keep(AroundMiddleTown);
            _settings.RoadPlan = plan with { Roads = [], Notes = [] };
        }

        StageRun<HighwayResult> build = null!;
        Run(s => build = _stages.Highways(s, cancel: Cancel));
        Assert.DoesNotContain(build.Result.Notes, IsWaysOpenedNote);
        Assert.Single(build.Result.Notes, n => n.Contains("Make a new road plan", StringComparison.Ordinal));
    }

    [Fact]
    public void A_shut_in_town_does_not_hide_the_other_town_groups()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Keep(AroundMiddleTown);
        for (int z = 0; z < Size; z++)
            _world.Water!.Row(z)[670..1280].Fill(90);
        var plan = Plan();
        Assert.Single(plan.Notes, n => n.Contains("town in a Keep area got no road", StringComparison.Ordinal));
        Assert.Single(plan.Notes, n => n.Contains("still in 2 groups", StringComparison.Ordinal));
    }

    [Fact]
    public void Plans_and_builds_agree_after_earlier_roads_are_kept()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        Highways(7);
        Keep(AroundMiddleTown);
        // Older saves can have a plan and generated roads at the same time.
        _settings.RoadPlan = new(7, false, [], [], []);
        var beforePreview = Take();
        using (var context = _stages.PrepareRoadEdit(null)) Assert.NotNull(context);
        AssertSame(beforePreview, Take());

        AssertBuildMatches(Plan());
        AssertBuildMatches(Plan());
        Assert.True(TownsJoined((1, 6), (6, 6)) && TownsJoined((6, 6), (11, 6)));
    }

    [Fact]
    public void A_highway_that_comes_down_cannot_hide_a_towns_need_for_a_strip()
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        int cell = KeepArea.CellOf(_world);
        int edge = (KeepArea.Box(AroundMiddleTown).Spans(Size, cell).Max(s => s.Z) + 1) * cell;
        Run(s =>
        {
            // The town's painted lane meets the shoulder of a generated highway just outside the future area.
            var lane = new List<Vector2> { new(975, 1049), new(975, edge - 5) };
            RoadOp.Draw(_world, new RoadPath(lane, RoadType.Gravel, 2), s);
            GeneratorEditState.Touch(s, _settings);
            var line = new List<Vector2> { new(800, edge + 2), new(1150, edge + 2) };
            var highway = new HighwayRoad
            {
                Kind = HighwayKind.Highway, Type = RoadType.Asphalt, Radius = HighwayStage.HighwayRadius,
                Points = [.. line.Select(p => new[] { p.X, p.Y })],
            };
            GroundCaptures.Run(captures =>
            {
                var path = new RoadPath(line, highway.Type, highway.Radius);
                var sampled = RoadOp.Centreline(line, 0);
                var layer = new RoadLayer(_world, Library, s, captures, StandingGround.CountFrom(_settings, s));
                layer.Lay(highway, path, sampled, RoadOp.GroundWithCauseways(_world, sampled).Heights);
                return true;
            });
            _settings.PlacedRoads.Add(highway);
        });
        Keep(AroundMiddleTown);
        Assert.True(Region().Contains(975, edge - 1));
        Assert.False(Region().Contains(975, edge));
        Assert.Equal(default, OpenedStrips().Count);

        var plan = Plan();
        Assert.Contains(plan.Notes, IsWaysOpenedNote);
        AssertBuildMatches(plan);
        AssertBuildMatches(Plan());
        Assert.True(TownsJoined((1, 6), (6, 6)) && TownsJoined((6, 6), (11, 6)));
    }

    private PrefabInstance AddCabin(int x, int z)
    {
        var cabin = new PrefabInstance { Name = "cabin_ways_out", Position = new(_world.GridToWorld(x), 45, _world.GridToWorld(z)) };
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            _world.Prefabs.Add(cabin);
        });
        return cabin;
    }

    private sealed class RoadProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
