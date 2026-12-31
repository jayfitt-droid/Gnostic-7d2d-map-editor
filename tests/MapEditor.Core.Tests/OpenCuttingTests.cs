using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Deleting a tunnel to an open cutting (#1049): the road stays whole in a valley that is ground like any other.</summary>
public sealed class OpenCuttingTests
{
    private const int Size = 1024;
    private const float Base = 40;
    private const string Tile = "rwg_tile_downtown_intersection";

    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, ["wilderness"], null) { DuplicateRepeatDistance = 0 };
    private static readonly PrefabInfo Prop = new("part_car", "Parts", new Int3(5, 3, 5), 0, 0, 0, ["part"], null);
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size);

    private readonly World _world = TestWorlds.Flat(Size, Base, water: true, roads: true);
    private readonly PrefabLibrary _library = PrefabLibrary.Of(TownGenerator.ShapeNames.Select(shape =>
            new PrefabInfo($"rwg_tile_downtown_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null))
        .Concat([Shop, Prop]).Concat(new[] { HighwayStage.BridgeTile, HighwayStage.BridgeEnd }.Select(name => new PrefabInfo(name, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null))));
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly List<PlacedBridge> _bridges = [];
    private readonly GeneratorSettings _settings = new();
    private readonly List<StoredPrefabInfo> _stored = [];
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;
    private Exception? _error;

    public OpenCuttingTests()
    {
        _edits = new(_undo);
        _edits.Failed += (_, e) => _error = e.Error;
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
    }

    private void Run(Action<EditSession> change) => Assert.True(_edits.Run(_world, "Edit", change), _error?.ToString());

    // ---- scenes ----

    private static List<Vector2> Route(string shape) => shape switch
    {
        "straight" => [new(512.5f, 200), new(512.5f, 850)],
        "slanted" => [new(330, 200), new(700, 850)],
        _ => [.. Enumerable.Range(0, 66).Select(i => new Vector2(512.5f + 90 * MathF.Sin(i / 65f * MathF.PI), 200 + 10 * i))],
    };

    private void Uneven()
    {
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) _world.Height[x, z] = TerrainBrush.ToRaw(Base + 1.5f * MathF.Sin(x / 17f) + 1.2f * MathF.Cos(z / 23f));
    }

    private void Raise(int z0 = 440, int z1 = 610, float peak = 40)
    {
        for (int z = z0; z < z1; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(_world.Height[x, z]) + Math.Clamp(Math.Min(z - z0, z1 - z), 0, peak));
    }

    private static HighwayRoad LayOn(World world, PrefabLibrary library, EditSession s, List<Vector2> points, RoadType type, float radius)
    {
        var road = new HighwayRoad { Type = type, Radius = radius, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        GroundCaptures.Run(captures =>
        {
            var line = RoadOp.Centreline(points, RoadOp.CornerRounding(type));
            new RoadLayer(world, library, s, captures, BuildCounter.None).Lay(road, new RoadPath(points, type, radius), line, [.. RoadOp.HeightProfile(world, line, type)]);
            return road;
        });
        return road;
    }

    private void Highway(List<Vector2> points)
    {
        Run(s =>
        {
            s.TouchList(_settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            _settings.PlacedRoads.Add(LayOn(_world, _library, s, points, RoadType.Asphalt, 5));
        });
        _settings.Done.Add(GeneratorStage.Highways);
    }

    private TunnelRoad RoadOf(List<Vector2> points, Grid<ushort> heights)
    {
        var line = new TunnelLine([.. points.Select(p => new TunnelPoint(p.X, p.Y, 0))]);
        return new([.. Enumerable.Range(0, (int)(line.Length / 5) + 1).Select(i => line.At(i * 5)).Select(p =>
            new TunnelPoint((float)p.X, (float)p.Z, World.HeightToMetres(heights[(int)p.X, (int)p.Z])))], 9, 6, RoadType.Asphalt);
    }

    /// <summary>A highway, then a mountain over it, then a tunnel. The last undo step is the tunnel.</summary>
    private PlacedTunnel Scene(string shape = "straight", bool uneven = false, float peak = 40)
    {
        if (uneven) Uneven();
        Highway(Route(shape));
        var road = RoadOf(Route(shape), _world.Height);
        Raise(peak: peak);
        return Tunnel(road);
    }

    private PlacedTunnel Tunnel(TunnelRoad road, int index = 0)
    {
        var plans = TunnelTool.Plan(_world, _library, _tunnels, road, _bridges, _settings.PlacedRoads);
        Assert.True(plans.Count(p => p.Refusal is null) > index, string.Join(", ", plans.Select(p => $"{p.From}-{p.To} {p.Refusal}")));
        Run(s => TunnelTool.Add(_world, _library, _tunnels, plans.Where(p => p.Refusal is null).ElementAt(index), s, _settings, _bridges));
        TunnelExport.AddPieces(_library, _world, _tunnels);
        return _tunnels[^1];
    }

    private TunnelOpenProblem? WhyNot(PlacedTunnel tunnel) => TunnelTakeDown.WhyNotOpen(_world, _library, _tunnels, tunnel, _bridges, _settings, _stored);

    private void Open(PlacedTunnel tunnel)
    {
        Assert.Null(WhyNot(tunnel));
        Run(s => TunnelTakeDown.RemoveToOpenCutting(_world, _library, _tunnels, tunnel, s, _bridges, _settings, _stored));
    }

    private static string StateOf(World world, GeneratorSettings settings, List<PlacedTunnel> tunnels, List<PlacedBridge> bridges) =>
        Hash(world.Height.Data) + Hash(world.Roads!.Data) + Hash(world.Water!.Data) + string.Join(";", world.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}"))
        + RecordsOf(settings) + JsonSerializer.Serialize(tunnels) + JsonSerializer.Serialize(bridges);

    private static string Hash<T>(T[] data) where T : unmanaged =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(data.AsSpan())));

    private static string RecordsOf(GeneratorSettings settings) =>
        JsonSerializer.Serialize(new { settings.PlacedRoads, settings.PlacedWilderness, settings.DrawnOutskirts, settings.RoadPlan });

    private string State() => StateOf(_world, _settings, _tunnels, _bridges);

    private void AssertRefuses(PlacedTunnel tunnel, TunnelOpenRefusal reason, string? prefab = null)
    {
        Assert.Equal(new TunnelOpenProblem(reason, prefab), WhyNot(tunnel));
        string before = State();
        Assert.False(_edits.Run(_world, "Open", s => TunnelTakeDown.RemoveToOpenCutting(_world, _library, _tunnels, tunnel, s, _bridges, _settings, _stored)));
        Assert.IsType<EditRefusedException>(_error);
        Assert.Equal(before, State());
        Assert.Contains(tunnel, _tunnels);
    }

    private PrefabInstance Put(string name, int x, int z)
    {
        var prefab = new PrefabInstance { Name = name, Position = new(_world.GridToWorld(x), 60, _world.GridToWorld(z)) };
        _world.Prefabs.Add(prefab);
        return prefab;
    }

    // ---- the cut ----

    [Theory]
    [MemberData(nameof(TunnelTests.Scenes), MemberType = typeof(TunnelTests))]
    public void The_road_is_whole_and_no_new_step_is_steeper_than_the_banks(string name)
    {
        var scene = TunnelTests.AllScenes.Single(s => s.Name == name);
        var (world, road) = TunnelTests.Build(scene);
        var before = TunnelRoadTests.Copy(world);
        List<PlacedTunnel> tunnels = [];
        foreach (var plan in TunnelTool.Plan(world, _library, [], road)) TunnelTool.Add(world, _library, tunnels, plan, new EditSession("T", world));
        var layout = new TunnelLayout(Assert.Single(tunnels));
        var built = world.Height.Clone();
        TunnelTakeDown.RemoveToOpenCutting(world, _library, tunnels, tunnels[0], new EditSession("O", world));

        Assert.Empty(tunnels);
        Assert.Empty(world.Prefabs);
        Assert.Equal(before.Roads!.Data, world.Roads!.Data);
        TunnelTests.AssertNoNewSteps(world, before.Height, [], OpenCutting.Slope + 2 * Math.Abs(scene.Grade) + 0.06);
        for (int i = 0; i < built.Data.Length; i++) Assert.True(world.Height.Data[i] <= built.Data[i]);
        foreach (var (x, z, cell) in layout.Field.Cells())
            if (cell.Offset <= layout.Half + TunnelCutting.Verge && cell.Beyond <= 0 && cell.Along >= layout.Tunnel.Start.Along && cell.Along <= layout.Tunnel.End.Along)
                Assert.True(World.HeightToMetres(world.Height[x, z]) <= cell.Floor + 0.06, $"{x}, {z}: {World.HeightToMetres(world.Height[x, z])} over {cell.Floor}");
    }

    [Theory]
    [InlineData("straight", true)]
    [InlineData("slanted", false)]
    [InlineData("slanted", true)]
    [InlineData("curved", true)]
    public void It_is_the_same_as_a_cut_made_by_hand_also_after_the_highway_goes(string shape, bool uneven)
    {
        if (uneven) Uneven();
        Highway(Route(shape));
        var road = RoadOf(Route(shape), _world.Height);
        Raise();
        var hand = TunnelRoadTests.Copy(_world);
        (hand.Water, hand.Biomes) = (_world.Water!.Clone(), _world.Biomes);
        var handSettings = _settings.Clone();
        var tunnel = Tunnel(road);
        var ground = hand.Height.Clone();
        Open(tunnel);

        TunnelTests.AssertNoNewSteps(_world, ground, [], OpenCutting.Slope + (uneven ? 0.14 : 0.06));
        Assert.Equal(hand.Roads!.Data, _world.Roads!.Data);
        _world.Height.Data.CopyTo(hand.Height.Data, 0);
        Assert.Equal(StateOf(hand, handSettings, [], []), State());

        GeneratorData data = new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla);
        Run(s => new GeneratorStages(_world, _settings, data, _bridges, tunnels: _tunnels).Remove(GeneratorStage.Highways, s));
        new GeneratorStages(hand, handSettings, data, []).Remove(GeneratorStage.Highways, new EditSession("R", hand));
        Assert.Equal(StateOf(hand, handSettings, [], []), State());
        // The valley stays.
        Assert.InRange(World.HeightToMetres(_world.Height[(int)tunnel.Line[tunnel.Line.Count / 2].X, 525]), Base - 4, Base + 4);
    }

    /// <summary>A road that turns in the mountain has one opening along x and one along z. The banks of the two approaches meet over a wall.</summary>
    [Theory]
    [InlineData(541, 519)]
    [InlineData(481, 459)]
    public void No_wall_stays_where_the_approaches_of_a_turning_road_meet(int peakX, int peakZ)
    {
        // About 45 degrees to the map grid, turning a little.
        List<Vector2> route = [.. Enumerable.Range(0, 61).Select(i => (i + 15) * MathF.PI / 180).Select(a => new Vector2(900 - 600 * MathF.Cos(a), 100 + 600 * MathF.Sin(a)))];
        Highway(route);
        var road = RoadOf(route, _world.Height);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Clamp(1.5f * (120 - Vector2.Distance(new(x, z), new(peakX, peakZ))), 0, 100));
        var ground = _world.Height.Clone();
        var tunnel = Tunnel(road);
        Assert.NotEqual(tunnel.Start.AlongZ, tunnel.End.AlongZ);
        Open(tunnel);
        TunnelTests.AssertNoNewSteps(_world, ground, [], OpenCutting.Slope + 0.06);
    }

    /// <summary>The bed has the road's own height, so on flat ground its record takes all of the paint away.</summary>
    [Fact]
    public void The_highway_takes_its_paint_out_of_the_valley()
    {
        var tunnel = Scene("slanted");
        Open(tunnel);
        Run(s => new GeneratorStages(_world, _settings, new(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla), _bridges, tunnels: _tunnels).Remove(GeneratorStage.Highways, s));
        Assert.DoesNotContain(_world.Roads!.Data, p => p != 0);
    }

    [Fact]
    public void The_bed_gets_the_height_that_the_highway_left()
    {
        Uneven();
        Highway(Route("slanted"));
        var road = RoadOf(Route("slanted"), _world.Height);
        var left = _world.Height.Clone();
        Raise();
        var tunnel = Tunnel(road);
        Open(tunnel);
        var bed = new TunnelLayout(tunnel).Field.Cells().Where(c => c.Cell.Offset <= 4 && c.Cell.Along > tunnel.Start.Along + 5 && c.Cell.Along < tunnel.End.Along - 5).ToList();
        Assert.InRange(bed.Count(c => _world.Height[c.X, c.Z] == left[c.X, c.Z]), bed.Count * 0.95, bed.Count);
    }

    [Fact]
    public void An_old_record_far_from_the_line_makes_no_wall()
    {
        var tunnel = Scene();
        var ground = _world.Height.Clone();
        var road = _settings.PlacedRoads[0];
        road.Ground = GroundRecord.WriteRuns(GroundRecord.ReadRuns(road.Ground).Select(r => r.Kind != 4 ? r
            : r with { Values = [.. r.Values.Select(v => r.Z % 40 < 20 ? v + 5 * 257 : v)] }));
        Open(tunnel);
        TunnelTests.AssertNoNewSteps(_world, ground, [], OpenCutting.Slope + 0.06);
    }

    [Fact]
    public void Undo_and_redo_are_one_step()
    {
        var tunnel = Scene("slanted", uneven: true);
        string before = State();
        Open(tunnel);
        string after = State();
        Assert.NotEqual(before, after);
        _undo.Undo();
        Assert.Equal(before, State());
        _undo.Redo();
        Assert.Equal(after, State());
        _undo.Undo();
        Assert.False(_edits.Run(_world, "Open", s =>
        {
            TunnelTakeDown.RemoveToOpenCutting(_world, _library, _tunnels, _tunnels[0], s, _bridges, _settings);
            throw new InvalidOperationException("stop");
        }));
        Assert.Equal(before, State());
    }

    [Fact]
    public void The_valley_is_the_same_after_save_and_load()
    {
        Open(Scene("slanted"));
        string dir = Directory.CreateTempSubdirectory("mapeditor-cutting-").FullName;
        try
        {
            string path = Path.Combine(dir, "Cutting.7dmap");
            ProjectStore.Save(_world, path, new() { Generator = _settings, Bridges = _bridges, Tunnels = _tunnels });
            var world = ProjectStore.Load(path, out var loaded, out _);
            Assert.Empty(loaded.Tunnels);
            Assert.Empty(world.Prefabs);
            Assert.Equal(_world.Height.Data, world.Height.Data);
            Assert.Equal(_world.Roads!.Data, world.Roads!.Data);
            Assert.Equal(RecordsOf(_settings), RecordsOf(loaded.Generator!));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A_tunnel_of_the_mountain_range_tool_opens()
    {
        var route = Route("slanted");
        Highway(route);
        var paint = _world.Roads!.Clone();
        var cancel = TestContext.Current.CancellationToken;
        var outline = MountainRange.MeasureOutline(Size, [(200, 380), (820, 380), (820, 680), (200, 680)], cancel)!;
        var delta = MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: 60, SlopeWidth: 60), cancel);
        var range = new MountainRangeTunnels(_world, _library, MountainRange.Protect(_world, _library, outline, cancel: cancel), CrossingRoads.Find(_world, outline, cancel),
            _tunnels, _bridges, _settings.PlacedRoads).Plan(delta, cancel);
        Run(s => range.Apply(_world, _tunnels, s));
        TunnelExport.AddPieces(_library, _world, _tunnels);
        var ground = _world.Height.Clone();
        Open(Assert.Single(_tunnels));
        Assert.Equal(paint.Data, _world.Roads.Data);
        TunnelTests.AssertNoNewSteps(_world, ground, [], OpenCutting.Slope + 0.06);
        // The whole road is open.
        for (int z = 210; z < 840; z++) Assert.InRange(World.HeightToMetres(_world.Height[(int)(330 + (z + 0.5 - 200) * 370 / 650), z]), Base - 1, Base + 1);
    }

    [Fact]
    public void A_keep_area_does_not_stop_it()
    {
        var tunnel = Scene();
        _settings.KeepAreas = [KeepArea.Box(new(480, 480, 560, 560))];
        Open(tunnel);
        Assert.Equal(Base, World.HeightToMetres(_world.Height[512, 525]), 0.1);
    }

    [Fact]
    public void The_banks_stop_at_the_edge_of_the_map()
    {
        List<Vector2> route = [new(30.5f, 200), new(30.5f, 850)];
        Highway(route);
        var road = RoadOf(route, _world.Height);
        Raise();
        Open(Tunnel(road));
        Assert.True(World.HeightToMetres(_world.Height[0, 525]) < Base + 35);
    }

    // ---- what is in the way ----

    /// <summary>The ground gets lower up to about 35 m from the road here.</summary>
    [Theory]
    [InlineData("shop", 540, true)]
    [InlineData("part_car", 540, true)]
    [InlineData("shop", 565, false)]
    public void A_prefab_on_the_ground_that_goes_is_named(string name, int x, bool blocks)
    {
        var tunnel = Scene();
        Put(name, x, 510);
        if (blocks) AssertRefuses(tunnel, TunnelOpenRefusal.Prefab, name);
        else Open(tunnel);
    }

    /// <summary>The game folder no longer has it. Its south-west corner is west of the ground that goes.</summary>
    [Theory]
    [InlineData(30, false, TunnelOpenRefusal.Prefab)]
    [InlineData(150, true, TunnelOpenRefusal.Town)]
    [InlineData(null, false, null)]
    public void A_missing_prefab_is_in_the_way_with_its_saved_size(int? size, bool tile, TunnelOpenRefusal? reason)
    {
        var tunnel = Scene();
        Put("mod_shop", 455, 510);
        if (size is int side) _stored.Add(new("mod_shop", new(side, 12, side), -1, 0, [], 0, false, false, tile));
        if (reason is { } blocked) AssertRefuses(tunnel, blocked, tile ? null : "mod_shop");
        else Open(tunnel);
    }

    [Fact]
    public void The_levelled_ground_of_a_wilderness_poi_is_in_the_way_until_the_poi_is_gone()
    {
        var tunnel = Scene();
        var shop = Put("shop", 610, 510);
        _settings.PlacedWilderness.Add(new() { Name = "shop", Drawn = true, Prefabs = [PlacedPrefab.Of(shop)], Ground = GroundRecord.WriteRuns([new(4, 520, 535, 60, [.. Enumerable.Repeat(new[] { 20000, 20100 }, 60).SelectMany(v => v)])]) });
        AssertRefuses(tunnel, TunnelOpenRefusal.Prefab, "shop");
        _world.Prefabs.Remove(shop);
        Open(tunnel);
    }

    [Fact]
    public void A_poi_group_is_in_the_way()
    {
        var tunnel = Scene();
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new(Shop.Name, new(0, 50, 0), 0), new(Shop.Name, new(40, 50, 0), 0)]), _library);
        Run(s => new PoiGroupPlacer(_world, _library).Place(group, 560, 510, 0, s, _settings.PlacedWilderness));
        AssertRefuses(tunnel, TunnelOpenRefusal.PoiGroup);
    }

    [Fact]
    public void A_street_tile_is_in_the_way()
    {
        var tunnel = Scene();
        Put(Tile, 540, 450);
        AssertRefuses(tunnel, TunnelOpenRefusal.Town);
    }

    [Fact]
    public void The_ground_of_an_organic_town_is_in_the_way_while_it_stands()
    {
        var tunnel = Scene();
        var tile = Put(Tile, 700, 450);
        _settings.DrawnOutskirts.Add(new() { Area = new(535, 450, 700, 600), Tiles = [[700, 450]], Ground = GroundRecord.WriteRuns([new(4, 520, 535, 1, [20000, 20100])]) });
        AssertRefuses(tunnel, TunnelOpenRefusal.Town);
        _world.Prefabs.Remove(tile);
        Open(tunnel);
    }

    /// <summary>A gravel road that joins the highway in front of the tunnel, where the ground beside the road is a little higher.</summary>
    [Fact]
    public void A_side_road_that_joins_past_the_opening_is_not_in_the_way()
    {
        var tunnel = Scene();
        int z = tunnel.Start.At - 35;
        for (int x = 518; x < 560; x++)
            for (int k = z - 3; k < z + 3; k++)
            {
                _world.Roads![x, k] = (byte)RoadType.Gravel;
                _world.Height[x, k] = TerrainBrush.ToRaw(Base + Math.Min(6, (x - 517) * 0.9f));
            }
        var ground = _world.Height.Clone();
        Open(tunnel);
        for (int x = 518; x < 560; x++) Assert.Equal(ground[x, z], _world.Height[x, z]);
    }

    /// <summary>The deck stands on the ground that goes, or only its ramp does.</summary>
    [Theory]
    [InlineData(560, 510)]
    [InlineData(600, 510)]
    public void A_bridge_of_the_bridge_tool_is_in_the_way(int x, int z)
    {
        var tunnel = Scene();
        Run(s => BridgeTool.Add(_world, BridgeKit.From(_library)!, _bridges, new BridgeLine(false, z, x, 6), 82, s));
        AssertRefuses(tunnel, TunnelOpenRefusal.Bridge);
    }

    /// <summary>The bridge and its ramps stand clear. Only the bank of a ramp would reach the ground that goes, when it is built again.</summary>
    [Fact]
    public void A_bridge_whose_bank_would_reach_there_is_in_the_way()
    {
        var tunnel = Scene();
        Run(s => BridgeTool.Add(_world, BridgeKit.From(_library)!, _bridges, new BridgeLine(true, 575, 440, 3), 82, s));
        _bridges[0].Grounds = [];
        AssertRefuses(tunnel, TunnelOpenRefusal.Bridge);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bridge_of_the_highways_stage_is_in_the_way(bool pieces)
    {
        var tunnel = Scene();
        var bridge = new HighwayRoad { Kind = HighwayKind.Bridge };
        if (pieces) bridge.Prefabs = [PlacedPrefab.Of(Put(HighwayStage.BridgeTile, 535, 510))];
        else bridge.Ground = GroundRecord.WriteRuns([new(4, 520, 535, 1, [20000, 20100])]);
        _settings.PlacedRoads.Add(bridge);
        AssertRefuses(tunnel, TunnelOpenRefusal.Bridge);
    }

    [Theory]
    [InlineData(540, true)]
    [InlineData(565, false)]
    public void Another_road_is_in_the_way(int x, bool blocks)
    {
        var tunnel = Scene();
        for (int z = 500; z < 540; z++) _world.Roads![x, z] = (byte)RoadType.Gravel;
        if (blocks) AssertRefuses(tunnel, TunnelOpenRefusal.Road);
        else Open(tunnel);
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(20, false)]
    [InlineData(150, false)]
    public void Another_tunnel_close_by_is_in_the_way(int gap, bool blocks)
    {
        Highway(Route("straight"));
        var road = RoadOf(Route("straight"), _world.Height);
        Raise(300, 420, 30);
        Raise(420 + gap, 540 + gap, 30);
        Tunnel(road);
        Tunnel(road);
        var (first, second) = (_tunnels[0], _tunnels[1]);
        if (blocks)
        {
            AssertRefuses(first, TunnelOpenRefusal.Tunnel);
            Run(s => TunnelTakeDown.RemoveToSolidGround(_world, _library, _tunnels, second, s, _bridges, _settings));
            first = Assert.Single(_tunnels);
        }
        var grounds = second.Grounds;
        Open(first);
        if (!blocks) Assert.Same(grounds, Assert.Single(_tunnels).Grounds);
    }

    [Theory]
    [InlineData(60, true)]
    [InlineData(1, false)]
    public void Water_that_would_run_in_is_in_the_way(byte level, bool blocks)
    {
        var tunnel = Scene();
        for (int z = 515; z < 525; z++)
            for (int x = 530; x < 540; x++) _world.Water![x, z] = level;
        if (blocks) AssertRefuses(tunnel, TunnelOpenRefusal.Water);
        else Open(tunnel);
    }

    // ---- texts ----

    [Fact]
    public void The_question_offers_the_open_cutting_or_says_what_is_in_the_way()
    {
        Assert.Equal(("Open Cutting", "Solid Ground"), (TunnelText.OpenCutting, TunnelText.SolidGround));
        var free = TunnelText.DeleteQuestion(null);
        Assert.Equal("", free.Box);
        Assert.Contains("Open Cutting:", free.Body);
        foreach (var reason in Enum.GetValues<TunnelOpenRefusal>())
        {
            var blocked = TunnelText.DeleteQuestion(new(reason, "shop"));
            Assert.StartsWith("Open Cutting is not possible: ", blocked.Box);
            Assert.DoesNotContain("Open Cutting", blocked.Body);
            Assert.Equal(reason == TunnelOpenRefusal.Prefab, blocked.Box.Contains("shop"));
        }
    }
}
