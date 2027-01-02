using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>What stood beside a tunnel before it was built, and the rules that the stages follow beside one.</summary>
public sealed class TunnelNearbyTests
{
    private const int Size = 1024;
    private const float Base = 40;

    private static readonly PrefabInfo Shop = new("shop_test", "POIs", new Int3(25, 10, 25), 0, 0, 0, ["wilderness"], null)
    {
        DuplicateRepeatDistance = 0, Markers = [new(new Int3(10, 0, 0), new Int3(4, 1, 4), MarkerType.RoadExit)],
    };
    private static readonly PrefabInfo Barn = new("barn_test", "POIs", new Int3(60, 10, 25), 0, 0, 0, [], null);
    private static readonly PrefabInfo Tile = new("rwg_tile_rural_straight", "Tiles", new Int3(150, 10, 150), 0, 0, 0, ["streettile"], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop, Barn,
        new(BridgeOp.Tile, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null), new(BridgeOp.End, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null),
        .. TownGenerator.ShapeNames.Select(shape => Tile with { Name = $"rwg_tile_rural_{shape}" })]);
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <township name="rural"><property name="outskirt_district" value="rural"/></township>
          <district name="rural"><property name="spawn_weight" value="1"/><property name="required_township" value="rural"/></district>
        </rwgmixer>
        """), Size);

    private readonly World _world = TestWorlds.Flat(Size, Base, water: true, roads: true);
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly List<PlacedBridge> _bridges = [];
    private readonly GeneratorSettings _settings = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;
    private static BridgeKit Kit => BridgeKit.From(Library)!;

    /// <summary>A road north through a mountain from west to east, or through a hill of its own. Without the ridges there is only the relief.</summary>
    private TunnelRoad Mountain(bool wide = true, float relief = 0, bool ridges = true)
    {
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                float ridge = Math.Clamp(Math.Min(z - 440, 610 - z), 0, 40);
                if (!ridges) ridge = 0;
                if (!wide) ridge = Math.Min(ridge, Math.Max(0, (75 - Math.Abs(x - 512)) * 0.7f));
                _world.Height[x, z] = TerrainBrush.ToRaw(Base + ridge + relief * MathF.Sin(x / 45f) * MathF.Sin(z / 38f));
            }
        return new([.. Enumerable.Range(0, 133).Select(i => new TunnelPoint(512.5f, 200 + i * 5, Base))], 9, 6, RoadType.Asphalt);
    }

    private PlacedTunnel Build(TunnelRoad road, bool seeBridges = true)
    {
        var plan = Assert.Single(TunnelTool.Plan(_world, Library, _tunnels, road, seeBridges ? _bridges : []));
        Assert.Null(plan.Refusal);
        return TunnelTool.Add(_world, Library, _tunnels, plan, Session(), bridges: seeBridges ? _bridges : null);
    }

    private EditSession Session() => new("Edit", _world);

    private GeneratorStages Stages(List<PlacedTunnel>? tunnels) =>
        new(_world, _settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla), _bridges, tunnels: tunnels);

    private static void AssertSame(Grid<ushort> before, World world, IReadOnlyList<GridRect> areas)
    {
        foreach (var area in areas)
        {
            var r = area.Clamp(world.Size, world.Size);
            for (int z = r.Z0; z < r.Z1; z++)
                Assert.True(before.Row(z)[r.X0..r.X1].SequenceEqual(world.Height.Row(z)[r.X0..r.X1]), $"The ground changed in row {z}, {r.X0} to {r.X1}.");
        }
    }

    private static readonly GridRect Everything = new(0, 0, Size, Size);

    // ---- bridges from before the tunnel ----

    /// <summary>A bridge that a tunnel may stand beside is still there after Rebuild all, and both give their ground back.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void A_tunnel_is_refused_where_a_standing_bridge_could_not_be_built_again(int seed)
    {
        var (counts, failures) = BesideBridges(seed, 6);
        Assert.True(failures.Count == 0, string.Join(" | ", failures) + " " + counts);
    }

    private static ((int Built, int Refused) Counts, List<string> Failures) BesideBridges(int seed, int scenes)
    {
        var random = new Random(seed * 7919);
        int built = 0, refused = 0;
        var failures = new List<string>();
        for (int n = 0; n < scenes; n++)
        {
            var t = new TunnelNearbyTests();
            var road = t.Mountain(wide: n % 2 == 0, relief: n % 3);
            bool alongZ = random.Next(2) == 0;
            int pieces = random.Next(3, 9), away = random.Next(22, 90) * (random.Next(2) == 0 ? 1 : -1);
            var line = alongZ ? new BridgeLine(true, 512 + away, random.Next(230, 720), pieces)
                : new BridgeLine(false, random.Next(230, 800), away > 0 ? 512 + away : 512 + away - pieces * BridgeOp.Piece, pieces);
            var bare = t._world.Height.Clone();
            int y = Math.Max(1, BridgeTool.AutoY(t._world, line) + random.Next(-8, 21));
            var bridge = BridgeTool.Add(t._world, Kit, t._bridges, line, y, t.Session());
            // A dam across the road is a second stretch to go under.
            var plans = TunnelTool.Plan(t._world, Library, [], road, t._bridges);
            if (plans is not [{ Refusal: null } plan])
            {
                refused++;
                continue;
            }
            built++;
            TunnelTool.Add(t._world, Library, t._tunnels, plan, t.Session(), bridges: t._bridges);
            var ground = TunnelBuffer.GroundOf(t._tunnels);
            var before = t._world.Height.Clone();
            string scene = $"seed {seed}, scene {n}: {line}, height {y}";
            if (random.Next(2) == 0)
            {
                var (_, dropped) = BridgeTool.RebuildEvery(t._world, Kit, t._bridges, t.Session(), tunnels: t._tunnels);
                if (dropped > 0) failures.Add($"{scene}: dropped");
                if (Differ(before, t._world.Height, ground)) failures.Add($"{scene}: the rebuilt bridge changed the tunnel's ground");
                bridge = t._bridges.FirstOrDefault();
            }
            if (bridge is not null) BridgeTool.Remove(t._world, t._bridges, bridge, t.Session(), Library, tunnels: t._tunnels);
            if (Differ(before, t._world.Height, ground)) failures.Add($"{scene}: the tunnel's ground went with the bridge");
            TunnelTakeDown.RemoveToSolidGround(t._world, Library, t._tunnels, t._tunnels[0], t.Session(), t._bridges);
            if (Differ(bare, t._world.Height, [Everything])) failures.Add($"{scene}: the ground isn't back");
        }
        return ((built, refused), failures);

        static bool Differ(Grid<ushort> a, Grid<ushort> b, IReadOnlyList<GridRect> areas) => areas.Any(r =>
            Enumerable.Range(r.Z0, r.Z1 - r.Z0).Any(z => !a.Row(z)[r.X0..r.X1].SequenceEqual(b.Row(z)[r.X0..r.X1])));
    }

    /// <summary>
    /// Where a tunnel leaves no room for today's height and ramps, a bridge that is built again keeps its own, and its banks leave the
    /// tunnel's ground as it is (#1050).
    /// </summary>
    [Theory]
    [InlineData("higher deck", false, false)]
    [InlineData("higher deck", true, false)]
    [InlineData("higher deck", false, true)]
    [InlineData("end of the bank", false, false)]
    [InlineData("end of the bank", true, false)]
    [InlineData("mountain range", false, false)]
    [InlineData("mountain range", true, false)]
    public void A_bridge_beside_a_tunnel_keeps_its_height_where_a_new_one_does_not_fit(string scene, bool byStage, bool oldProject)
    {
        // A higher deck would put its ramps in the way in the first scene. In the others the deck is the same height
        // and only the last metre of a bank is in the way.
        var (line, y) = scene switch
        {
            "higher deck" => (new BridgeLine(true, 457, 456, 5), 46),
            "end of the bank" => (new BridgeLine(true, 457, 473, 7), 47),
            _ => (new BridgeLine(true, 558, 682, 7), 29),
        };
        bool range = scene == "mountain range";
        var road = Mountain(wide: false, relief: scene == "higher deck" ? 3 : 2, ridges: !range);
        if (range) PaintRoad(road);
        if (scene == "higher deck") Assert.True(BridgeTool.AutoY(_world, line) > y);
        var bare = _world.Height.Clone();
        var bridge = BridgeTool.Add(_world, Kit, _bridges, line, y, Session());
        var (start, end) = (bridge.StartRampLength, bridge.EndRampLength);
        if (range) BuildRange();
        else Build(road);
        if (oldProject) (bridge.StartRampLength, bridge.EndRampLength) = (null, null);
        _settings.Wilderness.CountScale = 0;
        var ground = TunnelBuffer.GroundOf(_tunnels);
        var before = _world.Height.Clone();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        // What is left without a rebuild. The range's mountain stays.
        Grid<ushort>[] gone = [Gone(bridgeFirst: true), Gone(bridgeFirst: false)];
        if (!range) Assert.All(gone, g => Assert.Equal(bare.Data, g.Data));

        Assert.True(edits.Run(_world, "Rebuild", s =>
        {
            if (byStage) Assert.Equal((1, 0), Stages(_tunnels).Wilderness(s, cancel: Cancel).Changes is var c ? (c.BridgesRebuilt, c.BridgesDropped) : default);
            else Assert.Equal((1, 0), BridgeTool.RebuildEvery(_world, Kit, _bridges, s, tunnels: _tunnels));
        }));
        var built = Assert.Single(_bridges);
        Assert.NotSame(bridge, built);
        Assert.Equal((line, y, start, end), (built.Where, built.Y, built.StartRampLength, built.EndRampLength));
        AssertSame(before, _world, ground);

        Assert.Equal(gone[0].Data, Gone(bridgeFirst: true).Data);
        Assert.Equal(gone[1].Data, Gone(bridgeFirst: false).Data);
        undo.Undo();
        Assert.Equal(before.Data, _world.Height.Data);
        Assert.Equal((y, oldProject ? null : start), (Assert.Single(_bridges).Y, _bridges[0].StartRampLength));

        Grid<ushort> Gone(bool bridgeFirst)
        {
            Assert.True(edits.Run(_world, "Remove both", s =>
            {
                if (bridgeFirst) BridgeTool.Remove(_world, _bridges, _bridges[0], s, Library, tunnels: _tunnels);
                if (bridgeFirst) AssertSame(before, _world, ground);
                while (_tunnels.Count > 0) TunnelTakeDown.RemoveToSolidGround(_world, Library, _tunnels, _tunnels[0], s, _bridges);
                if (!bridgeFirst) BridgeTool.Remove(_world, _bridges, _bridges[0], s, Library, tunnels: _tunnels);
            }));
            var left = _world.Height.Clone();
            undo.Undo();
            return left;
        }
    }

    [Fact]
    public void A_ramp_that_keeps_its_length_beside_a_tunnel_still_stops_at_a_prefab()
    {
        var road = Mountain(wide: false, relief: 3);
        _world.Prefabs.Add(new() { Name = Shop.Name, Position = new(_world.GridToWorld(445), 40, _world.GridToWorld(541)) });
        var line = new BridgeLine(true, 457, 456, 5);
        Assert.True(BridgeTool.AutoY(_world, line) > 46);
        BridgeTool.Add(_world, Kit, _bridges, line, 46, Session());
        Assert.Equal(40, _bridges[0].EndRampLength);
        Build(road);
        var before = _world.Height.Clone();
        Assert.Equal((1, 0), BridgeTool.RebuildEvery(_world, Kit, _bridges, Session(), tunnels: _tunnels));
        Assert.Equal((46, 40), (_bridges[0].Y, _bridges[0].EndRampLength));
        Assert.Equal(before.Data, _world.Height.Data);
    }

    [Fact]
    public void A_bridge_that_fits_beside_a_tunnel_gets_todays_height()
    {
        Build(Mountain());
        var line = new BridgeLine(true, 700, 250, 4);
        int y = BridgeTool.AutoY(_world, line);
        BridgeTool.Add(_world, Kit, _bridges, line, y + 6, Session(), tunnels: _tunnels);
        Assert.Equal((1, 0), BridgeTool.RebuildEvery(_world, Kit, _bridges, Session(), tunnels: _tunnels));
        Assert.Equal(y, _bridges[0].Y);
    }

    private void PaintRoad(TunnelRoad road)
    {
        foreach (var (x, z, _) in new TunnelField(new TunnelLine([road.Points[0] with { Z = 60 }, road.Points[^1] with { Z = 960 }]), 4.5).Cells())
            _world.Roads![x, z] = (byte)RoadType.Asphalt;
    }

    /// <summary>A mountain range across the painted road, with a tunnel for it.</summary>
    private void BuildRange()
    {
        var outline = Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(Size, [(200, 330), (820, 330), (820, 690), (200, 690)], Cancel));
        var delta = MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: 60, SlopeWidth: 60, RoadSideSlope: 33), Cancel);
        var range = new MountainRangeTunnels(_world, Library, MountainRange.Protect(_world, Library, outline, cancel: Cancel),
            CrossingRoads.Find(_world, outline, Cancel), _tunnels, _bridges, []).Plan(delta, Cancel);
        Assert.NotEmpty(range.Tunnels);
        range.Apply(_world, _tunnels, Session());
    }

    /// <summary>
    /// A tunnel in ground that an older bridge or town had changed takes over what they would put back there, so it is still right
    /// after they are gone, and the first ground comes back with the tunnel.
    /// </summary>
    [Theory]
    [InlineData("delete")]
    [InlineData("rebuild")]
    [InlineData("move")]
    [InlineData("stage")]
    [InlineData("town")]
    public void Older_ground_under_a_tunnel_is_handed_to_it(string way)
    {
        var road = PrepareOlder(way);
        var control = new TunnelNearbyTests();
        control.PrepareOlder(way);
        var tunnel = Build(road, seeBridges: false);
        var bare = new TunnelNearbyTests();
        bare.Mountain();
        var cut = tunnel.Grounds.Take(2).SelectMany(GroundRecord.ReadRuns).Where(r => r.Kind == 4).ToList();
        Assert.Contains(cut, r => Enumerable.Range(0, r.Count).Any(i => r.Values[2 * i] != bare._world.Height[r.X0 + i, r.Z]));
        GridRect[] cells = [.. cut.Select(r => new GridRect(r.X0, r.Z, r.X0 + r.Count, r.Z + 1))];
        var before = _world.Height.Clone();

        TakeOlderDown(way);
        control.TakeOlderDown(way);
        AssertSame(before, _world, cells);
        TunnelTakeDown.RemoveToSolidGround(_world, Library, _tunnels, _tunnels[0], Session(), _bridges, _settings);
        foreach (var bridge in _bridges.ToArray()) BridgeTool.Remove(_world, _bridges, bridge, Session(), Library);
        foreach (var bridge in control._bridges.ToArray()) BridgeTool.Remove(control._world, control._bridges, bridge, control.Session(), Library);
        AssertSame(control._world.Height, _world, [Everything]);
    }

    private TunnelRoad PrepareOlder(string way)
    {
        var road = Mountain();
        _settings.Wilderness.CountScale = 0;
        if (way == "town")
        {
            // A street of its outskirts on a dam: the bank reaches the way into the tunnel.
            var street = new RoadPath([new(549, 360), new(549, 470)], RoadType.Asphalt, 4.5f);
            var line = RoadOp.Centreline(street.Points);
            var record = GroundRecord.Capture(_world, street, line, () =>
                RoadOp.Draw(_world, street, line, [.. line.Select(_ => Base + 12)], Session(), Library));
            _settings.Sites = [new TownSite { Township = "rural", Seed = 5, Built = true, Outskirts = new() { Ground = record } }];
        }
        else BridgeTool.Add(_world, Kit, _bridges, new(true, 560, 330, 4), 46, Session());
        return road;
    }

    private void TakeOlderDown(string way)
    {
        if (way == "delete") BridgeTool.Remove(_world, _bridges, _bridges[0], Session(), Library, tunnels: _tunnels);
        else if (way == "rebuild") BridgeTool.RebuildEvery(_world, Kit, _bridges, Session(), tunnels: _tunnels);
        else if (way == "move") BridgeTool.Replace(_world, Kit, _bridges, _bridges[0], new(true, 800, 330, 4), 46, Session(), tunnels: _tunnels);
        else if (way == "stage") Stages(_tunnels).Wilderness(Session(), cancel: Cancel);
        else Assert.Equal(1, Stages(_tunnels).ReplanTowns(Session(), Cancel).Changes.Towns);
    }

    // ---- prefabs from before the tunnel ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_prefab_beside_a_tunnel_can_be_replaced_turned_and_moved_no_nearer(bool tile)
    {
        var info = tile ? Tile : Shop;
        var road = Mountain();
        var tunnel = Build(road);
        int edge = TunnelBuffer.BoundsOf(TunnelBuffer.Of(tunnel)).X1;
        var prefab = new PrefabInstance { Name = info.Name, Position = new(_world.GridToWorld(edge + 2), 52, _world.GridToWorld(450)) };
        _world.Prefabs.Add(prefab);
        var spot = new PrefabSpot(prefab.Position.X, 52, prefab.Position.Z, 0);
        var ground = TunnelBuffer.GroundOf(tunnel);
        var before = _world.Height.Clone();
        Assert.NotNull(PrefabPlacer.TunnelBlocked(_world, info, spot, _tunnels));

        var other = tile ? Library.Find("rwg_tile_rural_t")! : Shop;
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, prefab, other, tunnels: _tunnels).Blocked);
        Assert.DoesNotContain(PrefabPlacer.PlanReplace(_world, Library, prefab, other, tunnels: _tunnels).Warnings, w => w.Contains("tunnel"));
        prefab = PrefabPlacer.Replace(_world, Library, prefab, other, true, Session(), tunnels: _tunnels).Prefab;
        PrefabPlacer.Move(_world, Library, prefab, spot with { Rotation = 2 }, true, Session(), tunnels: _tunnels);
        Assert.Null(new PrefabGroup(_world, Library, [prefab], [], tunnels: _tunnels).Apply(1, 0, 0, true, true, Session()));
        Assert.Equal(spot.X + 1, prefab.Position.X);
        Assert.Equal(World.MetresToHeight(PrefabPlacer.GroundUnder(info, prefab.Position.Y)), _world.Height[edge + 10, 460]);
        // The new blend ended before the tunnel.
        Assert.NotEqual(before.Data, _world.Height.Data);
        AssertSame(before, _world, ground);

        // Nearer is still refused.
        var nearer = spot with { X = prefab.Position.X - 1 };
        Assert.Throws<EditRefusedException>(() => PrefabPlacer.Move(_world, Library, prefab, nearer, true, Session(), tunnels: _tunnels));
        Assert.NotNull(new PrefabGroup(_world, Library, [prefab], [], tunnels: _tunnels).Preview(-1, 0, 0).Problem);
        if (!tile) Assert.NotNull(PrefabPlacer.PlanReplace(_world, Library, prefab, Barn, tunnels: _tunnels).Blocked);
    }

    [Fact]
    public void Without_levelling_only_the_buffer_counts()
    {
        var tunnel = Build(Mountain());
        int edge = TunnelBuffer.Of(tunnel).Where(r => r.Z0 < 540 && r.Z1 > 515).Max(r => r.X1);
        var spot = new PrefabSpot(_world.GridToWorld(edge + 1), 52, _world.GridToWorld(515), 0);
        var far = new PrefabInstance { Name = Shop.Name, Position = new(spot.X + 100, 52, spot.Z) };
        _world.Prefabs.Add(far);
        Assert.Contains("too close to a tunnel", PrefabPlacer.Check(_world, Library, Shop, spot, tunnels: _tunnels));
        Assert.DoesNotContain("too close to a tunnel", PrefabPlacer.Check(_world, Library, Shop, spot, tunnels: _tunnels, flatten: false));

        var group = new PrefabGroup(_world, Library, [far], [], tunnels: _tunnels);
        Assert.NotNull(group.Preview(-100, 0, 0).Problem);
        Assert.Null(group.Preview(-100, 0, 0, flatten: false).Problem);
        Assert.NotNull(group.Preview(-102, 0, 0, flatten: false).Problem);
        Assert.NotNull(group.Apply(-100, 0, 0, true, true, Session()));
        var before = _world.Height.Clone();
        Assert.Null(group.Apply(-100, 0, 0, false, true, Session()));
        Assert.Equal(before.Data, _world.Height.Data);

        far.Position = far.Position with { X = _world.GridToWorld(edge + 20) };
        // The barn is wider, so it comes nearer than the shop.
        Assert.NotNull(PrefabPlacer.PlanReplace(_world, Library, far, Barn, tunnels: _tunnels).Blocked);
        Assert.Null(PrefabPlacer.PlanReplace(_world, Library, far, Barn, tunnels: _tunnels, flatten: false).Blocked);
    }

    // ---- the stages ----

    [Fact]
    public void Wilderness_pois_and_their_roads_leave_the_tunnels_ground_as_it_is()
    {
        var road = Mountain(relief: 4);
        // A road beside the tunnel for the POIs to join.
        RoadOp.Draw(_world, new RoadPath([new(660, 100), new(660, 950)], RoadType.Asphalt, 4.5f, Grade: false), Session());
        var tunnel = Build(road);
        var ground = TunnelBuffer.GroundOf(tunnel);
        var buffer = TunnelBuffer.Of(tunnel);
        _settings.Wilderness.Roads = true;
        _settings.Wilderness.Gap = 0;
        int near = 0, roads = 0, all = 0;
        for (int seed = 1; seed <= 24; seed++)
        {
            _settings.Wilderness.Seed = seed;
            var undo = new UndoStack();
            var before = _world.Height.Clone();
            Assert.True(new EditRunner(undo).Run(_world, "Wilderness", s => Stages(_tunnels).Wilderness(s, cancel: Cancel)));
            AssertSame(before, _world, ground);
            foreach (var poi in _settings.PlacedWilderness.Where(p => p.Drawn))
            {
                var cells = PrefabPlacer.Footprint(_world, Shop, poi.X, poi.Z, poi.Rotation);
                Assert.False(TunnelBuffer.MeetsBlend(ground, cells, PrefabPlacer.PoiBlend));
                if (TunnelBuffer.MeetsBlend(ground, cells, 60)) near++;
                if (poi.Road is not { Points.Count: > 1 } own) continue;
                all++;
                Assert.False(TunnelBuffer.CrossesRoad(buffer, [.. own.Points.Select(p => new Vector2(p[0], p[1]))], HighwayStage.Step));
                if (TunnelBuffer.CrossesRoad(ground, [.. own.Points.Select(p => new Vector2(p[0], p[1]))], own.Radius + 32)) roads++;
            }
            undo.Undo();
        }
        Assert.True(near > 0 && roads > 0, $"{near} POIs and {roads} roads near the tunnel of {all}");
    }

    /// <summary>Planned round the buffer with room for their banks, not along its edge.</summary>
    [Fact]
    public void Planned_highways_leave_room_beside_a_tunnel()
    {
        int near = 0;
        foreach (int row in new[] { 2, 3, 4 })
        {
            var scene = new TunnelNearbyTests();
            var road = scene.Mountain(wide: false);
            foreach (int x in new[] { 1, 5 })
                scene._world.Prefabs.Add(new() { Name = "rwg_tile_rural_intersection", Position = new(scene._world.GridToWorld(x * 150), 40, scene._world.GridToWorld(row * 150)) });
            scene._settings.Highways.Bridges = false;
            scene._settings.Highways.JoinUp = true;
            var buffer = TunnelBuffer.Of(scene.Build(road));
            for (int seed = 1; seed <= 4; seed++)
            {
                scene._settings.Highways.Seed = seed;
                scene.Stages(scene._tunnels).PlanRoads(scene.Session(), cancel: Cancel);
                Assert.NotEmpty(scene._settings.RoadPlan!.Roads);
                foreach (var planned in scene._settings.RoadPlan.Roads)
                {
                    Vector2[] line = [.. planned.Line.Select(p => p.ToVector())];
                    Assert.False(TunnelBuffer.CrossesRoad(buffer, line, HighwayStage.Step));
                    if (TunnelBuffer.CrossesRoad(buffer, line, HighwayStage.Step * 5)) near++;
                }
            }
        }
        Assert.True(near > 0, "No road came near the tunnel.");
    }

    [Fact]
    public void An_edited_road_that_runs_into_a_tunnels_buffer_is_refused()
    {
        var road = Mountain();
        foreach (int x in new[] { 1, 5 })
            _world.Prefabs.Add(new() { Name = "rwg_tile_rural_intersection", Position = new(_world.GridToWorld(x * 150), 40, _world.GridToWorld(150)) });
        _settings.Highways.JoinUp = true;
        Build(road);
        var stages = Stages(_tunnels);
        stages.PlanRoads(Session(), cancel: Cancel);
        var plan = _settings.RoadPlan!;
        using var edit = Assert.IsType<HighwayStage.RoadEditContext>(stages.PrepareRoadEdit(null));
        PlannedRoad Across(float x) => new(HighwayKind.JoinUp, [new(x, 460), new(x, 600)], [new(x, 460), new(x, 600)], StartsAtTown: false, EndsAtTown: false, Pinned: true);
        Assert.Throws<EditRefusedException>(() => stages.ApplyRoadEdit(Session(), edit, plan with { Roads = plan.Roads.Add(Across(520)) }));
        Assert.Same(plan, _settings.RoadPlan);
        Assert.True(stages.ApplyRoadEdit(Session(), edit, plan with { Roads = plan.Roads.Add(Across(900)) }));
    }

    // ---- outskirts ----

    /// <summary>A tunnel across a main street: the street goes another way or not at all, and its banks leave the tunnel's ground alone.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(9)]
    public void Main_streets_keep_off_tunnels(int seed)
    {
        using var scene = new OutskirtTests();
        var free = scene.StagePlan(seed, 30, null);
        var streets = free.Plan.MainStreets.Where(s => s.Points.Count > 1).ToList();
        Assert.NotEmpty(streets);
        GridRect[] ground = [.. streets.Select(s => Vector2.Lerp(s.Points[0], s.Points[^1], 0.6f)).Select(p => new GridRect((int)p.X - 15, (int)p.Y - 15, (int)p.X + 15, (int)p.Y + 15))];
        var room = new TunnelRoom([.. ground.Select(r => TunnelBuffer.Expand(r, TunnelBuffer.Margin))], ground);
        var (world, plan, before) = scene.StagePlan(seed, 30, room);
        Assert.All(plan.MainStreets, s => Assert.False(TunnelBuffer.CrossesRoad(room.Buffer, s.Points, s.Radius), "A main street runs into a buffer."));
        OutskirtBuilder.Apply(world, scene.Library, plan, new EditSession("Outskirts", world));
        AssertSame(before, world, ground);
    }

    /// <summary>A bank or an eased step that reaches a tunnel's ground ends before it.</summary>
    [Fact]
    public void Building_outskirts_leaves_a_tunnels_ground_beside_a_street()
    {
        using var scene = new OutskirtTests();
        var (world, free, _, _) = scene.Planned(OutskirtMethod.Flow, hills: 30);
        var (control, plain, _, _) = scene.Planned(OutskirtMethod.Flow, hills: 30);
        GridRect[] ground = [.. free.Streets.Concat(free.Lots.SelectMany(l => l.Drives)).SelectMany(s => s.Line.Where((_, i) => i % 5 == 0))
            .Select(p => new GridRect((int)p.X + 8, (int)p.Y + 8, (int)p.X + 14, (int)p.Y + 14))
            .Where(r => !free.Lots.Any(l => TunnelBuffer.Overlaps([TunnelBuffer.Expand(l.Cells, PrefabPlacer.PoiBlend)], r)))];
        var plan = new OutskirtPlan { Options = free.Options with { Tunnels = new(ground, ground) }, Tiles = free.Tiles };
        plan.Streets.AddRange(free.Streets);
        plan.Lots.AddRange(free.Lots);
        var before = world.Height.Clone();
        OutskirtBuilder.Apply(world, scene.Library, plan, new EditSession("Outskirts", world));
        OutskirtBuilder.Apply(control, scene.Library, plain, new EditSession("Outskirts", control));
        AssertSame(before, world, ground);
        Assert.Contains(ground, r => control.Height[r.X0, r.Z0] != before[r.X0, r.Z0]);
    }

    /// <summary>Tunnels where the outskirts would have put something: they keep off the buffers and leave the ground as it is.</summary>
    [Theory]
    [MemberData(nameof(OutskirtTests.Methods), MemberType = typeof(OutskirtTests))]
    public void Outskirts_keep_off_tunnels(OutskirtMethod method)
    {
        using var scene = new OutskirtTests();
        var (_, free, _, _) = scene.Planned(method, hills: 14);
        var ground = free.Lots.Where((_, i) => i % 6 == 0).Select(l => TunnelBuffer.Expand(l.Cells, -8)).ToArray();
        var room = new TunnelRoom([.. ground.Select(r => TunnelBuffer.Expand(r, TunnelBuffer.Margin))], ground);
        var (world, plan, edits, _) = scene.Planned(method, hills: 14, tunnels: room);
        Assert.True(plan.Lots.Count > 10);
        const int blend = PrefabPlacer.PoiBlend;
        Assert.All(plan.Lots, l => Assert.False(TunnelBuffer.Overlaps(room.Buffer, l.Cells)));
        Assert.All(plan.Streets.Concat(plan.Lots.SelectMany(l => l.Drives)), s =>
            Assert.False(TunnelBuffer.CrossesRoad(room.Buffer, s.Line, s.Radius), "A street runs into a buffer."));
        Assert.Contains(plan.Lots, l => TunnelBuffer.Overlaps([.. room.Buffer.Select(r => TunnelBuffer.Expand(r, blend * 2))], l.Cells));
        var before = world.Height.Clone();
        Assert.True(edits.Run(world, "Outskirts", s => OutskirtBuilder.Apply(world, scene.Library, plan, s)));
        AssertSame(before, world, ground);
    }
}
