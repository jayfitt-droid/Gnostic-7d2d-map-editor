using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>What the Generate stages, a heightmap import and the Town tool do with the project's tunnels.</summary>
public sealed class TunnelStageTests
{
    private const int Size = 1024;
    private const float Base = 40;

    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, ["wilderness"], null) { DuplicateRepeatDistance = 0 };
    private const string Tile = "rwg_tile_downtown_intersection";

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world name="t"><property name="world_size" value="0,99000"/><property class="wilderness"><property name="count" value="30,30,30"/></property><property class="forest_wilderness"><property name="count" value="30,30,30"/></property></world>
          <township name="town"><property name="spawn_gateway" value="false"/></township>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
        </rwgmixer>
        """), Size);

    private readonly World _world = TestWorlds.Flat(Size, Base, water: true, roads: true);
    private readonly PrefabLibrary _library = PrefabLibrary.Of(TownGenerator.ShapeNames.Select(shape =>
            new PrefabInfo($"rwg_tile_downtown_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null))
        .Append(Shop)
        .Concat(new[] { HighwayStage.BridgeTile, HighwayStage.BridgeEnd }.Select(name => new PrefabInfo(name, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null))));
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly List<PlacedBridge> _bridges = [];
    private readonly GeneratorSettings _settings = new() { Highways = { Seed = 7 } };
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private readonly GeneratorStages _stages;
    private Exception? _error;

    public TunnelStageTests()
    {
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        // A mountain from west to east.
        for (int z = 440; z < 610; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Clamp(Math.Min(z - 440, 610 - z), 0, 40));
        _stages = Stages();
    }

    private GeneratorStages Stages(bool withTunnels = true) =>
        new(_world, _settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), _bridges, tunnels: withTunnels ? _tunnels : null);

    private void Run(Action<EditSession> change) => Assert.True(_edits.Run(_world, "Edit", change), _error?.ToString());

    // ---- roads and tunnels ----

    /// <summary>From south to north through the mountain: straight, slanted, or in a bend.</summary>
    private static List<Vector2> Route(string shape) => shape switch
    {
        "straight" => [new(512.5f, 200), new(512.5f, 850)],
        "slanted" => [new(330, 200), new(700, 850)],
        _ => [.. Enumerable.Range(0, 66).Select(i => new Vector2(512.5f + 90 * MathF.Sin(i / 65f * MathF.PI), 200 + 10 * i))],
    };

    public static TheoryData<string> Shapes => ["straight", "slanted", "curved"];

    private HighwayRoad Lay(EditSession s, List<Vector2> points, RoadType type = RoadType.Asphalt, float radius = 5)
    {
        var road = new HighwayRoad { Type = type, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        GroundCaptures.Run(captures =>
        {
            var path = new RoadPath(points, type, radius);
            var line = RoadOp.Centreline(points, RoadOp.CornerRounding(type));
            new RoadLayer(_world, _library, s, captures, BuildCounter.None).Lay(road, path, line, [.. RoadOp.HeightProfile(_world, line, type)]);
            return road;
        });
        return road;
    }

    private HighwayRoad Highway(List<Vector2> points)
    {
        HighwayRoad road = null!;
        Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            _settings.PlacedRoads.Add(road = Lay(s, points));
        });
        _settings.Done.Add(GeneratorStage.Highways);
        return road;
    }

    private void Wild(List<Vector2> road)
    {
        Run(s =>
        {
            s.TouchList(_settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            _settings.PlacedWilderness.Add(new() { Name = "shop", Drawn = true, Road = Lay(s, road, RoadType.Gravel, 3) });
        });
        _settings.Done.Add(GeneratorStage.Wilderness);
    }

    /// <summary>A road painted by hand, on the ground as it is.</summary>
    private void Paint(List<Vector2> points) => Run(s =>
    {
        s.Touch(_world.Roads!, new(0, 0, Size, Size));
        foreach (var (x, z, _) in new TunnelField(new TunnelLine([.. points.Select(p => new TunnelPoint(p.X, p.Y, Base))]), 4.5).Cells())
            _world.Roads![x, z] = (byte)RoadType.Asphalt;
    });

    private static TunnelRoad RoadOf(List<Vector2> points, RoadType surface = RoadType.Asphalt)
    {
        var line = new TunnelLine([.. points.Select(p => new TunnelPoint(p.X, p.Y, Base))]);
        var sampled = Enumerable.Range(0, (int)(line.Length / 5) + 1).Select(i => line.At(Math.Min(i * 5, line.Length)))
            .Select(p => new TunnelPoint((float)p.X, (float)p.Z, Base)).ToList();
        var last = line.At(line.Length);
        if (sampled[^1].X != (float)last.X || sampled[^1].Z != (float)last.Z) sampled.Add(new((float)last.X, (float)last.Z, Base));
        return new(sampled, 9, 6, surface);
    }

    private PlacedTunnel Tunnel(List<Vector2> points, int index = 0)
    {
        var plans = TunnelTool.Plan(_world, _library, _tunnels, RoadOf(points), _bridges, GeneratorStages.RoadsOf(_settings, highways: true));
        Assert.True(plans.Any(p => p.Refusal is null), string.Join(", ", plans.Select(p => $"{p.From}-{p.To} {p.Refusal}")));
        var plan = plans.Where(p => p.Refusal is null).ElementAt(index);
        PlacedTunnel made = null!;
        Run(s => made = TunnelTool.Add(_world, _library, _tunnels, plan, s, _settings, _bridges));
        TunnelExport.AddPieces(_library, _world, _tunnels);
        return made;
    }

    private sealed record State(Grid<ushort> Heights, Grid<byte> Roads, List<string> Prefabs, int Tunnels, int Highways, int Pois);

    private State Take() => new(_world.Height.Clone(), _world.Roads!.Clone(), [.. _world.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}")],
        _tunnels.Count, _settings.PlacedRoads.Count, _settings.PlacedWilderness.Count);

    private void AssertIs(State was)
    {
        var now = Take();
        AssertSame(was.Heights, now.Heights);
        AssertSame(was.Roads, now.Roads);
        Assert.Equal(was.Prefabs, now.Prefabs);
        Assert.Equal((was.Tunnels, was.Highways, was.Pois), (now.Tunnels, now.Highways, now.Pois));
    }

    private static void AssertSame<T>(Grid<T> was, Grid<T> now) where T : unmanaged, IEquatable<T>
    {
        int off = 0, first = -1;
        for (int i = 0; i < was.Data.Length; i++)
            if (!was.Data[i].Equals(now.Data[i]))
            {
                off++;
                if (first < 0) first = i;
            }
        Assert.True(off == 0, first < 0 ? "" : $"{off} cells differ, the first at {first % Size}, {first / Size}: {was.Data[first]} is {now.Data[first]} now");
    }

    /// <summary>Runs an edit that must leave <paramref name="after"/>, then undoes and redoes it, and fails it halfway.</summary>
    private void AssertLeaves(State after, Action<EditSession> edit)
    {
        var before = Take();
        Assert.False(_edits.Run(_world, "Fails", s =>
        {
            edit(s);
            throw new InvalidOperationException("stop");
        }));
        AssertIs(before);
        Run(edit);
        AssertIs(after);
        _undo.Undo();
        AssertIs(before);
        _undo.Redo();
        AssertIs(after);
    }

    // ---- roads that go ----

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_tunnel_goes_with_the_highway_that_ran_through_it(string shape)
    {
        var bare = Take();
        Highway(Route(shape));
        var made = Tunnel(Route(shape));
        StageChanges changes = new();
        AssertLeaves(bare, s => changes = _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal((1, 1), (changes.Highways, changes.Tunnels));
        Assert.True(made.Prefabs.Count > 3);
    }

    public static TheoryData<string> Ways => ["highways", "towns", "plan towns", "features", "plan roads"];

    private StageChanges TakeWay(string way, EditSession s) => way switch
    {
        "highways" => _stages.Highways(s).Changes,
        "towns" => _stages.Towns(s).Changes,
        "plan towns" => _stages.ReplanTowns(s).Changes,
        "features" => _stages.Features(s).Changes,
        _ => _stages.PlanRoads(s).Changes,
    };

    [Theory]
    [MemberData(nameof(Ways))]
    public void Every_stage_that_takes_the_highways_down_takes_their_tunnels(string way)
    {
        if (way == "plan roads")
            foreach (int x in new[] { 1, 5 })
                _world.Prefabs.Add(new() { Name = Tile, Position = new(_world.GridToWorld(x * 150), 28, _world.GridToWorld(150)) });
        else
        {
            _settings.Features.Rows = [];
            _settings.Towns.Rows = [];
        }
        var bare = Take();
        Highway(Route("slanted"));
        Tunnel(Route("slanted"));
        StageChanges changes = new();
        AssertLeaves(bare, s => changes = TakeWay(way, s));
        Assert.Equal((1, 1), (changes.Highways, changes.Tunnels));
    }

    [Fact]
    public void Both_tunnels_of_a_highway_go_with_it()
    {
        for (int z = 800; z < 890; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Clamp(Math.Min(z - 800, 890 - z), 0, 30));
        List<Vector2> route = [new(512.5f, 150), new(512.5f, 1015)];
        var bare = Take();
        Highway(route);
        Tunnel(route);
        Tunnel(route);
        Assert.Equal(2, _tunnels.Count);
        AssertLeaves(bare, s => Assert.Equal(2, _stages.Remove(GeneratorStage.Highways, s).Tunnels));
    }

    [Fact]
    public void A_tunnel_goes_with_the_road_of_a_wilderness_poi_but_not_with_the_highways()
    {
        var bare = Take();
        Highway([new(100, 150), new(900, 150)]);
        var highway = Take();
        Wild(Route("straight"));
        Tunnel(Route("straight"));
        AssertLeaves(highway, s => Assert.Equal((1, 1), (_stages.Remove(GeneratorStage.Wilderness, s) is var c ? c.Wilderness : 0, 1 - _tunnels.Count)));
        _undo.Undo();
        AssertLeaves(bare, s => Assert.Equal(1, _stages.Remove(GeneratorStage.Highways, s).Tunnels));
    }

    /// <summary>One road crosses in front of the buffer, one runs parallel outside it, and one crosses above.</summary>
    [Fact]
    public void A_road_that_only_crosses_or_passes_leaves_the_tunnel_alone()
    {
        Paint(Route("straight"));
        var painted = Take();
        Highway([new(300, 415), new(720, 415)]);
        Highway([new(610, 200), new(610, 850)]);
        Tunnel(Route("straight"));
        // Simulate a road laid over the tunnel anyway: it still does not own the tunnel.
        Highway([new(300, 525), new(720, 525)]);
        var pieces = _world.Prefabs.Count;
        Run(s => Assert.Equal((3, 0), _stages.Remove(GeneratorStage.Highways, s) is var c ? (c.Highways, c.Tunnels) : default));
        Assert.Single(_tunnels);
        Assert.Equal(pieces, _world.Prefabs.Count);
        // The road up to the tunnel is still open, and the mountain is back as it was once the tunnel goes too.
        Assert.Equal(TerrainBrush.ToRaw(Base), _world.Height[512, _tunnels[0].Start.OuterRow]);
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings));
        AssertSame(painted.Heights, _world.Height);
        for (int i = 0; i < painted.Roads.Data.Length; i++)
            if (painted.Roads.Data[i] == 0) Assert.Equal(0, _world.Roads!.Data[i]);
    }

    [Theory]
    [MemberData(nameof(Ways))]
    public void A_tunnel_on_a_painted_road_stays_as_it_is(string way)
    {
        _settings.Features.Rows = [];
        _settings.Towns.Rows = [];
        Paint(Route("curved"));
        Highway([new(100, 150), new(900, 150)]);
        Tunnel(Route("curved"));
        var before = _tunnels[0].Clone();
        var heights = _world.Height.Clone();
        Run(s => Assert.Equal(0, TakeWay(way, s).Tunnels));
        Assert.Same(before.Grounds[0], Assert.Single(_tunnels).Grounds[0]);
        for (int z = 300; z < Size; z++) Assert.True(heights.Row(z).SequenceEqual(_world.Height.Row(z)));
    }

    [Fact]
    public void A_run_that_only_adds_takes_no_tunnel_down()
    {
        Highway(Route("straight"));
        Tunnel(Route("straight"));
        var before = Take();
        var stages = new GeneratorStages(_world, _settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), addOnly: true);
        _settings.Features.Rows = [];
        Run(s => stages.Features(s));
        AssertIs(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_keep_area_the_tunnel_stays_and_outside_it_goes(bool overTunnel)
    {
        var bare = Take();
        Highway(Route("straight"));
        Tunnel(Route("straight"));
        var before = Take();
        GridRect area = overTunnel ? new(496, 504, 528, 536) : new(480, 800, 544, 840);
        _settings.KeepAreas = [KeepArea.Box(area)];
        StageChanges changes = new();
        Run(s => changes = _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(overTunnel ? (1, 0, 1) : (0, 1, 0), (_tunnels.Count, changes.Tunnels, changes.Kept.Tunnels));
        Assert.NotEmpty(_settings.PlacedRoads);
        // What stands in the area is as it was.
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++) Assert.True(before.Heights[x, z] == _world.Height[x, z], $"{x}, {z}: {before.Heights[x, z]} {_world.Height[x, z]}");
        if (!overTunnel) Assert.DoesNotContain(_world.Prefabs, p => TunnelPrefabs.IsPiece(p.Name));
        _undo.Undo();
        AssertIs(before);
        // Without the area the rest goes too, and the ground from before all of it is back.
        _undo.Redo();
        _settings.KeepAreas = [];
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertIs(bare);
    }

    /// <summary>A road that was cut at a Keep area has a slope outside it, which reaches over the tunnel's approach.</summary>
    [Fact]
    public void A_deleted_tunnel_leaves_the_slope_of_a_cut_road_right()
    {
        var bare = Take();
        Highway(Route("straight"));
        var painted = Tunnel(Route("straight"));
        _settings.KeepAreas = [KeepArea.Box(new(496, 504, 528, 536))];
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.NotNull(Assert.Single(_settings.PlacedRoads).Tail);
        var tunnel = Assert.Single(_tunnels);
        Assert.True(TunnelTool.IsSame(painted, tunnel));
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, tunnel, s, _bridges, _settings));
        _settings.KeepAreas = [];
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertIs(bare);
    }

    /// <summary>
    /// A newer road crosses the approach, and an area beside the tunnel cuts it: only the slope outside the area is left on the approach.
    /// </summary>
    [Theory]
    [InlineData(544, 600, true)]
    [InlineData(544, 600, false)]
    [InlineData(424, 480, true)]
    public void A_deleted_tunnel_hands_its_ground_to_the_slope_of_a_newer_road(int x0, int x1, bool tunnelFirst)
    {
        Paint(Route("straight"));
        var bare = Take();
        var tunnel = Tunnel(Route("straight"));
        Highway([new(300, 452), new(720, 452)]);
        GridRect area = new(x0, 424, x1, 480);
        _settings.KeepAreas = [KeepArea.Box(area)];
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        var road = Assert.Single(_settings.PlacedRoads);
        var approach = tunnel.Grounds.Take(2).SelectMany(GroundRecord.ChangedHeights).Select(c => (c.X, c.Z)).ToHashSet();
        Assert.DoesNotContain(GroundRecord.ChangedHeights(road.Ground), c => approach.Contains((c.X, c.Z)));
        Assert.Contains(GroundRecord.ChangedHeights(road.Tail!), c => approach.Contains((c.X, c.Z)));
        var cut = Take();

        void Delete() => Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, Assert.Single(_tunnels), s, _bridges, _settings));
        void RemoveRoad()
        {
            _settings.KeepAreas = [];
            Run(s => _stages.Remove(GeneratorStage.Highways, s));
        }
        if (tunnelFirst)
        {
            Delete();
            var deleted = Take();
            _undo.Undo();
            AssertIs(cut);
            _undo.Redo();
            AssertIs(deleted);
            for (int z = area.Z0; z < area.Z1; z++) Assert.True(cut.Heights.Row(z)[x0..x1].SequenceEqual(_world.Height.Row(z)[x0..x1]));
            RemoveRoad();
        }
        else
        {
            RemoveRoad();
            Delete();
        }
        Assert.Empty(_settings.PlacedRoads);
        AssertSame(bare.Heights, _world.Height);
    }

    // ---- deleting on a highway ----

    [Theory]
    [InlineData("straight")]
    [InlineData("slanted")]
    [InlineData("curved")]
    public void After_a_tunnel_was_deleted_its_highway_still_puts_everything_back(string shape)
    {
        var bare = Take();
        Highway(Route(shape));
        var tunnel = Tunnel(Route(shape));
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, tunnel, s, _bridges, _settings));
        AssertLeaves(bare, s => _stages.Remove(GeneratorStage.Highways, s));
    }

    [Fact]
    public void A_highway_laid_later_on_an_approach_gives_the_ground_back_when_both_are_gone()
    {
        Paint(Route("straight"));
        var bare = Take();
        var tunnel = Tunnel(Route("straight"));
        Highway([new(300, 452), new(720, 452)]);
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, tunnel, s, _bridges, _settings));
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        AssertSame(bare.Heights, _world.Height);
    }

    /// <summary>The approach was cut from the bank of an older highway. The bank goes with the highway, and doesn't come back with the mountain.</summary>
    [Theory]
    [InlineData(44)]
    [InlineData(45)]
    public void A_highway_that_goes_leaves_an_approach_cut_from_its_bank(int away)
    {
        Paint(Route("straight"));
        var bare = Take();
        Highway([new(512.5f + away, 200), new(512.5f + away, 850)]);
        var tunnel = Tunnel(Route("straight"));
        var bank = GroundRecord.ChangedHeights(_settings.PlacedRoads[0].Ground).Select(c => (c.X, c.Z)).ToHashSet();
        var shared = tunnel.Grounds.SelectMany(GroundRecord.ChangedHeights).Where(c => bank.Contains((c.X, c.Z))).ToList();
        Assert.NotEmpty(shared);
        var cut = _world.Height.Clone();
        Run(s => _stages.Remove(GeneratorStage.Highways, s));
        Assert.All(shared, c => Assert.Equal(cut[c.X, c.Z], _world.Height[c.X, c.Z]));
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, Assert.Single(_tunnels), s, _bridges, _settings));
        AssertSame(bare.Heights, _world.Height);
    }

    // ---- new ground ----

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void New_ground_in_an_area_takes_the_tunnels_it_touches_whole(int tile, bool goes)
    {
        Paint(Route("straight"));
        var painted = Take();
        Tunnel(Route("straight"));
        var before = Take();
        // Its approaches or boxes reach into the blend band.
        GridRect area = goes ? new(tile, tile, tile + 1, tile + 1) : new(3, 0, 4, 1);
        var region = TerrainStage.RunRegion(area, Size);
        Assert.Equal(goes, TunnelTakeDown.Touches(_tunnels[0], region));
        StageChanges changes = new();
        Run(s => changes = _stages.Terrain(s, area: area).Changes);
        Assert.Equal(goes ? 1 : 0, changes.Tunnels);
        Assert.Equal(goes ? 0 : 1, _tunnels.Count);
        Assert.Equal(goes ? 0 : before.Prefabs.Count, _world.Prefabs.Count);
        var outside = goes ? painted : before;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (!region.Contains(x, z)) Assert.Equal(outside.Heights[x, z], _world.Height[x, z]);
        _undo.Undo();
        AssertIs(before);
    }

    [Fact]
    public void An_imported_heightmap_takes_the_tunnels_and_keeps_its_heights()
    {
        Paint(Route("straight"));
        Tunnel(Route("straight"));
        var before = Take();
        var roads = _world.Roads!.Clone();
        var imported = new Grid<ushort>(Size, Size);
        for (int i = 0; i < imported.Data.Length; i++) imported.Data[i] = (ushort)(9000 + i % 977);
        HeightmapImportResult result = default;
        Run(s => result = HeightmapFile.ApplyImported(_world, imported, _settings, _library, s, _bridges, _tunnels));
        Assert.Equal(1, result.TunnelsTakenDown);
        Assert.Empty(_tunnels);
        Assert.Empty(_world.Prefabs);
        AssertSame(imported, _world.Height);
        AssertSame(roads, _world.Roads!);
        _undo.Undo();
        AssertIs(before);
    }

    // ---- new roads and POIs ----

    [Fact]
    public void New_highways_keep_off_a_tunnel_and_its_approaches()
    {
        foreach (int x in new[] { 1, 5 }) _world.Prefabs.Add(new() { Name = Tile, Position = new(_world.GridToWorld(x * 150), 28, _world.GridToWorld(450)) });
        for (int z = 400; z < 640; z++)
            for (int x = 0; x < Size; x++)
                if (x is < 320 or > 720) _world.Height[x, z] = TerrainBrush.ToRaw(Base);
        Tunnel(Route("straight"));
        var areas = TunnelBuffer.GroundOf(_tunnels[0]);
        Run(s => Stages(withTunnels: false).Highways(s));
        Assert.True(CellsIn(areas) > 0, "The road must run over the tunnel without the check.");
        _undo.Undo();
        Run(s => _stages.Highways(s));
        Assert.NotEmpty(_settings.PlacedRoads);
        Assert.Equal(0, CellsIn(areas));
        _undo.Undo();

        // The same for a plan, and for one that is built.
        Run(s => _stages.PlanRoads(s));
        Run(s => _stages.Highways(s));
        Assert.NotEmpty(_settings.PlacedRoads);
        Assert.Equal(0, CellsIn(areas));

        int CellsIn(IReadOnlyList<GridRect> within) => _settings.PlacedRoads.SelectMany(r => GroundRecord.RoadRuns(r.Ground))
            .Sum(r => within.Sum(a => r.Z >= a.Z0 && r.Z < a.Z1 ? Math.Max(0, Math.Min(a.X1, r.X0 + r.Count) - Math.Max(a.X0, r.X0)) : 0));
    }

    [Fact]
    public void A_new_tunnel_drops_the_road_plan_as_a_new_bridge_does()
    {
        foreach (int x in new[] { 1, 5 }) _world.Prefabs.Add(new() { Name = Tile, Position = new(_world.GridToWorld(x * 150), 28, _world.GridToWorld(150)) });
        Run(s => _stages.PlanRoads(s));
        Assert.NotNull(_settings.RoadPlan);
        Tunnel(Route("straight"));
        Assert.Null(_settings.RoadPlan);
        _undo.Undo();
        Assert.NotNull(_settings.RoadPlan);
    }

    [Fact]
    public void New_wilderness_pois_keep_off_a_tunnel_and_its_approaches()
    {
        Tunnel(Route("straight"));
        var areas = TunnelBuffer.GroundOf(_tunnels[0]);
        _settings.Wilderness.Roads = true;
        bool Over(WildernessPoi poi) => poi.Prefabs.Any(p => areas.Any(a => GroupGroundEdit.Overlaps(a,
            PrefabPlacer.Footprint(_world, _library.Find(p.Name)!, p.X, p.Z, p.Rotation))));
        int seed = Enumerable.Range(1, 300).First(n =>
        {
            _settings.Wilderness.Seed = n;
            Run(s => Stages(withTunnels: false).Wilderness(s));
            bool over = _settings.PlacedWilderness.Any(Over);
            _undo.Undo();
            return over;
        });
        _settings.Wilderness.Seed = seed;
        Run(s => _stages.Wilderness(s));
        Assert.NotEmpty(_settings.PlacedWilderness);
        Assert.DoesNotContain(_settings.PlacedWilderness, Over);
    }

    [Theory]
    [InlineData(false, false, false, null)]
    [InlineData(true, false, false, "another town is in the way")]
    [InlineData(false, true, false, "an asphalt road is in the way")]
    [InlineData(false, false, true, "a tunnel is in the way")]
    [InlineData(true, true, false, "another town and an asphalt road are in the way")]
    [InlineData(true, false, true, "another town and a tunnel are in the way")]
    [InlineData(false, true, true, "an asphalt road and a tunnel are in the way")]
    [InlineData(true, true, true, "another town, an asphalt road and a tunnel are in the way")]
    public void The_town_tool_says_what_is_in_the_way(bool town, bool road, bool tunnel, string? expected)
    {
        if (tunnel) Tunnel(Route("straight"));
        // Only the approach is in the selection, not the tunnel's boxes.
        var selection = new GridRect(430, 330, 600, 447);
        if (tunnel) Assert.DoesNotContain(new TunnelLayout(_tunnels[0]).Boxes, b => GroupGroundEdit.Overlaps(b.Cells, selection));
        if (road) _world.Roads![440, 340] = (byte)RoadType.Asphalt;
        if (town) _world.Prefabs.Add(new() { Name = Tile, Position = new(_world.GridToWorld(550), 28, _world.GridToWorld(250)) });
        Assert.Equal(expected, TownObstacles.Find(_world, _library, _settings, selection, _tunnels));
    }

    // ---- what stands on the ground of a tunnel ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bridge_built_later_on_an_approach_and_the_tunnel_can_go_in_any_order(bool tunnelFirst)
    {
        var bare = Take();
        var tunnel = Tunnel(Route("straight"));
        Run(s => BridgeTool.Add(_world, BridgeKit.From(_library)!, _bridges, new BridgeLine(false, 420, 400, 8), 52, s));
        Assert.Contains(_bridges[0].Grounds.SelectMany(GroundRecord.ChangedCells), a => tunnel.Grounds.SelectMany(GroundRecord.ChangedCells).Any(b => GroupGroundEdit.Overlaps(a, b)));
        for (int i = 0; i < 2; i++)
            if (tunnelFirst == (i == 0)) Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings));
            else Run(s => BridgeTool.Remove(_world, _bridges, _bridges[0], s, _library, _settings));
        AssertSame(bare.Heights, _world.Height);
    }

    private void Group(int x, int z)
    {
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new(Shop.Name, new(0, 50, 0), 0), new(Shop.Name, new(40, 50, 0), 0)]), _library);
        Run(s => new PoiGroupPlacer(_world, _library, bridges: new BridgeOwners(_bridges, _settings.PlacedRoads)).Place(group, x, z, 0, s, _settings.PlacedWilderness));
    }

    private void DeleteGroup() => Run(s => new PrefabGroup(_world, _library, [.. _world.Prefabs.Where(p => p.Group is not null)], [],
        bridges: new BridgeOwners(_bridges, _settings.PlacedRoads), wilderness: _settings.PlacedWilderness).Delete(s));

    [Fact]
    public void A_group_placed_later_beside_an_approach_keeps_its_ground_until_it_goes()
    {
        var bare = Take();
        var tunnel = Tunnel(Route("straight"));
        Group(530, 414);
        var member = _world.Prefabs.First(p => p.Group is not null);
        var level = _world.Height[545, 430];
        Assert.Contains(GroundRecord.ChangedCells(member.Group!.GroundRecord), a => tunnel.Grounds.SelectMany(GroundRecord.ChangedCells).Any(b => GroupGroundEdit.Overlaps(a, b)));
        Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings));
        Assert.Equal(level, _world.Height[545, 430]);
        DeleteGroup();
        AssertSame(bare.Heights, _world.Height);
    }

    [Fact]
    public void A_stage_that_lifts_a_group_beside_an_approach_leaves_the_road_to_the_tunnel_open()
    {
        Paint(Route("straight"));
        Highway([new(300, 415), new(720, 415)]);
        Tunnel(Route("straight"));
        // The placer doesn't get the tunnel here, so the group stands beside the approach.
        Group(558, 414);
        var before = Take();
        _settings.Features.Rows = [];
        Run(s => _stages.Features(s));
        Assert.Single(_tunnels);
        for (int z = 430; z < _tunnels[0].Start.At; z++) Assert.Equal(before.Heights[512, z], _world.Height[512, z]);
        Assert.DoesNotContain(Validate.TunnelChecks.Find(_world, _library, _tunnels, Validate.TunnelChecks.PiecesOf(_world, _tunnels)), _ => true);
    }

    /// <summary>The records of two tunnels on one road as they were before a tunnel could be deleted.</summary>
    [Fact]
    public void Tunnels_from_before_their_records_had_every_cell_still_give_the_ground_back()
    {
        var (world, road) = TunnelRoadTests.Valley(30, 0, (-90, -20), (20, 90));
        var heights = world.Height.Clone();
        List<PlacedTunnel> tunnels = [];
        foreach (var plan in TunnelTool.Plan(world, _library, [], road).Where(p => p.Refusal is null)) TunnelTool.Add(world, _library, tunnels, plan, new EditSession("T", world));
        foreach (var tunnel in tunnels)
            tunnel.Grounds = [.. tunnel.Grounds.Select((g, i) => i == 2 ? g : GroundRecord.WriteRuns(GroundRecord.ReadRuns(g).Where(r => r.Values[0] != r.Values[1])))];
        while (tunnels.Count > 0) TunnelTakeDown.RemoveToSolidGround(world, _library, tunnels, tunnels[0], new EditSession("D", world));
        AssertSame(heights, world.Height);
    }

    [Fact]
    public void A_saved_and_loaded_tunnel_is_deleted_like_a_new_one()
    {
        var bare = Take();
        Highway(Route("curved"));
        Tunnel(Route("curved"));
        string dir = Directory.CreateTempSubdirectory("mapeditor-tunnel-").FullName;
        try
        {
            string path = Path.Combine(dir, "Tunnel.7dmap");
            ProjectStore.Save(_world, path, new() { Generator = _settings, Bridges = _bridges, Tunnels = _tunnels });
            var world = ProjectStore.Load(path, out var loaded, out _);
            var stages = new GeneratorStages(world, loaded.Generator!, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), loaded.Bridges, tunnels: loaded.Tunnels);
            stages.Remove(GeneratorStage.Highways, new EditSession("Remove", world));
            Assert.Empty(loaded.Tunnels);
            Assert.Empty(world.Prefabs);
            AssertSame(bare.Heights, world.Height);
            AssertSame(bare.Roads, world.Roads!);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- texts ----

    [Fact]
    public void The_texts_name_what_happens_to_the_tunnels()
    {
        Assert.Equal("Deleted the tunnel. The road ends at the mountain now.", TunnelText.Deleted(open: false));
        Assert.Equal("", TunnelText.TakenDown(0));
        Assert.Equal(" 1 tunnel was taken down.", TunnelText.TakenDown(1));
        Assert.Equal(" 2 tunnels were taken down.", TunnelText.TakenDown(2));
        Assert.Contains("bridge, tunnel, road", TerrainRunQuestion.Build(new("W", 0, false, null, false, false, false, false, false) { HasTunnels = true })!.Box);
        Assert.Contains("tunnels on those roads", GenerateSettingsText.ReplanTownsQuestion(1, 0, reroll: false, tunnels: true).Box);
    }

    private static World FlatWorld(bool uneven = false)
    {
        var world = TestWorlds.Flat(Size, Base, water: true, roads: true);
        world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        if (uneven)
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    world.Height[x, z] = TerrainBrush.ToRaw(Base + 1.5f * MathF.Sin(x / 17f) + 1.2f * MathF.Cos(z / 23f));
        return world;
    }

    private static void RaiseRidge(World world, int z0, int z1, float peak)
    {
        for (int z = z0; z < z1; z++)
            for (int x = 0; x < Size; x++)
            {
                float add = Math.Clamp(Math.Min(z - z0, z1 - z), 0, peak);
                world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(world.Height[x, z]) + add);
            }
    }

    private static HighwayRoad LayOn(World world, PrefabLibrary library, List<HighwayRoad> roads, List<Vector2> points,
        RoadType type = RoadType.Asphalt, float radius = 5)
    {
        var s = new EditSession("Lay", world);
        s.TouchList(roads, r => r.Clone(), GridRect.Empty);
        var road = new HighwayRoad { Type = type, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        GroundCaptures.Run(captures =>
        {
            var path = new RoadPath(points, type, radius);
            var line = RoadOp.Centreline(points, RoadOp.CornerRounding(type));
            new RoadLayer(world, library, s, captures, BuildCounter.None).Lay(road, path, line, [.. RoadOp.HeightProfile(world, line, type)]);
            return road;
        });
        roads.Add(road);
        return road;
    }

    private static TunnelRoad SampleRoad(World world, List<Vector2> points, float width = 9, RoadType surface = RoadType.Asphalt, float shiftX = 0)
    {
        var rawLine = new TunnelLine([.. points.Select(p => new TunnelPoint(p.X + shiftX, p.Y, Base))]);
        var sampled = new List<TunnelPoint>();
        for (double along = 0; along <= rawLine.Length; along += 5)
        {
            var (x, z, _) = rawLine.At(along);
            int cx = Math.Clamp((int)Math.Floor(x), 0, world.Size - 1);
            int cz = Math.Clamp((int)Math.Floor(z), 0, world.Size - 1);
            sampled.Add(new((float)x, (float)z, World.HeightToMetres(world.Height[cx, cz])));
        }
        var end = rawLine.At(rawLine.Length);
        if (sampled[^1].X != (float)end.X || sampled[^1].Z != (float)end.Z)
        {
            int cx = Math.Clamp((int)Math.Floor(end.X), 0, world.Size - 1);
            int cz = Math.Clamp((int)Math.Floor(end.Z), 0, world.Size - 1);
            sampled.Add(new((float)end.X, (float)end.Z, World.HeightToMetres(world.Height[cx, cz])));
        }
        return new(sampled, width, 6, surface);
    }

    /// <summary>
    /// The cells of these tunnels where the mountain came over the road after the highway: <paramref name="low"/> is the ground right after
    /// the highway. The paint there goes with the tunnel, but stays without one.
    /// </summary>
    internal static HashSet<int> Buried(World reference, Grid<ushort> low, IEnumerable<PlacedTunnel> tunnels) =>
        [.. tunnels.SelectMany(t => t.Grounds).SelectMany(GroundRecord.ReadRuns)
            .SelectMany(r => Enumerable.Range(r.X0 + r.Z * reference.Size, r.Count))
            .Where(k => reference.Height.Data[k] > low.Data[k])];

    /// <summary>
    /// A gravel road and a shop beside the cutting don't refuse the tunnel (#584). They stay as they are, and in whatever order all of
    /// it goes, the ground is as without the tunnel.
    /// </summary>
    [Theory]
    [InlineData("THW")]
    [InlineData("TWH")]
    [InlineData("HW")]
    [InlineData("WH")]
    [InlineData("WTH")]
    [InlineData("HWP")]
    [InlineData("PTW")]
    [InlineData("TPH")]
    public void A_side_road_and_a_shop_beside_the_cutting_stay_as_they_are(string order)
    {
        // The roads are older than the mountain. Its foot lies over the highway, so the cutting is long.
        var mountain = _world.Height.Clone();
        for (int z = 400; z < 440; z++)
            for (int x = 506; x < 526; x++) mountain[x, z] = TerrainBrush.ToRaw(Base + Math.Min(z - 400, 6));
        _world.Height.Data.AsSpan().Fill(TerrainBrush.ToRaw(Base));
        Highway(Route("straight"));
        Wild([new(505, 428), new(300, 428)]);
        Run(s =>
        {
            s.Touch(_world.Height, new(0, 0, Size, Size));
            mountain.Data.AsSpan().CopyTo(_world.Height.Data);
        });
        Run(s =>
        {
            s.TouchList(_settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            s.TouchList(_world.Prefabs, p => p.Clone(), GridRect.Empty);
            _world.Prefabs.Add(new() { Name = "shop", Position = new(_world.GridToWorld(528), 39, _world.GridToWorld(390)) });
        });
        GridRect shop = new(528, 390, 558, 420), side = new(300, 420, 500, 437);
        var (before, paint) = (_world.Height.Clone(), _world.Roads!.Clone());
        var reference = TunnelRoadTests.Copy(_world);
        var plain = _settings.Clone();

        var tunnel = Tunnel(Route("straight"));
        Assert.True(TunnelBuffer.Overlaps(tunnel, shop) && TunnelBuffer.Overlaps(tunnel, new(490, 425, 500, 431)));
        foreach (var area in new[] { shop, side })
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++) Assert.Equal((before[x, z], paint[x, z]), (_world.Height[x, z], _world.Roads![x, z]));

        var without = new GeneratorStages(reference, plain, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), []);
        foreach (char step in order)
            switch (step)
            {
                case 'T': Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, tunnel, s, _bridges, _settings)); break;
                case 'P':
                    Run(s => WildernessStage.Remove(_world, _settings.PlacedWilderness, [.. _settings.PlacedWilderness], s, _library, PlacedGroupSites.Read(_world, _library), _bridges, tunnels: _tunnels));
                    WildernessStage.Remove(reference, plain.PlacedWilderness, [.. plain.PlacedWilderness], new EditSession("P", reference), _library, PlacedGroupSites.Read(reference, _library), []);
                    break;
                default:
                    var stage = step == 'H' ? GeneratorStage.Highways : GeneratorStage.Wilderness;
                    Run(s => _stages.Remove(stage, s));
                    without.Remove(stage, new EditSession("Remove", reference));
                    break;
            }
        Assert.Empty(_tunnels);
        AssertSame(reference.Height, _world.Height);
        TunnelTests.AssertNoNewSteps(_world, reference.Height, []);
    }

    /// <summary>The highway's record leaves ground alone that changed later, so its paint must not come back with it.</summary>
    [Theory]
    [InlineData("straight", false)]
    [InlineData("slanted", true)]
    [InlineData("curved", false)]
    public void A_highway_that_goes_with_its_tunnel_leaves_no_paint_on_a_mountain_raised_later(string shape, bool uneven)
    {
        var route = Route(shape);
        var world = FlatWorld(uneven);
        var settings = new GeneratorSettings();
        LayOn(world, _library, settings.PlacedRoads, route);
        var road = SampleRoad(world, route);
        var low = world.Height.Clone();
        RaiseRidge(world, 440, 610, 40);
        var control = TunnelRoadTests.Copy(world);
        var controlSettings = settings.Clone();
        List<PlacedTunnel> tunnels = [];
        TunnelTool.Add(world, _library, tunnels, TunnelTool.Plan(world, _library, tunnels, road).Single(p => p.Refusal is null), new EditSession("Add", world), settings);

        GeneratorData data = new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla);
        new GeneratorStages(world, settings, data, [], tunnels: tunnels).Remove(GeneratorStage.Highways, new EditSession("Remove", world));
        new GeneratorStages(control, controlSettings, data, []).Remove(GeneratorStage.Highways, new EditSession("Remove", control));

        Assert.Empty(tunnels);
        AssertSame(control.Height, world.Height);
        int left = Enumerable.Range(0, Size * Size).Count(i => RoadPaint.IsRoad(world.Roads!.Data[i]) && world.Height.Data[i] - low.Data[i] > 257);
        Assert.Equal(0, left);
        Assert.Contains(Enumerable.Range(0, Size * Size), i => RoadPaint.IsRoad(control.Roads!.Data[i]) && control.Height.Data[i] - low.Data[i] > 257);
    }

    [Theory]
    [InlineData("straight", false)]
    [InlineData("slanted", false)]
    [InlineData("curved", false)]
    [InlineData("straight", true)]
    [InlineData("slanted", true)]
    [InlineData("curved", true)]
    public void Solid_ground_after_highway_then_mountain_leaves_no_trench(string shape, bool uneven)
    {
        // A highway first, then a mountain over it, then the tunnel.
        var route = Route(shape);
        var world = FlatWorld(uneven);
        var settings = new GeneratorSettings();
        LayOn(world, _library, settings.PlacedRoads, route);
        var tunnelRoad = SampleRoad(world, route);
        RaiseRidge(world, 440, 610, 40);

        // Reference without tunnels.
        var expected = TunnelRoadTests.Copy(world);
        var expectedSettings = settings.Clone();
        var afterMountain = world.Height.Clone();

        List<PlacedTunnel> tunnels = [];
        var plan = TunnelTool.Plan(world, _library, tunnels, tunnelRoad).Single(p => p.Refusal is null);
        TunnelTool.Add(world, _library, tunnels, plan, new EditSession("Add", world), settings);

        TunnelTakeDown.RemoveToSolidGround(world, _library, tunnels, tunnels[0], new EditSession("Solid", world), [], settings);
        AssertSame(afterMountain, world.Height);
        TunnelTests.AssertNoNewSteps(world, afterMountain, []);

        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), [], tunnels: tunnels);
        stages.Remove(GeneratorStage.Highways, new EditSession("Remove", world));
        var expectedStages = new GeneratorStages(expected, expectedSettings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), []);
        expectedStages.Remove(GeneratorStage.Highways, new EditSession("Remove", expected));
        AssertSame(expected.Height, world.Height);
        TunnelTests.AssertNoNewSteps(world, expected.Height, []);
    }

    [Theory]
    [InlineData("replan")]
    [InlineData("terrain")]
    [InlineData("hand")]
    public void Stage_poi_group_beside_approach_taken_down_leaves_open_road_intact(string mode)
    {
        // Raise a gentle hill under the group so it levels above the tunnel's road height; place the group before the road, as TownSites does.
        for (int z = 390; z < 470; z++)
            for (int x = 510; x < 680; x++)
                _world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(_world.Height[x, z]) + 4);
        var bare = Take();
        Paint(Route("straight"));
        var plan = TunnelTool.Plan(_world, _library, _tunnels, RoadOf(Route("straight"))).Single(p => p.Refusal is null);
        // The placer doesn't get the tunnel here, so the group stands beside the approach.
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new(Shop.Name, new(0, 50, 0), 0), new(Shop.Name, new(80, 50, 0), 0)]), _library);
        var origin = new PoiGroupOrigin("rwg_group_test.xml|Test", 0);
        Run(s => new PoiGroupPlacer(_world, _library, bridges: new BridgeOwners(_bridges, _settings.PlacedRoads))
            .Place(group, 590, 444, 0, s, _settings.PlacedWilderness, origin));
        PlacedTunnel tunnel = null!;
        Run(s => _tunnels.Add(tunnel = TunnelTool.Place(_world, _library, plan, s)));
        TunnelExport.AddPieces(_library, _world, _tunnels);
        var before = Take();

        if (mode == "replan")
        {
            _settings.Towns.Rows = [];
            Run(s => _stages.ReplanTowns(s));
        }
        else if (mode == "terrain")
        {
            // Area terrain that touches the group's eastern end (x=640+) without touching the tunnel.
            GridRect area = new(3, 1, 4, 2);
            var region = TerrainStage.RunRegion(area, Size);
            Assert.False(TunnelTakeDown.Touches(tunnel, region));
            Assert.NotEmpty(TownOutput.GroupsUnder(_world, _library, region));
            Run(s => _stages.Terrain(s, area: area));
        }
        else
        {
            Run(s => new PrefabGroup(_world, _library, [.. _world.Prefabs.Where(p => p.Group is not null)], [],
                bridges: new BridgeOwners(_bridges, _settings.PlacedRoads), wilderness: _settings.PlacedWilderness, tunnels: _tunnels).Delete(s));
        }

        Assert.Single(_tunnels);
        for (int z = 435; z < tunnel.Start.At; z++)
            Assert.Equal(before.Heights[512, z], _world.Height[512, z]);
        if (mode != "terrain")
        {
            Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings));
            AssertSame(bare.Heights, _world.Height);
        }
    }

    [Fact]
    public void TownCells_marks_tunnel_approaches_unusable_for_towns_and_organic_outskirts()
    {
        // Gentle south foot from z=435 so tunnel pieces start past z=455 (cell 3,3) while the south approach cuts into cell (3,2) (z=300..450).
        var world = FlatWorld();
        for (int z = 435; z < 630; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Clamp(Math.Min((z - 435) * 0.4f, (630 - z) * 0.8f), 0, 40));
        List<PlacedTunnel> tunnels = [];
        var plan = TunnelTool.Plan(world, _library, tunnels, RoadOf(Route("straight"))).Single(p => p.Refusal is null);
        TunnelTool.Add(world, _library, tunnels, plan, new EditSession("Add", world));
        TunnelExport.AddPieces(_library, world, tunnels);

        var boxes = new TunnelLayout(tunnels[0]).Boxes.Select(b => b.Cells).ToList();
        var areas = TunnelBuffer.GroundOf(tunnels[0]);
        var cell = (Cx: -1, Cz: -1);
        for (int cz = 0; cz < Size / TownSiteStage.Cell; cz++)
            for (int cx = 0; cx < Size / TownSiteStage.Cell; cx++)
            {
                var rect = new GridRect(cx * TownSiteStage.Cell, cz * TownSiteStage.Cell, (cx + 1) * TownSiteStage.Cell, (cz + 1) * TownSiteStage.Cell);
                if (areas.Any(a => GroupGroundEdit.Overlaps(a, rect)) && !boxes.Any(b => GroupGroundEdit.Overlaps(b, rect)))
                    cell = (cx, cz);
            }
        Assert.True(cell.Cx >= 0, "Expected a 150 m cell with approach only.");
        var without = TownCells.Build(world, BiomeTable.Vanilla, _library, null, crossBorders: false);
        Assert.True(without.IsValid(cell.Cx, cell.Cz), "Cell should be valid without tunnel approaches.");
        var withTunnels = TownCells.Build(world, BiomeTable.Vanilla, _library, null, crossBorders: false, tunnels: tunnels);
        Assert.False(withTunnels.IsValid(cell.Cx, cell.Cz), "Cell with tunnel approach must be unusable.");
    }

    [Fact]
    public void Highway_across_older_painted_asphalt_still_owns_its_tunnel()
    {
        // Paint older asphalt along the road's middle before the highway is laid so the highway record has no paint entries there.
        Run(s =>
        {
            s.Touch(_world.Roads!, new(508, 505, 517, 540));
            for (int z = 505; z < 540; z++)
                for (int x = 508; x < 517; x++) _world.Roads![x, z] = (byte)RoadType.Asphalt;
        });
        Highway(Route("straight"));
        Tunnel(Route("straight"));
        StageChanges changes = new();
        Run(s => changes = _stages.Remove(GeneratorStage.Highways, s));
        Assert.Equal(1, changes.Tunnels);
        Assert.Empty(_tunnels);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(6)]
    public void Random_multi_tunnel_deletes_then_remove_highways_matches_without_tunnels(int seed)
    {
        var rng = new Random(seed * 104729);
        bool uneven = seed % 2 == 0;
        var world = FlatWorld(uneven);
        double angle = (rng.NextDouble() - 0.5) * 60 * Math.PI / 180;
        double dx = Math.Sin(angle), dz = Math.Cos(angle);
        double bend = seed % 3 == 0 ? (rng.NextDouble() - 0.5) * 100 : 0;
        int steps = bend == 0 ? 1 : 30;
        var route = Enumerable.Range(0, steps + 1).Select(i =>
        {
            double t = (double)i / steps, along = (t - 0.5) * 700, side = bend * Math.Sin(t * Math.PI);
            return new Vector2((float)(512.5 + along * dx + side * dz), (float)(512.5 + along * dz - side * dx));
        }).ToList();

        var settings = new GeneratorSettings();
        LayOn(world, _library, settings.PlacedRoads, route);
        var tunnelRoad = SampleRoad(world, route);
        var low = world.Height.Clone();
        var line = new TunnelLine([.. route.Select(p => new TunnelPoint(p.X, p.Y, Base))]);
        var ridges = new List<(double X, double Z, double Half, float Peak, double Nx, double Nz)>();
        double cursor = 110;
        for (int i = 0; i < 3; i++)
        {
            double width = 80 + rng.NextDouble() * 45, gap = i == 0 ? 10 : 18 + rng.NextDouble() * 55;
            if (cursor + gap + width > line.Length - 110) break;
            double center = cursor + gap + width / 2;
            var (rx, rz, _) = line.At(center);
            var (rdx, rdz) = line.Direction(line.SegmentAt(center));
            ridges.Add((rx, rz, width / 2, (float)(25 + rng.NextDouble() * 15), rdx, rdz));
            cursor += gap + width;
        }
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                float add = 0;
                foreach (var r in ridges)
                {
                    double d = Math.Abs((x + 0.5 - r.X) * r.Nx + (z + 0.5 - r.Z) * r.Nz);
                    if (d < r.Half) add = Math.Max(add, Math.Clamp((float)(r.Half - d), 0, r.Peak));
                }
                if (add > 0) world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(world.Height[x, z]) + add);
            }

        var expected = TunnelRoadTests.Copy(world);
        var expectedSettings = settings.Clone();
        var plans = TunnelTool.Plan(world, _library, [], tunnelRoad).Where(p => p.Refusal is null).OrderBy(_ => rng.Next()).ToList();
        Assert.NotEmpty(plans);
        List<PlacedTunnel> tunnels = [];
        foreach (var plan in plans) TunnelTool.Add(world, _library, tunnels, plan, new EditSession("Add", world), settings);

        int deletes = 1 + rng.Next(tunnels.Count);
        var lost = new HashSet<int>();
        for (int d = 0; d < deletes; d++)
        {
            var tunnel = tunnels[rng.Next(tunnels.Count)];
            lost.UnionWith(TunnelRemoveTests.DeleteAndFindLostPaint(world, tunnel,
                () => TunnelTakeDown.RemoveToSolidGround(world, _library, tunnels, tunnel, new EditSession("Solid", world), [], settings)));
        }

        var stages = new GeneratorStages(world, settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), [], tunnels: tunnels);
        lost.UnionWith(Buried(expected, low, tunnels));
        stages.Remove(GeneratorStage.Highways, new EditSession("RH", world));
        var expStages = new GeneratorStages(expected, expectedSettings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), []);
        expStages.Remove(GeneratorStage.Highways, new EditSession("RH", expected));

        AssertSame(expected.Height, world.Height);
        // The mountain that came after the highway keeps its paint, but not where a tunnel was.
        foreach (int cell in lost) expected.Roads!.Data[cell] = 0;
        AssertSame(expected.Roads!, world.Roads!);
        TunnelTests.AssertNoNewSteps(world, expected.Height, []);
    }
}
