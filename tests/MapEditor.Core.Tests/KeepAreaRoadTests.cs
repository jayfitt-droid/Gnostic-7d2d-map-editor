using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Highways, road plans and their edits beside Keep areas, and the kept roads that new ones go on from (#1006).</summary>
public sealed partial class KeepAreaRoadTests
{
    private const int Size = 2048;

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

    private readonly World _world = TestWorlds.Flat(Size, water: true, roads: true);
    private readonly GeneratorSettings _settings = new() { Highways = { Seed = 7 } };
    private readonly List<PlacedBridge> _bridges = [];
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly UndoStack _undo = new(4L << 30);
    private readonly EditRunner _edits;
    private readonly GeneratorStages _stages;
    private Exception? _error;

    public KeepAreaRoadTests()
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = World.MetresToHeight(45 + 5 * MathF.Sin(x / 70f) + 4 * MathF.Cos(z / 55f));
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        _stages = new(_world, _settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla), _bridges, tunnels: _tunnels);
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // ---- the world ----

    private static GridRect Tile(int x, int z) => new(x * 150, z * 150, x * 150 + 150, z * 150 + 150);

    private void Town(int x, int z, bool gateway = false, bool straight = false)
    {
        var tile = Tile(x, z);
        for (int cz = tile.Z0; cz < tile.Z1; cz++) _world.Height.Row(cz)[tile.X0..tile.X1].Fill(World.MetresToHeight(45));
        _world.Prefabs.Add(new()
        {
            Name = gateway ? "rwg_tile_gateway_straight" : straight ? "rwg_tile_downtown_straight" : "rwg_tile_downtown_intersection",
            Position = new Int3(_world.GridToWorld(tile.X0), 45, _world.GridToWorld(tile.Z0)),
        });
    }

    private void Run(Action<EditSession> edit) => Assert.True(_edits.Run(_world, "Test", edit), _error?.ToString());

    private void Keep(params GridRect[] boxes) => Keep([.. boxes.Select(KeepArea.Box)]);

    private void Keep(List<KeepArea> areas) => Run(s =>
    {
        GeneratorEditState.Touch(s, _settings);
        _settings.KeepAreas = areas;
    });

    private KeptRegion Region() => KeptRegion.Find(_world, _settings, _bridges, Library, StampLibrary.Empty, rebuilds: true, tunnels: _tunnels, forRoads: true)!;

    private StageRun<HighwayResult> Highways(int seed)
    {
        StageRun<HighwayResult> run = null!;
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            _settings.Highways.Seed = seed;
            run = _stages.HighwaysIgnoringPlan(s, cancel: Cancel);
        });
        return run;
    }

    private RoadPlan Plan(int? seed = null)
    {
        Run(s => _stages.PlanRoads(s, seed, cancel: Cancel));
        return _settings.RoadPlan!;
    }

    /// <summary>A road drawn by hand, that new ground took away again outside the areas.</summary>
    private void DrawnRoad(KeptRegion region, RoadType type, float width, params Vector2[] points)
    {
        ushort[] ground = [.. _world.Height.Data];
        Run(s => RoadOp.Draw(_world, new RoadPath(points, type, width), s));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!region.Contains(x, z)) (_world.Height[x, z], _world.Roads![x, z]) = (ground[x + z * Size], 0);
    }

    // ---- what the tests look at ----

    private sealed record State(ushort[] Height, byte[] Roads, byte[] Water, string[] Prefabs, string Settings);

    private State Take() => new([.. _world.Height.Data], [.. _world.Roads!.Data], [.. _world.Water!.Data],
        [.. _world.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}")], JsonSerializer.Serialize(_settings));

    private static void AssertSame(State expected, State now)
    {
        Assert.True(expected.Height.AsSpan().SequenceEqual(now.Height), "The heights differ.");
        Assert.True(expected.Roads.AsSpan().SequenceEqual(now.Roads), "The roads differ.");
        Assert.True(expected.Water.AsSpan().SequenceEqual(now.Water), "The water differs.");
        Assert.Equal(expected.Prefabs, now.Prefabs);
        Assert.Equal(expected.Settings, now.Settings);
    }

    /// <summary>The cells of the areas that differ.</summary>
    private int ChangedIn(KeptRegion region, State before)
    {
        int changed = 0;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (region.Contains(x, z) && x + z * Size is var i && (before.Height[i] != _world.Height.Data[i]
                    || before.Roads[i] != _world.Roads!.Data[i] || before.Water[i] != _world.Water!.Data[i])) changed++;
        return changed;
    }

    private bool Paved(Vector2 p) => RoadPaint.IsRoad(_world.Roads![(int)p.X, (int)p.Y]);

    /// <summary>Whether road paint leads from one place to the other.</summary>
    private bool Joined(Vector2 from, Vector2 to)
    {
        Assert.True(Paved(from), $"There is no road at {from}.");
        var seen = new HashSet<(int X, int Z)> { ((int)from.X, (int)from.Y) };
        var open = new Stack<(int X, int Z)>(seen);
        while (open.TryPop(out var c))
        {
            if (c == ((int)to.X, (int)to.Y)) return true;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (c.X + dx is >= 0 and < Size && c.Z + dz is >= 0 and < Size && RoadPaint.IsRoad(_world.Roads![c.X + dx, c.Z + dz])
                        && seen.Add((c.X + dx, c.Z + dz))) open.Push((c.X + dx, c.Z + dz));
        }
        return false;
    }

    /// <summary>
    /// No gap in the paint and no step along the middle of a road from 12 m inside the edge to 8 m outside, at a point where the road
    /// crosses the edge on the way out of the area.
    /// </summary>
    private void AssertJoint(Vector2 edge, Vector2 way, float half = 0, int back = 12)
    {
        way = Vector2.Normalize(way);
        var across = new Vector2(-way.Y, way.X);
        foreach (float side in new[] { 0, -half, half })
        {
            float? last = null;
            for (int d = -back; d <= 8; d++)
            {
                var p = edge + way * d + across * side;
                Assert.True(Paved(p), $"No road at {p}, {d} m from the edge.");
                float height = World.HeightToMetres(_world.Height[(int)p.X, (int)p.Y]);
                if (last is { } l) Assert.True(MathF.Abs(height - l) < 0.35f, $"A step of {height - l} m at {p}, {d} m from the edge.");
                last = height;
            }
        }
    }

    /// <summary>The middle of the road where it leaves an area over a side of a box, or null.</summary>
    private float MiddleAlong(int from, int to, Func<int, Vector2> at)
    {
        var road = Enumerable.Range(from, to - from).Where(i => Paved(at(i))).ToList();
        Assert.NotEmpty(road);
        Assert.Equal(road.Count, road[^1] - road[0] + 1);
        return (road[0] + road[^1] + 1) / 2f;
    }

    /// <summary>
    /// The edit changes nothing in the areas, also after Undo and Redo and when it is cancelled partway. Without the areas it does.
    /// </summary>
    private void AssertKeepsOut(GridRect[] areas, Action<EditSession> edit)
    {
        Keep(areas);
        var region = Region();
        var before = Take();
        Keep();
        Run(edit);
        Assert.True(ChangedIn(region, before) > 1000, "Without the areas no road was built there.");
        _undo.Undo();
        _undo.Undo();
        AssertSame(before, Take());

        Assert.False(_edits.Run(_world, "Test", s =>
        {
            edit(s);
            throw new OperationCanceledException();
        }));
        Assert.IsType<OperationCanceledException>(_error);
        AssertSame(before, Take());

        Run(edit);
        Assert.Equal(0, ChangedIn(region, before));
        var after = Take();
        _undo.Undo();
        AssertSame(before, Take());
        _undo.Redo();
        AssertSame(after, Take());
    }

    private static Vector2 ExitOf(int x, int z, int dir) => new HighwayStage.Tile(Tile(x, z), 15, false).ExitPoint(dir) + HighwayStage.Outward(dir) * 2;

    /// <summary>Whether a road leads from any street exit of one town to any of the other.</summary>
    private bool TownsJoined((int X, int Z) a, (int X, int Z) b)
    {
        var ends = Enumerable.Range(0, 4).Select(d => ExitOf(b.X, b.Z, d)).Where(Paved).ToList();
        return Enumerable.Range(0, 4).Select(d => ExitOf(a.X, a.Z, d)).Where(Paved).Any(p => ends.Any(e => Joined(p, e)));
    }

    // ---- keeping out ----

    [Theory]
    [InlineData("run")]
    [InlineData("plan")]
    [InlineData("reroll")]
    public void New_roads_go_round_an_area(string how)
    {
        Town(1, 6);
        Town(11, 6);
        AssertKeepsOut([new(700, 500, 1100, 1300)], s =>
        {
            if (how == "run") _stages.HighwaysIgnoringPlan(s, cancel: Cancel);
            else
            {
                _stages.PlanRoads(s, cancel: Cancel);
                if (how == "reroll") _stages.PlanRoads(s, newSeed: 12, cancel: Cancel);
                _stages.Highways(s, cancel: Cancel);
            }
        });
        Assert.True(TownsJoined((1, 6), (11, 6)));
    }

    [Fact]
    public void Roads_stopped_while_they_are_planned_put_everything_back()
    {
        Town(1, 6);
        Town(11, 6);
        Highways(7);
        Keep(new GridRect(700, 500, 1100, 1300));
        var before = Take();
        using var cancel = new CancellationTokenSource();
        Assert.False(_edits.Run(_world, "Test", s => _stages.HighwaysIgnoringPlan(s, new StopAt(0.6, cancel), cancel.Token)));
        Assert.IsType<OperationCanceledException>(_error, exactMatch: false);
        AssertSame(before, Take());
    }

    private sealed class StopAt(double share, CancellationTokenSource cancel) : IProgress<double>
    {
        public void Report(double value)
        {
            if (value >= share) cancel.Cancel();
        }
    }

    /// <summary>The bank of a road in a deep cut would reach far into the area.</summary>
    [Fact]
    public void A_wide_bank_gets_narrower_before_an_area()
    {
        Town(1, 6);
        Town(11, 6);
        // A steep slope beside the straight way: to the north of it the ground is high, and in the area too.
        for (int z = 960; z < 1200; z++)
            for (int x = 400; x < 1600; x++)
                _world.Height[x, z] += World.MetresToHeight(40 * Math.Clamp((z - 960) / 40f, 0, 1) * Math.Clamp(Math.Min(x - 400, 1600 - x) / 200f, 0, 1));
        AssertKeepsOut([new(700, 965, 1100, 1500)], s => _stages.HighwaysIgnoringPlan(s, cancel: Cancel));
        // The slope was up to 1.1 m a metre there.
        int edge = Enumerable.Range(940, 40).First(z => Region().Contains(900, z));
        float most = Enumerable.Range(700, 400).Max(x => MathF.Abs(World.HeightToMetres(_world.Height[x, edge]) - World.HeightToMetres(_world.Height[x, edge - 1])));
        Assert.True(most < 1.7f, $"A step of {most} m at the edge.");
        Assert.True(TownsJoined((1, 6), (11, 6)));
    }

    // ---- going on from kept roads ----

    [Fact]
    public void A_highway_cut_on_both_sides_is_joined_on_both()
    {
        Town(1, 6, gateway: true);
        Town(11, 6, gateway: true);
        ushort[] ground = [.. _world.Height.Data];
        Highways(7);
        var area = new GridRect(800, 500, 1100, 1500);
        float west = MiddleAlong(area.Z0, area.Z1, z => new(area.X0, z)), east = MiddleAlong(area.Z0, area.Z1, z => new(area.X1 - 1, z));
        Keep(area);
        var region = Region();
        var before = Take();
        var run = Highways(31);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.Empty(run.Notes);
        Assert.True(TownsJoined((1, 6), (11, 6)));
        // One new road on each side, and none beside the area.
        Assert.Equal(2, run.Result.Added.Count);
        var ends = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(region, _settings.PlacedRoads, []));
        AssertJoint(new(area.X0, west), new(-1, 0));
        AssertJoint(new(area.X1 - 1, east), new(1, 0));
        // Now that the roads go on, there is nothing left to join.
        Assert.All(ends.Where(t => t.KeptRoads is not null).SelectMany(t => t.Exits), e => Assert.True(e.Used));

        // Another run, and then all of it goes with the area.
        Highways(32);
        Assert.Equal(0, ChangedIn(region, before));
        Keep();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.Empty(_settings.PlacedRoads);
        Assert.True(ground.AsSpan().SequenceEqual(_world.Height.Data), "The ground is not as it was before the roads.");
        Assert.DoesNotContain(_world.Roads!.Data, RoadPaint.IsRoad);
    }

    /// <summary>With the last one, the paint must fill a sharp corner between the edge and the end of the kept road.</summary>
    [Theory]
    [InlineData(RoadType.Asphalt, 700, 1300, 1120)]
    [InlineData(RoadType.Gravel, 700, 1300, 1120)]
    [InlineData(RoadType.Asphalt, 740, 1300, 950)]
    public void A_road_drawn_by_hand_goes_on_at_its_own_angle(RoadType type, int fromZ, int toX, int toZ)
    {
        Town(1, 1, gateway: true);
        Town(11, 11, gateway: true);
        var area = new GridRect(800, 800, 1200, 1200);
        Keep(area);
        var region = Region();
        float half = type == RoadType.Asphalt ? 8 : 4.5f, beside = type == RoadType.Asphalt ? 6.5f : 2;
        // It leaves over the south side and the east side, at an angle.
        Vector2 from = new(880, fromZ), to = new(toX, toZ), way = to - from;
        DrawnRoad(region, type, half, from, to);
        var before = Take();
        var run = Highways(7);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.DoesNotContain(run.Notes, n => n.Contains("Keep area"));
        AssertJoint(from + way * ((800 - from.Y) / way.Y), -way, beside);
        AssertJoint(from + way * ((1200 - from.X) / way.X), way, beside);
        Assert.True(Joined(from + way * ((1090 - from.X) / way.X), Enumerable.Range(0, 4).Select(d => ExitOf(1, 1, d)).First(Paved)));
        Assert.True(TownsJoined((1, 1), (11, 11)));
        // The same project gives the same ends.
        _undo.Undo();
        var ends = Ends();
        Assert.Equal(2, ends.Count);
        Assert.Equal(ends, Ends());

        List<Vector2> Ends() => [.. HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(region, [], [])).SelectMany(t => t.KeptRoads is null ? [] : t.Exits).Select(e => e.Point)];
    }

    /// <summary>It crosses the edge at 5 degrees, so straight ahead a new road would stay beside the area for hundreds of metres.</summary>
    [Fact]
    public void A_highway_that_leaves_almost_along_the_edge_turns_off_it()
    {
        Town(1, 11, gateway: true);
        Keep(new GridRect(600, 700, 1600, 1200));
        var region = Region();
        Vector2[] line = [new(650, 1150), new(1350, 1213)];
        DrawnRoad(region, RoadType.Asphalt, 8, line);
        _settings.PlacedRoads.Add(new() { Kind = HighwayKind.Highway, Type = RoadType.Asphalt, Radius = 8, Points = [.. line.Select(p => new[] { p.X, p.Y })] });
        var end = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(region, _settings.PlacedRoads, [])).SelectMany(t => t.Exits).Single(e => e.EndsKeptRoad);
        var before = Take();
        var run = Highways(7);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.DoesNotContain(run.Notes, n => n.Contains("Keep area"));
        Assert.True(Joined(new(800, 1163), Enumerable.Range(0, 4).Select(d => ExitOf(1, 11, d)).First(Paved)));
        AssertJoint(end.Point, end.Direction);
    }

    /// <summary>The paint doesn't tell how such a road goes on, but the line that the stage saved does.</summary>
    [Fact]
    public void A_highway_that_bends_right_behind_the_edge_goes_on()
    {
        Town(1, 1, gateway: true);
        Keep(new GridRect(800, 800, 1200, 1504));
        Vector2[] line = [new(700, 898), new(814, 1012), new(814, 1400)];
        DrawnRoad(Region(), RoadType.Asphalt, 8, line);
        _settings.PlacedRoads.Add(new() { Kind = HighwayKind.Highway, Type = RoadType.Asphalt, Radius = 8, Points = [.. line.Select(p => new[] { p.X, p.Y })] });
        Highways(7);
        Assert.True(Joined(new(814, 1300), Enumerable.Range(0, 4).Select(d => ExitOf(1, 1, d)).First(Paved)));
    }

    /// <summary>The road crosses the steps of a round edge almost along them, so its side meets more than one of them.</summary>
    [Fact]
    public void A_kept_road_has_one_end_where_it_leaves_an_area()
    {
        Keep([KeepArea.Outline([.. Enumerable.Range(0, 24).Select(k => new LandPoint((int)(512 + 229 * Math.Cos(k * Math.PI / 12)), (int)(512 + 229 * Math.Sin(k * Math.PI / 12))))])]);
        var region = Region();
        DrawnRoad(region, RoadType.Gravel, 4.5f, new(199.7461f, 642.32666f), new(285.3035f, 467.0013f), new(421.1396f, 194.01328f));
        var ends = HighwayStage.WithKeptRoads(_world, Library, [], new(region, [], [])).SelectMany(t => t.Exits).Select(e => e.Point).ToList();
        Assert.Equal(2, ends.Count);
        Assert.True(Vector2.Distance(ends[0], ends[1]) > 30);
    }

    /// <summary>As in a world made by another tool, without the file for the roads.</summary>
    [Fact]
    public void Highways_go_round_an_area_in_a_world_without_a_roads_layer()
    {
        Town(1, 6);
        Town(11, 6);
        Keep(new GridRect(800, 800, 1200, 1200));
        var region = Region();
        _world.Roads = null;
        ushort[] before = [.. _world.Height.Data];
        Assert.NotEmpty(Highways(7).Result.Added);
        Assert.NotNull(_world.Roads);
        for (int z = 800; z < 1200; z++)
            for (int x = 800; x < 1200; x++)
                Assert.True(!region.Contains(x, z) || before[x + z * Size] == _world.Height[x, z] && _world.Roads[x, z] == 0, $"{x},{z} changed.");
        Assert.True(TownsJoined((1, 6), (11, 6)));
    }

    /// <summary>Another area lies along it for longer than a lead goes, at a distance that new highways don't choose.</summary>
    [Fact]
    public void A_highway_that_leaves_close_beside_an_area_goes_on()
    {
        Town(1, 1, gateway: true);
        Town(1, 11, gateway: true);
        Keep(new GridRect(800, 800, 1200, 1200), new GridRect(1040, 1200, 1200, 1400));
        DrawnRoad(Region(), RoadType.Asphalt, 8, new(1024, 900), new(1024, 1300));
        var run = Highways(7);
        Assert.DoesNotContain(run.Notes, n => n.Contains("Keep area"));
        Assert.True(Joined(new(1024, 1100), Enumerable.Range(0, 4).Select(d => ExitOf(1, 11, d)).First(Paved)));
        AssertJoint(new(1024, 1200), new(0, 1));
    }

    /// <summary>The gravel road of a wilderness POI that came down leaves a stub in the area.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_stub_of_a_road_to_a_poi_gets_no_new_road(bool ofPoi)
    {
        Town(1, 1, gateway: true);
        Town(11, 1, gateway: true);
        Keep(new GridRect(800, 800, 1200, 1200));
        Vector2[] line = [new(1000, 700), new(1000, 1000)];
        DrawnRoad(Region(), RoadType.Gravel, 2.5f, line);
        if (ofPoi) _settings.PlacedWilderness.Add(new() { Name = "cabin", Drawn = true, Road = new() { Kind = HighwayKind.Country, Type = RoadType.Gravel, Radius = 2.5f, Points = [[1000, 800], [1000, 1000]] } });
        var run = Highways(7);
        Assert.Equal(!ofPoi, Paved(new(1000, 795)));
        Assert.DoesNotContain(run.Notes, n => n.Contains("Keep area"));
    }

    [Fact]
    public void Kept_highways_are_joined_when_there_is_no_other_highway()
    {
        Town(1, 6);
        var area = new GridRect(900, 700, 1200, 1200);
        Keep(area);
        DrawnRoad(Region(), RoadType.Asphalt, 8, new(800, 950), new(1300, 950));
        var run = Highways(7);
        Assert.NotEmpty(run.Result.Added);
        Assert.True(Joined(new(1000, 950), Enumerable.Range(0, 4).Select(d => ExitOf(1, 6, d)).First(Paved)));
        AssertJoint(new(900, 950), new(-1, 0));
    }

    [Fact]
    public void A_road_goes_straight_on_over_a_narrow_gap_between_two_areas()
    {
        Town(1, 6);
        Town(11, 6);
        Highways(7);
        GridRect west = new(600, 300, 900, 1700), east = new(940, 300, 1300, 1700);
        float from = MiddleAlong(300, 1700, z => new(899, z)), to = MiddleAlong(300, 1700, z => new(940, z));
        Keep(west, east);
        var region = Region();
        var before = Take();
        Highways(31);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.True(TownsJoined((1, 6), (11, 6)));
        for (int x = 890; x < 950; x++)
            Assert.True(Paved(new(x, from + (to - from) * Math.Clamp((x - 900) / 40f, 0, 1))), $"A gap at {x}.");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_town_deep_in_an_area_is_reached_over_its_kept_road_only(bool hasRoad)
    {
        Town(1, 6);
        Town(6, 6);
        Town(11, 6);
        if (hasRoad) Highways(7);
        Keep(new GridRect(700, 700, 1250, 1250));
        var region = Region();
        var before = Take();
        var plan = Plan(seed: 40);
        Assert.Equal(hasRoad ? 0 : 1, plan.Unconnected.Length);
        if (!hasRoad)
        {
            Assert.True(region.Contains((int)plan.Unconnected[0].X, (int)plan.Unconnected[0].Z));
            Assert.Contains(plan.Notes, n => n.StartsWith("The towns are still in 2 groups", StringComparison.Ordinal));
        }
        Run(s => _stages.Highways(s, cancel: Cancel));
        Assert.Equal(0, ChangedIn(region, before));
        // The road from one side to the other goes over the street of the town.
        if (hasRoad) Assert.True(TownsJoined((1, 6), (6, 6)) && TownsJoined((6, 6), (11, 6)));
        else Assert.True(TownsJoined((1, 6), (11, 6)));
        if (!hasRoad) Assert.DoesNotContain(Enumerable.Range(0, 4), d => Paved(ExitOf(6, 6, d)));
    }

    /// <summary>Areas are drawn in cells of 8 m, so there can be a strip of one before a street. That can have a piece of the old road.</summary>
    [Theory]
    [InlineData(8, 0, false)]
    [InlineData(6, 4, false)]
    [InlineData(8, 8, false)]
    [InlineData(6, 4, true)]
    [InlineData(6, 12, true)]
    [InlineData(8, 16, true)]
    public void A_street_at_the_very_edge_of_an_area_is_an_exit(int column, int strip, bool hadRoad)
    {
        Town(1, 6);
        Town(column, 6);
        if (hadRoad) Highways(7);
        // Free ground is left to the west of the tile only.
        int street = Tile(column, 6).X0, edge = street - strip;
        Keep(new GridRect(edge, 500, 1500, 1500));
        var region = Region();
        Assert.Equal((false, true), (region.Contains(edge - 1, 975), region.Contains(edge, 975)));
        var before = Take();
        Highways(8);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.True(Joined(new(edge - 1, 975), Enumerable.Range(0, 4).Select(d => ExitOf(1, 6, d)).First(Paved)));
        if (hadRoad) Assert.All(Enumerable.Range(edge - 10, strip + 10), x => Assert.True(Paved(new(x, 975))));
    }

    /// <summary>
    /// However near the edge of an area is to a street, the road between them is joined again: from the end of a kept road that starts in
    /// the town, or of one that leads up to it.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void A_town_stays_joined_at_any_distance_from_the_edge(bool inside, bool gateway)
    {
        var cut = new List<string>();
        for (int margin = 0; margin <= 40; margin += 2)
        {
            // The edge lies on the cells of 8 m of an area.
            int row = Enumerable.Range(5, 4).First(r => (r * 150 - margin) % 8 == 0), street = Tile(6, row).Z0, edge = street - margin;
            var test = new KeepAreaRoadTests();
            // Their streets run north and south.
            test.Town(6, 1, gateway, straight: true);
            test.Town(6, row, gateway, straight: true);
            test.Highways(7);
            if (inside) test.Keep(new GridRect(500, edge, 1500, 1700));
            else test.Keep(new GridRect(500, 456, 1500, edge), new GridRect(500, street + 158, 1500, 1700));
            var region = test.Region();
            Assert.Equal(inside, region.Contains(975, edge));
            var before = test.Take();
            var plan = test.Plan(seed: 8);
            test.Run(s => test._stages.Highways(s, cancel: Cancel));
            Assert.Equal(0, test.ChangedIn(region, before));
            if (!test.TownsJoined((6, 1), (6, row))) cut.Add($"{margin} m");
            else if (plan.Unconnected.Length > 0) cut.Add($"{margin} m, by the plan");
        }
        Assert.Empty(cut);
    }

    /// <summary>The area is nearer to the middle of the way out than half a highway, and further than half a country road.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_area_that_only_runs_beside_a_country_street_leaves_it_open(bool highways)
    {
        if (highways)
        {
            Town(1, 9, gateway: true);
            Town(11, 9, gateway: true);
        }
        else Town(6, 9);
        Town(6, 1, straight: true);
        // The other street of the town leads into an area.
        Keep(new GridRect(984, 304, 1400, highways ? 500 : 328), new GridRect(700, 0, 1300, 144));
        var region = Region();
        var before = Take();
        Highways(7);
        Assert.Equal(0, ChangedIn(region, before));
        Assert.True(Paved(ExitOf(6, 1, 0)));
        var goal = highways ? (1, 9) : (6, 9);
        Assert.True(TownsJoined((6, 1), goal));
        // Without a highway to go to, one starts here, as wide as the area lets it.
        Assert.Equal(highways ? RoadType.Gravel : RoadType.Asphalt, (RoadType)_world.Roads![975, 320]);
    }

    /// <summary>The kept road passes in front of the street, 15 m off, and does not lead to it.</summary>
    [Fact]
    public void A_kept_road_that_only_passes_a_town_does_not_join_it()
    {
        Town(1, 6);
        Town(6, 6, straight: true);
        Town(11, 6);
        Keep(new GridRect(700, 700, 1250, 1250));
        DrawnRoad(Region(), RoadType.Gravel, 4.5f, new(600, 1066), new(1350, 1066));
        Assert.False(Paved(ExitOf(6, 6, 0)));
        var plan = Plan();
        Assert.Equal(new(975, 975), Assert.Single(plan.Unconnected).ToVector());
    }

    /// <summary>The paint of a kept road before the street tells only that it leads to the edge of the area.</summary>
    [Fact]
    public void A_town_in_an_area_is_cut_off_when_the_road_that_joins_it_leaves_the_plan()
    {
        Town(1, 6);
        Town(6, 6);
        Highways(7);
        Keep(new GridRect(700, 700, 1250, 1250));
        var plan = Plan(seed: 40);
        Assert.Empty(plan.Unconnected);
        while (_settings.RoadPlan!.Roads.Length > 0) Run(s => _stages.RemovePlannedRoad(s, 0));
        Assert.Contains(new(new Vector2(975, 975)), _settings.RoadPlan.Unconnected);
    }

    /// <summary>A road drawn by hand leads from the street through the area and out again. The street lies in the area or just before it.</summary>
    [Theory]
    [InlineData(700)]
    [InlineData(1072)]
    public void A_town_whose_kept_road_goes_on_outside_is_connected(int from)
    {
        Town(1, 6);
        Town(6, 6, straight: true);
        Keep(new GridRect(700, from, 1250, 1400), new GridRect(700, 700, 1250, 888));
        Run(s => RoadOp.Draw(_world, new RoadPath([new Vector2(975, 1051), new Vector2(975, 1700)], RoadType.Asphalt, 8), s));
        Plan();
        while (_settings.RoadPlan!.Roads.Length > 0) Run(s => _stages.RemovePlannedRoad(s, 0));
        Assert.DoesNotContain(new(new Vector2(975, 975)), _settings.RoadPlan.Unconnected);
    }

    [Fact]
    public void Towns_on_one_kept_road_are_not_joined_again_by_hand()
    {
        Town(4, 6);
        Town(7, 6);
        Town(11, 6);
        Highways(7);
        Keep(new GridRect(500, 700, 1400, 1300));
        Plan(seed: 40);
        var kept = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(Region(), [], [])).Single(t => t.KeptRoads is not null);
        Assert.Equal([0, 1], kept.Touching.Select(t => t.Id).Order());
        // The end at the edge is free again.
        while (_settings.RoadPlan!.Roads.Length > 0) Run(s => _stages.RemovePlannedRoad(s, 0));
        var plan = _settings.RoadPlan;
        Run(s => Assert.False(_stages.JoinPlannedTowns(s, 0, 1, Cancel)));
        Assert.Same(plan, _settings.RoadPlan);
        Run(s => Assert.True(_stages.JoinPlannedTowns(s, 0, 2, Cancel)));
    }

    [Fact]
    public void A_route_changed_by_hand_still_leaves_a_kept_road_straight_ahead()
    {
        Town(1, 1, gateway: true);
        Town(1, 11, gateway: true);
        Keep(new GridRect(600, 700, 1000, 1200));
        DrawnRoad(Region(), RoadType.Gravel, 4.5f, new(500, 975), new(900, 975));
        var plan = Plan();
        int index = Enumerable.Range(0, plan.Roads.Length).First(i => plan.Roads[i].StartsAtKeptRoad);
        var end = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new(Region(), [], [])).SelectMany(t => t.Exits)
            .Single(e => e.EndsKeptRoad && e.Point == plan.Roads[index].Line[0].ToVector());
        Run(s => Assert.True(_stages.ChangePlannedRoute(s, index, new(end.Point.X - 60, end.Point.Y + 100), Cancel)));
        // It may bend a little, as any corner beyond the straight lead is rounded.
        var line = _settings.RoadPlan!.Roads[index].Line.Select(p => p.ToVector()).Where(p => Vector2.Distance(p, end.Point) < 8).ToList();
        Assert.True(line.Count > 2);
        Assert.All(line, p => Assert.True(end.IsOnWayOut(p, 8, 1.5f), $"The road turns off at {p}."));
    }

    // ---- bridges ----

    private void TwoIslands()
    {
        Town(1, 6);
        Town(11, 6);
        for (int z = 0; z < Size; z++)
        {
            _world.Height.Row(z)[900..1080].Fill(World.MetresToHeight(18));
            _world.Water!.Row(z)[900..1080].Fill(40);
        }
        _settings.Highways.Bridges = true;
    }

    /// <summary>The deck is 14 m wide, and the ground is raised up to 6 m beside it, round its pillars. The area lies over the water only.</summary>
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(0, true, false)]
    [InlineData(8, false, true)]
    [InlineData(8, true, true)]
    public void An_older_plan_leaves_out_a_bridge_whose_pillars_would_change_an_area(int away, bool pinned, bool built)
    {
        TwoIslands();
        var plan = Plan();
        int index = Enumerable.Range(0, plan.Roads.Length).Single(i => plan.Roads[i].Bridge is not null);
        var bridge = plan.Roads[index].Bridge!;
        Assert.False(bridge.AlongZ);
        if (pinned) Pin(index);
        int edge = (bridge.Line - BridgeOp.Width / 2) / 8 * 8 - away;
        Assert.InRange(bridge.Line - BridgeOp.Width / 2 - edge, away, away + 5);
        Keep(new GridRect(928, edge - 80, 1056, edge));
        var region = Region();
        var before = Take();
        StageRun<HighwayResult>? run = null;
        bool done = _edits.Run(_world, "Test", s => run = _stages.Highways(s, cancel: Cancel));
        Assert.Equal(built || !pinned, done);
        Assert.Equal(0, ChangedIn(region, before));
        if (!done)
        {
            Assert.StartsWith("A bridge that you added or changed can't be built because of a Keep area.", Assert.IsType<EditRefusedException>(_error).Message);
            AssertSame(before, Take());
            return;
        }
        Assert.Equal(built ? 3 : 0, run!.Result.Added.Count);
        Assert.Equal(!built, run.Notes.Any(n => n.StartsWith("Skipped roads", StringComparison.Ordinal)));
        Assert.Equal(built, _world.Prefabs.Any(p => Library.Find(p.Name)!.IsBridge));
    }

    [Fact]
    public void A_bridge_and_its_roads_stay_out_of_an_area_over_the_coast()
    {
        TwoIslands();
        AssertKeepsOut([new(780, 700, 1200, 1200)], s => _stages.HighwaysIgnoringPlan(s, cancel: Cancel));
        Assert.Contains(_settings.PlacedRoads, r => r.Kind == HighwayKind.Bridge);
        var region = Region();
        Assert.DoesNotContain(_world.Prefabs.Where(p => Library.Find(p.Name)!.IsBridge), p => region.Overlaps(PrefabPlacer.Footprint(_world, p, Library)));
    }

    // ---- plans ----

    private PlannedRoad Pin(int index)
    {
        var plan = _settings.RoadPlan!;
        Run(s =>
        {
            GeneratorEditState.Touch(s, _settings);
            _settings.RoadPlan = plan with { Roads = plan.Roads.SetItem(index, plan.Roads[index] with { Pinned = true }) };
        });
        return _settings.RoadPlan!.Roads[index];
    }

    [Fact]
    public void An_older_plan_leaves_out_the_roads_through_an_area_and_says_so()
    {
        Town(1, 6);
        Town(11, 6);
        Town(1, 11);
        Plan();
        Keep(new GridRect(800, 100, 1100, 1900));
        var region = Region();
        var before = Take();
        StageRun<HighwayResult> run = null!;
        Run(s => run = _stages.Highways(s, cancel: Cancel));
        Assert.Equal(0, ChangedIn(region, before));
        Assert.Contains("Skipped roads or crossings that a Keep area is in the way of. Make a new road plan to join the towns again.", run.Notes);
        Assert.True(TownsJoined((1, 6), (1, 11)));
        Assert.False(TownsJoined((1, 6), (11, 6)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_pinned_road_through_an_area_is_refused(bool reroll)
    {
        Town(1, 6);
        Town(11, 6);
        Plan();
        Pin(0);
        Keep(new GridRect(800, 100, 1100, 1900));
        var before = Take();
        Assert.False(_edits.Run(_world, "Test", s =>
        {
            if (reroll) _stages.PlanRoads(s, newSeed: 9, cancel: Cancel);
            else _stages.Highways(s, cancel: Cancel);
        }));
        Assert.StartsWith("A road that you added or changed can't be built because of a Keep area.", Assert.IsType<EditRefusedException>(_error).Message);
        AssertSame(before, Take());
    }

    /// <summary>The street ends at x = 299. The area lies over it, or further ahead of it than a new road needs to be straight.</summary>
    [Theory]
    [InlineData(264, 352, false)]
    [InlineData(264, 352, true)]
    [InlineData(336, 376, false)]
    [InlineData(336, 376, true)]
    public void An_older_plan_leaves_out_a_road_whose_way_out_of_a_town_is_in_an_area(int x0, int x1, bool pinned)
    {
        Town(1, 6);
        Town(11, 6);
        var road = Assert.Single(Plan().Roads);
        Assert.Contains(new RoadPlanPoint(299, 975), new[] { road.Line[0], road.Line[^1] });
        if (pinned) Pin(0);
        Keep(new GridRect(x0, 896, x1, 1056));
        var before = Take();
        StageRun<HighwayResult>? run = null;
        Assert.Equal(!pinned, _edits.Run(_world, "Test", s => run = _stages.Highways(s, cancel: Cancel)));
        if (pinned)
        {
            Assert.StartsWith("A road that you added or changed can't be built because of a Keep area.", Assert.IsType<EditRefusedException>(_error).Message);
            AssertSame(before, Take());
            return;
        }
        Assert.Empty(run!.Result.Added);
        Assert.Contains(run.Notes, n => n.StartsWith("Skipped roads", StringComparison.Ordinal));
        // A new plan goes round it.
        Run(s => run = _stages.HighwaysIgnoringPlan(s, cancel: Cancel));
        Assert.True(TownsJoined((1, 6), (11, 6)));
    }

    /// <summary>The street is too close to the area for a straight lead, so its exit is closed. The road over the short gap still leaves from it.</summary>
    [Theory]
    [InlineData(6)]
    [InlineData(14)]
    [InlineData(22)]
    public void A_road_over_a_short_gap_from_a_closed_exit_is_built_from_the_saved_plan(int margin)
    {
        int row = Enumerable.Range(5, 4).First(r => (r * 150 - margin) % 8 == 0), street = Tile(6, row).Z0;
        Town(6, 1, straight: true);
        Town(6, row, straight: true);
        Highways(7);
        Keep(new GridRect(500, 456, 1500, street - margin), new GridRect(500, street + 158, 1500, 1700));
        var plan = Plan(seed: 8);
        var closed = HighwayStage.WithKeptRoads(_world, Library, _stages.ReadRoadTowns(), new KeptPlaces(Region(), _settings.PlacedRoads, _settings.PlacedWilderness))
            .SelectMany(t => t.Exits).Where(e => e.IsClosed && !e.EndsKeptRoad).Select(e => new RoadPlanPoint(e.Point)).ToList();
        Assert.Contains(plan.Roads, r => closed.Contains(r.Line[0]) || closed.Contains(r.Line[^1]));
        _settings.RoadPlan = JsonSerializer.Deserialize<RoadPlan>(JsonSerializer.Serialize(plan));
        StageRun<HighwayResult> run = null!;
        Run(s => run = _stages.Highways(s, cancel: Cancel));
        Assert.Equal(plan.Roads.Length, run.Result.Added.Count);
        Assert.DoesNotContain(run.Notes, n => n.StartsWith("Skipped roads", StringComparison.Ordinal));
        Assert.True(TownsJoined((6, 1), (6, row)));
    }

    /// <summary>The kept road's end has no room for a straight lead either. A new plan lays no second road beside the one that stays.</summary>
    [Fact]
    public void A_new_plan_keeps_a_pinned_road_over_a_short_gap_as_the_only_one()
    {
        int street = Tile(6, 8).Z0;
        Town(6, 1, straight: true);
        Town(6, 8, straight: true);
        Highways(7);
        Keep(new GridRect(500, 456, 1500, street - 16), new GridRect(500, street + 160, 1500, 1700));
        var plan = Plan(seed: 8);
        int index = Assert.Single(Enumerable.Range(0, plan.Roads.Length), i => plan.Roads[i].StartsAtKeptRoad && plan.Roads[i].EndsAtTown && plan.Roads[i].Line[^1].Z == street
            || plan.Roads[i].EndsAtKeptRoad && plan.Roads[i].StartsAtTown && plan.Roads[i].Line[0].Z == street);
        Pin(index);
        var again = Plan(seed: 9);
        Assert.Single(again.Roads, r => r.Pinned);
        Assert.Equal(plan.Roads.Length, again.Roads.Length);
        Assert.Equal(plan.Notes, again.Notes);
    }

    /// <summary>
    /// The area is just beside the street of the south town, so that exit is closed. A kept gravel road ends right ahead of it, and the
    /// planner opens the exit for the road over that gap. The road to the other town leaves there too.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_road_that_leaves_beside_one_over_a_short_gap_stays_in_the_saved_plan(bool pinned)
    {
        Town(6, 6, straight: true);
        Town(9, 11, straight: true);
        Keep(new GridRect(976, 1056, 1040, 1072), new GridRect(936, 1160, 1016, 1312));
        DrawnRoad(Region(), RoadType.Gravel, 4.5f, new Vector2(975, 1120), new Vector2(975, 1290));
        var plan = Plan();
        RoadPlanPoint street = new(975, 1049);
        int[] leaving = [.. Enumerable.Range(0, plan.Roads.Length).Where(i => plan.Roads[i].Line[0] == street || plan.Roads[i].Line[^1] == street)];
        Assert.Equal(2, leaving.Length);
        Assert.Empty(plan.Notes);
        if (pinned)
        {
            Pin(leaving[0]);
            plan = Plan(seed: 8);
            // The other road still leaves there, and no second one goes over the same gap.
            Assert.Equal(2, plan.Roads.Count(r => r.Line[0] == street || r.Line[^1] == street));
        }
        _settings.RoadPlan = JsonSerializer.Deserialize<RoadPlan>(JsonSerializer.Serialize(plan));
        StageRun<HighwayResult> run = null!;
        Run(s => run = _stages.Highways(s, cancel: Cancel));
        Assert.Equal(plan.Roads.Length, run.Result.Added.Count);
        Assert.True(TownsJoined((6, 6), (9, 11)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_plan_from_the_end_of_a_kept_road_needs_that_end(bool pinned)
    {
        Town(1, 6, gateway: true);
        Town(11, 6, gateway: true);
        Highways(7);
        Keep(new GridRect(800, 100, 1100, 1900));
        var plan = Plan(seed: 31);
        Assert.Equal(2, plan.Roads.Length);
        Assert.All(plan.Roads, r => Assert.True(r.StartsAtKeptRoad ^ r.EndsAtKeptRoad));
        if (pinned) Pin(0);
        // The road in the area goes, so its ends do too.
        Keep();
        for (int z = 100; z < 1900; z++) _world.Roads!.Row(z)[800..1100].Clear();
        StageRun<HighwayResult> run = null!;
        bool built = _edits.Run(_world, "Test", s => run = _stages.Highways(s, cancel: Cancel));
        Assert.Equal(!pinned, built);
        if (pinned) Assert.IsType<EditRefusedException>(_error);
        else
        {
            Assert.Empty(run.Result.Added);
            Assert.Contains(run.Notes, n => n.StartsWith("Skipped roads", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void A_saved_plan_keeps_what_it_starts_on()
    {
        Town(1, 6);
        Town(11, 6);
        string without = JsonSerializer.Serialize(Plan());
        Assert.DoesNotContain("KeptRoad", without, StringComparison.Ordinal);
        Run(s => _stages.Highways(s, cancel: Cancel));
        Keep(new GridRect(800, 100, 1100, 1900));
        var plan = Plan(seed: 31);
        var read = JsonSerializer.Deserialize<RoadPlan>(JsonSerializer.Serialize(plan))!;
        Assert.Equal(plan.Roads.Select(r => (r.StartsAtKeptRoad, r.EndsAtKeptRoad)), read.Roads.Select(r => (r.StartsAtKeptRoad, r.EndsAtKeptRoad)));
    }

    [Fact]
    public void A_road_joined_by_hand_goes_round_an_area()
    {
        Town(1, 6);
        Town(11, 6);
        Plan();
        Run(s => _stages.RemovePlannedRoad(s, 0));
        AssertPlanKeepsOut(s => _stages.JoinPlannedTowns(s, 0, 1, Cancel));
        Assert.Empty(_settings.RoadPlan!.Unconnected);
    }

    [Fact]
    public void A_route_changed_by_hand_goes_round_an_area()
    {
        Town(1, 6);
        Town(11, 6);
        // It goes far to the north, so the area isn't in its way until it is dragged south.
        Keep(new GridRect(300, 500, 1650, 1100));
        Plan();
        Keep();
        AssertPlanKeepsOut(s => _stages.ChangePlannedRoute(s, 0, new(900, 1300), Cancel));
        Assert.True(Assert.Single(_settings.RoadPlan!.Roads).Pinned);
        // No route goes through a point in the area.
        var plan = _settings.RoadPlan;
        _edits.Run(_world, "Test", s => _stages.ChangePlannedRoute(s, 0, new(900, 900), Cancel));
        AssertClear(_settings.RoadPlan!);
        Assert.NotNull(plan);
    }

    [Fact]
    public void A_country_road_joined_by_hand_goes_round_an_area()
    {
        Town(1, 6);
        Town(11, 6);
        var highway = Assert.Single(Plan().Roads);
        Town(6, 11);
        var towns = _stages.ReadRoadTowns();
        int from = towns.FindIndex(t => t.Centre.Y > 1500);
        var target = highway.Line[highway.Line.Length / 2];
        AssertPlanKeepsOut(s =>
        {
            using var context = _stages.PrepareRoadEdit(null)!;
            return _stages.ApplyRoadEdit(s, context, context.JoinTownToRoad(from, 0, target, Cancel));
        }, new GridRect(800, 1200, 1200, 1500));
    }

    /// <summary>A planned road goes through this area without it, and round it with it.</summary>
    private void AssertPlanKeepsOut(Func<EditSession, bool> edit, GridRect? area = null)
    {
        Run(s => Assert.True(edit(s)));
        Keep(area ?? new GridRect(750, 850, 1100, 1250));
        Assert.True(Crossing(_settings.RoadPlan!) > 0, "Without the area no road was planned there.");
        _undo.Undo();
        _undo.Undo();
        Keep(area ?? new GridRect(750, 850, 1100, 1250));
        Run(s => Assert.True(edit(s)));
        AssertClear(_settings.RoadPlan!);
    }

    private void AssertClear(RoadPlan plan) => Assert.Equal(0, Crossing(plan));

    private int Crossing(RoadPlan plan)
    {
        var region = Region();
        return plan.Roads.Sum(r => r.Line.Count(p => region.DistanceTo((int)p.X, (int)p.Z) < 9));
    }
}
