using System.Numerics;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>What stands on what once a project has Keep areas, and how it comes down in any order (#1006).</summary>
public sealed partial class KeepAreaTests
{
    private void Remove(GeneratorStage stage) => Run(s => _stages.Remove(stage, s));

    private void DeleteGroup() => Run(s => new PrefabGroup(_world, Library, [.. _world.Prefabs.Where(p => p.Group is not null)], [],
        bridges: new BridgeOwners(_bridges, _settings.PlacedRoads), wilderness: _settings.PlacedWilderness).Delete(s));

    /// <summary>The records as they were before project format 7: the change of each height, and the paint from before.</summary>
    private void ToOldRecords()
    {
        foreach (var road in _settings.PlacedRoads) road.Ground = GroundRecord.WriteRuns(GroundRecord.ReadRuns(road.Ground).Select(r => r.Kind switch
        {
            4 => r with { Kind = 3, Values = [.. Enumerable.Range(0, r.Count).Select(i => r.Values[2 * i] - r.Values[2 * i + 1])] },
            5 => r with { Kind = 2, Values = [.. Enumerable.Range(0, r.Count).Select(i => r.Values[2 * i])] },
            _ => r,
        }));
    }

    /// <summary>The level ground of an organic town, without its core and its prefabs.</summary>
    private TownOutskirts Outskirts(EditSession session, GridRect land, GridRect pad, int level) => new()
    {
        Area = land,
        Ground = GroundRecord.Capture(_world, [Around(land, 40)], () => PrefabPlacer.Flatten(_world, pad, level, 25, session, library: Library)),
    };

    /// <summary>A town of the Town tool, with a street tile east of its land.</summary>
    private TownOutskirts DrawTown(GridRect land, GridRect pad, int level)
    {
        TownOutskirts town = null!;
        Run(s =>
        {
            s.TouchList(_settings.DrawnOutskirts, t => t.Clone(), GridRect.Empty);
            town = Outskirts(s, land, pad, level);
            town.Prefabs = [PlacedPrefab.Of(Add(s, Shop, pad.X0, pad.Z0, level))];
            town.Tiles = [[land.X1, land.Z0]];
            Add(s, Tile, land.X1, land.Z0, level);
            _settings.DrawnOutskirts.Add(town);
        });
        return town;
    }

    /// <summary>Takes out a town of <see cref="DrawTown"/> alone, with its street tile.</summary>
    private void TakeOut(TownOutskirts town) => Run(s =>
    {
        s.TouchList(_settings.DrawnOutskirts, t => t.Clone(), GridRect.Empty);
        s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
        // First the tile, or it holds its ground.
        _world.Prefabs.RemoveAll(p => p.Name == Tile.Name && town.Owns(PrefabPlacer.Footprint(_world, p, Library)));
        OutskirtStage.TakeDown(_world, town, s, new GroundTakeDown(_world, Library, s, PlacedGroupSites.Read(_world, Library), standing: null, kept: null,
            over: StandingGround.Find(_world, _settings, s, null)));
        _settings.DrawnOutskirts.Remove(town);
    });

    /// <summary>A town of the Towns stage with only its outskirts: a shop on level ground.</summary>
    private TownSite StageTown(GridRect land, GridRect pad, int level)
    {
        TownSite town = null!;
        Run(s =>
        {
            int order = Orders(s).Next();
            s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
            town = new() { Township = "town", Built = true, Cells = [[0, 0]], Land = [], Outskirts = Outskirts(s, land, pad, level) };
            town.Outskirts.BuildOrder = order;
            town.Outskirts.Prefabs = [PlacedPrefab.Of(Add(s, Shop, pad.X0, pad.Z0, level))];
            _settings.Sites.Add(town);
        });
        return town;
    }

    /// <summary>Takes these towns down as the Towns stage does, but leaves the roads, the POIs and the other towns.</summary>
    private void TakeDownTowns(params TownSite[] towns) => Run(s =>
    {
        StandingGround.EnsureOrder(_world, _settings, _bridges, _tunnels, s);
        s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
        Assert.Equal(towns.Length, TownSiteStage.TakeDown(_world, Library, towns, null, s, leaving: null, standing: null, over: StandingGround.Find(_world, _settings, s, null)));
    });

    /// <summary>An area far from everything, which only gives the project its order. With <paramref name="gone"/>, it is deleted again.</summary>
    private void KeepFarAway(bool gone)
    {
        Keep(new GridRect(960, 960, 1000, 1000));
        if (!gone) return;
        Remove(GeneratorStage.Features);
        Keep();
        Assert.True(StandingGround.HasOrder(_settings));
    }

    /// <summary>
    /// A project from before the Keep areas: a POI group stood while the highway was built, so the highway has a
    /// <see cref="HighwayRoad.GroundOrder"/>. The group was gone when the wilderness was built.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Where_a_group_once_stood_the_stages_come_down_in_their_order(bool area)
    {
        var bare = Take();
        Group(60, 60);
        Highway(6, new(60, 580), new(980, 640));
        DeleteGroup();
        var highway = Take();
        Poi(590, 300, -5, new(605, 331), new(605, 610));
        Assert.NotEqual(0, _settings.PlacedRoads[0].GroundOrder);
        Assert.Equal(0, _settings.PlacedWilderness[0].GroundOrder);
        if (area) Keep(new GridRect(8, 8, 40, 40));

        Remove(GeneratorStage.Wilderness);
        AssertWorld(highway, Take());
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>As above, with cuts and a new highway before everything goes.</summary>
    [Fact]
    public void Where_a_group_once_stood_cut_roads_come_out_exactly()
    {
        var bare = Take();
        Group(60, 60);
        Highway(2, new(60, 540), new(980, 540));
        DeleteGroup();
        Poi(480, 300, 0, new(495, 331), new(495, 800));
        Keep(Box);
        Remove(GeneratorStage.Highways);
        Highway(1, new(660, 60), new(660, 980));
        Keep();
        Remove(GeneratorStage.Wilderness);
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>A town of the Town tool and a tool bridge stand on a road from when the records only had the change of the ground.</summary>
    [Fact]
    public void An_old_road_under_a_drawn_town_and_a_bridge_comes_out_exactly()
    {
        var bare = Take();
        Highway(5, new(60, 520), new(980, 520));
        ToOldRecords();
        var town = DrawTown(new(690, 480, 760, 580), new(690, 505, 720, 535), 55);
        var bridge = Bridge(new BridgeLine(false, 710, 520, 4));
        Keep(Box);
        Remove(GeneratorStage.Highways);
        Keep();
        Run(s => BridgeTool.Remove(_world, _bridges, bridge, s, Library, _settings));
        TakeOut(town);
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// A new road runs over older gravel in an area, on the same paint. It keeps all its paint when the gravel road goes: also in the second of
    /// two areas, and where it runs just <paramref name="beside"/> the area with only its edge inside.
    /// </summary>
    [Theory]
    [InlineData(RoadType.Asphalt, false)]
    [InlineData(RoadType.Gravel, false)]
    [InlineData(RoadType.Gravel, true)]
    public void A_cut_road_keeps_its_paint_when_the_road_under_it_goes(RoadType type, bool beside)
    {
        var bare = Take();
        GridRect[] areas = beside ? [Box] : [new(200, 480, 280, 560), new(600, 480, 680, 560)];
        void Build()
        {
            Run(s =>
            {
                s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
                _settings.PlacedRoads.Add(Lay(s, type, 4, beside ? [new(420, 642), new(620, 642)] : [new(100, 520), new(800, 520)]));
            });
            Remove(GeneratorStage.Highways);
        }
        Keep(areas);
        Build();
        byte[] alone = [.. _world.Roads!.Data];
        Assert.Contains(alone, c => c != 0);
        for (int i = 0; i < 3; i++) _undo.Undo();

        if (beside) Poi(450, 420, 2, new(465, 420), new(500, 639));
        else Poi(610, 480, 2, new(625, 480), new(640, 560));
        Keep(areas);
        Remove(GeneratorStage.Highways);
        Build();
        Assert.Equal(beside ? 0 : 2, _settings.PlacedRoads.Count(r => r.Points.Count > 0));
        Keep();
        Remove(GeneratorStage.Wilderness);
        // The kept POI makes the second area larger, so there is more of the road outside it.
        foreach (var area in areas)
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                    Assert.True(alone[x + z * Size] == _world.Roads!.Data[x + z * Size], $"The paint changed at {x}, {z}.");
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>A highway that lies on a town of the stage only where another highway does. The town goes, and both follow.</summary>
    [Fact]
    public void Two_cut_highways_on_a_town_follow_when_it_goes()
    {
        var bare = Take();
        Run(s =>
        {
            s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
            GridRect land = new(480, 480, 640, 640);
            _settings.Sites.Add(new() { Township = "town", Built = true, Cells = [[3, 3]], Land = [], Outskirts = Outskirts(s, land, Around(land, -40), 52) });
        });
        Highway(2, new(60, 570), new(980, 480));
        Highway(-2, new(60, 570), new(520, 525));
        Keep(new GridRect(280, 560, 360, 640));
        Assert.False(Region().Keeps(_settings.Sites[0]));
        Run(s => _stages.ReplanTowns(s));
        Assert.True(StandingGround.HasTails(_settings));
        Keep();
        Run(s => _stages.ReplanTowns(s));
        Assert.Empty(_settings.PlacedRoads);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// A tail of a highway lies on a town, and the towns are planned again. The tail follows the ground.
    /// </summary>
    [Fact]
    public void A_tail_on_a_town_that_goes_follows_the_ground()
    {
        var bare = Take();
        StageTown(new(690, 470, 760, 570), new(690, 505, 720, 535), 55);
        Highway(4, new(60, 520), new(680, 520));
        Keep(Box);
        Remove(GeneratorStage.Highways);
        var town = Assert.Single(_settings.Sites);
        Assert.False(Region().Keeps(town));
        Assert.True(GroupGroundEdit.Overlaps(GroundRecord.BoundsOf(_settings.PlacedRoads[0].Tail!), GroundRecord.BoundsOf(town.Outskirts!.Ground)));
        Run(s => _stages.ReplanTowns(s));
        Assert.Empty(_settings.Sites);
        Assert.NotNull(_settings.PlacedRoads[0].Tail);
        Keep();
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>The areas move between the runs, and the project is saved and loaded in between.</summary>
    [Fact]
    public void Areas_that_move_between_runs_and_saves_leave_the_old_ground()
    {
        var bare = Take();
        _settings.GeneratedLand = _settings.Terrain.Shape.Clone();
        Highway(5, new(60, 520), new(980, 500));
        Poi(700, 600, -4, new(700, 600), new(560, 500), new(300, 640));
        GridRect[][] moves = [[Box, new(200, 440, 280, 640), new(720, 560, 800, 640)], [new(480, 480, 560, 560)], [new(240, 480, 520, 560), new(700, 400, 760, 640)]];
        for (int i = 0; i < moves.Length; i++)
        {
            Keep(moves[i]);
            Reload();
            var region = Region();
            var before = Take();
            Remove(i == 1 ? GeneratorStage.Wilderness : GeneratorStage.Highways);
            AssertKept(region, before, PrefabsIn(region), []);
            Highway(i - 2, new(330 + 20 * i, 60), new(330 + 20 * i, 980));
            Reload();
        }
        Keep();
        Remove(GeneratorStage.Wilderness);
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
    }

    private void Reload()
    {
        string path = Path.Combine(_dir, "reload" + ProjectStore.Extension);
        TestWorlds.AddLevelFile(_world);
        var before = Take();
        ProjectStore.Save(_world, path, new() { Generator = _settings, Bridges = _bridges, Tunnels = _tunnels });
        _world = ProjectStore.Load(path, out var loaded);
        (_settings, _bridges, _tunnels, _undo) = (loaded.Generator!, loaded.Bridges, loaded.Tunnels, new());
        _stages = new(_world, _settings, _data, _bridges, tunnels: _tunnels);
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        AssertWorld(before, Take());
        Assert.Equal(before.Settings, Take().Settings);
    }

    /// <summary>
    /// The order goes with the last area and tail, in the next edit of the ground. Undo brings it back, and so does a run that is
    /// cancelled.
    /// </summary>
    [Fact]
    public void The_order_ends_with_the_last_area_and_comes_back_with_undo()
    {
        var bare = Take();
        Highway(3, new(100, 520), new(900, 520));
        Poi(450, 470, 2, new(450, 480), new(520, 560));
        Assert.False(StandingGround.HasOrder(_settings));
        Keep(Box);
        Remove(GeneratorStage.Wilderness);
        Assert.True(StandingGround.HasOrder(_settings));
        Keep();
        var ordered = Take();

        Assert.False(_edits.Run(_world, "Test", s =>
        {
            _stages.Remove(GeneratorStage.Features, s);
            Assert.False(StandingGround.HasOrder(_settings));
            throw new OperationCanceledException();
        }));
        Assert.Equal(ordered.Settings, Take().Settings);

        Remove(GeneratorStage.Features);
        var ended = Take();
        Assert.DoesNotContain("\"BuildOrder\"", ended.Settings);
        Assert.Single(_settings.PlacedWilderness);
        _undo.Undo();
        Assert.Equal(ordered.Settings, Take().Settings);
        _undo.Redo();
        Assert.Equal(ended.Settings, Take().Settings);
        Remove(GeneratorStage.Highways);
        AssertWorld(bare, Take());
    }

    /// <summary>A run that is cancelled after it gave an old project its order leaves the old records as they were.</summary>
    [Fact]
    public void A_cancelled_cut_leaves_the_old_records()
    {
        Highway(5, new(60, 520), new(980, 520));
        Highway(3, new(700, 300), new(620, 560));
        ToOldRecords();
        Keep(Box);
        var before = Take();
        Assert.False(_edits.Run(_world, "Test", s =>
        {
            _stages.Remove(GeneratorStage.Highways, s);
            throw new OperationCanceledException();
        }));
        AssertWorld(before, Take());
        Assert.Equal(before.Settings, Take().Settings);
    }

    /// <summary>
    /// A tunnel on a highway east of the area, through a ridge there. A cut leaves the same ground with old records as with
    /// those of today, so the tunnel's cuttings and the paint it took away are not in them.
    /// </summary>
    [Fact]
    public void An_old_road_under_a_tunnel_is_cut_as_one_of_today()
    {
        Ground((x, _) => x is >= 720 and < 820 ? 75 : 45);
        Highway(-1, new(60, 520), new(980, 520));
        var now = Cut();
        for (int i = 0; i < 3; i++) _undo.Undo();
        ToOldRecords();
        AssertWorld(now, Cut());

        State Cut()
        {
            AddTunnel(new(660, 520.5f, 45), new(880, 520.5f, 45));
            Assert.Contains(_tunnels[0].Grounds.SelectMany(GroundRecord.ChangedHeights), c => c.X < 720);
            Keep(Box);
            Assert.False(Region().Keeps(_tunnels[0]));
            Remove(GeneratorStage.Highways);
            return Take();
        }
    }

    private void AddTunnel(TunnelPoint from, TunnelPoint to)
    {
        var road = new TunnelRoad([.. Enumerable.Range(0, 56).Select(i => new TunnelPoint(from.X + (to.X - from.X) * i / 55, from.Z, 45))], 9, 6, RoadType.Asphalt);
        var plan = Assert.Single(TunnelTool.Plan(_world, Library, _tunnels, road));
        Assert.Null(plan.Refusal);
        Run(s => TunnelTool.Add(_world, Library, _tunnels, plan, s));
    }

    /// <summary>New ground outside takes loose prefabs with it, and a tunnel's pieces are loose prefabs. One that reaches into an area stays whole.</summary>
    [Fact]
    public void A_tunnel_partly_inside_stays_whole()
    {
        Ground((x, _) => x is >= 600 and < 720 ? 75 : 45);
        AddTunnel(new(540, 520.5f, 45), new(780, 520.5f, 45));
        Keep(Box);
        var region = Region();
        Assert.True(region.Keeps(_tunnels[0]));
        var before = Take();
        string[] pieces = PrefabsIn(region);
        Assert.Equal(_tunnels[0].Prefabs.Count, pieces.Length);
        Assert.Contains(_tunnels[0].Prefabs, p => _world.WorldToGrid(p.X) > Box.X1);
        Run(s => TerrainStages().Terrain(s, new() { Seed = 5, BaseHeight = 40 }));
        AssertKept(region, before, pieces, []);
        Assert.Equal(before.Prefabs, Take().Prefabs);
    }

    /// <summary>
    /// A gravel road runs under a town of the Town tool and goes. The ground beside the town's shop slopes as in a project that
    /// never had an area: it has no cliff. The town's record follows the slope, so the old ground is back once the town is gone too.
    /// </summary>
    [Theory]
    [InlineData(5, 50, 560, false)]
    [InlineData(5, 50, 560, true)]
    [InlineData(-4, 46, 530, false)]
    [InlineData(2, 46, 560, true)]
    public void The_ground_beside_a_drawn_town_slopes_as_without_an_area(float rise, int level, int z, bool gone)
    {
        TownOutskirts Build(KeepAreaTests t)
        {
            t.Poi(300, 300, rise, new(315, 331), new(760, z));
            return t.DrawTown(new(600, 480, 780, 580), new(635, 515, 665, 545), level);
        }
        using var plain = new KeepAreaTests();
        Build(plain);
        plain.Remove(GeneratorStage.Wilderness);

        var bare = Take();
        var town = Build(this);
        KeepFarAway(gone);
        Remove(GeneratorStage.Wilderness);
        // Only the heights: without an area, the gravel stays painted where the town moved the ground.
        Assert.True(plain._world.Height.Data.AsSpan().SequenceEqual(_world.Height.Data), "The slopes differ.");
        TakeOut(town);
        AssertWorld(bare, Take());
    }

    /// <summary>The same when the town under the edge of another one goes. A highway that was built over both since only makes its own bank.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_ground_beside_a_town_slopes_when_the_one_under_it_goes(bool highway)
    {
        (TownSite Old, TownSite New) Build(KeepAreaTests t) => (t.StageTown(new(540, 480, 640, 580), new(560, 500, 630, 570), 55), t.StageTown(new(630, 480, 700, 580), new(635, 515, 665, 545), 50));
        using var plain = new KeepAreaTests();
        plain.TakeDownTowns(Build(plain).Old);

        var bare = Take();
        var towns = Build(this);
        KeepFarAway(gone: false);
        if (highway) Highway(2, new(500, 600), new(900, 480));
        TakeDownTowns(towns.Old);
        if (highway) Remove(GeneratorStage.Highways);
        if (!highway) Assert.True(plain._world.Height.Data.AsSpan().SequenceEqual(_world.Height.Data), "The slopes differ.");
        Assert.InRange(SteepestStep(new(520, 460, 720, 620)), 0, plain.SteepestStep(new(520, 460, 720, 620)) + 0.01f);
        TakeDownTowns(towns.New);
        AssertWorld(bare, Take());
    }

    /// <summary>A POI and its road stand on the land of a town that goes. The ground under the POI stays level, and slopes to its road.</summary>
    [Fact]
    public void A_POI_on_a_town_that_goes_keeps_its_level_ground()
    {
        var bare = Take();
        var town = StageTown(new(540, 480, 640, 580), new(560, 500, 630, 570), 55);
        var poi = Poi(520, 520, 0, new(535, 535), new(620, 600), new(700, 700));
        int level = _world.Height[525, 535];
        KeepFarAway(gone: false);
        var before = Take();
        TakeDownTowns(town);
        var after = Take();
        _undo.Undo();
        AssertWorld(before, Take());
        Assert.Equal(before.Settings, Take().Settings);
        _undo.Redo();
        AssertWorld(after, Take());
        Assert.Equal(after.Settings, Take().Settings);
        for (int z = 520; z < 550; z++)
            for (int x = 520; x < 550; x++) Assert.Equal(level, _world.Height[x, z]);
        Assert.InRange(SteepestStep(new(490, 490, 580, 580)), 0, 0.8f);
        Assert.Contains(poi, _settings.PlacedWilderness);
        Remove(GeneratorStage.Wilderness);
        AssertWorld(bare, Take());
    }

    /// <summary>In metres, between two cells side by side.</summary>
    private float SteepestStep(GridRect area)
    {
        int most = 0;
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
                most = Math.Max(most, Math.Max(Math.Abs(_world.Height[x, z] - _world.Height[x + 1, z]), Math.Abs(_world.Height[x, z] - _world.Height[x, z + 1])));
        return most / 257f;
    }

    /// <summary>A town of the Town tool on an older road is all that needs the order. It is deleted by hand, and the order goes with the next town.</summary>
    [Fact]
    public void The_order_ends_with_the_next_town_when_the_one_that_needs_it_is_gone()
    {
        Highway(3, new(100, 520), new(900, 520));
        var town = DrawTown(new(600, 480, 700, 580), new(635, 515, 665, 545), 50);
        KeepFarAway(gone: true);
        void Build(int z)
        {
            var plan = new TownPlan { Township = new("town", [], false, false, null, 0), Ground = 46 };
            plan.Tiles.Add(new TownTile(0, 0, 0, z));
            Run(s => DrawnTown.Build(_world, Library, plan, plan.Bounds, _settings, null, s));
        }
        Build(0);
        Assert.Equal([town], _settings.DrawnOutskirts);
        Assert.True(StandingGround.HasOrder(_settings));
        _world.Prefabs.Clear();
        Build(150);
        Assert.Empty(_settings.DrawnOutskirts);
        Assert.False(StandingGround.HasOrder(_settings));
    }

    /// <summary>The CLI runs the stages one after the other without taking anything down. What an area left when it went still goes first.</summary>
    [Theory]
    [InlineData(GeneratorStage.Highways)]
    [InlineData(GeneratorStage.Wilderness)]
    public void A_run_that_only_adds_takes_out_what_an_area_left(GeneratorStage stage)
    {
        var bare = Take();
        if (stage == GeneratorStage.Highways) Highway(4, new(60, 540), new(980, 560));
        Poi(480, 440, 6, new(495, 471), new(300, 560), new(760, 700));
        Keep(Box);
        Remove(GeneratorStage.Highways);
        Highway(5, new(660, 60), new(660, 980));
        Keep();
        if (stage == GeneratorStage.Wilderness)
        {
            Remove(stage);
            var expected = Take();
            _undo.Undo();
            _settings.Wilderness.CountScale = 0;
            WildernessResult result = null!;
            Run(s => result = new GeneratorStages(_world, _settings, _data, addOnly: true).Wilderness(s).Result);
            Assert.NotEqual(0, result.Removed);
            AssertWorld(expected, Take());
            return;
        }
        Run(s => new GeneratorStages(_world, _settings, _data, addOnly: true).Highways(s));
        AssertWorld(bare, Take());
    }
    /// <summary>
    /// A gravel road under a town of the Town tool is cut at an area, and its tail ends under the slope beside the town's shop. When the
    /// tail goes too, the slope goes down with the ground under it, as if there never was an area: also under a newer town or highway,
    /// and with the project saved in between. The old ground is back once everything is out.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("a newer town")]
    [InlineData("a newer highway")]
    [InlineData("saved")]
    public void The_slope_beside_a_town_moves_with_the_ground_under_it(string over)
    {
        void Build(KeepAreaTests t)
        {
            t.Poi(300, 300, 8, new(315, 331), new(330, 530), new(760, 545));
            t.DrawTown(new(600, 420, 860, 580), new(640, 520, 670, 550), 52);
            if (over == "a newer town") t.DrawTown(new(630, 590, 860, 660), new(640, 600, 670, 630), 48);
        }
        using var plain = new KeepAreaTests();
        Build(plain);
        plain.Remove(GeneratorStage.Wilderness);

        _settings.GeneratedLand = _settings.Terrain.Shape.Clone();
        var bare = Take();
        Build(this);
        Keep(new GridRect(504, 480, 584, 600));
        Remove(GeneratorStage.Wilderness);
        Assert.NotNull(_settings.PlacedWilderness[0].Road?.Tail);
        Assert.Contains(_settings.DrawnOutskirts, t => t.Tail is not null);
        if (over == "a newer highway") Highway(1, new(612, 60), new(612, 980));
        if (over == "saved") Reload();
        Keep();
        Remove(GeneratorStage.Wilderness);
        Assert.Empty(_settings.PlacedWilderness);
        Assert.InRange(SteepestStep(new(500, 440, 760, 640)), 0, plain.SteepestStep(new(500, 440, 760, 640)) + 0.5f);
        if (over == "a newer highway") Remove(GeneratorStage.Highways);
        // A slope made in two steps is a little shorter, but nothing of the road's 8 m is left.
        AssertClose(plain, 4);

        while (_settings.DrawnOutskirts.Count > 0) TakeOut(_settings.DrawnOutskirts[0]);
        AssertWorld(bare, Take());
        Assert.False(StandingGround.HasTails(_settings));
    }

    /// <summary>
    /// A highway and two gravel roads run under a town. The gravel roads go and leave a slope beside the town's shop. When the highway goes
    /// too, the slope goes with the ground, and still meets the town's own ground without a cliff.
    /// </summary>
    [Fact]
    public void The_slope_beside_a_town_is_made_again_when_a_highway_under_it_goes()
    {
        void Build(KeepAreaTests t)
        {
            t.Highway(6, new(610, 416), new(599, 557));
            t.Poi(251, 356, 7, new(256, 361), new(712, 332));
            t.Poi(293, 393, -2, new(298, 398), new(624, 468));
            t.DrawTown(new(548, 400, 860, 500), new(568, 420, 608, 460), 44);
        }
        using var plain = new KeepAreaTests();
        Build(plain);
        plain.Remove(GeneratorStage.Wilderness);
        plain.Remove(GeneratorStage.Highways);

        var bare = Take();
        Build(this);
        KeepFarAway(gone: false);
        Remove(GeneratorStage.Wilderness);
        Assert.NotNull(_settings.DrawnOutskirts[0].Tail);
        Remove(GeneratorStage.Highways);
        // A project without an area has cliffs here too (#975), so only the places count where it has none.
        for (int z = 350; z < 530; z++)
            for (int x = 500; x < 680; x++)
                Assert.True(SteepestStep(new(x, z, x + 1, z + 1)) <= plain.SteepestStep(new(x - 2, z - 2, x + 3, z + 3)) + 0.5f, $"There is a new step at {x}, {z}.");
        TakeOut(_settings.DrawnOutskirts[0]);
        AssertWorld(bare, Take());
    }

    /// <summary>The heights of another world, to within <paramref name="most"/> metres.</summary>
    private void AssertClose(KeepAreaTests other, float most)
    {
        var (off, at) = Enumerable.Range(250 * Size, (Size - 250) * Size).Max(i => (Math.Abs(other._world.Height.Data[i] - _world.Height.Data[i]), i));
        Assert.True(off <= most * 257, $"{off / 257f:0.00} m off at {at % Size}, {at / Size}.");
    }

    /// <summary>A POI stands on two towns. One after the other goes, and the slope beside the POI follows, as when both go at once.</summary>
    [Fact]
    public void The_slope_beside_a_POI_moves_with_the_ground_under_it()
    {
        void Build(KeepAreaTests t)
        {
            t.StageTown(new(440, 460, 800, 700), new(470, 440, 680, 650), 56);
            t.StageTown(new(440, 300, 800, 700), new(475, 445, 675, 645), 70);
            t.Poi(560, 530, 0);
            t.KeepFarAway(gone: false);
        }
        using var plain = new KeepAreaTests();
        Build(plain);
        plain.TakeDownTowns([.. Enumerable.Reverse(plain._settings.Sites)]);

        var bare = Take();
        Build(this);
        TakeDownTowns(_settings.Sites[1]);
        var poi = Assert.Single(_settings.PlacedWilderness);
        Assert.NotNull(poi.Tail);
        TakeDownTowns(_settings.Sites[0]);
        Assert.InRange(SteepestStep(new(440, 410, 720, 690)), 0, plain.SteepestStep(new(440, 410, 720, 690)) + 0.5f);
        // The towns took off 25 m in two steps.
        AssertClose(plain, 7);
        Remove(GeneratorStage.Wilderness);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// The slopes that features and groups leave beside a town or POI are apart from its own ground too, in a project with an area.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_a_feature_or_group_leaves_beside_a_prefab_is_a_slope(bool group)
    {
        var bare = Take();
        PlacedPoiGroup? under = null;
        if (group) under = Group(500, 500, stage: false);
        else Lake(560, 520, 160);
        if (group) Poi(580, 540, 6);
        else DrawTown(new(500, 480, 780, 580), new(560, 505, 590, 535), 50);
        KeepFarAway(gone: false);
        // The first edit gives the order.
        Remove(GeneratorStage.Spawns);
        Run(s => StandingGround.EnsureOrder(_world, _settings, _bridges, null, s));
        IOrderedGround item = group ? _settings.PlacedWilderness[0] : _settings.DrawnOutskirts[0];
        var own = GroundRecord.HeightsIn(item.Ground, [new(0, 0, Size, Size)], Size).Keys.ToHashSet();
        if (group) DeleteGroup();
        else Remove(GeneratorStage.Features);
        item = group ? _settings.PlacedWilderness[0] : _settings.DrawnOutskirts[0];
        Assert.NotNull(item.Tail);
        Assert.Subset(own, GroundRecord.HeightsIn(item.Ground, [new(0, 0, Size, Size)], Size).Keys.ToHashSet());
        if (group) Remove(GeneratorStage.Wilderness);
        else TakeOut(_settings.DrawnOutskirts[0]);
        AssertWorld(bare, Take());
    }

    /// <summary>
    /// A POI's gravel road runs over the gravel of an older town, at the same height, so its record had nothing of that paint. Both stood
    /// before the first area. The road stays painted when the town goes.
    /// </summary>
    [Fact]
    public void A_road_from_before_the_area_keeps_its_paint_when_a_town_under_it_goes()
    {
        StageTown(new(480, 480, 700, 640), new(500, 500, 530, 530), 50);
        Run(s =>
        {
            s.TouchList(_settings.Sites, t => t.Clone(), GridRect.Empty);
            var town = _settings.Sites[0].Outskirts!;
            var street = new GridRect(600, 560, 608, 640);
            town.Ground = GroundRecord.WriteRuns([.. GroundRecord.ReadRuns(town.Ground), .. GroundRecord.ReadRuns(GroundRecord.Capture(_world, [street], () =>
            {
                s.Touch(_world.Roads!, street);
                for (int z = street.Z0; z < street.Z1; z++) _world.Roads!.Row(z)[street.X0..street.X1].Fill((byte)RoadType.Gravel);
            }))]);
        });
        var bare = Take();
        Poi(690, 605, 0, new(690, 610), new(450, 610));
        Assert.Contains(GroundRecord.ReadRuns(_settings.PlacedWilderness[0].Road!.Ground), r => r.Kind == 5);
        Assert.DoesNotContain(GroundRecord.ReadRuns(_settings.PlacedWilderness[0].Road!.Ground), r => r.Kind == 5 && r.Z == 610 && r.X0 <= 604 && r.X0 + r.Count > 604);
        KeepFarAway(gone: false);
        TakeDownTowns(_settings.Sites[0]);
        Assert.Equal((byte)RoadType.Gravel, _world.Roads![604, 610]);
        Assert.NotEqual(0, bare.Roads[604 + 630 * Size]);
        Assert.Equal(0, _world.Roads![604, 630]);
        Remove(GeneratorStage.Wilderness);
        Assert.Equal(0, _world.Roads![604, 610]);
    }

    /// <summary>
    /// A POI from a mod that is no longer installed stands on a town that goes. Its size isn't known, so nothing levels the
    /// ground under it again: only its record holds it.
    /// </summary>
    [Fact]
    public void The_ground_under_a_POI_the_library_does_not_have_stays()
    {
        var bare = Take();
        StageTown(new(480, 480, 700, 580), new(500, 500, 640, 570), 56);
        Poi(550, 520, 0);
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            s.TouchList(_settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            string was = Shop.Name;
            _world.Prefabs.Single(p => p.Name == was && _world.WorldToGrid(p.Position.X) == 550).Name = "gone_shop";
            _settings.PlacedWilderness[0].Prefabs[0].Name = "gone_shop";
        });
        int level = _world.Height[565, 535];
        KeepFarAway(gone: false);
        TakeDownTowns(_settings.Sites[0]);
        for (int z = 520; z < 550; z++)
            for (int x = 550; x < 580; x++) Assert.Equal(level, _world.Height[x, z]);
        Remove(GeneratorStage.Wilderness);
        AssertWorld(bare, Take());
    }
}
