using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Where tunnels and nearby building keep clear of one another.</summary>
public sealed partial class TunnelBufferTests
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(0.035f, true)]
    public void An_approach_ends_before_a_distant_bump(float grade, bool uneven)
    {
        var world = TestWorlds.Flat(1024, 60, roads: true);
        var points = new List<TunnelPoint>();
        for (int z = 12; z < 1012; z += 4)
            points.Add(new(512.5f, z, Floor(z)));
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
            {
                float ridge = Math.Clamp(42 - Math.Abs(z - 350), 0, 24);
                float bump = Math.Clamp(26 - Math.Abs(z - 900), 0, 7);
                float noise = uneven ? 0.3f * MathF.Sin(z * 0.17f + x * 0.12f) : 0;
                world.Height[x, z] = TerrainBrush.ToRaw(Floor(z) + Math.Max(ridge, bump) + noise);
                if (Math.Abs(x - 512) <= 4 || z == 990) world.Roads![x, z] = (byte)RoadType.Asphalt;
            }
        var road = new TunnelRoad(points, 9, 6, RoadType.Asphalt);
        var plan = Assert.Single(TunnelTool.Plan(world, Library, [], road), p => p.Refusal != TunnelRefusal.TooShort);
        Assert.Null(plan.Refusal);
        var tunnel = TunnelTool.Add(world, Library, [], plan, new EditSession("Tunnel", world));
        Assert.All(TunnelBuffer.Of(tunnel), area => Assert.InRange(area.Z1, 300, 470));

        float Floor(int z) => 60 + grade * (z - 350);
    }

    private const int Size = 1024;
    private const float Base = 40;

    private static readonly PrefabInfo BridgeTile = new(BridgeOp.Tile, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null);
    private static readonly PrefabInfo BridgeEnd = new(BridgeOp.End, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null);
    private static readonly PrefabInfo Shop = new("shop_test", "POIs", new Int3(25, 10, 25), 0, 0, 0, ["wilderness"], null);
    private static readonly PrefabInfo Tile = new("rwg_tile_rural_straight", "Tiles", new Int3(150, 10, 150), 0, 0, 0, ["streettile"], null);
    private static readonly PrefabInfo Prop = new("part_car_test", "Parts", new Int3(5, 3, 5), 0, 0, 0, ["part"], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([BridgeTile, BridgeEnd, Shop, Tile, Prop,
        .. TownGenerator.ShapeNames.Where(shape => shape != "straight").Select(shape =>
            new PrefabInfo($"rwg_tile_rural_{shape}", "Tiles", Tile.Size, 0, 0, 0, ["streettile"], null))]);
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <township name="rural">
            <property name="outskirt_district" value="rural"/>
          </township>
          <district name="rural">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="rural"/>
          </district>
        </rwgmixer>
        """), Size);

    private static World FlatWorld() => TestWorlds.Flat(Size, Base, water: true, roads: true);

    private static void RaiseRidge(World world, int z0, int z1, float peak)
    {
        for (int z = z0; z < z1; z++)
        {
            float add = Math.Clamp(Math.Min(z - z0, z1 - 1 - z), 0, peak);
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(world.Height[x, z]) + add);
        }
    }

    private static void LayHighway(World world, List<HighwayRoad> roads, List<Vector2> route, RoadType type = RoadType.Asphalt, float radius = 4.5f)
    {
        var path = new RoadPath(route, type, radius);
        var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
        var session = new EditSession("Road", world);
        byte[] ground = GroundRecord.Capture(world, path, line, () =>
            RoadOp.Draw(world, path, line, RoadOp.HeightProfile(world, line, type), session, Library));
        roads.Add(new HighwayRoad
        {
            Kind = type == RoadType.Asphalt ? HighwayKind.Highway : HighwayKind.Country,
            Type = type, Radius = radius,
            Points = [.. route.Select(p => new[] { p.X, p.Y })],
            Ground = ground,
        });
    }

    private static TunnelRoad SampleRoad(World world, List<Vector2> route, float width = 9f, RoadType surface = RoadType.Asphalt)
    {
        var line = RoadOp.Centreline(route, RoadOp.CornerRounding(surface));
        var pts = new List<TunnelPoint>(line.Count);
        foreach (var p in line)
        {
            int x = Math.Clamp((int)MathF.Floor(p.X), 0, world.Size - 1);
            int z = Math.Clamp((int)MathF.Floor(p.Y), 0, world.Size - 1);
            pts.Add(new(p.X, p.Y, World.HeightToMetres(world.Height[x, z])));
        }
        return new(pts, width, 6, surface);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(8)]
    public void Random_obstacles_and_take_downs_match_the_ground_without_tunnels(int seed)
    {
        var (counts, failures) = DeleteAmongObstacles(seed);
        Assert.True(failures.Count == 0, string.Join(", ", failures) + " | " + string.Join(", ", counts));
    }

    private static (Dictionary<string, int> Counts, List<string> Failures) DeleteAmongObstacles(int seed)
    {
        var random = new Random(seed * 104729);
        var counts = new Dictionary<string, int>();
        var failures = new List<string>();
        void Count(string name) => counts[name] = counts.GetValueOrDefault(name) + 1;

        var world = FlatWorld();
        var settings = new GeneratorSettings();
        var tunnels = new List<PlacedTunnel>();
        var bridges = new List<PlacedBridge>();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Exception? error = null;
        runner.Failed += (_, e) => error = e.Error;
        bool Try(string label, Action<EditSession> run) => runner.Run(world, label, run);
        void Edit(string label, Action<EditSession> run) => Assert.True(Try(label, run), error?.ToString());

        bool painted = seed % 4 == 0;
        if (seed % 3 != 0)
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                {
                    float grade = seed % 3 == 1 ? 0.025f * (z - Size / 2) : 0;
                    float noise = 0.7f * MathF.Sin(z / 25f) * MathF.Sin(x / 30f);
                    world.Height[x, z] = TerrainBrush.ToRaw(Base + grade + noise);
                }
        float tilt = random.Next(-100, 101);
        var line = new List<Vector2> { new(512.5f - tilt, 115), new(512.5f + tilt, 945) };
        var road = SampleRoad(world, line, width: painted ? 9 : 18);
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        if (painted)
            Edit("Paint", s => RoadOp.Draw(world, new RoadPath(line, RoadType.Asphalt, 4.5f, Grade: false),
                [.. road.Points.Select(p => new Vector2(p.X, p.Z))], [.. road.Points.Select(p => p.Floor)], s, Library));
        else
            Edit("Highway", s => BuildRoad(world, settings, [], line[0], line[1], s));
        var low = world.Height.Clone();
        int ridgeCount = random.Next(1, 4);
        for (int i = 0; i < ridgeCount; i++)
            RaiseRidge(world, 230 + 200 * i, 350 + 200 * i, random.Next(27, 40));
        var reference = TunnelRoadTests.Copy(world);
        var refSettings = settings.Clone();
        var refBridges = new List<PlacedBridge>();
        undo.Clear();

        var kit = BridgeKit.From(Library)!;
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new(Shop.Name, new(0, 40, 0), 0)]), Library);
        var stages = new GeneratorStages(world, settings, data, bridges, tunnels: tunnels);
        var control = new GeneratorStages(reference, refSettings, data, refBridges);
        var solidPaint = new HashSet<int>();
        void Obstacle(string when, int kind, int x, int z)
        {
            void Build(World target, GeneratorSettings generator, List<PlacedBridge> decks, List<PlacedTunnel> bores, EditSession s)
            {
                if (kind == 0)
                    BuildRoad(target, generator, bores, new(x, z - 52), new(x, z + 52), s);
                else if (kind == 1)
                    BridgeTool.Add(target, kit, decks, new(false, z, x - 15, 3), 49, s, tunnels: bores);
                else if (kind == 2)
                {
                    var spot = new PrefabSpot(target.GridToWorld(x), 55, target.GridToWorld(z), 0);
                    var covered = PrefabPlacer.Covered(target, Library, Shop, spot);
                    if (PrefabPlacer.Blocked(target, Library, Shop, spot, covered, null, tunnels: bores) is { } blocked)
                        throw new EditRefusedException(blocked);
                    PrefabPlacer.Place(target, Shop, spot, false, s);
                }
                else
                    new PoiGroupPlacer(target, Library, tunnels: bores).Place(group, x, z, 0, s);
            }

            if (!Try("Obstacle", s => Build(world, settings, bridges, tunnels, s)))
            {
                Assert.IsType<EditRefusedException>(error);
                Count($"{when} {kind} refused");
                return;
            }
            Build(reference, refSettings, refBridges, [], new EditSession("Obstacle", reference));
            Count($"{when} {kind} built");
        }

        if (seed % 3 != 0) Obstacle("before", seed % 4, 512 + random.Next(-160, 161), 300 + random.Next(-30, 31));
        var plans = TunnelTool.Plan(world, Library, tunnels, road, bridges, settings.PlacedRoads);
        foreach (var p in plans)
            if (p.Refusal is { } reason) Count($"tunnel refused {reason}");
        foreach (var p in plans.Where(p => p.Refusal is null).OrderBy(_ => random.Next()))
        {
            Edit("Tunnel", s => TunnelTool.Add(world, Library, tunnels, p, s, settings, bridges));
            Count("tunnel built");
        }
        int near = random.Next(-105, 106), zNear = 300 + random.Next(-28, 29);
        for (int i = 0; i < 4; i++) Obstacle("after", i, 512 + near + 25 * i, zNear + 130 * (i % 2));

        while (tunnels.Count > 0 && (painted || random.Next(4) != 0))
        {
            var t = tunnels[random.Next(tunnels.Count)];
            solidPaint.UnionWith(TunnelRemoveTests.DeleteAndFindLostPaint(world, t,
                () => Edit("Delete", s => TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, t, s, bridges, settings))));
            Count("solid ground");
        }

        solidPaint.UnionWith(TunnelStageTests.Buried(reference, low, tunnels));
        ushort[] beforeRemoval = (ushort[])world.Height.Data.Clone();
        byte[] paintBeforeRemoval = (byte[])world.Roads!.Data.Clone();
        Edit("Remove highways", s => stages.Remove(GeneratorStage.Highways, s));
        ushort[] afterRemoval = (ushort[])world.Height.Data.Clone();
        byte[] paintAfterRemoval = (byte[])world.Roads.Data.Clone();
        if (undo.UndoName == "Remove highways")
        {
            Assert.NotNull(undo.Undo());
            Assert.True(beforeRemoval.AsSpan().SequenceEqual(world.Height.Data) && paintBeforeRemoval.AsSpan().SequenceEqual(world.Roads.Data));
            Assert.NotNull(undo.Redo());
            Assert.True(afterRemoval.AsSpan().SequenceEqual(world.Height.Data) && paintAfterRemoval.AsSpan().SequenceEqual(world.Roads.Data));
        }
        control.Remove(GeneratorStage.Highways, new EditSession("Remove highways", reference));
        Assert.Empty(tunnels);

        while (bridges.Count > 0)
        {
            int index = random.Next(bridges.Count);
            Edit("Remove bridge", s => BridgeTool.Remove(world, bridges, bridges[index], s, Library, settings));
            BridgeTool.Remove(reference, refBridges, refBridges[index], new EditSession("Remove bridge", reference), Library, refSettings);
        }
        RemovePois(reference, refSettings, new EditSession("Remove POIs", reference));
        Edit("Remove POIs", s => RemovePois(world, settings, s));
        // A tunnel that goes also takes the paint where the mountain is over the road. It never comes back.
        foreach (int cell in solidPaint) reference.Roads!.Data[cell] = 0;
        if (painted)
        {
            // The hand-painted road is removed too. A solid tunnel already erased parts of that same paint.
            Edit("Remove paint", s => ClearPaint(world, s));
            ClearPaint(reference, new EditSession("Remove paint", reference));
        }

        int wrongHeight = world.Height.Data.Zip(reference.Height.Data).Count(p => p.First != p.Second);
        int wrongRoad = world.Roads!.Data.Zip(reference.Roads!.Data).Count(p => p.First != p.Second);
        if (wrongHeight > 0) failures.Add($"{wrongHeight} heights");
        if (wrongRoad > 0) failures.Add($"{wrongRoad} road cells: " + string.Join(", ", world.Roads.Data.Zip(reference.Roads.Data)
            .Where(p => p.First != p.Second).GroupBy(p => p).Select(g => $"{g.Key}: {g.Count()}")) + " at " + string.Join(", ",
            Enumerable.Range(0, Size * Size).Where(k => world.Roads.Data[k] != reference.Roads.Data[k])
                .Take(10).Select(k => $"({k % Size},{k / Size}, solid={solidPaint.Contains(k)})")));
        try { TunnelTests.AssertNoNewSteps(world, reference.Height, []); }
        catch (Xunit.Sdk.XunitException) { failures.Add("new steps"); }
        return (counts, failures);

        void BuildRoad(World target, GeneratorSettings generator, IReadOnlyList<PlacedTunnel> bores, Vector2 a, Vector2 b, EditSession s)
        {
            var through = RoadOp.Centreline([a, b]);
            var planned = new PlannedRoad(HighwayKind.Highway, [new(a), new(b)], [.. through.Select(p => new RoadPlanPoint(p))], false, false, Pinned: true);
            HighwayStage.Build(target, new RoadPlan(seed, false, [planned], [], []), generator.PlacedRoads, Library, Mixer, [], s, tunnels: bores);
        }

        void RemovePois(World target, GeneratorSettings generator, EditSession s)
        {
            foreach (var poi in target.Prefabs.Where(p => p.Name == Shop.Name && p.Group is null).ToArray())
                PrefabPlacer.Delete(target, Library, poi, s);
            foreach (var members in target.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group).ToArray())
                Assert.Null(new PrefabGroup(target, Library, members, [], wilderness: generator.PlacedWilderness).Delete(s));
        }

        static void ClearPaint(World target, EditSession s)
        {
            s.Touch(target.Roads!, new(0, 0, target.Size, target.Size));
            target.Roads!.Data.AsSpan().Clear();
        }
    }

    /// <summary>
    /// Runs Highways, Wilderness and Town sites on random land round a hill with a tunnel, and the same without the tunnel. The tunnel's
    /// ground stays as it is, and no step over 3 m is new.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void The_stages_leave_a_tunnels_ground_and_no_wall_beside_it(int seed)
    {
        var random = new Random(104729 * seed);
        var world = FlatWorld();
        world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        // Flat, uneven or sloping.
        float grade = seed % 3 == 0 ? 0.03f : 0, relief = seed % 3 == 1 ? 0 : seed % 2 == 0 ? 1 : 9;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(Base + (z - 512) * grade + relief * MathF.Sin(x / 45f + seed) * MathF.Sin(z / 38f + seed));
        int middleX = random.Next(460, 575), middleZ = random.Next(430, 580);
        List<Vector2> route = [new(middleX + 0.5f, 290), new(middleX + 0.5f, 730)];
        var road = SampleRoad(world, route);
        RoadOp.Draw(world, new RoadPath(route, RoadType.Asphalt, 4.5f, Grade: false), new EditSession("Paint", world));
        RaiseLocalHill(world, middleX, middleZ, random.Next(42, 75), random.Next(22, 42));
        foreach (int side in new[] { 20, 620 })
            foreach (int end in new[] { 60, 560 })
                world.Prefabs.Add(new PrefabInstance { Name = Tile.Name, Rotation = TownGenerator.TileRotation(Tile, random.Next(4)),
                    Position = new(world.GridToWorld(side + random.Next(230)), (int)Base, world.GridToWorld(end + random.Next(300))) });
        var settings = new GeneratorSettings
        {
            Highways = { Seed = seed, Bridges = false, JoinUp = true },
            Wilderness = { Seed = seed + 365, Gap = 12 },
            Sites = [new TownSite { Township = "rural", Seed = seed, Cells = [[4, 3], [4, 2], [4, 4]], Exact = true }],
        };
        var control = TunnelRoadTests.Copy(world);
        control.Biomes = world.Biomes;
        control.Water = world.Water?.Clone();
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        var without = new GeneratorStages(control, settings.Clone(), data, []);
        List<PlacedTunnel> tunnels = [];
        var stages = new GeneratorStages(world, settings, data, [], tunnels: tunnels);
        var tunnel = TunnelTool.Add(world, Library, tunnels, Assert.Single(TunnelTool.Plan(world, Library, [], road)), new EditSession("Tunnel", world));
        var before = world.Height.Clone();
        var cancel = TestContext.Current.CancellationToken;

        var highways = stages.Highways(new EditSession("Highways", world), cancel: cancel);
        without.Highways(new EditSession("Highways", control), cancel: cancel);
        Assert.True(highways.Added > 0);
        Check();
        stages.Wilderness(new EditSession("Wilderness", world), cancel: cancel);
        without.Wilderness(new EditSession("Wilderness", control), cancel: cancel);
        Check();
        foreach (var target in new[] { world, control }) target.Prefabs.RemoveAll(p => p.Name == Tile.Name);
        stages.Towns(new EditSession("Towns", world), cancel: cancel);
        without.Towns(new EditSession("Towns", control), cancel: cancel);
        Check();

        void Check()
        {
            Assert.Same(tunnel, Assert.Single(tunnels));
            AssertProtected(before, world, TunnelBuffer.GroundOf(tunnel));
            AssertNoNewWalls(world, before, control.Height, TunnelBuffer.Of(tunnel));
        }
    }

    /// <summary>No step over 3 m in or beside <paramref name="areas"/> that isn't there in one of the other two.</summary>
    private static void AssertNoNewWalls(World world, Grid<ushort> before, Grid<ushort> without, IReadOnlyList<GridRect> areas)
    {
        // The last few units are what the end of a blend changes beside a portal's own face.
        const int rounding = 13;
        foreach (var rect in areas)
        {
            var area = TunnelBuffer.Expand(rect, 40).Clamp(Size - 1, Size - 1);
            for (int z = area.Z0; z < area.Z1; z++)
                for (int x = area.X0; x < area.X1; x++)
                    foreach (var (nx, nz) in new[] { (x + 1, z), (x, z + 1) })
                    {
                        int step = Step(world.Height);
                        if (step > 3 * 257 + rounding && step > Math.Max(Step(before), Step(without)) + rounding)
                            Assert.Fail($"A step of {step / 257f:0.0} m at {x}, {z}: {Step(before) / 257f:0.0} m before, {Step(without) / 257f:0.0} m without the tunnel.");
                        int Step(Grid<ushort> g) => Math.Abs(g[x, z] - g[nx, nz]);
                    }
        }
    }

    /// <summary>A road's bank comes out of the ground before the ground to keep, and isn't cut off at its edge.</summary>
    [Theory]
    [InlineData(20)]
    [InlineData(-20)]
    public void A_roads_bank_ends_before_the_ground_to_keep(float rise)
    {
        var world = TestWorlds.Flat(256, 60, roads: true);
        var road = new RoadPath([new(100, 10), new(100, 240)], RoadType.Asphalt, 9);
        var line = RoadOp.Centreline(road.Points);
        GridRect keep = new(120, 60, 160, 180);
        RoadOp.Draw(world, road, line, [.. line.Select(_ => 60 + rise)], new EditSession("Road", world), Library, null, keepGround: [keep]);
        Assert.Equal(TerrainBrush.ToRaw(60 + rise), world.Height[100, 120]);
        for (int z = keep.Z0; z < keep.Z1; z++)
            for (int x = keep.X0; x < keep.X1; x++) Assert.Equal(TerrainBrush.ToRaw(60), world.Height[x, z]);
        for (int x = 90; x < 170; x++) Assert.InRange(Math.Abs(world.Height[x, 120] - world.Height[x + 1, 120]), 0, 5 * 257);
        Assert.InRange(Math.Abs(world.Height[119, 120] - world.Height[120, 120]), 0, 257);
    }

    /// <summary>A highway cut deep into the mountain beside the tunnel: its bank comes out of the ground before the tunnel's ground.</summary>
    [Theory]
    [InlineData(14)]
    [InlineData(18)]
    public void A_highway_beside_the_buffer_leaves_the_tunnels_ground_and_no_wall(int away)
    {
        var (world, road, settings) = StraightMountainScene();
        var (control, _, controlSettings) = StraightMountainScene();
        List<PlacedTunnel> tunnels = [];
        var tunnel = TunnelTool.Add(world, Library, tunnels, Assert.Single(TunnelTool.Plan(world, Library, [], road)), new EditSession("Tunnel", world));
        var before = world.Height.Clone();
        float x = TunnelBuffer.BoundsOf(TunnelBuffer.Of(tunnel)).X1 + away;
        var beside = new PlannedRoad(HighwayKind.JoinUp, [new(x, 300), new(x, 750)], [new(x, 300), new(x, 750)], StartsAtTown: false, EndsAtTown: false, Pinned: true);
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        Build(world, settings, tunnels);
        Build(control, controlSettings, []);

        Assert.True(control.Height[(int)x, 515] < before[(int)x, 515] - 5 * 257, "The road must be cut into the mountain.");
        Assert.Same(tunnel, Assert.Single(tunnels));
        Assert.Contains(TunnelBuffer.GroundOf(tunnel), a => Enumerable.Range(a.Z0, a.Z1 - a.Z0)
            .Any(z => control.Height[a.X1 - 1, z] != before[a.X1 - 1, z]));
        AssertProtected(before, world, TunnelBuffer.GroundOf(tunnel));
        AssertNoNewWalls(world, before, control.Height, TunnelBuffer.Of(tunnel));

        void Build(World target, GeneratorSettings with, List<PlacedTunnel> standing)
        {
            with.Highways.Bridges = false;
            with.PlacedRoads.Clear();
            var stages = new GeneratorStages(target, with, data, [], tunnels: standing);
            with.RoadPlan = new(1, false, [beside], [], []);
            stages.Highways(new EditSession("Build", target), cancel: TestContext.Current.CancellationToken);
            Assert.Single(with.PlacedRoads);
        }
    }

    // ---- Buffer geometry, persistence, and TunnelTool.Plan / Add ----

    [Fact]
    public void Bridge_and_prefab_banks_that_reach_tunnel_ground_are_refused()
    {
        var (world, road, _) = StraightMountainScene();
        var tunnel = TunnelTool.Add(world, Library, [], Assert.Single(TunnelTool.Plan(world, Library, [], road)),
            new EditSession("Tunnel", world));
        var ground = TunnelBuffer.GroundOf([tunnel]);
        var buffer = TunnelBuffer.BoundsOf(TunnelBuffer.Of(tunnel));
        var shop = new PrefabSpot(world.GridToWorld(TunnelBuffer.Of(tunnel).Where(r => r.Z0 < 540 && r.Z1 > 515).Max(r => r.X1)), 85, world.GridToWorld(515), 0);
        var cells = PrefabPlacer.Footprint(world, Shop, shop.X, shop.Z, shop.Rotation);
        Assert.False(TunnelBuffer.Overlaps(tunnel, cells));
        Assert.NotNull(PrefabPlacer.TunnelBlocked(world, Shop, shop, [tunnel]));
        Assert.Throws<EditRefusedException>(() => PrefabPlacer.Place(world, Shop, shop, true,
            new EditSession("POI", world), library: Library, tunnels: [tunnel]));

        var kit = BridgeKit.From(Library)!;
        var line = new BridgeLine(AlongZ: true, Line: buffer.X1 + BridgeOp.Width / 2, Start: 465, Pieces: 3);
        Assert.False(TunnelBuffer.Overlaps(tunnel, line.Rect));
        Assert.NotNull(BridgeTool.Blocked(world, kit, line, 90, [tunnel]));
        Assert.Throws<EditRefusedException>(() =>
            BridgeTool.Add(world, kit, [], line, 90, new EditSession("Bridge", world), tunnels: [tunnel]));

        var flatShop = shop with { X = shop.X + PrefabPlacer.PoiBlend };
        PrefabPlacer.Place(world, Shop, flatShop, true, new EditSession("POI", world), library: Library, tunnels: [tunnel]);
        var near = new BridgeLine(AlongZ: true, Line: buffer.X1 + BridgeOp.Width / 2 + 45, Start: 465, Pieces: 3);
        var before = world.Height.Clone();
        BridgeTool.Add(world, kit, [], near, 57, new EditSession("Bridge", world), tunnels: [tunnel]);
        AssertProtected(before, world, ground);
    }

    private static void AssertProtected(Grid<ushort> before, World world, IReadOnlyList<GridRect> protectedAreas)
    {
        foreach (var area in protectedAreas)
        {
            var r = area.Clamp(world.Size, world.Size);
            for (int z = r.Z0; z < r.Z1; z++)
                Assert.Equal(before.Row(z)[r.X0..r.X1].ToArray(), world.Height.Row(z)[r.X0..r.X1].ToArray());
        }
    }

    [Fact]
    public void Town_sites_blend_leaves_the_tunnels_ground_and_no_wall()
    {
        var world = FlatWorld();
        world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        var road = new TunnelRoad([new(538.5f, 300, Base), new(538.5f, 800, Base)], 9, 6, RoadType.Asphalt);
        RaiseLocalHill(world, 538, 514, 60, 28);
        var plan = Assert.Single(TunnelTool.Plan(world, Library, [], road));
        var tunnel = TunnelTool.Add(world, Library, [], plan, new EditSession("Tunnel", world));
        var site = new TownSite { Seed = 5, Township = "rural", Cells = [[4, 2], [4, 3], [4, 4]], Exact = true };
        var settings = new GeneratorSettings { Sites = [site] };
        for (int z = 0; z < Size; z++)
            for (int x = 600; x < Size; x++) world.Height[x, z] = TerrainBrush.ToRaw(Base + 12);
        // The town's blend reaches into the buffer.
        Assert.InRange(TunnelBuffer.BoundsOf(TunnelBuffer.Of(tunnel)).X1, 600 - 40, 600);
        var before = world.Height.Clone();
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        var stages = new GeneratorStages(world, settings, data, [], tunnels: [tunnel]);
        var result = stages.Towns(new EditSession("Towns", world), cancel: TestContext.Current.CancellationToken);
        var town = Assert.Single(result.Result.Towns);
        Assert.NotEmpty(town.Plan.Tiles);
        AssertProtected(before, world, TunnelBuffer.GroundOf([tunnel]));
        int steepest = 0;
        for (int z = 310; z < 740; z++)
            for (int x = 540; x < 605; x++)
                if (Math.Abs(world.Height[x, z] - world.Height[x + 1, z]) is var step && step > Math.Abs(before[x, z] - before[x + 1, z]))
                    steepest = Math.Max(steepest, step);
        Assert.InRange(World.HeightToMetres((ushort)steepest), 0.1f, 3);
    }

    private static void RaiseLocalHill(World world, int cx, int cz, int along, int peak)
    {
        for (int z = Math.Max(0, cz - along); z <= Math.Min(world.Size - 1, cz + along); z++)
            for (int x = Math.Max(0, cx - 65); x <= Math.Min(world.Size - 1, cx + 65); x++)
            {
                float lift = Math.Max(0, Math.Min(peak, Math.Min(along - Math.Abs(cz - z), (65 - Math.Abs(cx - x)) * 0.7f)));
                if (lift > 0) world.Height[x, z] = TerrainBrush.ToRaw(World.HeightToMetres(world.Height[x, z]) + lift);
            }
    }

    private static (World World, TunnelRoad Road, GeneratorSettings Settings) StraightMountainScene()
    {
        var route = new List<Vector2> { new(512.5f, 180), new(512.5f, 860) };
        var world = FlatWorld();
        var settings = new GeneratorSettings();
        LayHighway(world, settings.PlacedRoads, route);
        var road = SampleRoad(world, route);
        RaiseRidge(world, 440, 610, 35);
        return (world, road, settings);
    }

    [Fact]
    public void Buffer_hugs_slanted_tunnel_and_follows_its_approach_records()
    {
        var world = FlatWorld();
        var route = new List<Vector2> { new(260.5f, 260.5f), new(760.5f, 760.5f) };
        var settings = new GeneratorSettings();
        LayHighway(world, settings.PlacedRoads, route);
        var road = SampleRoad(world, route);
        // Diagonal ridge perpendicular to the 45-degree road.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double along = ((x + 0.5) + (z + 0.5) - 1024) / Math.Sqrt(2);
                double add = Math.Clamp(60 - Math.Abs(along), 0, 35);
                if (add > 0) world.Height[x, z] = TerrainBrush.ToRaw(Base + (float)add);
            }

        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        var tunnel = TunnelTool.Add(world, Library, tunnels, plan, new EditSession("Add", world), settings);

        var buffer = TunnelBuffer.Of(tunnel);
        Assert.True(buffer.Count > 3, "Slanted tunnel buffer must be small rectangles, not one big box.");
        // A corner of the outer bounding box far from the 45-degree road must NOT be in the buffer.
        var outer = buffer.Aggregate(GridRect.Empty, (a, b) => a.Union(b));
        Assert.False(TunnelBuffer.Overlaps(tunnel, new GridRect(outer.X0, outer.Z1 - 2, outer.X0 + 2, outer.Z1)));

        var dir = Directory.CreateTempSubdirectory("mapeditor-tbuf-").FullName;
        try
        {
            var projSettings = new ProjectStore.ProjectSettings { Generator = settings, Tunnels = tunnels };
            world.Height.Data.AsSpan().Fill(TerrainBrush.ToRaw(120));
            string path = Path.Combine(dir, "tunnel.7dmap");
            ProjectStore.Save(world, path, projSettings);
            ProjectStore.Load(path, out var loaded);
            Assert.Equal(buffer, TunnelBuffer.Of(loaded.Tunnels[0]));
            Assert.Same(buffer, TunnelBuffer.Of(tunnel));

            var approach = GroundRecord.WriteRuns([new(4, 152, 152, 1, [20000, 19000])]);
            tunnel.Grounds[0] = approach;
            Assert.True(TunnelBuffer.Overlaps(tunnel, new(143, 143, 144, 144)));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Plan_refuses_poi_and_tile_in_buffer_but_allows_part_outside_pieces()
    {
        var (world, road, settings) = StraightMountainScene();
        // Place a POI on the eastern bank (x=540, outside the pieces but within their margin).
        world.Prefabs.Add(new PrefabInstance { Name = Shop.Name, Position = new Int3(world.GridToWorld(525), 55, world.GridToWorld(515)) });
        var plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsPrefab, plan.Refusal);
        Assert.Equal(Shop.Name, plan.Prefab);

        // Swap to a street tile in the buffer: also refused.
        world.Prefabs[0] = new PrefabInstance { Name = Tile.Name, Position = new Int3(world.GridToWorld(525), 55, world.GridToWorld(450)) };
        plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsPrefab, plan.Refusal);
        Assert.Equal(Tile.Name, plan.Prefab);

        // Swap to a part (prop) in the buffer outside the pieces' boxes: ALLOWED.
        world.Prefabs[0] = new PrefabInstance { Name = Prop.Name, Position = new Int3(world.GridToWorld(525), 55, world.GridToWorld(515)) };
        plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads));
        Assert.Null(plan.Refusal);

        // Move the part inside a piece's box: REFUSED.
        world.Prefabs[0] = new PrefabInstance { Name = Prop.Name, Position = new Int3(world.GridToWorld(512), 55, world.GridToWorld(520)) };
        plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsPrefab, plan.Refusal);
        Assert.Equal(Prop.Name, plan.Prefab);
    }

    [Fact]
    public void Plan_refuses_poi_group_blend_in_buffer()
    {
        var (world, road, settings) = StraightMountainScene();
        // Group placed so its site lies outside the buffer, while its 50 m blend reaches it.
        var group = new PoiGroup(new PoiGroupFile("rwg_group_t.xml", "G", [new(Shop.Name, new(0, 40, 0), 0)]), Library);
        new PoiGroupPlacer(world, Library).Place(group, 576, 525, 0, new EditSession("G", world));
        var plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsPrefab, plan.Refusal);
    }

    [Fact]
    public void Plan_refuses_tool_bridge_and_stage_bridge_in_buffer()
    {
        var (world, road, settings) = StraightMountainScene();
        var bridges = new List<PlacedBridge>();
        var kit = BridgeKit.From(Library)!;
        // Tool bridge west of the tunnel so its east ramp enters the buffer.
        BridgeTool.Add(world, kit, bridges, new BridgeLine(AlongZ: false, Line: 525, Start: 410, Pieces: 4), 60, new EditSession("B", world));
        var plan = Assert.Single(TunnelTool.Plan(world, Library, [], road, bridges, settings.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsBridge, plan.Refusal);

        // Highways stage bridge in the buffer.
        var (world2, road2, settings2) = StraightMountainScene();
        var stageBridge = BridgeOp.Build(world2, new BridgePlan(kit, false, 525, 524, 3, 55), new EditSession("SB", world2));
        settings2.PlacedRoads.Add(stageBridge);
        var plan2 = Assert.Single(TunnelTool.Plan(world2, Library, [], road2, [], settings2.PlacedRoads));
        Assert.Equal(TunnelRefusal.OverlapsBridge, plan2.Refusal);
    }

    [Fact]
    public void Plan_refuses_another_road_wider_paint_and_hairpin_in_buffer()
    {
        // Another painted road in the buffer.
        var (world, road, settings) = StraightMountainScene();
        for (int z = 510; z < 540; z++)
            for (int x = 524; x < 532; x++) world.Roads![x, z] = (byte)RoadType.Gravel;
        Assert.Equal(TunnelRefusal.OverlapsRoad, Assert.Single(TunnelTool.Plan(world, Library, [], road, [], settings.PlacedRoads)).Refusal);

        // Another generated road in the buffer (even with its paint erased by hand).
        var (world2, road2, settings2) = StraightMountainScene();
        LayHighway(world2, settings2.PlacedRoads, [new(526.5f, 380), new(526.5f, 660)], RoadType.Gravel, 3f);
        for (int z = 370; z < 670; z++)
            for (int x = 521; x < 540; x++) world2.Roads![x, z] = 0;
        Assert.Equal(TunnelRefusal.OverlapsRoad, Assert.Single(TunnelTool.Plan(world2, Library, [], road2, [], settings2.PlacedRoads)).Refusal);

        // Own road paint wider than half + 3 m (width 9 => half + 3 = 7.5; paint out to 9.5).
        var (world3, road3, settings3) = StraightMountainScene();
        for (int z = 500; z < 550; z++)
            for (int x = 521; x <= 522; x++) world3.Roads![x, z] = (byte)RoadType.Asphalt;
        Assert.Equal(TunnelRefusal.OverlapsRoad, Assert.Single(TunnelTool.Plan(world3, Library, [], road3, [], settings3.PlacedRoads)).Refusal);

        // Strongly bent hairpin road coming back into its own buffer.
        var world4 = FlatWorld();
        RaiseRidge(world4, 440, 610, 35);
        var pts = new List<TunnelPoint>();
        for (int z = 250; z <= 680; z += 5) pts.Add(new(500.5f, z, Base));
        for (int i = 1; i < 18; i++)
            pts.Add(new((float)(500.5 + 11 * (1 - Math.Cos(Math.PI * i / 18))), (float)(680 + 11 * Math.Sin(Math.PI * i / 18)), Base));
        for (int z = 680; z >= 250; z -= 5) pts.Add(new(522.5f, z, Base));
        foreach (var (x, z, _) in new TunnelField(new TunnelLine(pts), 4.5).Cells()) world4.Roads![x, z] = (byte)RoadType.Asphalt;
        var hairpinPlans = TunnelTool.Plan(world4, Library, [], new TunnelRoad(pts, 9, 6, RoadType.Asphalt));
        Assert.All(hairpinPlans, p => Assert.Equal(TunnelRefusal.OverlapsRoad, p.Refusal));
    }

    [Fact]
    public void Plan_refuses_tunnel_of_another_road_in_buffer_but_allows_same_road()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var first = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        TunnelTool.Add(world, Library, tunnels, first, new EditSession("T1", world), settings);

        // Parallel road 40 m east: inside first tunnel's buffer -> refused as OverlapsTunnel (or OverlapsRoad if paint hits).
        var otherPts = new List<TunnelPoint> { new(552.5f, 180, Base), new(552.5f, 860, Base) };
        var otherPlan = Assert.Single(TunnelTool.Plan(world, Library, tunnels, new TunnelRoad(otherPts, 9, 6, RoadType.Asphalt)));
        Assert.Equal(TunnelRefusal.OverlapsTunnel, otherPlan.Refusal);

        // A second tunnel planned separately on the same road can share the first tunnel's buffer.
        RaiseRidge(world, 621, 801, 35);
        var second = Assert.Single(TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads), p => p.Refusal is null);
        var placed = TunnelTool.Add(world, Library, tunnels, second, new EditSession("T2", world), settings);
        Assert.True(TunnelBuffer.Overlaps(TunnelBuffer.Of(tunnels[0]), TunnelBuffer.Of(placed)));
    }

    [Fact]
    public void Add_rechecks_buffer_if_obstacle_placed_after_plan()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);

        // Place a POI into the buffer AFTER Plan was made: Add must refuse without changing the world.
        world.Prefabs.Add(new PrefabInstance { Name = Shop.Name, Position = new Int3(world.GridToWorld(525), 55, world.GridToWorld(515)) });
        var before = world.Height.Clone();
        Assert.Throws<ArgumentException>(() => TunnelTool.Add(world, Library, tunnels, plan, new EditSession("Add", world), settings));
        Assert.Empty(tunnels);
        Assert.Equal(before.Data, world.Height.Data);
    }

    [Fact]
    public void Add_checks_the_buffer_against_the_ground_at_build_time()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = Assert.Single(TunnelTool.Plan(world, Library, tunnels, road));
        Assert.Null(plan.Refusal);

        // A taller bank beside the approach makes the cutting reach this bridge.
        List<PlacedBridge> bridges = [];
        BridgeTool.Add(world, BridgeKit.From(Library)!, bridges, new BridgeLine(AlongZ: true, Line: 575, Start: 426, Pieces: 3), 45, new EditSession("B", world));
        Assert.Null(Assert.Single(TunnelTool.Plan(world, Library, tunnels, road, bridges)).Refusal);
        for (int z = 420; z < 456; z++)
            for (int x = 520; x < 650; x++) world.Height[x, z] = TerrainBrush.ToRaw(120);
        Assert.Equal(TunnelRefusal.OverlapsBridge, Assert.Single(TunnelTool.Plan(world, Library, tunnels, road, bridges)).Refusal);

        Assert.Throws<ArgumentException>(() => TunnelTool.Add(world, Library, tunnels, plan, new EditSession("Add", world), settings, bridges));
        Assert.Empty(tunnels);
    }

    /// <summary>A cell strictly inside <paramref name="tunnel"/>'s buffer but outside its <see cref="TunnelBuffer.GroundOf(PlacedTunnel)"/>.</summary>
    private static (int X, int Z) MarginCellOf(PlacedTunnel tunnel)
    {
        var areas = TunnelBuffer.GroundOf(tunnel);
        foreach (var r in TunnelBuffer.Of(tunnel))
            for (int z = r.Z0; z < r.Z1; z++)
                for (int x = r.X0; x < r.X1; x++)
                    if (!areas.Any(a => a.Contains(x, z))) return (x, z);
        throw new InvalidOperationException("No cell in the margin.");
    }

    [Fact]
    public void Building_highways_skips_a_blocked_automatic_road_but_refuses_a_pinned_road()
    {
        var (world, road, settings) = StraightMountainScene();
        // Place two towns east and west of the mountain so a planned highway crosses x=512 at z=525.
        world.Prefabs.Add(new PrefabInstance { Name = Tile.Name, Position = new Int3(world.GridToWorld(150), 40, world.GridToWorld(450)) });
        world.Prefabs.Add(new PrefabInstance { Name = Tile.Name, Position = new Int3(world.GridToWorld(750), 40, world.GridToWorld(450)) });
        var tunnels = new List<PlacedTunnel>();
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        var stages = new GeneratorStages(world, settings, data, [], tunnels: tunnels);

        // Plan a highway BEFORE the tunnel exists.
        var ct = TestContext.Current.CancellationToken;
        var planRun = stages.PlanRoads(new EditSession("Plan", world), cancel: ct);
        Assert.NotNull(planRun.Result);
        Assert.NotEmpty(planRun.Result!.Roads);
        var crossing = new PlannedRoad(HighwayKind.JoinUp,
            [new(300, 525), new(700, 525)], [new(300, 525), new(700, 525)],
            StartsAtTown: false, EndsAtTown: false, Pinned: false);
        var clear = crossing with { Points = [new(300, 800), new(700, 800)], Line = [new(300, 800), new(700, 800)] };

        settings.PlacedRoads.Clear();
        var plan = TunnelTool.Plan(world, Library, tunnels, road).Single(p => p.Refusal is null);
        TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world));

        settings.RoadPlan = planRun.Result with { Roads = [crossing with { Pinned = true }, clear] };
        Assert.Throws<EditRefusedException>(() => stages.Highways(new EditSession("Build", world), cancel: ct));
        settings.RoadPlan = planRun.Result with { Roads = [crossing, clear] };
        var result = stages.Highways(new EditSession("Build", world), cancel: ct);
        Assert.Single(settings.PlacedRoads);
        Assert.Contains(result.Result.Notes, s => s.Contains("tunnel", StringComparison.OrdinalIgnoreCase));
        Assert.Equal((byte)RoadType.Asphalt, world.Roads![500, 800]);
        Assert.Equal((byte)RoadType.None, world.Roads[500, 525]);
    }

    /// <summary>The cells are whole, so a strip at the north and the east edge of the map has none.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_tunnel_at_the_strip_without_town_cells_blocks_only_the_cells_beside_it(bool east)
    {
        const int cells = Size / TownSiteStage.Cell, edge = cells * TownSiteStage.Cell;
        TunnelPoint At(int along) => east ? new(edge, along, Base) : new(along, edge, Base);
        var tunnel = new PlacedTunnel { Line = [At(470), At(580)], Width = 6, InsideHeight = 6, Surface = RoadType.Gravel,
            Start = new(east, 480, 1, 10), End = new(east, 570, -1, 100) };
        Assert.Contains(TunnelBuffer.AreasOf([tunnel]), a => (east ? a.X1 : a.Z1) > edge + 1);
        var built = TownCells.Build(TestWorlds.Flat(Size, Base), BiomeTable.Vanilla, Library, null, tunnels: [tunnel]);
        Assert.False(east ? built.IsValid(cells - 1, 3) : built.IsValid(3, cells - 1));
        for (int i = 0; i < cells; i++) Assert.True(east ? built.IsValid(0, i) : built.IsValid(i, 0));
    }

    [Fact]
    public void BuildingLater_TownCells_and_TownObstacles_use_buffer_margin()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        var tunnel = TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);
        var (mx, mz) = MarginCellOf(tunnel);

        // Selection overlapping ONLY the buffer margin (not the ground) must be blocked by TownObstacles.
        var sel = new GridRect(mx, mz, mx + 1, mz + 1);
        Assert.False(TunnelTakeDown.Touches(tunnel, sel));
        Assert.True(TunnelBuffer.Overlaps(tunnel, sel));
        Assert.NotNull(TownObstacles.Find(world, Library, settings, sel, tunnels));

        // Shift the tunnel so its buffer margin crosses into an otherwise free 150 m cell (e.g. cell x=3 -> [450..600], or edge cell).
        var shifted = tunnel.Clone();
        shifted.Grounds[0] = GroundRecord.WriteRuns([new(4, 148, 148, 1, [20000, 19000])]);
        var cells = TownCells.Build(world, BiomeTable.Vanilla, Library, null, crossBorders: false, tunnels: [shifted]);
        Assert.False(cells.IsValid(1, 1));
    }

    [Fact]
    public void BuildingLater_GroupSiteStage_and_PoiGroupPlacer_keep_blend_off_buffer()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        var tunnel = TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);

        // Place a POI group whose 50 m blend enters the buffer while its footprint is outside the buffer.
        var buf = TunnelBuffer.Of(tunnel).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
        var group = new PoiGroup(new PoiGroupFile("rwg_group_t.xml", "G", [new(Shop.Name, new(0, 40, 0), 0)]), Library);
        int gx = buf.X1 + 25; // site X0 = buf.X1 + 10 (outside buffer), blend reaches buf.X1 - 40 (inside buffer!)
        int gz = (buf.Z0 + buf.Z1) / 2;
        var placer = new PoiGroupPlacer(world, Library, tunnels: tunnels);
        var gp = placer.Plan(group, gx, gz, 0);
        Assert.NotNull(gp.Blocked);
        Assert.Throws<EditRefusedException>(() => placer.Place(group, gx, gz, 0, new EditSession("G", world)));

        // Moving an existing group into the buffer (via PrefabGroup) must also be blocked.
        var placed = placer.Place(group, gx + 100, gz, 0, new EditSession("G2", world));
        var pg = new PrefabGroup(world, Library, placed.Placed, [], tunnels: tunnels);
        var moveErr = pg.Apply(-100, 0, 0, flatten: true, replaceCovered: true, new EditSession("Move", world));
        Assert.NotNull(moveErr);

        // GroupSiteStage.Plan with a group request must not place a group whose blend overlaps the buffer.
        var ct = TestContext.Current.CancellationToken;
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla) { Groups = [group] };
        var townOpts = new TownSiteOptions { Seed = 1, Groups = [new PoiGroupRequest(group.File.Key, "G", "Test", 1)] };
        var stages = new GeneratorStages(world, settings, data, [], tunnels: tunnels);
        var groupPlan = stages.PlanTownSites(TownCells.Build(world, BiomeTable.Vanilla, Library, null, false, tunnels), townOpts, [], ct);
        foreach (var gs in groupPlan.SitePlan.GroupSites)
        {
            var gSite = new PlacedGroupSites.Site(gs.Bounds, group.Layout(gs.Turn).Runs);
            Assert.False(TunnelBuffer.Overlaps(tunnels, gSite, PrefabPlacer.StreetTileBlend));
        }

        // GroupSiteStage.Problem via GeneratorStages.Towns must reject a pre-planned GroupSite overlapping the buffer
        // (for a tunnel on a painted road, which stays when Towns takes down Highways).
        settings.PlacedRoads.Clear();
        settings.GroupSites = [new GroupSite(group.File.Key, "G", gx, gz, 0, 30, 30)];
        var run = stages.Towns(new EditSession("Towns", world), cancel: ct);
        Assert.Equal(0, run.Result.Groups);
        Assert.Contains(run.Result.GroupNotes, n => n.Contains("tunnel", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void BuildingLater_PrefabGroup_blocks_poi_and_tile_in_buffer_but_allows_part()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);

        // Loose POI far away, try moving into the buffer (x=525, z=515, outside pieces' boxes).
        var poi = new PrefabInstance { Name = Shop.Name, Position = new Int3(world.GridToWorld(200), 40, world.GridToWorld(515)) };
        world.Prefabs.Add(poi);
        var pg = new PrefabGroup(world, Library, [poi], [], tunnels: tunnels);
        Assert.NotNull(pg.Apply(325, 0, 0, flatten: false, replaceCovered: true, new EditSession("MovePoi", world)));

        // Loose part far away, moving into the buffer outside pieces' boxes: ALLOWED.
        var prop = new PrefabInstance { Name = Prop.Name, Position = new Int3(world.GridToWorld(200), 40, world.GridToWorld(515)) };
        world.Prefabs.Add(prop);
        var pgPart = new PrefabGroup(world, Library, [prop], [], tunnels: tunnels);
        Assert.Null(pgPart.Apply(335, 0, 0, flatten: false, replaceCovered: true, new EditSession("MovePart", world)));
    }

    [Fact]
    public void BuildingLater_BridgeTool_keeps_deck_and_ramps_off_buffer_and_allows_after_delete()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var bridges = new List<PlacedBridge>();
        var kit = BridgeKit.From(Library)!;
        var plan = TunnelTool.Plan(world, Library, tunnels, road, bridges, settings.PlacedRoads).Single(p => p.Refusal is null);
        TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);

        // Deck in buffer: refused by Blocked and Add.
        var inDeck = new BridgeLine(AlongZ: false, Line: 525, Start: 520, Pieces: 3);
        Assert.NotNull(BridgeTool.Blocked(world, kit, inDeck, 60, tunnels));
        Assert.Throws<EditRefusedException>(() => BridgeTool.Add(world, kit, bridges, inDeck, 60, new EditSession("B1", world), tunnels: tunnels));

        // Deck outside buffer, ramp enters buffer: refused by Blocked and Add.
        var buf = TunnelBuffer.Of(tunnels[0]).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
        var rampIn = new BridgeLine(AlongZ: false, Line: 525, Start: buf.X0 - 50, Pieces: 4);
        Assert.False(TunnelBuffer.Overlaps(tunnels, rampIn.Rect));
        Assert.NotNull(BridgeTool.Blocked(world, kit, rampIn, 60, tunnels));
        Assert.Throws<EditRefusedException>(() => BridgeTool.Add(world, kit, bridges, rampIn, 60, new EditSession("B2", world), tunnels: tunnels));

        // Far bridge can be built, then Replace moving it into buffer is refused, leaving original intact.
        var far = new BridgeLine(AlongZ: false, Line: 250, Start: 200, Pieces: 3);
        var built = BridgeTool.Add(world, kit, bridges, far, 40, new EditSession("B3", world), tunnels: tunnels);
        Assert.Throws<EditRefusedException>(() => BridgeTool.Replace(world, kit, bridges, built, inDeck, 60, new EditSession("B4", world), tunnels: tunnels));

        // RebuildAll drops a bridge whose ramp enters a tunnel's buffer.
        var close = BridgeTool.Add(world, kit, bridges, rampIn, 60, new EditSession("BLeg", world));
        int dropped = BridgeTool.RebuildAll(world, kit, bridges, [close], new EditSession("BReb", world), tunnels: tunnels);
        Assert.Equal(1, dropped);
        Assert.DoesNotContain(close, bridges);

        // After deleting the tunnel to solid ground, the buffer is gone and the bridge builds.
        TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, tunnels[0], new EditSession("Solid", world), bridges, settings);
        Assert.Null(BridgeTool.Blocked(world, kit, rampIn, 60, tunnels));
        BridgeTool.Add(world, kit, bridges, rampIn, 60, new EditSession("B5", world), tunnels: tunnels);
    }

    [Fact]
    public void BuildingLater_PrefabPlacer_blocks_poi_and_tile_in_buffer_allows_part_and_after_delete()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);

        // POI in buffer (outside pieces' boxes): Blocked + Check warning.
        var spot = new PrefabSpot(world.GridToWorld(525), 55, world.GridToWorld(515), 0);
        Assert.NotNull(PrefabPlacer.Blocked(world, Library, Shop, spot, [], null, tunnels: tunnels));
        Assert.Contains(PrefabPlacer.Check(world, Library, Shop, spot, tunnels: tunnels), w => w.Contains("tunnel", StringComparison.OrdinalIgnoreCase));

        // Street tile in buffer: Blocked.
        var tileSpot = new PrefabSpot(world.GridToWorld(525), 55, world.GridToWorld(450), 0);
        Assert.NotNull(PrefabPlacer.Blocked(world, Library, Tile, tileSpot, [], null, tunnels: tunnels));

        // Beside the buffer the blend would still reach the tunnel's ground. Without levelling the POI can stand there.
        int edge = TunnelBuffer.Of(tunnels[0]).Where(r => r.Z0 < 540 && r.Z1 > 515).Max(r => r.X1);
        var beside = spot with { X = world.GridToWorld(edge) };
        Assert.NotNull(PrefabPlacer.Blocked(world, Library, Shop, beside, [], null, tunnels: tunnels));
        Assert.Null(PrefabPlacer.Blocked(world, Library, Shop, beside, [], null, tunnels: tunnels, flatten: false));

        // Part in buffer: NOT blocked and NO tunnel warning.
        Assert.Null(PrefabPlacer.Blocked(world, Library, Prop, spot, [], null, tunnels: tunnels));
        Assert.DoesNotContain(PrefabPlacer.Check(world, Library, Prop, spot, tunnels: tunnels), w => w.Contains("tunnel", StringComparison.OrdinalIgnoreCase));

        // Replace small POI outside buffer with larger POI reaching into buffer: blocked by PlanReplace and Replace.
        var buf = TunnelBuffer.Of(tunnels[0]).Aggregate(GridRect.Empty, (a, b) => a.Union(b));
        var small = new PrefabInfo("small_poi", "POIs", new Int3(10, 8, 10), 0, 0, 0, [], null);
        var big = new PrefabInfo("big_poi", "POIs", new Int3(40, 8, 40), 0, 0, 0, [], null);
        var lib = PrefabLibrary.Of([Shop, Tile, Prop, small, big]);
        var placed = new PrefabInstance { Name = small.Name, Position = new Int3(world.GridToWorld(buf.X1 + 2), 40, world.GridToWorld(515)) };
        world.Prefabs.Add(placed);
        Assert.NotNull(PrefabPlacer.PlanReplace(world, lib, placed, big, tunnels: tunnels).Blocked);
        Assert.Throws<EditRefusedException>(() => PrefabPlacer.Replace(world, lib, placed, big, false, new EditSession("Rep", world), tunnels: tunnels));

        // After deleting the tunnel, placing in the same spot is allowed.
        TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, tunnels[0], new EditSession("Delete", world), [], settings);
        Assert.Null(PrefabPlacer.Blocked(world, Library, Shop, spot, [], null, tunnels: tunnels));
    }

    [Fact]
    public void BuildingLater_Wilderness_and_TownGenerator_keep_off_buffer()
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = TunnelTool.Plan(world, Library, tunnels, road, [], settings.PlacedRoads).Single(p => p.Refusal is null);
        var tunnel = TunnelTool.Add(world, Library, tunnels, plan, new EditSession("T", world), settings);

        // Wilderness stage keeps POIs and roads off the buffer.
        var ct = TestContext.Current.CancellationToken;
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        var stages = new GeneratorStages(world, settings, data, [], tunnels: tunnels);
        settings.Wilderness.Seed = 3;
        stages.Wilderness(new EditSession("Wild", world), cancel: ct);
        foreach (var wp in settings.PlacedWilderness.Where(p => p.Drawn))
            foreach (var p in wp.Prefabs)
                Assert.False(TunnelBuffer.Overlaps(tunnels, PrefabPlacer.Footprint(world, Library.Find(p.Name)!, p.X, p.Z, p.Rotation)));

        // TownGenerator.Plan excludes cells overlapping the buffer (even when only the 10 m margin touches the cell).
        var shifted = tunnel.Clone();
        shifted.Grounds[0] = GroundRecord.WriteRuns([new(4, 148, 148, 1, [20000, 19000])]);
        var sel = new GridRect(150, 150, 300, 300);
        var township = Mixer.Townships.First();
        var townPlan = TownGenerator.Plan(world, Library, Mixer, BiomeTable.Vanilla, sel, new TownOptions(township, 1) { Tunnels = [shifted] });
        Assert.Empty(townPlan.Tiles);
    }

    /// <summary>In the buffer, or beside it where only its blend would reach the tunnel's ground.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Wilderness_leaves_a_waiting_hand_placed_poi_out_of_the_buffer(bool beside)
    {
        var (world, road, settings) = StraightMountainScene();
        var tunnels = new List<PlacedTunnel>();
        var plan = Assert.Single(TunnelTool.Plan(world, Library, tunnels, road));
        TunnelTool.Add(world, Library, tunnels, plan, new EditSession("Tunnel", world));
        int edge = TunnelBuffer.Of(tunnels[0]).Where(r => r.Z0 < 540 && r.Z1 > 515).Max(r => r.X1);
        var poi = new WildernessPoi { Name = Shop.Name, ByHand = true, X = world.GridToWorld(beside ? edge : 525), Z = world.GridToWorld(515) };
        Assert.Equal(!beside, TunnelBuffer.Overlaps(tunnels, PrefabPlacer.Footprint(world, Shop, poi.X, poi.Z, 0)));
        settings.PlacedWilderness.Add(poi);
        var data = new GeneratorData(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla);
        var result = new GeneratorStages(world, settings, data, [], tunnels: tunnels)
            .Wilderness(new EditSession("Wilderness", world), cancel: TestContext.Current.CancellationToken);
        Assert.False(poi.Drawn);
        Assert.Empty(poi.Prefabs);
        Assert.Contains(result.Result.Notes, s => s.Contains("tunnel", StringComparison.OrdinalIgnoreCase));
    }
}
