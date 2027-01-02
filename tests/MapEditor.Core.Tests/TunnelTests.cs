using System.Globalization;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Tunnels: the prefab files, the shape, planning, building and the saved list.</summary>
public sealed class TunnelTests : IDisposable
{
    private const int Size = 512, Middle = Size / 2;
    private const float Base = 40;

    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-tunnel-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>A small valid record, for tests of saving.</summary>
    internal static PlacedTunnel Record() => new()
    {
        Line = [new(100.5f, 60, 40), new(100.5f, 200, 41.25f)], Width = 9, InsideHeight = 6, Surface = RoadType.Gravel,
        Start = new(true, 90, 1, 30), End = new(true, 170, -1, 110),
        Grounds = [[1, 2], [3], []], GroundOrder = 5, Prefabs = [new() { Name = "gnostic_tunnel_x", X = 1, Y = 2, Z = 3 }],
    };

    // ---- a road through a mountain ----

    /// <summary>
    /// A road through the middle of the map: <paramref name="Angle"/> degrees from north, with a rise per metre, a bend and a
    /// width. The mountain's foot is turned by <paramref name="Foot"/> degrees from east-west.
    /// </summary>
    internal sealed record Scene(string Name, double Angle = 0, double Grade = 0, double Radius = 0, float Width = 9, float Inside = 6,
        double Foot = 0, RoadType Surface = RoadType.Asphalt, double Thick = 45, double Rise = 40);

    private static readonly Scene Straight = new("straight");

    internal static readonly Scene[] AllScenes =
    [
        Straight,
        new("narrow", Width: 4.5f, Inside: 5),
        new("narrow and high", Width: 4.5f, Inside: 12),
        new("east-west", Angle: 90, Foot: 90),
        new("sloping", Grade: 0.08),
        new("steep and slanted", Angle: 30, Grade: -0.12, Foot: 20),
        new("curved", Radius: 100),
        new("curved the other way and sloping", Radius: -90, Grade: 0.06),
        new("45 degrees", Angle: 45),
        new("-45 degrees, gravel", Angle: -45, Surface: RoadType.Gravel),
        new("27 degrees, sloping", Angle: 27, Grade: 0.08, Surface: RoadType.Gravel),
        new("18 m wide", Width: 18, Inside: 8),
        new("18 m wide at 45 degrees", Angle: 45, Width: 18, Inside: 8, Grade: 0.05),
        new("mountainside at 30 degrees", Foot: 30),
        new("63 degrees", Angle: 63, Foot: 63),
    ];

    public static TheoryData<string> Scenes => [.. AllScenes.Select(s => s.Name)];

    private static List<TunnelPoint> Points(Scene s)
    {
        double angle = s.Angle * Math.PI / 180, dirX = Math.Sin(angle), dirZ = Math.Cos(angle);
        var points = new List<TunnelPoint>();
        for (int along = -180; along <= 180; along += 4)
        {
            double forward = along, side = 0;
            if (s.Radius != 0)
            {
                double turn = Math.Clamp(along / s.Radius, -1.2, 1.2);
                (forward, side) = (s.Radius * Math.Sin(turn), s.Radius * (1 - Math.Cos(turn)));
                if (Math.Abs(along / s.Radius) > 1.2) continue;
            }
            points.Add(new((float)(Middle + 0.25 + forward * dirX + side * dirZ), (float)(Middle + 0.25 + forward * dirZ - side * dirX), (float)(Base + s.Grade * along)));
        }
        return points;
    }

    /// <summary>Land level with the road along its length, with a mountain ridge across it and the road's paint.</summary>
    internal static (World World, TunnelRoad Road) Build(Scene s)
    {
        var world = TestWorlds.Flat(Size, Base, water: true, roads: true);
        var road = new TunnelRoad(Points(s), s.Width, s.Inside, s.Surface);
        double foot = s.Foot * Math.PI / 180;
        var field = new TunnelField(new TunnelLine(road.Points), 90);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double ground = field.TryGet(x, z, out var cell) ? cell.Floor : Base;
                double from = Math.Abs((x + 0.5 - Middle) * Math.Sin(foot) + (z + 0.5 - Middle) * Math.Cos(foot));
                double t = Math.Clamp((s.Thick + 25 - from) / 40, 0, 1);
                world.Height[x, z] = TerrainBrush.ToRaw((float)(ground + s.Rise * t * t * (3 - 2 * t)));
                if (cell.Offset <= s.Width / 2 && field.TryGet(x, z, out _)) world.Roads![x, z] = (byte)s.Surface;
            }
        return (world, road);
    }

    private static TunnelPlan PlanOne(World world, TunnelRoad road) =>
        Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road));

    private TunnelChecks Checks(World world, PlacedTunnel tunnel, Scene s)
    {
        TunnelShape.Write(TunnelShape.Pieces(tunnel), _dir);
        return new(world, tunnel, _dir) { GradeOf = (_, _) => s.Grade };
    }

    // ---- files ----

    [Fact]
    public void The_block_file_has_the_layout_the_game_reads()
    {
        var file = new PrefabFile(new Int3(2, 1, 2), -1, ["air", "terrStone"]);
        file.Set(1, 0, 0, 1, -128);
        file.Set(0, 0, 1, 1, 63, rotation: 9);
        file.Write(Path.Combine(_dir, "new folder"), "thing");

        byte[] expected =
        [
            0x74, 0x74, 0x73, 0, 19, 0, 0, 0, 2, 0, 1, 0, 2, 0,
            0, 0, 0, 0, 1, 0, 0, 0, 1, 0, 9, 0, 0, 0, 0, 0, // Blocks, x first: the type, and the rotation above it.
            0, 0x80, 63, 0, // Density.
            0, 0, 0, 0, 0, 0, 0, 0, // Damage.
            1, 0, 0, 0, 0, 1, 0, 0, 0, 0, // No paint and no water.
            0, 0, 0, 0, // No tile entities and no triggers.
        ];
        string path = Path.Combine(_dir, "new folder", "thing");
        Assert.Equal(expected, File.ReadAllBytes(path + ".tts"));
        Assert.Equal((byte[])[1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 3, .. "air"u8, 1, 0, 0, 0, 9, .. "terrStone"u8], File.ReadAllBytes(path + ".blocks.nim"));
        Assert.Equal(3, Directory.GetFiles(Path.Combine(_dir, "new folder")).Length);

        // The editor's own readers agree with it.
        var info = Assert.IsType<PrefabInfo>(PrefabLibrary.TryRead(path + ".xml"));
        Assert.Equal((new Int3(2, 1, 2), -1, true, true), (info.Size, info.YOffset, info.IsPart, info.HasTag("hideui")));
        var blocks = Assert.IsType<PrefabBlocks>(PrefabBlocks.Read(path + ".tts"));
        Assert.Equal((1, 1, 0), (blocks.TypeAt(1, 0, 0), blocks.TypeAt(0, 0, 1), blocks.TypeAt(1, 0, 1)));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("..")]
    [InlineData(" ")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("a:b")]
    public void A_name_that_is_no_file_name_is_refused(string name)
    {
        string folder = Path.Combine(_dir, "prefabs");
        Assert.Throws<ArgumentException>(() => new PrefabFile(new Int3(1, 1, 1), 0, ["air"]).Write(folder, name));
        Assert.Empty(Directory.GetFileSystemEntries(_dir));
    }

    // ---- the shape ----

    [Theory]
    [MemberData(nameof(Scenes))]
    public void A_built_tunnel_is_open_closed_in_and_smooth(string name)
    {
        var scene = AllScenes.Single(s => s.Name == name);
        var (world, road) = Build(scene);
        var tunnels = new List<PlacedTunnel>();
        var plan = PlanOne(world, road);
        Assert.Null(plan.Refusal);
        var tunnel = TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, new EditSession("Tunnel", world));
        Assert.InRange(tunnel.Length, 40, 180);

        var checks = Checks(world, tunnel, scene);
        // The prefabs' bottom layers leave the ground alone in both versions of the game.
        Assert.Equal(world.Height.Data, TunnelChecks.HeightsInGame(world, checks.Pieces, game26: false));
        Assert.Equal(world.Height.Data, TunnelChecks.HeightsInGame(world, checks.Pieces, game26: true));
        checks.AssertBases();
        checks.AssertClearWidth();
        checks.AssertPortals();
        checks.AssertConcreteBehindOpenings();
        checks.AssertClosed();
        checks.AssertShellIsThick();
        checks.AssertFloorIsSmooth();
        checks.AssertDrivable();
        checks.AssertMiddleFitsThreeMetres();
        Assert.True(checks.LowestStability() >= 1);
        // Cut on one grid, so boxes of one tunnel can't overlap.
        Assert.All(checks.Pieces, p => Assert.Equal((p.X / 32, p.Z / 32), ((p.X + p.Files.SizeX - 1) / 32, (p.Z + p.Files.SizeZ - 1) / 32)));
        Assert.True(TunnelShape.IsCurrent(tunnel, Size));
        Assert.Empty(TunnelExportTests.ProblemsWith(world, tunnels));
    }

    /// <summary>The widest road at the most slanted angle has the widest beam. It must hold wherever the road lies on the grid.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(0.5f)]
    public void The_widest_slanted_portal_holds_at_any_place_on_the_grid(float shift)
    {
        var scene = new Scene("test", Angle: 45, Width: 18, Inside: 8);
        var (world, road) = Build(scene);
        road = road with { Points = [.. road.Points.Select(p => p with { X = p.X + shift })] };
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        Assert.InRange(new TunnelLayout(tunnel).Portals.Max(p => p.To - p.From + 1), 28, 29);
        Assert.True(Checks(world, tunnel, scene).LowestStability() >= 1);
    }

    [Fact]
    public void The_height_rule_check_notices_a_prefab_without_the_concrete_base()
    {
        var (world, road) = Build(Straight);
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        var pieces = Checks(world, tunnel, Straight).Pieces;
        foreach (var p in pieces)
            for (int i = 0; i < p.Files.Blocks.Length; i++)
                if (p.Files.NameAt(i) == TunnelChecks.Cube) p.Files.Blocks[i] = (uint)Array.IndexOf(p.Files.Names, "terrStone");
        Assert.NotEqual(world.Height.Data, TunnelChecks.HeightsInGame(world, pieces, game26: false));
    }

    [Fact]
    public void The_same_record_gives_the_same_files_in_any_language_after_saving_and_loading()
    {
        var scene = new Scene("test", Angle: 27, Grade: 0.08, Radius: 120);
        var (world, road) = Build(scene);
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        var before = TunnelShape.Pieces(tunnel);

        string path = Path.Combine(_dir, "world" + ProjectStore.Extension);
        ProjectStore.Save(world, path, new() { Tunnels = [tunnel] });
        var loaded = ProjectStore.Load(path, out var settings);
        var culture = CultureInfo.CurrentCulture;
        IReadOnlyList<TunnelPiece> after;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE") { NumberFormat = { NegativeSign = "~" } };
            after = TunnelShape.Pieces(Assert.Single(settings.Tunnels));
        }
        finally { CultureInfo.CurrentCulture = culture; }

        Assert.Equal(before.Select(p => (p.Name, p.X, p.Y, p.Z)), after.Select(p => (p.Name, p.X, p.Y, p.Z)));
        foreach (var (a, b) in before.Zip(after))
        {
            Assert.Equal(a.File.Tts(), b.File.Tts());
            Assert.Equal(a.File.BlockNames(), b.File.BlockNames());
            Assert.Equal(a.File.Xml(), b.File.Xml());
        }
        Assert.Equal(before.Select(p => p.Name), tunnel.Prefabs.Select(p => p.Name));
        Assert.Equal(tunnel.Grounds, settings.Tunnels[0].Grounds);
        Assert.Equal((tunnel.Start, tunnel.End, tunnel.Width, tunnel.InsideHeight, tunnel.Surface, tunnel.Style),
            (settings.Tunnels[0].Start, settings.Tunnels[0].End, settings.Tunnels[0].Width, settings.Tunnels[0].InsideHeight, settings.Tunnels[0].Surface, settings.Tunnels[0].Style));
        Assert.All(loaded.Prefabs, p => Assert.Contains(settings.Tunnels[0].Prefabs, w => w.Matches(p)));
    }

    /// <summary>The names stand for the content, so a change to the shape shows here. Then saved tunnels need new files.</summary>
    [Fact]
    public void The_files_of_a_known_record_stay_the_same()
    {
        var tunnel = new PlacedTunnel
        {
            Line = [new(100, 60, 40), new(130, 120, 42.5f), new(170, 180, 44)], Width = 9, InsideHeight = 6, Surface = RoadType.Asphalt,
            Start = new(true, 90, 1, 33.54102f), End = new(true, 150, -1, 103.137764f),
        };
        Assert.Equal(KnownNames, TunnelShape.Pieces(tunnel).Select(p => p.Name));
    }

    private static readonly string[] KnownNames =
    [
        "gnostic_tunnel_7dfd1c23f4eb5f17", "gnostic_tunnel_fa9cc2a2671b93fe", "gnostic_tunnel_05c9a5d970ce69e6",
        "gnostic_tunnel_1dc581b70069dca4", "gnostic_tunnel_84d7ff608c0e837a",
    ];

    [Fact]
    public void A_changed_record_gets_new_names()
    {
        var (world, road) = Build(Straight);
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        var names = TunnelShape.Pieces(tunnel).Select(p => p.Name).ToHashSet();
        Assert.All(names, n => Assert.Matches("^gnostic_tunnel_[0-9a-f]{16}$", n));
        foreach (Action<PlacedTunnel> change in new Action<PlacedTunnel>[]
            { t => t.Width = 10, t => t.InsideHeight = 7, t => t.Surface = RoadType.Gravel, t => t.Line = [.. t.Line.Select(p => p with { Floor = p.Floor + 0.25f })] })
        {
            var changed = tunnel.Clone();
            change(changed);
            Assert.DoesNotContain(TunnelShape.Pieces(changed), p => names.Contains(p.Name));
            Assert.False(TunnelShape.IsCurrent(changed, Size));
        }
        Assert.True(TunnelShape.IsCurrent(tunnel, Size));
    }

    // ---- planning ----

    /// <summary>A road north through x 256.5 on flat ground at 40 m, with blocks of mountain between two rows each.</summary>
    internal static (World World, TunnelRoad Road) Blocks(params (int From, int To, float Height)[] mountains)
    {
        var world = TestWorlds.Flat(Size, Base, water: true, roads: true);
        foreach (var (from, to, height) in mountains)
            for (int z = from; z < to; z++) world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + height));
        return (world, new([new(256.5f, 20, Base), new(256.5f, 490, Base)], 9, 6, RoadType.Asphalt));
    }

    [Fact]
    public void Each_covered_stretch_is_its_own_plan()
    {
        var (world, road) = Blocks((60, 120, 30), (150, 162, 30), (200, 300, 30), (350, 400, 8.9f));
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
        Assert.Equal([null, TunnelRefusal.TooShort, null], plans.Select(p => p.Refusal));
        Assert.Equal([(60, 1), (200, 1)], new[] { plans[0], plans[2] }.Select(p => (p.Start!.Value.At, p.Start.Value.Inward)));
        Assert.Equal([(120, -1), (300, -1)], new[] { plans[0], plans[2] }.Select(p => (p.End!.Value.At, p.End.Value.Inward)));
        Assert.Equal((40, 100, 60), (plans[0].From, plans[0].To, plans[0].Length));

        // Each one can be built. The two cuttings leave the distant short stretches as they are.
        var tunnels = new List<PlacedTunnel>();
        var session = new EditSession("Tunnels", world);
        TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plans[0], session);
        Assert.Equal(TerrainBrush.ToRaw(Base + 30), world.Height[256, 155]);
        Assert.Equal(TerrainBrush.ToRaw(Base + 30), world.Height[256, 200]);
        TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plans[2], session);
        Assert.Equal(TerrainBrush.ToRaw(Base + 30), world.Height[256, 90]);
        Assert.Equal(TerrainBrush.ToRaw(Base + 8.9f), world.Height[256, 380]);
        Assert.Equal(2, tunnels.Count);
    }

    [Fact]
    public void A_cutting_between_two_tunnels_slopes_up_to_the_neighbours_portal()
    {
        // The valley is still higher than the road. Its run-out must return to the ground before the other portal.
        var (world, road) = Blocks((60, 120, 30), (120, 200, 8), (200, 300, 30));
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
        Assert.Equal([null, null], plans.Select(p => p.Refusal));
        var before = world.Height.Clone();
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, plans[0], new EditSession("Tunnel", world));
        Assert.Equal(TerrainBrush.ToRaw(Base), world.Height[256, 140]);
        Assert.Equal(before[256, 199], world.Height[256, 199]);
        TunnelTests.AssertNoNewSteps(world, before, [tunnel]);
        for (int x = 200; x < 312; x++) Assert.Equal(TerrainBrush.ToRaw(Base + 30), world.Height[x, 200]);
    }

    [Fact]
    public void Ground_of_nine_metres_over_the_road_is_enough_and_less_is_not()
    {
        var (world, road) = Blocks((100, 200, 9));
        Assert.Null(PlanOne(world, road).Refusal);
        (world, road) = Blocks((100, 200, 8.9f));
        Assert.Empty(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road));
    }

    [Fact]
    public void The_ground_must_be_deep_enough_over_the_whole_width()
    {
        // The mountain rises to the east only: at the middle of the road it is high enough long before the west side is.
        var (world, road) = Blocks((100, 200, 30));
        for (int z = 100; z < 150; z++)
            for (int x = 0; x < 250; x++) world.Height[x, z] = TerrainBrush.ToRaw(Base + 8);
        var plan = PlanOne(world, road);
        Assert.Null(plan.Refusal);
        Assert.Equal((150, 200), (plan.Start!.Value.At, plan.End!.Value.At));
    }

    [Fact]
    public void A_portal_on_a_slanted_mountainside_starts_where_all_of_it_is_covered()
    {
        var (world, road) = Build(new Scene("test", Foot: 35));
        var plan = PlanOne(world, road);
        Assert.Null(plan.Refusal);
        foreach (var (opening, step) in new[] { (plan.Start!.Value, 1), (plan.End!.Value, -1) })
        {
            float Lowest(int row) => Enumerable.Range(Middle - 8, 17).Min(x => World.HeightToMetres(world.Height[x, row]));
            Assert.Equal((true, step), (opening.AlongZ, opening.Inward));
            Assert.True(Lowest(opening.InnerRow) >= Base + 9 - 0.01);
            // One metre farther out, one side isn't.
            Assert.True(Lowest(opening.OuterRow) < Base + 9.5);
        }
    }

    [Fact]
    public void The_ground_covers_the_beam_of_a_slanted_portal_on_a_slope()
    {
        // The beam is level with the road's highest point under it, so on the low side it stands high over the road. There
        // nine metres of ground aren't enough. The mountain is only just that high for its first 20 m.
        var scene = new Scene("test", Angle: 40, Grade: 0.12);
        var (world, road) = Build(scene);
        var field = new TunnelField(new TunnelLine(road.Points), 90);
        foreach (var (x, z, cell) in field.Cells())
            if ((uint)x < Size && (uint)z < Size)
                world.Height[x, z] = TerrainBrush.ToRaw((float)cell.Floor + (Math.Abs(z - Middle) < 40 ? 30 : Math.Abs(z - Middle) < 60 ? 9.1f : 0));
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        var checks = Checks(world, tunnel, scene);
        checks.AssertPortals();
        checks.AssertConcreteBehindOpenings();
        checks.AssertClosed();
    }

    [Fact]
    public void A_stretch_that_cannot_be_a_tunnel_says_why()
    {
        // Too short.
        var (world, road) = Blocks((100, 119, 30));
        Assert.Equal(TunnelRefusal.TooShort, PlanOne(world, road).Refusal);
        // The road ends in the mountain.
        (world, road) = Blocks((400, 512, 30));
        var plan = PlanOne(world, road);
        Assert.Equal((TunnelRefusal.NoOpening, 400, null), (plan.Refusal, plan.Start?.At, plan.End));
        Assert.Throws<ArgumentException>(() => TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("T", world)));

        // Under a lake, and beside one that would run into the cutting.
        (world, road) = Blocks((100, 200, 30));
        world.Water![256, 150] = 80;
        Assert.Equal(TunnelRefusal.UnderWater, PlanOne(world, road).Refusal);
        (world, road) = Blocks((90, 200, 8), (100, 200, 30));
        world.Water![258, 95] = 45;
        Assert.Equal(TunnelRefusal.UnderWater, PlanOne(world, road).Refusal);
        world.Water[258, 95] = 0;
        world.Water[300, 150] = 80;
        Assert.Null(PlanOne(world, road).Refusal);

        // A prefab, by its whole footprint, in the buffer.
        var library = PrefabLibrary.Of([new PrefabInfo("cabin", "POIs", new Int3(20, 10, 20), 0, 0, 0, [], null)]);
        (world, road) = Blocks((100, 200, 30));
        world.Prefabs.Add(new() { Name = "cabin", Position = new Int3(world.GridToWorld(233), 70, world.GridToWorld(140)) });
        plan = Assert.Single(TunnelTool.Plan(world, library, [], road));
        Assert.Equal((TunnelRefusal.OverlapsPrefab, "cabin"), (plan.Refusal, plan.Prefab));
        world.Prefabs[0].Position = world.Prefabs[0].Position with { X = world.GridToWorld(150) };
        Assert.Null(Assert.Single(TunnelTool.Plan(world, library, [], road)).Refusal);

        // Another tunnel, crossing at any height.
        (world, road) = Blocks((100, 200, 60));
        for (int z = 100; z < 200; z++)
            for (int x = 0; x < Size; x++)
                if (x is < 150 or > 350) world.Height[x, z] = TerrainBrush.ToRaw(Base);
        var tunnels = new List<PlacedTunnel>();
        TunnelTool.Add(world, library, tunnels, PlanOne(world, road), new EditSession("T", world));
        var across = road with { Points = [new(100, 150.5f, Base + 20), new(400, 150.5f, Base + 20)] };
        Assert.Equal(TunnelRefusal.OverlapsTunnel, Assert.Single(TunnelTool.Plan(world, library, tunnels, across)).Refusal);

        // Off the map.
        (world, road) = Blocks((100, 200, 30));
        Assert.Equal(TunnelRefusal.OutsideMap, PlanOne(world, road with { Points = [new(3, 20, Base), new(3, 490, Base)] }).Refusal);

        // Above and below what the game has.
        foreach (float floor in new[] { 4f, 246f })
        {
            world = TestWorlds.Flat(Size, floor);
            for (int z = 100; z < 200; z++) world.Height.Row(z).Fill(TerrainBrush.ToRaw(floor + 9));
            Assert.Equal(TunnelRefusal.OutsideHeights, PlanOne(world, road with { Points = [new(256.5f, 20, floor), new(256.5f, 490, floor)] }).Refusal);
        }

        // A corner without a curve.
        world = TestWorlds.Flat(Size, Base + 30);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (x < 100 || z < 100) world.Height[x, z] = TerrainBrush.ToRaw(Base);
        Assert.Equal(TunnelRefusal.BendTooTight, PlanOne(world, road with { Points = [new(256.5f, 20, Base), new(256.5f, 256, Base), new(20, 256, Base)] }).Refusal);
    }

    [Fact]
    public void The_bottom_of_the_pieces_never_shows_beside_a_slanted_road()
    {
        // The box of a slanted road's piece reaches far to its side. There the ground is a deep valley.
        var (world, road) = Build(new Scene("test", Angle: 45, Foot: 45, Thick: 130));
        Assert.Null(PlanOne(world, road).Refusal);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (x - z > 24) world.Height[x, z] = TerrainBrush.ToRaw(10);
        Assert.Equal(TunnelRefusal.LowGroundBeside, PlanOne(world, road).Refusal);
    }

    /// <summary>Two legs of one road through a ridge, <paramref name="gap"/> metres apart and at 30 degrees to the grid.</summary>
    private static (World World, TunnelRoad Road) TwoLegs(double gap)
    {
        double sin = Math.Sin(Math.PI / 6), cos = Math.Cos(Math.PI / 6);
        var world = TestWorlds.Flat(Size, Base);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (Math.Abs((x + 0.5 - Middle) * sin + (z + 0.5 - Middle) * cos) < 60) world.Height[x, z] = TerrainBrush.ToRaw(Base + 60);
        var points = new List<TunnelPoint>();
        for (int v = -150; v <= 100; v += 5) Add(0, v);
        for (int i = 1; i < 18; i++) Add(gap / 2 * (1 - Math.Cos(Math.PI * i / 18)), 100 + gap / 2 * Math.Sin(Math.PI * i / 18));
        for (int v = 100; v >= -150; v -= 5) Add(gap, v);
        return (world, new(points, 9, 6, RoadType.Asphalt));

        void Add(double u, double v) => points.Add(new((float)(Middle + 0.5 + u * cos + v * sin), (float)(Middle + 0.5 + v * cos - u * sin), Base));
    }

    [Fact]
    public void Two_tunnels_of_one_road_never_overlap()
    {
        // A hairpin bending back into its own buffer is refused.
        var (world, road) = TwoLegs(24);
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
        Assert.All(plans, p => Assert.Equal(TunnelRefusal.OverlapsRoad, p.Refusal));
        // Two ridges well separated on a straight road both succeed.
        (world, road) = Blocks((80, 180, 30), (300, 400, 30));
        plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
        Assert.Equal([null, null], plans.Select(p => p.Refusal));
        var tunnels = new List<PlacedTunnel>();
        foreach (var plan in plans) TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, new EditSession("T", world));
        Assert.Equal(2, tunnels.Count);
    }

    [Fact]
    public void Adding_a_plan_that_overlaps_a_tunnel_built_since_changes_nothing()
    {
        // Two roads planned apart from each other, and then both built.
        var (world, road) = TwoLegs(24);
        var plans = new[] { road.Points.Take(51), road.Points.TakeLast(51) }.Select(leg => PlanOne(world, road with { Points = [.. leg] })).ToArray();
        Assert.All(plans, p => Assert.Null(p.Refusal));
        var tunnels = new List<PlacedTunnel>();
        TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plans[0], new EditSession("T", world));
        var (heights, prefabs) = (world.Height.Clone(), world.Prefabs.Count);
        Assert.Throws<ArgumentException>(() => TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plans[1], new EditSession("T", world)));
        Assert.Equal(heights.Data, world.Height.Data);
        Assert.Equal((prefabs, 1), (world.Prefabs.Count, tunnels.Count));
    }

    [Fact]
    public void The_road_outside_the_map_is_no_cover()
    {
        // The road starts and ends outside the map, on open ground.
        var (world, road) = Blocks((100, 200, 30));
        road = road with { Points = [new(256.5f, -60, Base), new(256.5f, Size + 60, Base)] };
        var plan = PlanOne(world, road);
        Assert.Equal((null, 100, 200), (plan.Refusal, plan.Start!.Value.At, plan.End!.Value.At));
        // A mountain at the edge has no opening there.
        (world, _) = Blocks((0, 60, 30), (100, 200, 30), (450, Size, 30));
        Assert.Equal([TunnelRefusal.OutsideMap, null, TunnelRefusal.OutsideMap], TunnelTool.Plan(world, PrefabLibrary.Empty, [], road).Select(p => p.Refusal));
    }

    [Fact]
    public void Bad_road_values_are_an_error()
    {
        var (world, road) = Blocks((100, 200, 30));
        foreach (var bad in new[]
        {
            road with { Width = 4 }, road with { Width = 19 }, road with { Width = float.NaN }, road with { InsideHeight = 4.9f },
            road with { Surface = RoadType.Water }, road with { Points = [new(1, 1, float.NaN), new(2, 2, 2)] },
        })
            Assert.ThrowsAny<ArgumentException>(() => TunnelTool.Plan(world, PrefabLibrary.Empty, [], bad));
        Assert.Empty(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road with { Points = [new(5, 5, 5), new(5, 5, 6)] }));
    }

    // ---- building ----

    [Fact]
    public void A_diagonal_gravel_tunnel_cuts_a_small_entrance_in_a_high_mountain()
    {
        var (world, road) = Build(new("high gravel", Angle: 45, Width: 4.5f, Surface: RoadType.Gravel, Rise: 150));
        var before = world.Height.Clone();
        var plan = PlanOne(world, road);
        List<PlacedTunnel> tunnels = [];
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Tunnel",
            session => TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, session)));

        double volume = before.Data.Zip(world.Height.Data, (was, now) => (long)was - now).Sum() / 257.0;
        // Each newly steep edge on the one-metre grid contributes one metre of face.
        int faceLength = 0;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                if (x + 1 < Size && IsFace(x, z, x + 1, z)) faceLength++;
                if (z + 1 < Size && IsFace(x, z, x, z + 1)) faceLength++;
            }
        AssertNoNewSteps(world, before, tunnels);
        Assert.True(volume is > 0 and < 800 && faceLength is > 0 and < 65,
            $"Removed {volume:F2} cubic metres, with {faceLength} metres of face across both entrances.");

        bool IsFace(int x, int z, int nx, int nz)
        {
            const double steepEdge = (OpenCutting.Slope + 0.02) * 257;
            int was = Math.Abs(before[x, z] - before[nx, nz]);
            int now = Math.Abs(world.Height[x, z] - world.Height[nx, nz]);
            return now > Math.Max(steepEdge, was + 2);
        }
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void The_cuttings_only_lower_the_ground_and_slope_evenly(string name)
    {
        var scene = AllScenes.Single(s => s.Name == name);
        var (world, road) = Build(scene);
        var before = world.Height.Clone();
        var plan = PlanOne(world, road);
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("Tunnel", world));
        var line = new TunnelLine(road.Points);
        var field = new TunnelField(line, 150);
        double flat = scene.Width / 2.0 + 3;
        int lowered = 0;
        foreach (var (x, z, cell) in field.Cells())
        {
            if ((uint)x >= Size || (uint)z >= Size || cell.Beyond > 0) continue;
            Assert.True(world.Height[x, z] <= before[x, z]);
            if (world.Height[x, z] == before[x, z]) continue;
            lowered++;
            // Not lower than the bank needs. On a sloping road the lowest bank comes from a little farther down it.
            double aside = Math.Max(0, cell.Offset - flat), slope = Math.Sqrt(TunnelCutting.BankSlope * TunnelCutting.BankSlope - scene.Grade * scene.Grade);
            double lowest = cell.Floor + aside * slope - (scene.Radius == 0 ? 0 : 3 * Math.Abs(scene.Grade) * aside);
            Assert.True(World.HeightToMetres(world.Height[x, z]) >= lowest - 0.02);
        }
        Assert.True(lowered > 100);
        // The road up to each opening is at its height.
        foreach (var p in road.Points)
        {
            int x = (int)p.X, z = (int)p.Z;
            Assert.True(field.TryGet(x, z, out var cell));
            var (first, last) = (tunnel.Start.OuterRow, tunnel.End.OuterRow);
            bool outside = tunnel.Start.AlongZ ? z <= first && tunnel.Start.Inward > 0 || z >= last && tunnel.End.Inward < 0 : x <= first && tunnel.Start.Inward > 0 || x >= last && tunnel.End.Inward < 0;
            if (outside && tunnel.Start.AlongZ == tunnel.End.AlongZ) Assert.InRange(World.HeightToMetres(world.Height[x, z]) - cell.Floor, -0.01, 0.01);
        }
        AssertNoNewSteps(world, before, [tunnel], TunnelCutting.BankSlope + 2 * Math.Abs(scene.Grade));
    }

    /// <summary>
    /// No neighbours anywhere on the map differ by more than <paramref name="slope"/>, unless they did before. Only the faces
    /// beside the portals' walls may, as far as the mountain is higher there than the banks. Far inside a bend a road's rise
    /// is squeezed together.
    /// </summary>
    internal static void AssertNoNewSteps(World world, Grid<ushort> before, IReadOnlyList<PlacedTunnel> tunnels, double slope = TunnelCutting.BankSlope)
    {
        var faces = tunnels.SelectMany(t => new[] { FaceOf(before, t, t.Start), FaceOf(before, t, t.End) }).ToArray();
        double worst = 0;
        string where = "";
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                for (int k = 0; k < 2; k++)
                {
                    var (nx, nz) = k == 0 ? (x + 1, z) : (x, z + 1);
                    if (nx >= world.Size || nz >= world.Size) continue;
                    double step = Math.Abs(world.Height[x, z] - world.Height[nx, nz]) / 257.0, old = Math.Abs(before[x, z] - before[nx, nz]) / 257.0;
                    double over = step - Math.Max(old, slope);
                    if (over <= worst || faces.Any(f => f(x, z, nx, nz))) continue;
                    worst = over;
                    where = FormattableString.Invariant($"A step of {step:0.00} m at {x}, {z}; it was {old:0.00}.");
                }
        Assert.True(worst <= 0.05, where);
    }

    /// <summary>
    /// Tells whether the mountain can end in a face between two neighbours: on the portal's row beside the road, and farther out on the
    /// line square to the road or along the row, up to where the mountain is as low as the banks. It is the shorter of the two.
    /// </summary>
    private static Func<int, int, int, int, bool> FaceOf(Grid<ushort> before, PlacedTunnel tunnel, TunnelOpening opening)
    {
        var line = new TunnelLine(tunnel.Line);
        var (x, z, floor) = line.At(opening.Along);
        var (dx, dz) = line.Direction(line.SegmentAt(opening.Along));
        double flat = tunnel.Width / 2 + 3, straight = Math.Ceiling(flat / Math.Abs(opening.AlongZ ? dz : dx)) + 1;
        double inward = Math.Sign(opening.AlongZ ? dz : dx) * opening.Inward;
        var sides = new[] { Side(-1), Side(1) };
        return (ax, az, bx, bz) =>
        {
            double cx = (ax + bx + 1) / 2.0, cz = (az + bz + 1) / 2.0, beside = opening.AlongZ ? cx - x : cz - z;
            if (Math.Abs(beside) <= straight + 0.01 && (opening.AlongZ ? bz == opening.At && ax == bx : bx == opening.At && az == bz)) return true;
            return sides.Any(side =>
            {
                double from = Off(ax + 0.5, az + 0.5), to = Off(bx + 0.5, bz + 0.5), along = (cx - side.X) * side.WayX + (cz - side.Z) * side.WayZ;
                // At 45 degrees the line can go through the cells' middles, which then belong to either side.
                return Math.Min(from, to) < 1e-3 && Math.Max(from, to) > -1e-3 && along >= -1 && along <= side.Reach + 1;

                double Off(double px, double pz) => (px - side.X) * side.WayZ - (pz - side.Z) * side.WayX;
            });
        };

        // Where the face turns, which way it goes on from there, and how far.
        (double X, double Z, double WayX, double WayZ, double Reach) Side(int sign)
        {
            var (px, pz) = opening.AlongZ ? (x + sign * straight, (double)opening.At) : (opening.At, z + sign * straight);
            double aside = (px - x) * dz - (pz - z) * dx, away = Math.Sign(aside);
            var (alongX, alongZ) = opening.AlongZ ? ((double)sign, 0.0) : (0.0, (double)sign);
            double square = Reach(dz * away, -dx * away), row = Reach(alongX, alongZ);
            return row < square ? (px, pz, alongX, alongZ, row) : (px, pz, dz * away, -dx * away, square);

            double Reach(double wx, double wz)
            {
                for (double reach = 0; ; reach++)
                {
                    int cx = (int)Math.Floor(px + wx * reach + dx * inward * 0.75), cz = (int)Math.Floor(pz + wz * reach + dz * inward * 0.75);
                    if (!before.Contains(cx, cz)) return 4 * before.Width;
                    if (before[cx, cz] / 257.0 <= floor + TunnelCutting.FaceSlope * (Math.Abs(aside) + reach * Math.Abs(wx * dz - wz * dx) - flat)) return reach;
                }
            }
        }
    }

    /// <summary>
    /// A straight way can go through two parts of a face and end on the side it started on. A bank there doesn't go round the face:
    /// otherwise ground stays on the road before the opening.
    /// </summary>
    [Theory]
    [InlineData(5, 18, 15, 19, true)]
    [InlineData(5, 18, 17, 21, false)]
    [InlineData(15, 19, 29, 28, false)]
    [InlineData(5, 18, 29, 28, true)]
    public void A_way_through_two_parts_of_a_face_is_not_through_it(double ax, double az, double bx, double bz, bool through) =>
        Assert.Equal(through, SlantedFace.IsBetween((ax, az), (bx, bz)));

    /// <summary>The way round goes along the corner that is on its side, and not through the other side of the face.</summary>
    [Fact]
    public void The_way_round_a_face_does_not_go_through_it()
    {
        // Past the near end, in sight of both places.
        Assert.Equal(Way((5, 18), (0, 10), (15, 19)), SlantedFace.Round((5, 18), (15, 19)), 6);
        // From behind the far side, round the corner before it.
        Assert.Equal(Way((1, 12), (0, 10), (20, 20), (24, 22)), SlantedFace.Round((1, 12), (24, 22)), 6);
        // One side along the grid and one square to the road: round the only corner.
        var half = new TunnelCutting.Wall(alongZ: true, [(-58, 0), (-18, 0), (18, 0), (36, 18)]);
        foreach (double x in new[] { -30, -21.1, -21, -10 })
            Assert.Equal(Way((x, -1), (18, 0), (36, 18), (34, 18)), half.Round((x, -1), (34, 18)), 6);

        static double Way(params (double X, double Z)[] points) => points.Zip(points.Skip(1), (a, b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z))).Sum();
    }

    private static readonly TunnelCutting.Wall SlantedFace = new(alongZ: true, [(0, 10), (10, 20), (20, 20), (30, 30)]);

    /// <summary>Where the mountainside follows the map grid, a face square to a slanted road would run far into the mountain.</summary>
    [Theory]
    [InlineData(25, 0)]
    [InlineData(-25, 0)]
    [InlineData(65, 90)]
    [InlineData(115, 90)]
    public void The_face_follows_the_grid_where_that_is_shorter(double angle, double foot)
    {
        var (world, road) = Build(new("slanted", angle, Foot: foot));
        var before = world.Height.Clone();
        TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        long cut = before.Data.Zip(world.Height.Data, (old, now) => (long)(old - now)).Sum() / 257;
        Assert.True(cut < 2300, $"{cut} m³ cut away");
    }

    /// <summary>A road along the foot of a mountain that bends 90 degrees into it.</summary>
    [Theory]
    [InlineData(40, 1, false)]
    [InlineData(40, 1.5, true)]
    [InlineData(60, 1.5, false)]
    [InlineData(90, 1, true)]
    [InlineData(90, 1.5, false)]
    [InlineData(120, 1.5, false)]
    [InlineData(120, 1, true)]
    public void A_road_that_bends_into_a_mountainside_leaves_no_cliffs(double radius, double steep, bool reversed)
    {
        var points = new List<TunnelPoint>();
        for (double x = 20; x < 250 - radius; x += 5) points.Add(new((float)x, 200, Base));
        for (int i = 0; i <= 18; i++)
        {
            double turn = Math.PI / 2 * i / 18;
            points.Add(new((float)(250 - radius + radius * Math.Sin(turn)), (float)(200 + radius - radius * Math.Cos(turn)), Base));
        }
        for (double z = 205 + radius; z <= 490; z += 5) points.Add(new(250, (float)z, Base));
        if (reversed) points.Reverse();
        var world = TestWorlds.Flat(Size, Base);
        for (int z = 0; z < Size; z++)
            world.Height.Row(z).Fill(TerrainBrush.ToRaw((float)(Base + Math.Clamp(Math.Min((z - 212) * steep, (440 - z) * steep), 0, 70))));
        var before = world.Height.Clone();
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, new(points, 9, 6, RoadType.Asphalt)), new EditSession("T", world));
        Assert.NotEqual(before.Data, world.Height.Data);
        AssertNoNewSteps(world, before, [tunnel]);
    }

    /// <summary>
    /// A road north to south at x 200, round a half circle, and back up beside itself into a ridge at z 380 to 460. The road
    /// climbs all the way.
    /// </summary>
    private static List<TunnelPoint> Switchback(double radius, double grade)
    {
        var points = new List<TunnelPoint>();
        for (int z = 350; z >= 100; z -= 4) Add(200, z);
        for (int i = 1; i < 18; i++) Add(200 + radius - radius * Math.Cos(Math.PI * i / 18), 100 - radius * Math.Sin(Math.PI * i / 18));
        for (int z = 100; z <= 500; z += 4) Add(200 + 2 * radius, z);
        return points;

        void Add(double x, double z)
        {
            double floor = points.Count == 0 ? Base : points[^1].Floor + grade * Math.Sqrt(Math.Pow(x - points[^1].X, 2) + Math.Pow(z - points[^1].Z, 2));
            points.Add(new((float)x, (float)z, (float)floor));
        }
    }

    [Theory]
    [InlineData(20, 0.08)]
    [InlineData(40, 0.06)]
    [InlineData(60, 0.1)]
    public void A_sloping_switchback_that_reenters_its_buffer_is_refused(double radius, double grade)
    {
        var points = Switchback(radius, grade);
        var world = TestWorlds.Flat(Size, Base);
        var field = new TunnelField(new TunnelLine(points), 150);
        double At(bool upper, int z) => points.Where(p => p.X > 200 + radius == upper).MinBy(p => Math.Abs(p.Z - z)).Floor;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double t = Math.Clamp((x - 208) / (2 * radius - 16), 0, 1);
                double road = z >= 100 ? At(false, z) * (1 - t) + At(true, z) * t : field.TryGet(x, z, out var cell) ? cell.Floor : Base;
                world.Height[x, z] = TerrainBrush.ToRaw((float)(road + (z is >= 380 and < 460 ? 30 : 6)));
            }
        Assert.Equal(TunnelRefusal.OverlapsRoad, PlanOne(world, new(points, 9, 6, RoadType.Asphalt)).Refusal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_s_bend_leaves_no_cliffs(bool reversed)
    {
        var points = new List<TunnelPoint>();
        for (int z = 10; z <= 500; z += 3) points.Add(new((float)(256 + 60 * Math.Sin(z / 45.0)), z, Base + z * 0.03f));
        if (reversed) points.Reverse();
        var world = TestWorlds.Flat(Size, Base);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + z * 0.03 + Math.Clamp(Math.Min((z - 140) * 0.8 + x * 0.05, (380 - z) * 1.2), 0, 45)));
        var before = world.Height.Clone();
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, new(points, 9, 6, RoadType.Asphalt)), new EditSession("T", world));
        AssertNoNewSteps(world, before, [tunnel], TunnelCutting.BankSlope + 0.1);
    }

    [Fact]
    public void A_separate_bump_and_its_banks_stay_as_they_were()
    {
        // A steep bank stands beside the whole road, 8 m from its middle. Ground lies over the road in two short parts.
        var (world, road) = Blocks((100, 200, 30), (260, 272, 12), (330, 340, 5));
        for (int z = 220; z < 490; z++)
            for (int x = 265; x < 300; x++) world.Height[x, z] = Math.Max(world.Height[x, z], TerrainBrush.ToRaw(Base + Math.Min(20, (x - 264) * 1.5f)));
        var before = world.Height.Clone();
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
        var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, plans[0], new EditSession("T", world));
        for (int z = 235; z < 490; z++)
            for (int x = 220; x < 310; x++) Assert.Equal(before[x, z], world.Height[x, z]);
        AssertNoNewSteps(world, before, [tunnel]);
    }

    [Fact]
    public void Another_road_beside_the_cutting_keeps_its_ground()
    {
        var (world, road) = Blocks((40, 100, 8), (100, 200, 40));
        for (int z = 40; z < 100; z++)
            for (int x = 264; x < Size; x++) world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Min(20, 8 + 1.5f * (x - 263)));
        for (int z = 0; z < Size; z++)
            for (int x = 276; x < 282; x++) world.Roads![x, z] = (byte)RoadType.Gravel;
        var before = world.Height.Clone();
        var tunnel = TunnelTool.Add(world, PrefabLibrary.Empty, [], PlanOne(world, road), new EditSession("T", world));
        Assert.True(TunnelBuffer.Overlaps(tunnel, new(276, 40, 282, 100)));
        for (int z = 0; z < Size; z++)
        {
            Assert.True(before.Row(z)[276..282].SequenceEqual(world.Height.Row(z)[276..282]));
            Assert.All(world.Roads!.Row(z)[276..282].ToArray(), p => Assert.Equal((byte)RoadType.Gravel, p));
        }
        // 10 m from the pieces is too close.
        for (int z = 140; z < 150; z++) world.Roads![272, z] = (byte)RoadType.Gravel;
        before.Data.CopyTo(world.Height.Data, 0);
        Assert.Equal(TunnelRefusal.OverlapsRoad, PlanOne(world, road).Refusal);
    }

    [Fact]
    public void A_long_road_with_many_points_is_cut_without_much_memory()
    {
        const int size = 4096;
        var world = TestWorlds.Flat(size, Base);
        for (int z = 0; z < size; z++)
            for (int x = size / 2 + 4; x < size; x++) world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Min(60, (x - size / 2 - 4) * 1.2f));
        for (int z = 2000; z < 2100; z++) world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + 60));
        var road = new TunnelRoad([.. Enumerable.Range(100, 3900).Select(z => new TunnelPoint(size / 2 + 0.5f, z, Base))], 9, 6, RoadType.Asphalt);
        long start = GC.GetAllocatedBytesForCurrentThread();
        TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("T", world));
        Assert.Equal(TerrainBrush.ToRaw(Base + 2.4f), world.Height[size / 2 + 6, 3900]);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - start, 0, 150_000_000);
    }

    /// <summary>Random roads through random mountains: each plan that is accepted builds into something sound.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Random_roads_build_sound_tunnels(int seed)
    {
        var random = new Random(seed);
        int built = 0;
        for (int i = 0; i < 14; i++)
        {
            double Next(double from, double to) => from + random.NextDouble() * (to - from);
            double angle = random.Next(3) == 0 ? 45 * random.Next(8) : Next(0, 360);
            var scene = new Scene($"{seed}.{i}", Angle: angle, Grade: random.Next(3) == 0 ? 0 : Next(-0.12, 0.12),
                Radius: random.Next(2) == 0 ? 0 : (random.Next(2) * 2 - 1) * Next(60, 150), Width: new[] { 4.5f, 6, 9, 12, 18 }[random.Next(5)],
                Inside: new[] { 5, 6, 8, 12f }[random.Next(4)], Foot: angle + Next(-40, 40), Thick: Next(10, 45));
            var (world, road) = Build(scene);
            if (random.Next(2) == 0) road = road with { Points = [.. road.Points.Reverse()] };
            var (heights, paint) = (world.Height.Clone(), world.Roads!.Clone());
            foreach (var plan in TunnelTool.Plan(world, PrefabLibrary.Empty, [], road).Where(p => p.Refusal is null).Take(1))
            {
                built++;
                var tunnel = TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("T", world));
                var checks = Checks(world, tunnel, scene);
                Assert.Equal(world.Height.Data, TunnelChecks.HeightsInGame(world, checks.Pieces, game26: false));
                Assert.Equal(world.Height.Data, TunnelChecks.HeightsInGame(world, checks.Pieces, game26: true));
                checks.AssertBases();
                checks.AssertClearWidth();
                checks.AssertShellIsThick();
                AssertNoNewSteps(world, heights, [tunnel], TunnelCutting.BankSlope + 3 * Math.Abs(scene.Grade));
                foreach (var ground in tunnel.Grounds.AsEnumerable().Reverse()) GroundRecord.Restore(world, ground, new EditSession("Back", world));
                Assert.Equal(heights.Data, world.Height.Data);
                Assert.Equal(paint.Data, world.Roads.Data);
            }
        }
        Assert.True(built >= 7, $"Only {built} were built.");
    }

    [Fact]
    public void Building_removes_the_paint_between_the_openings_and_undo_puts_everything_back()
    {
        var (world, road) = Build(new Scene("test", Angle: 20, Grade: 0.05));
        world.Prefabs.Add(new() { Name = "cabin", Position = new Int3(-200, 40, -200) });
        var (heights, paint) = (world.Height.Clone(), world.Roads!.Clone());
        var tunnels = new List<PlacedTunnel>();
        var undo = new UndoStack();
        PlacedTunnel? tunnel = null;
        var plan = PlanOne(world, road);
        Assert.Equal(heights.Data, world.Height.Data); // Planning changes nothing.
        Assert.True(new EditRunner(undo).Run(world, "Tunnel", session => tunnel = TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, session)));

        Assert.Same(tunnel, Assert.Single(tunnels));
        Assert.Equal(0, tunnel!.GroundOrder);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                Assert.Equal(z >= tunnel.Start.At && z < tunnel.End.At ? 0 : paint[x, z], world.Roads[x, z]);
        Assert.Equal(1 + tunnel.Prefabs.Count, world.Prefabs.Count);
        Assert.All(world.Prefabs.Skip(1), p => Assert.Equal((p.Position.Y + 1, true), GroundLevel.ForFile(p, null)));

        // The record holds the ground from before: heights of each approach, then the paint over the tunnel.
        // Beside the road the faces turn square to it, by the road's 20 degrees.
        double Turned(GridRect row, TunnelOpening opening)
        {
            double aside = Math.Max(Math.Abs(row.X0 - new TunnelLine(tunnel.Line).At(opening.Along).X), Math.Abs(row.X1 - new TunnelLine(tunnel.Line).At(opening.Along).X));
            return aside <= tunnel.Width / 2 + TunnelCutting.Verge ? 0 : aside * Math.Tan(20 * Math.PI / 180);
        }
        Assert.Equal(3, tunnel.Grounds.Count);
        Assert.All(GroundRecord.ChangedCells(tunnel.Grounds[0]), r => Assert.True(r.Z1 <= tunnel.Start.At + Turned(r, tunnel.Start)));
        Assert.All(GroundRecord.ChangedCells(tunnel.Grounds[1]), r => Assert.True(r.Z0 >= tunnel.End.At - Turned(r, tunnel.End)));
        Assert.NotEmpty(GroundRecord.RoadRuns(tunnel.Grounds[2]));
        Assert.Empty(GroundRecord.ChangedHeights(tunnel.Grounds[2]));
        var copy = new World { Name = "T", Size = Size, Height = world.Height.Clone(), Roads = world.Roads.Clone() };
        foreach (var ground in tunnel.Grounds.AsEnumerable().Reverse()) GroundRecord.Restore(copy, ground, new EditSession("Back", copy));
        Assert.Equal(heights.Data, copy.Height.Data);
        Assert.Equal(paint.Data, copy.Roads!.Data);

        undo.Undo();
        Assert.Equal(heights.Data, world.Height.Data);
        Assert.Equal(paint.Data, world.Roads.Data);
        Assert.Equal("cabin", Assert.Single(world.Prefabs).Name);
        Assert.Empty(tunnels);
        undo.Redo();
        Assert.Single(tunnels);
        Assert.NotEqual(heights.Data, world.Height.Data);
    }

    [Fact]
    public void A_failed_edit_puts_everything_back()
    {
        var (world, road) = Build(Straight);
        world.Roads = null;
        var heights = world.Height.Clone();
        var tunnels = new List<PlacedTunnel>();
        var plan = PlanOne(world, road);
        Assert.False(new EditRunner(new UndoStack()).Run(world, "Tunnel", session =>
        {
            TunnelTool.Add(world, PrefabLibrary.Empty, tunnels, plan, session);
            Assert.NotEmpty(world.Prefabs);
            throw new InvalidOperationException();
        }));
        Assert.Equal(heights.Data, world.Height.Data);
        Assert.Empty(world.Prefabs);
        Assert.Empty(tunnels);
        Assert.Null(world.Roads);
    }

    [Fact]
    public void A_prefab_beside_the_cutting_refuses_the_tunnel()
    {
        var library = PrefabLibrary.Of([new PrefabInfo("cabin", "POIs", new Int3(20, 10, 20), 0, 0, 0, [], null),
            new PrefabInfo("rwg_tile_rural_straight", "RWGTiles", new Int3(150, 10, 150), 0, 0, 0, [], null)]);
        var (world, road) = Blocks((60, 200, 8), (100, 200, 30));
        world.Prefabs.Add(new() { Name = "cabin", Position = new Int3(world.GridToWorld(266), 49, world.GridToWorld(70)) });
        var plan = Assert.Single(TunnelTool.Plan(world, library, [], road));
        Assert.Equal((TunnelRefusal.OverlapsPrefab, "cabin"), (plan.Refusal, plan.Prefab));
        world.Prefabs.Clear();
        world.Prefabs.Add(new() { Name = "rwg_tile_rural_straight", Position = new Int3(world.GridToWorld(100), 49, world.GridToWorld(-55)) });
        plan = Assert.Single(TunnelTool.Plan(world, library, [], road));
        Assert.Equal((TunnelRefusal.OverlapsPrefab, "rwg_tile_rural_straight"), (plan.Refusal, plan.Prefab));
    }

    [Fact]
    public void A_mountain_away_from_the_road_is_not_cut()
    {
        // A cliff 20 m to the side rises more steeply than the cutting's sides, but level ground lies between.
        var (world, road) = Blocks((100, 200, 30));
        for (int z = 30; z < 90; z++)
            for (int x = 285; x < 330; x++) world.Height[x, z] = TerrainBrush.ToRaw(Base + 60);
        var before = world.Height.Clone();
        TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("Tunnel", world));
        for (int z = 30; z < 90; z++)
            for (int x = 285; x < 330; x++) Assert.Equal(before[x, z], world.Height[x, z]);
    }

    [Fact]
    public void A_tunnel_in_a_world_with_a_placed_group_gets_an_order()
    {
        var (world, road) = Build(Straight);
        world.Prefabs.Add(new() { Name = "shop", Position = new Int3(-200, 40, -200), Group = new(Guid.NewGuid(), "Test", 40, []) { Order = 5 } });
        Assert.True(TunnelTool.Place(world, PrefabLibrary.Empty, PlanOne(world, road), new EditSession("T", world)).GroundOrder > 5);
    }

    // ---- saving ----

    [Fact]
    public void A_record_with_impossible_values_is_dropped_and_missing_lists_are_filled_in()
    {
        var world = TestWorlds.Flat(256);
        PlacedTunnel Changed(Action<PlacedTunnel> change)
        {
            var tunnel = Record();
            change(tunnel);
            return tunnel;
        }
        var good = Changed(t => { t.Grounds = null!; t.Prefabs = [null!, new() { Name = null! }]; });
        var settings = new ProjectStore.ProjectSettings
        {
            Tunnels =
            [
                good, null!, new(), Changed(t => t.Line = null!), Changed(t => t.Line = [t.Line[0]]), Changed(t => t.Width = 40), Changed(t => t.InsideHeight = 0),
                Changed(t => t.Surface = RoadType.Water), Changed(t => t.Style = (TunnelStyle)99), Changed(t => t.Start = default),
                Changed(t => t.End = t.End with { Along = 5000 }), Changed(t => t.End = t.Start), Changed(t => t.End = t.End with { At = 100 }),
                Changed(t => t.Line[0] = new(-9999, 60, 40)), Changed(t => t.Line[0] = new(100.5f, 60, 900)), Changed(t => t.Start = t.Start with { Inward = 0 }),
            ],
        };
        string path = Path.Combine(_dir, "bad" + ProjectStore.Extension);
        // A copy needs the lists, so write the settings as they are.
        ProjectStore.Save(world, path, settings);
        ProjectStore.Load(path, out var loaded);
        var kept = Assert.Single(loaded.Tunnels);
        Assert.Equal(Record().Line, kept.Line);
        Assert.Empty(kept.Grounds);
        Assert.Empty(kept.Prefabs);
        Assert.NotEmpty(TunnelShape.Pieces(kept));
    }

    [Fact]
    public void A_tunnel_counts_as_unsaved_project_data_and_its_ground_counts_once_in_the_undo_memory()
    {
        Assert.NotEqual(ProjectStore.FolderSaveContent(new())["tunnels"], ProjectStore.FolderSaveContent(new() { Tunnels = [Record()] })["tunnels"]);
        byte[] ground = new byte[5000];
        var tunnel = Record();
        tunnel.Grounds = [ground];
        var shared = new HashSet<object>(ReferenceEqualityComparer.Instance);
        long bytes = UndoMemory.ItemBytes(tunnel, shared);
        Assert.Equal(bytes, UndoMemory.ItemBytes(tunnel.Clone(), shared));
        Assert.Same(ground, Assert.Single(shared));
        Assert.True(bytes < 5000);
        tunnel.Line = [.. Enumerable.Repeat(new TunnelPoint(1, 2, 3), 1000)];
        Assert.True(UndoMemory.ItemBytes(tunnel, null) > 12000);
    }
}
