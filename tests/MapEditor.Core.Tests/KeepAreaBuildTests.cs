using System.Numerics;
using System.Text.Json;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>What the Generate stages build round the Keep areas, and that nothing of it goes into them (#1006).</summary>
public sealed class KeepAreaBuildTests : KeepAreaBuildBase
{
    /// <summary>Most of the map, so that anything placed at random would land in it.</summary>
    private static readonly GridRect Wide = new(700, 700, 2500, 2500);

    /// <summary>Over the coast, the edge of a town, a lake and the biome border.</summary>
    private static readonly GridRect[] Three = [new(200, 1200, 640, 1700), new(1300, 800, 1750, 1300), new(2100, 1900, 2350, 2500)];

    // ---- towns and POI groups ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_towns_and_groups_stay_out(bool organic)
    {
        _settings.Towns.Organic = organic;
        _settings.Towns.Groups = [new(_group.File.Key, _group.File.Name, _group.File.Mod, 3)];
        GridRect[] areas = [new(900, 900, 1500, 2300), new(1900, 900, 2300, 2300)];
        // Outskirts need more room.
        AssertKeepsOut(organic ? areas[..1] : areas, s =>
        {
            _stages.ReplanTowns(s);
            var built = _stages.Towns(s);
            Assert.True(built.Result.Groups > 0);
            Assert.True(built.Result.Towns.Count > 0);
            if (organic) Assert.Contains(_settings.Sites, t => t.Outskirts is not null && t.Land is { Count: > 0 });
        }, c => c.Height > 1000 && c.Items > 5);
        // What was built stays clear of the areas, so the next run does not take it for a part of them.
        var region = Region();
        Assert.DoesNotContain(_settings.Sites, region.Keeps);
        Assert.DoesNotContain(TownOutput.Groups(_world), region.Keeps);
    }

    [Fact]
    public void A_plan_made_outside_an_edit_sees_the_areas_of_now()
    {
        var cells = TownCells.Build(_world, BiomeTable.Vanilla, _library, null);
        _settings.Towns.Organic = true;
        TownPlanResult Plan() => _stages.PlanTownSites(cells, _settings.Towns, [], Cancel);
        bool In(TownPlanResult plan, KeptRegion region) => plan.SitePlan.Sites.Any(s => region.Overlaps(s.Bounds)) || plan.Towns.Any(t => region.Overlaps(t.Plan.Bounds));

        var free = Plan();
        Keep(new GridRect(700, 700, 1700, 1700));
        var region = Region();
        Assert.True(In(free, region));
        var kept = Plan();
        Assert.NotEmpty(kept.Towns);
        Assert.False(In(kept, region));
        // The saved sites from before, with the same cells the panel has kept.
        Assert.False(In(new(new([], []), _stages.PlanTowns(cells, free.SitePlan.Sites, _settings.Towns, Cancel)), region));
        // Not those of an edit that is over.
        Run(s => _stages.Spawns(s));
        Keep();
        Assert.True(In(Plan(), region));
    }

    /// <summary>The outskirts drawn on the map keep off as those that are built.</summary>
    [Fact]
    public void Drafted_outskirts_are_the_ones_that_are_built()
    {
        _settings.Towns.Organic = true;
        Run(s => _stages.ReplanTowns(s));
        var organic = _settings.Sites.First(s => s.Organic);
        OutskirtPlan Draft()
        {
            var towns = _stages.PlanTowns(TownCells.Build(_world, BiomeTable.Vanilla, _library, _settings.TerrainPlan), _settings.Sites, _settings.Towns, Cancel);
            var drafts = new List<(PlannedTown Town, OutskirtPlan Outskirts)>();
            _stages.DraftOutskirts(towns)!.Plan(new Collect(drafts), Cancel);
            return drafts.Single(d => d.Town.Site.Seed == organic.Seed).Outskirts;
        }
        // On the lot farthest from the core.
        var core = organic.Cells.Select(c => new Vector2(c[0] + 0.5f, c[1] + 0.5f) * TownSiteStage.Cell).ToList();
        var lot = Draft().Lots.Select(l => PrefabPlacer.Footprint(_world, l.Poi, _library)).MaxBy(f => core.Min(c => Geometry.Distance(f, c)));
        Keep(lot);
        var region = Region();
        var drafted = Draft();
        Assert.NotEmpty(drafted.Lots);
        Assert.DoesNotContain(drafted.Lots, l => region.Overlaps(PrefabPlacer.Footprint(_world, l.Poi, _library)));

        Run(s => _stages.Towns(s));
        Assert.Equal(drafted.Lots.Select(l => Describe(l.Poi)).Order(),
            organic.Outskirts!.Prefabs.Where(p => _library.Find(p.Name) is { IsPart: false }).Select(p => $"{p.Name} {new Int3(p.X, p.Y, p.Z)} {p.Rotation}").Order());
    }

    private sealed class Collect(List<(PlannedTown, OutskirtPlan)> into) : IProgress<(PlannedTown Town, OutskirtPlan Outskirts)>
    {
        public void Report((PlannedTown Town, OutskirtPlan Outskirts) value) => into.Add(value);
    }

    [Fact]
    public void Sites_planned_before_the_area_are_dropped_or_made_smaller_with_a_note()
    {
        _settings.Sites.AddRange([
            new() { Township = "town", Seed = 1, Cells = [[8, 8], [9, 8]] },
            new() { Township = "town", Seed = 2, Cells = [[12, 8], [13, 8], [14, 8]] },
            new() { Township = "town", Seed = 3, Cells = [[8, 16], [9, 16]] }]);
        _settings.GroupSites = [new GroupSite(_group.File.Key, _group.File.Name, 1300, 1150, 0, 130, 40)];
        var cells = TownCells.Build(_world, BiomeTable.Vanilla, _library, null);
        Keep(new GridRect(1200, 1200, 1700, 1400));
        var region = Region();
        var before = Take();

        StageRun<TownBuildResult> run = null!;
        Run(s => run = _stages.Towns(s, cells));

        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, []));
        Assert.Equal([2, 3], _settings.Sites.Select(s => s.Seed));
        Assert.All(_settings.Sites, s => Assert.True(s.Built));
        Assert.Equal([[13, 8], [14, 8]], _settings.Sites[0].Cells);
        Assert.Equal(["1 planned town was skipped: a Keep area is now too close.", "1 planned town was made smaller: a Keep area is now too close."],
            run.Result.TownNotes);
        Assert.Equal([$"{_group.File.Name} was skipped: a Keep area is now too close to its site."], run.Result.GroupNotes);
        Assert.Equal("; some groups were skipped; a Keep area was too close to some towns", GenerateSettingsText.BuildNotesShort(run.Result));
        var after = Take();
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    [Fact]
    public void Towns_and_groups_in_an_area_count_for_the_ones_asked_for()
    {
        _settings.Towns.Rows[0].Count = 3;
        _settings.Towns.Groups = [new(_group.File.Key, _group.File.Name, _group.File.Mod, 2)];
        void Build()
        {
            Run(s =>
            {
                _stages.ReplanTowns(s);
                _stages.Towns(s);
            });
            Assert.Equal((3, 2), (_settings.Sites.Count(s => s.Built), TownOutput.Groups(_world).Count));
        }
        Build();
        var town = _settings.Sites[0];
        var group = TownOutput.Groups(_world)[0];
        var stands = _world.Prefabs.First(p => p.Group == group);
        var spot = PlacedGroupSites.Footprint(_world, stands, _library);
        var core = new GridRect(town.Cells[0][0], town.Cells[0][1], town.Cells[0][0] + 1, town.Cells[0][1] + 1).Scale(TownSiteStage.Cell);
        Keep(new GridRect(core.X0 + 50, core.Z0 + 50, core.X0 + 90, core.Z0 + 90), spot);
        string cells = JsonSerializer.Serialize(town.Cells);
        _settings.Towns.Seed = 77;
        Build();
        Assert.Contains(_settings.Sites, s => JsonSerializer.Serialize(s.Cells) == cells);
        Assert.Contains(group, TownOutput.Groups(_world));
    }

    /// <summary>The group between them has blends that meet those of both others, so it is levelled again with the new one.</summary>
    [Fact]
    public void A_new_group_levels_no_group_in_an_area_again()
    {
        Array.Fill(_world.Height.Data, World.MetresToHeight(50));
        Array.Clear(_world.Water!.Data);
        Run(s => new PoiGroupPlacer(_world, _library).Place(_group, 1200, 1400, 0, s));
        Run(s => new PoiGroupPlacer(_world, _library).Place(_group, 1370, 1400, 0, s));
        Run(s =>
        {
            s.Touch(_world.Height, new GridRect(1170, 1400, 1171, 1401));
            _world.Height[1170, 1400] = World.MetresToHeight(55);
        });
        Keep(new GridRect(1160, 1390, 1180, 1410));
        var region = Region();
        Assert.True(region.Keeps(_world.Prefabs[0].Group!));
        Assert.False(region.Keeps(_world.Prefabs[2].Group!));
        _settings.GroupSites = [new GroupSite(_group.File.Key, _group.File.Name, 1540, 1400, 0, 100, 40)];
        var before = Take();
        string[] items = ItemsIn(region);

        StageRun<TownBuildResult> run = null!;
        Run(s => run = _stages.Towns(s));

        Assert.Equal(1, run.Result.Groups);
        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
    }

    [Fact]
    public void A_group_site_too_near_an_area_takes_no_feature_out()
    {
        _settings.Features.Rows.ForEach(r => r.Count = r.Kind == FeatureKind.Crater ? 1 : 0);
        Run(s => _stages.Features(s));
        var feature = Assert.Single(_settings.PlacedFeatures);
        int x = (int)feature.X, edge = feature.Reach(Size).Z1 + 16;
        _settings.GroupSites = [new GroupSite(_group.File.Key, _group.File.Name, x, edge - 30, 0, 130, 40)];
        Keep(new GridRect(x - 80, edge, x + 100, edge + 80));
        Assert.False(Region().Keeps(feature));

        StageRun<TownBuildResult> run = null!;
        Run(s => run = _stages.Towns(s));

        Assert.Equal(0, run.Result.Groups);
        Assert.Single(_settings.PlacedFeatures);
    }

    /// <summary>Without any land, the outskirts would have all the ground round the town.</summary>
    [Fact]
    public void An_organic_town_that_loses_all_its_land_gets_no_outskirts()
    {
        _settings.Sites.Add(new() { Township = "town", Seed = 1, Cells = [[10, 10]], Land = [[8, 10]] });
        Keep(new GridRect(1050, 1500, 1190, 1650));
        var cells = TownCells.Build(_world, BiomeTable.Vanilla, _library, null);
        var towns = _stages.PlanTowns(cells, _settings.Sites, _settings.Towns, Cancel);
        var drafts = new List<(PlannedTown Town, OutskirtPlan Outskirts)>();
        _stages.DraftOutskirts(towns)?.Plan(new Collect(drafts), Cancel);
        Assert.Empty(drafts);

        StageRun<TownBuildResult> run = null!;
        Run(s => run = _stages.Towns(s, cells));

        var site = Assert.Single(_settings.Sites);
        Assert.True(site.Built);
        Assert.Null(site.Outskirts);
        Assert.Equal(["1 planned town was made smaller: a Keep area is now too close."], run.Result.TownNotes);
        Assert.Empty(run.Result.GroupNotes);
        // No group was skipped, so the card doesn't say so.
        Assert.Equal("; a Keep area was too close to some towns", GenerateSettingsText.BuildNotesShort(run.Result));
    }

    /// <summary>Land in an L: a Keep area in the corner of the box round it is not part of the town.</summary>
    [Fact]
    public void An_organic_town_is_kept_for_its_land_and_not_for_the_box_round_it()
    {
        var site = new TownSite { Township = "town", Built = true, Cells = [[6, 6]], Land = [[7, 6], [8, 6], [6, 7], [6, 8]],
            Outskirts = new() { Area = new GridRect(6, 6, 9, 9).Scale(TownSiteStage.Cell) } };
        _settings.Sites.Add(site);
        _settings.KeepAreas = [KeepArea.Box(new GridRect(1210, 1210, 1340, 1340))];
        Assert.False(Region().Keeps(site));
        // Without its land, as in a project where that was lost, the box counts.
        site.Land = [];
        Assert.True(Region().Keeps(site));
    }

    // ---- water and landforms ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_features_stay_out(bool longRivers)
    {
        _settings.Features.LongRivers = longRivers;
        _settings.Features.Rows.Single(r => r.Kind == FeatureKind.River).Count = 10;
        AssertKeepsOut([Wide with { X1 = 2000 }], s =>
        {
            var run = _stages.Features(s);
            Assert.Contains(run.Result.Added, f => f.Kind == FeatureKind.Lake);
            Assert.Contains(run.Result.Added, f => f.Kind == FeatureKind.River && f.Chain != 0 == longRivers);
        }, c => c.Height > 1000 && c.Water > 1000);
    }

    [Fact]
    public void Features_in_an_area_count_for_the_ones_asked_for()
    {
        Feature Part(FeatureKind kind, int x, int chain, bool byHand) => new()
        {
            Kind = kind, Stamp = kind == FeatureKind.Lake ? "lake_01" : "river_01", X = x, Z = 1500, Size = 100, BaseHeight = 45, WaterLevel = 40, Chain = chain, ByHand = byHand, Drawn = true,
        };
        // A lake of the stage, one placed by hand, and a long river that ends in a lake.
        _settings.PlacedFeatures.AddRange([Part(FeatureKind.Lake, 900, 0, false), Part(FeatureKind.Lake, 1100, 0, true),
            Part(FeatureKind.River, 1400, 1, false), Part(FeatureKind.River, 1500, 1, false), Part(FeatureKind.Lake, 1600, 1, false)]);
        _settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = kind is FeatureKind.Lake or FeatureKind.River ? 3 : 0, ScaleMin = 1, ScaleMax = 1 })];
        Keep(new GridRect(800, 1300, 1700, 1700));
        StageRun<FeatureResult> run = null!;
        Run(s => run = _stages.Features(s));
        Assert.Equal((2, 2), (run.Result.Added.Count(f => f.Kind == FeatureKind.Lake), run.Result.Added.Count(f => f.Kind == FeatureKind.River)));
        Assert.Empty(run.Result.Shortfalls);
    }

    /// <summary>Placed by hand and taken out by new ground: they come back, but not into the area.</summary>
    [Fact]
    public void A_waiting_feature_that_would_reach_into_an_area_goes_on_waiting()
    {
        Feature Waits(int x, int chain = 0) => new() { Kind = FeatureKind.River, Stamp = "river_01", X = x, Z = 1500, Size = 128, BaseHeight = 45, WaterLevel = 40, ByHand = true, Chain = chain };
        // The first two are one long river, of which only the second reaches in. The third lies beside the area with its water 20 m off.
        _settings.PlacedFeatures.AddRange([Waits(1000, 1), Waits(1120, 1), Waits(1500), Waits(2200)]);
        _settings.Features.Rows.ForEach(r => r.Count = 0);
        AssertKeepsOut([new(1150, 1400, 1400, 1600), new(1450, 1600, 1500, 1700)], s => _stages.Features(s), c => c.Height > 100);
        Assert.Equal([false, false, true, true], _settings.PlacedFeatures.Select(f => f.Drawn));
    }

    // ---- wilderness ----

    private void Highway(float x) => Run(s =>
    {
        RoadOp.Draw(_world, new RoadPath([new Vector2(x, 100), new Vector2(x, Size - 100)], RoadType.Asphalt, 9), s);
    });

    [Fact]
    public void New_pois_and_their_roads_stay_out()
    {
        Highway(1500);
        _settings.Wilderness.CountScale = 3;
        AssertKeepsOut([Wide with { Z1 = 1450 }, Wide with { Z0 = 1600 }], s =>
        {
            _stages.Wilderness(s);
            Assert.True(_settings.PlacedWilderness.Count(p => p.Road is not null) > 3);
        }, c => c.Height > 1000 && c.Roads > 100 && c.Items > 5);
    }

    [Fact]
    public void Pois_in_an_area_count_and_get_no_road()
    {
        _settings.Wilderness.Roads = false;
        Run(s => _stages.Wilderness(s));
        Assert.Equal(24, _settings.PlacedWilderness.Count);
        Keep(Wide);
        var region = Region();
        var kept = _settings.PlacedWilderness.Where(region.Keeps).ToList();
        Assert.True(kept.Count > 4);
        Highway(600);
        _settings.Wilderness.Roads = true;
        _settings.Wilderness.Seed = 9;
        StageRun<WildernessResult> run = null!;
        Run(s => run = _stages.Wilderness(s));
        Assert.Equal(24, run.Result.Added.Count + kept.Count);
        Assert.All(kept, p => Assert.Null(p.Road));
        Assert.Contains(run.Result.Added, p => p.Road is not null);
        Assert.DoesNotContain(run.Notes, n => n.Contains("in the forest: no more room") || n.Contains("in the desert: no more room"));
    }

    /// <summary>A POI in an area has its road outside laid again from where that was cut. One without a road still gets none.</summary>
    [Fact]
    public void A_poi_in_an_area_is_joined_to_a_road_again()
    {
        ushort[] ground = [.. _world.Height.Data];
        Highway(1500);
        ushort[] withHighway = [.. _world.Height.Data];
        Run(s => _stages.Wilderness(s));
        var poi = _settings.PlacedWilderness.Where(p => p.Road is { } r && Length(r) > 200).OrderBy(p => MathF.Abs(p.Road!.Points[0][0] - 1500)).First();
        var start = poi.Road!.Points[0];
        var foot = PrefabPlacer.Footprint(_world, _library.Find(poi.Name)!, poi.X, poi.Z, poi.Rotation);
        Keep(new GridRect(foot.X0 - 40, foot.Z0 - 40, foot.X1 + 40, foot.Z1 + 40));
        var region = Region(forRoads: true);
        Assert.True(region.Keeps(poi));
        Assert.False(region.Contains(1500, (int)start[1]));
        var before = Take();
        string[] items = ItemsIn(region);
        for (int seed = 20; seed < 23; seed++)
        {
            _settings.Wilderness.Seed = seed;
            Run(s => _stages.Wilderness(s));
            Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
            Assert.True(LeadsToHighway(start), $"The road of the POI ends at the area with seed {seed}.");
            // The new part is an entry of its own, which the next run takes down.
            Assert.Single(_settings.PlacedWilderness, p => p.Prefabs.Count == 0 && p.Road is { } r && r.Points.Any(q => MathF.Abs(q[0] - 1500) < 12));
        }
        Keep();
        _settings.Wilderness.Amount = 0;
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Empty(_settings.PlacedWilderness);
        Assert.True(withHighway.AsSpan().SequenceEqual(_world.Height.Data), "The ground is not as it was before the POIs.");
        Assert.NotEqual(ground, withHighway);

        static float Length(HighwayRoad r) => r.Points.Zip(r.Points.Skip(1), (a, b) => Vector2.Distance(new(a[0], a[1]), new(b[0], b[1]))).Sum();
    }

    /// <summary>High ground with steep sides lies ahead, so the new road has to turn sooner than it does elsewhere.</summary>
    [Fact]
    public void The_road_of_a_poi_in_an_area_turns_where_there_is_room()
    {
        Highway(1500);
        Run(s => _stages.Wilderness(s));
        // One whose road is the only one that leaves its area.
        GridRect area = default;
        HighwayStage.Exit end = null!;
        var poi = _settings.PlacedWilderness.Where(p => p.Road is { } r && MathF.Abs(r.Points[0][0] - 1500) > 200).First(p =>
        {
            var foot = PrefabPlacer.Footprint(_world, _library.Find(p.Name)!, p.X, p.Z, p.Rotation);
            Keep(area = new(foot.X0 / 8 * 8 - 40, foot.Z0 / 8 * 8 - 40, foot.X1 / 8 * 8 + 48, foot.Z1 / 8 * 8 + 48));
            var ends = HighwayStage.WithKeptRoads(_world, _library, [], new(Region(forRoads: true), [], [p])).SelectMany(t => t.Exits).ToList();
            end = ends.FirstOrDefault()!;
            return ends.Count == 1;
        });
        Run(s => _stages.Remove(GeneratorStage.Wilderness, s));
        Assert.Same(poi, Assert.Single(_settings.PlacedWilderness));
        var hill = end.Point + end.Direction * 55;
        for (int z = (int)hill.Y - 40; z < hill.Y + 40; z++)
            for (int x = (int)hill.X - 40; x < hill.X + 40; x++)
                if (Vector2.Distance(new(x, z), hill) < 30) _world.Height[x, z] += World.MetresToHeight(20);
        var region = Region(forRoads: true);
        Assert.True(region.Keeps(poi));
        var before = Take();
        string[] items = ItemsIn(region);
        _settings.Wilderness.Seed = 20;
        Run(s => _stages.Wilderness(s));
        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
        Assert.True(LeadsToHighway(poi.Road!.Points[0]));
    }

    /// <summary>A new gravel road can end on a kept road where that ends at the edge.</summary>
    [Fact]
    public void Gravel_roads_of_new_pois_join_the_end_of_a_kept_road()
    {
        var area = new GridRect(1300, 1300, 1600, 1600);
        Keep(area);
        Run(s => RoadOp.Draw(_world, new RoadPath([new Vector2(1450, 1400), new Vector2(1450, 1600)], RoadType.Asphalt, 8), s));
        for (int z = 1600; z < 1700; z++)
            for (int x = 1400; x < 1500; x++) _world.Roads![x, z] = 0;
        var region = Region(forRoads: true);
        var before = Take();
        Run(s => _stages.Wilderness(s));
        Assert.Equal((0, 0), Changes(region, before, []) is var c ? (c.Height, c.Roads) : default);
        Assert.Contains(_settings.PlacedWilderness, p => p.Road is { } r && Vector2.Distance(new(r.Points[^1][0], r.Points[^1][1]), new(1450, 1600)) < 2);
        Assert.Contains(Enumerable.Range(1440, 20), x => RoadPaint.IsRoad(_world.Roads![x, 1601]));
    }

    /// <summary>
    /// Roads go over a lake or river that stays, as they do over any other. Else one that crosses the map would cut the towns off from each
    /// other. New POIs stay off it.
    /// </summary>
    [Fact]
    public void A_feature_that_stays_keeps_roads_out_of_the_drawn_area_only()
    {
        Run(s => _stages.Features(s));
        var lake = _settings.PlacedFeatures.First(f => f.Kind == FeatureKind.Lake && f.Water.Count > 0);
        Keep(new GridRect((int)lake.X, (int)lake.Z, (int)lake.X + 40, (int)lake.Z + 40));
        KeptRegion all = Region(), roads = Region(forRoads: true);
        Assert.True(all.Keeps(lake) && roads.Keeps(lake));
        Assert.True(all.Contains((int)lake.X - 10, (int)lake.Z));
        Assert.False(roads.Contains((int)lake.X - 10, (int)lake.Z));
        Assert.True(roads.Contains((int)lake.X + 10, (int)lake.Z + 10));
        // It is never more than what stays for the other stages.
        Assert.All(roads.Rectangles(new GridRect(0, 0, Size, Size)), r => Assert.Equal((r.X1 - r.X0) * (r.Z1 - r.Z0), all.Rectangles(r).Sum(a => (a.X1 - a.X0) * (a.Z1 - a.Z0))));
    }

    /// <summary>
    /// A bridge, a road and a POI over a lake that stays, well outside the drawn area. A road stage and its Remove button take them down, as
    /// those only keep out of the lake in the area. The other stages leave them where they are.
    /// </summary>
    [Theory]
    [InlineData("run")]
    [InlineData("remove")]
    public void What_the_road_stages_built_on_a_lake_that_stays_can_go(string how)
    {
        Run(s => _stages.Features(s));
        var lake = _settings.PlacedFeatures.First(f => f.Kind == FeatureKind.Lake && f.Water.Count > 0);
        int x = (int)lake.X / 8 * 8, z = (int)lake.Z / 8 * 8;
        Keep(new GridRect(x, z, x + 40, z + 40));
        var before = Take();
        HighwayRoad bridge = null!, road = null!, gravel = null!;
        WildernessPoi poi = null!;
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            bridge = BridgeOp.Build(_world, new BridgePlan(BridgeKit.From(_library)!, AlongZ: true, x - 36, z - 24, 5, 40), s);
            GroundCaptures.Run(captures =>
            {
                var layer = new RoadLayer(_world, _library, s, captures, StandingGround.CountFrom(_settings, s));
                HighwayRoad Lay(int at)
                {
                    List<Vector2> line = [.. Enumerable.Range(0, 60).Select(i => new Vector2(at, z - 120 + i * 4))];
                    var laid = new HighwayRoad { Kind = HighwayKind.Country, Type = RoadType.Gravel, Radius = 3, Points = [[at, z - 120], [at, z + 116]] };
                    layer.Lay(laid, new RoadPath(line, RoadType.Gravel, 3), line, [.. RoadOp.GroundWithCauseways(_world, line).Heights.Select(h => h + 1)]);
                    return laid;
                }
                (road, gravel) = (Lay(x - 60), Lay(x - 50));
                return true;
            });
            s.TouchList(_world.Prefabs, p => p.Clone(), new GridRect(0, 0, Size, Size));
            var cabin = new PrefabInstance { Name = "cabin_01", Position = new Int3(_world.GridToWorld(x - 30), 45, _world.GridToWorld(z - 70)) };
            _world.Prefabs.Add(cabin);
            poi = new() { Name = cabin.Name, X = cabin.Position.X, Z = cabin.Position.Z, Drawn = true, Road = gravel, Prefabs = [new() { Name = cabin.Name, X = cabin.Position.X, Y = 45, Z = cabin.Position.Z }] };
            _settings.PlacedRoads.AddRange([bridge, road]);
            _settings.PlacedWilderness.Add(poi);
        });
        KeptRegion all = Region(), roads = Region(forRoads: true);
        Assert.True(all.Keeps(lake) && all.Keeps(bridge) && all.Keeps(poi));
        Assert.True(roads.Keeps(lake));
        Assert.False(roads.Keeps(bridge) || roads.Keeps(poi));

        Run(s =>
        {
            if (how == "run") _stages.HighwaysIgnoringPlan(s);
            else
            {
                _stages.Remove(GeneratorStage.Wilderness, s);
                Assert.Empty(_settings.PlacedWilderness);
                _stages.Remove(GeneratorStage.Highways, s);
            }
        });
        Assert.Empty(_settings.PlacedRoads);
        Assert.Empty(_settings.PlacedWilderness);
        var now = Take();
        Assert.Equal(before.Prefabs, now.Prefabs);
        Assert.True(before.Height.AsSpan().SequenceEqual(now.Height), "The ground is not as it was.");
        Assert.True(before.Roads.AsSpan().SequenceEqual(now.Roads), "Some of a road is left.");
        Assert.True(before.Water.AsSpan().SequenceEqual(now.Water), "The water is not as it was.");
    }

    /// <summary>What a cut left of a POI holds no place, although its old spot is saved with it.</summary>
    [Fact]
    public void What_a_cut_left_of_a_poi_is_not_a_poi()
    {
        Highway(1500);
        Run(s => _stages.Wilderness(s));
        // The middle of a long gravel road, away from the POIs.
        var middle = _settings.PlacedWilderness.Where(p => p.Road is { Points.Count: > 30 }).Select(p => p.Road!.Points[p.Road.Points.Count / 2])
            .First(at => _world.Prefabs.All(p => Geometry.Distance(PrefabPlacer.Footprint(_world, p, _library), new(at[0], at[1])) > 150));
        Keep(new GridRect((int)middle[0] - 4, (int)middle[1] - 4, (int)middle[0] + 4, (int)middle[1] + 4));
        _settings.Wilderness.CountScale = 40;
        Run(s => _stages.Wilderness(s));
        var left = Assert.Single(_settings.PlacedWilderness, WildernessStage.IsLeftover);
        int x = _world.WorldToGrid(left.X) / WildernessStage.Cell, z = _world.WorldToGrid(left.Z) / WildernessStage.Cell;
        Assert.Contains(_settings.PlacedWilderness, p => p.Prefabs.Count > 0
            && (_world.WorldToGrid(p.X) / WildernessStage.Cell, _world.WorldToGrid(p.Z) / WildernessStage.Cell) == (x, z));
    }

    [Fact]
    public void A_waiting_poi_too_near_an_area_goes_on_waiting()
    {
        WildernessPoi Waits(int x) => new() { Name = "cabin_01", X = _world.GridToWorld(x), Z = _world.GridToWorld(1500), ByHand = true };
        // 15 m from the edge, where the bank would go in, and 20 m from it.
        _settings.PlacedWilderness.AddRange([Waits(1155), Waits(1420)]);
        _settings.Wilderness.CountScale = 0;
        AssertKeepsOut([new(1200, 1400, 1400, 1600)], s => _stages.Wilderness(s), c => c.Height > 10);
        Assert.Equal([false, true], _settings.PlacedWilderness.Select(p => p.Drawn));
        Run(s => Assert.Contains("Could not put cabin_01 back because it is too close to a Keep area.", _stages.Wilderness(s).Notes));
    }

    // ---- spawns ----

    [Fact]
    public void Spawn_points_stay_out_by_road_and_as_top_up()
    {
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(new() { Name = "trader_rekt", Position = new(_world.GridToWorld(1500), 47, _world.GridToWorld(900)) });
            _world.Prefabs.Add(new() { Name = "cabin_01", Position = new(_world.GridToWorld(1700), 47, _world.GridToWorld(920)) });
        });
        var road = new HighwayRoad { Kind = HighwayKind.Country, Type = RoadType.Gravel, Radius = 2 };
        for (int x = 1650; x <= 1950; x += 10) road.Points.Add([x, 915]);
        _settings.PlacedWilderness.Add(new() { Name = "cabin_01", Drawn = true, Road = road, RoadOrder = 1 });
        int byRoad = 0;
        AssertKeepsOut([Wide], s =>
        {
            var run = _stages.Spawns(s);
            if (_settings.KeepAreas.Count == 0) byRoad = run.Result.ByRoad;
            else Assert.Equal((0, 20), (run.Result.ByRoad, run.Result.TopUp));
        }, c => c.Items > 5);
        Assert.True(byRoad > 0);
    }

    [Fact]
    public void Spawn_points_in_an_area_count_for_the_minimum_and_the_maximum()
    {
        _settings.Spawns.Min = 8;
        Run(s => _stages.Spawns(s));
        Assert.Equal(8, _world.Spawns.Count);
        Keep(Wide);
        var region = Region();
        int kept = _world.Spawns.Count(p => region.Contains(_world, p));
        Assert.InRange(kept, 3, 8);
        (_settings.Spawns.Seed, _settings.Spawns.Min) = (5, 12);
        StageRun<SpawnResult> run = null!;
        Run(s => run = _stages.Spawns(s));
        Assert.Equal((12, 12 - kept), (_world.Spawns.Count, run.Result.Added));
        (_settings.Spawns.Min, _settings.Spawns.Max) = (12, kept);
        Run(s => run = _stages.Spawns(s));
        Assert.Equal((kept, 0), (_world.Spawns.Count, run.Result.Added));
    }

    // ---- tool bridges ----

    /// <summary>The ground beside the bridges falls away on the new terrain, so they get the longest ramps they can have.</summary>
    [Fact]
    public void Tool_bridges_built_again_beside_an_area_change_nothing_in_it()
    {
        var kit = BridgeKit.From(_library)!;
        // Their ramps now end 100 m or more from the areas, which the longest ramps would reach or just miss.
        foreach (int x in new[] { 1100, 2000 })
            Run(s => BridgeTool.Add(_world, kit, _bridges, new BridgeLine(false, 1400, x, 6), BridgeTool.AutoY(_world, new BridgeLine(false, 1400, x, 6)) + 2, s));
        var reach = BridgeTool.RebuildArea(_bridges[0], Size);
        var clear = BridgeTool.RebuildArea(_bridges[1], Size);
        Keep(new GridRect(reach.X1 - 24, 1300, reach.X1 + 100, 1500), new GridRect(clear.X1 + 8, 1300, clear.X1 + 100, 1500));
        var region = Region();
        Assert.Equal([true, false], _bridges.Select(region.Keeps));
        var before = Take();
        string[] items = ItemsIn(region);
        // Ground lowered by hand all round, up to the areas.
        Run(s =>
        {
            s.Touch(_world.Height, new GridRect(700, 1200, 2700, 1600));
            for (int z = 1200; z < 1600; z++)
                for (int x = 700; x < 2700; x++)
                    if (!region.Contains(x, z)) _world.Height[x, z] -= World.MetresToHeight(12);
        });
        _settings.Features.Rows.ForEach(r => r.Count = 0);
        StageRun<FeatureResult> run = null!;
        Run(s => run = _stages.Features(s));
        Assert.Equal(1, run.Changes.BridgesRebuilt + run.Changes.BridgesDropped);
        Assert.Equal((0, 0, 0, 0, 0), Changes(region, before, items));
    }

    // ---- everything ----

    /// <summary>Areas over a coast, a lake, the border of two biomes and a part of a town, and every stage in order, with other seeds.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void All_stages_in_order_leave_the_areas_alone(int seed)
    {
        _settings.Towns.Organic = seed == 2;
        _settings.Features.LongRivers = seed == 2;
        _settings.BiomeMode = seed == 2 ? TerrainBiomeMode.AllBiomes : TerrainBiomeMode.ByHeight;
        GeneratorRunner.Run(_world, _settings, _data, GeneratorRunner.Order, cancel: Cancel);
        var town = _settings.Sites.First(s => s.Built).Bounds;
        var lake = _settings.PlacedFeatures.First(f => f.Kind == FeatureKind.Lake && f.Water.Count > 0);
        Keep([.. Three, new GridRect(town.X0 - 30, town.Z0 - 30, town.X0 + 60, town.Z0 + 60), new GridRect((int)lake.X, (int)lake.Z, (int)lake.X + 150, (int)lake.Z + 60)]);
        _settings.Terrain.Seed = _settings.Towns.Seed = _settings.Features.Seed = _settings.Wilderness.Seed = _settings.Spawns.Seed = _settings.Highways.Seed = seed + 50;

        foreach (var stage in GeneratorRunner.Order)
        {
            var region = Region(forRoads: stage is GeneratorStage.Highways or GeneratorStage.Wilderness);
            Assert.Contains(_settings.PlacedFeatures, region.Keeps);
            Assert.Contains(_settings.Sites, region.Keeps);
            var before = Take();
            string[] items = ItemsIn(region);
            Run(s =>
            {
                switch (stage)
                {
                    case GeneratorStage.Terrain: _stages.Terrain(s); break;
                    case GeneratorStage.TownSites: _stages.ReplanTowns(s); _stages.Towns(s); break;
                    case GeneratorStage.Features: _stages.Features(s); break;
                    case GeneratorStage.Highways: _stages.Highways(s); break;
                    case GeneratorStage.Wilderness: _stages.Wilderness(s); break;
                    default: _stages.Spawns(s); break;
                }
            });
            Assert.Equal((stage, (0, 0, 0, 0, 0)), (stage, Changes(region, before, items)));
        }
    }

    /// <summary>
    /// A town and a lake that stay are not the ones for the new ground, so Generate remaining makes those stages again. It has nothing
    /// to ask, as nothing outside is left to take down.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void After_new_ground_everything_outside_still_has_to_be_made(bool inArea)
    {
        GeneratorRunner.Run(_world, _settings, _data, GeneratorRunner.Order, cancel: Cancel);
        Assert.Empty(GeneratorPlan.Remaining(_settings, Mixer));
        var cell = _settings.Sites.First(s => s.Built).Cells[0];
        var town = new GridRect(cell[0], cell[1], cell[0] + 1, cell[1] + 1).Scale(TownSiteStage.Cell);
        var lake = _settings.PlacedFeatures.First(f => f.Kind == FeatureKind.Lake && f.Water.Count > 0);
        Keep(new GridRect(town.X0 + 50, town.Z0 + 50, town.X0 + 90, town.Z0 + 90), new GridRect((int)lake.X, (int)lake.Z, (int)lake.X + 60, (int)lake.Z + 60));
        int towns = _settings.Sites.Count(s => s.Built);
        _settings.Terrain.Seed = 51;
        // The selected area is the whole map.
        Run(s => _stages.Terrain(s, area: inArea ? new GridRect(0, 0, Size, Size) : null));
        Assert.InRange(_settings.Sites.Count(s => s.Built), 1, towns - 1);
        Assert.Contains(_settings.PlacedFeatures, f => f.Drawn);
        Assert.Equal(GeneratorRunner.Order.Skip(1), GeneratorPlan.Remaining(_settings, Mixer));
        Assert.Equal((0, 0, false), _stages.TownsToTakeDown());

        int kept = _settings.Sites.Count(s => s.Built);
        Run(s =>
        {
            _stages.ReplanTowns(s);
            _stages.Towns(s);
        });
        Assert.True(_settings.Sites.Count(s => s.Built) > kept);
        Assert.Equal(GeneratorRunner.Order.Skip(2), GeneratorPlan.Remaining(_settings, Mixer));

        // No more towns are asked for than those that stay: the stage is done, and not run without a result.
        foreach (var row in _settings.Towns.Rows) row.Count = 0;
        _settings.Towns.Groups = [];
        Keep(new GridRect(0, 0, Size, Size));
        Run(s => _stages.ReplanTowns(s));
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(_settings, GeneratorStage.TownSites));
    }

    /// <summary>The command line runs the same stages, without taking anything down.</summary>
    [Fact]
    public void A_run_that_only_adds_stays_out_too()
    {
        Keep(Three);
        foreach (var stage in GeneratorRunner.Order)
        {
            var region = Region(forRoads: stage is GeneratorStage.Highways or GeneratorStage.Wilderness);
            var before = Take();
            string[] items = ItemsIn(region);
            GeneratorRunner.Run(_world, _settings, _data, [stage], cancel: Cancel);
            Assert.Equal((stage, (0, 0, 0, 0, 0)), (stage, Changes(region, before, items)));
        }
        Assert.Contains(_settings.Sites, s => s.Built);
        Assert.NotEmpty(_settings.PlacedFeatures);
        Assert.NotEmpty(_settings.PlacedWilderness);
    }

    // ---- the guard ----

    private void Guarded(Action<EditSession> edit, string? message, Action<EditSession>? earlier = null)
    {
        bool ok = _edits.Run(_world, "Test", s =>
        {
            earlier?.Invoke(s);
            var guard = KeptGuard.Start(_world, Region(), s, _library);
            edit(s);
            guard!.Check();
        });
        Assert.Equal(message is null, ok);
        if (message is not null) Assert.Contains(message, Assert.IsType<InvalidOperationException>(_error).Message);
    }

    [Fact]
    public void The_guard_finds_a_change_of_any_kind_and_only_in_the_areas()
    {
        Assert.True(KeptGuard.On);
        Assert.Null(KeptGuard.Start(_world, null, new EditSession("Test", _world), _library));
        Keep(new GridRect(1200, 1200, 1400, 1400));
        void Set<T>(EditSession s, Grid<T> grid, int x, int z, T value) where T : unmanaged
        {
            s.Touch(grid, new GridRect(x, z, x + 1, z + 1), Size / grid.Width);
            grid[x, z] = value;
        }
        Guarded(s => Set(s, _world.Height, 1300, 1300, (ushort)1), "changed the ground");
        Guarded(s => Set(s, _world.Water!, 1399, 1399, (byte)9), "changed the water");
        Guarded(s => Set(s, _world.Roads!, 1200, 1200, (byte)1), "changed the road");
        Guarded(s => Set(s, _world.Biomes!.Indices, 1300 / Biome, 1300 / Biome, (byte)0), "changed the biome");
        Guarded(s => Set(s, _world.Radiation!, 1300 / 32, 1300 / 32, (byte)255), "changed the radiation");
        Guarded(s =>
        {
            s.TouchList(_world.Spawns, p => p.Clone(), GridRect.Empty);
            _world.Spawns.Add(new() { X = _world.GridToWorld(1300), Z = _world.GridToWorld(1300) });
        }, "added a spawn point");
        Run(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(new() { Name = "cabin_01", Position = new(_world.GridToWorld(1300), 40, _world.GridToWorld(1300)) });
        });
        Guarded(s =>
        {
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs[0].ExtraAttributes.Add(new("note", "new"));
        }, "removed cabin_01");
        Guarded(s =>
        {
            Set(s, _world.Height, 1400, 1300, (ushort)1);
            Set(s, _world.Water!, 1300, 1199, (byte)9);
            Set(s, _world.Biomes!.Indices, 1192 / Biome, 1300 / Biome, (byte)0);
        }, null);
        // An earlier part of the same edit is not its business, but what comes after that is.
        Guarded(_ => { }, null, earlier: s => Set(s, _world.Height, 1300, 1300, (ushort)2));
        Guarded(s => Set(s, _world.Height, 1301, 1300, (ushort)3), "changed the ground", earlier: s => Set(s, _world.Height, 1300, 1300, (ushort)3));
    }

    /// <summary>A highway drawn into an area stops the edit, as any other change there does.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Highways_are_guarded(bool plan)
    {
        Run(s => _stages.ReplanTowns(s));
        Run(s => _stages.Towns(s));
        Keep(new GridRect(1300, 300, 1800, 2800));
        Assert.False(_edits.Run(_world, "Test", s =>
        {
            void Draw(double _)
            {
                s.Touch(_world.Height, new GridRect(1500, 1500, 1501, 1501));
                _world.Height[1500, 1500]++;
            }
            if (plan) _stages.PlanRoads(s, progress: new Direct(Draw));
            else _stages.HighwaysIgnoringPlan(s, new Direct(Draw));
        }));
        Assert.Contains("changed the ground", Assert.IsType<InvalidOperationException>(_error).Message);
    }

    private sealed class Direct(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
