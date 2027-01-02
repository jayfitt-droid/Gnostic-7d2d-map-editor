using System.Numerics;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Localization;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Rendering;
using MapEditor.Core.Validate;

namespace MapEditor.Core.Tests;

/// <summary>Mountain ranges with tunnels for the painted roads through them (#584).</summary>
public sealed class MountainRangeTunnelTests
{
    private const int Size = 1024;
    private const float Base = 40;
    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, ["wilderness"], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of([Shop,
        new(BridgeOp.Tile, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null), new(BridgeOp.End, "Bridges", new Int3(9, 7, 9), 0, 0, 0, [], null)]);
    private static readonly (int X, int Z)[] Box = [(200, 330), (820, 330), (820, 690), (200, 690)];

    private readonly World _world = TestWorlds.Flat(Size, Base, water: true, roads: true);
    private readonly List<PlacedTunnel> _tunnels = [];
    private readonly List<PlacedBridge> _bridges = [];
    private readonly GeneratorSettings _settings = new();
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;

    public MountainRangeTunnelTests()
    {
        _edits = new(_undo);
        _world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
    }

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    // ---- scenes ----

    private void Paint(IEnumerable<Vector2> points, double half = 4.5, RoadType type = RoadType.Asphalt)
    {
        foreach (var (x, z, _) in new TunnelField(new TunnelLine([.. points.Select(p => new TunnelPoint(p.X, p.Y, Base))]), half).Cells())
            if (_world.Roads!.Contains(x, z)) _world.Roads[x, z] = (byte)type;
    }

    private static readonly Vector2[] North = [new(512.5f, 60), new(512.5f, 960)], East = [new(60, 512.5f), new(960, 512.5f)];

    private MountainRange.Outline Outline((int X, int Z)[]? trace = null) =>
        Assert.IsType<MountainRange.Outline>(MountainRange.MeasureOutline(Size, trace ?? Box, Cancel));

    private CrossingRoads Roads((int X, int Z)[]? trace = null) => CrossingRoads.Find(_world, Outline(trace), Cancel);

    private MountainRange.Delta _delta = null!;
    private int RoadSideSlope { get; set; } = 33;

    private MountainRangeTunnels Planner(out MountainRange.ProtectedOutline protection, int height, (int X, int Z)[]? trace)
    {
        var outline = Outline(trace);
        _delta = MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: height, SlopeWidth: 60, RoadSideSlope: RoadSideSlope), Cancel);
        protection = MountainRange.Protect(_world, Library, outline, cancel: Cancel);
        return new(_world, Library, protection, CrossingRoads.Find(_world, outline, Cancel), _tunnels, _bridges, GeneratorStages.RoadsOf(_settings, highways: true));
    }

    private RangeWithTunnels Plan(int height = 60, (int X, int Z)[]? trace = null) => Planner(out _, height, trace).Plan(_delta, Cancel);

    private void Build(RangeWithTunnels range)
    {
        Assert.True(_edits.Run(_world, "Mountain range", s => range.Apply(_world, _tunnels, s)));
        TunnelExport.AddPieces(Library, _world, _tunnels);
    }

    private double Over(float x, float z) => World.HeightToMetres(_world.Height[(int)x, (int)z]) - Base;

    /// <summary>How long a road is under the final ground, on its middle.</summary>
    private static int Buried(RangeWithTunnels range, World world, Func<int, (int X, int Z)> at, int from, int to) =>
        Enumerable.Range(from, to - from).Count(i => at(i) is var (x, z) && World.HeightToMetres(range.Patch.ReadHeight(world.Height, x, z)) > Base + 1);

    // ---- the face beside a portal ----

    /// <summary>A portal follows the map grid. The face beside it turns away from that line where it is long there, so it doesn't run on into the mountain.</summary>
    [Theory]
    [InlineData(RoadType.Asphalt, 4.5)]
    [InlineData(RoadType.Asphalt, 9)]
    [InlineData(RoadType.Gravel, 3)]
    public void The_face_beside_a_slanted_road_does_not_run_on_along_the_grid(RoadType type, double half)
    {
        Paint([new(200.5f, 200.5f), new(824.5f, 824.5f)], half, type);
        var trace = Enumerable.Range(0, 72).Select(i => ((int)(512 + 260 * Math.Cos(i * Math.PI / 36)), (int)(512 + 260 * Math.Sin(i * Math.PI / 36)))).ToArray();
        var range = Plan(100, trace);
        var tunnel = Assert.Single(range.Tunnels);
        double Height(int x, int z) => World.HeightToMetres(range.Patch.ReadHeight(_world.Height, x, z));
        foreach (var opening in new[] { tunnel.Start, tunnel.End })
        {
            var (px, pz, _) = new TunnelLine(tunnel.Line).At(opening.Along);
            int middle = (int)(opening.AlongZ ? px : pz), reach = (int)Math.Ceiling((half + TunnelCutting.Verge) * Math.Sqrt(2)) + 16;
            for (int c = 0; c < Size; c++)
            {
                if (Math.Abs(c - middle) <= reach) continue;
                var (ix, iz) = TunnelPortal.Cell(opening, opening.InnerRow, c);
                var (ox, oz) = TunnelPortal.Cell(opening, opening.OuterRow, c);
                // The mountain itself is steep in places.
                double own = Math.Abs(_delta.At(ix, iz) - _delta.At(ox, oz));
                Assert.True(Math.Abs(Height(ix, iz) - Height(ox, oz)) < own + 1.5, $"A step of {Height(ix, iz) - Height(ox, oz):0.0} m, {c - middle} m beside the road");
            }
        }
    }

    /// <summary>
    /// A gravel road at 45 degrees into a range 150 m high with steep sides. The ground beside the entrances is cut back at the slope of
    /// Open Cutting. At the slope of a gentle road cut the same entrances lost 30,000 and 649,000 m³ (#1121).
    /// </summary>
    [Theory]
    [InlineData(MountainRangeType.Mountains, 250, 0, 15_000)]
    [InlineData(MountainRangeType.Highland, 60, 37, 150_000)]
    public void A_slanted_entrance_in_a_high_range_loses_little_of_the_mountain(MountainRangeType type, int slopeWidth, int shift, int most)
    {
        float reach = 480 * MathF.Sqrt(0.5f);
        Paint([new(512.5f + shift - reach, 512.5f - reach), new(512.5f + shift + reach, 512.5f + reach)], 2.25, RoadType.Gravel);
        var outline = Outline();
        var delta = MountainRange.Plan(outline, new(type, Height: 150, SlopeWidth: slopeWidth, RoadSideSlope: 73), Cancel);
        var range = new MountainRangeTunnels(_world, Library, MountainRange.Protect(_world, Library, outline, cancel: Cancel), Roads(), _tunnels).Plan(delta, Cancel);
        var tunnel = Assert.Single(range.Tunnels);
        foreach (var ground in tunnel.Grounds.Take(2))
        {
            double cut = GroundRecord.HeightsIn(ground, [GroundRecord.BoundsOf(ground)], Size).Sum(c => c.Value.Before - c.Value.After) / 257.0;
            Assert.InRange(cut, 1, most);
        }
    }

    // ---- finding the roads ----

    [Theory]
    [InlineData(4.5, RoadType.Asphalt, 9)]
    [InlineData(9, RoadType.Asphalt, 18)]
    [InlineData(3, RoadType.Gravel, 7)]
    public void A_painted_road_through_the_area_is_followed_once_well_past_it(double half, RoadType type, double width)
    {
        Paint(North, half, type);
        var roads = Roads();
        var road = Assert.Single(roads.Through);
        Assert.Empty(roads.EndsInside);
        Assert.Equal(type, road.Surface);
        Assert.InRange(road.Width, width - 0.6, width + 0.6);
        Assert.All(road.Points, p => Assert.InRange(p.X, 511.5f, 513.5f));
        Assert.All(road.Points, p => Assert.Equal(World.HeightToMetres(World.MetresToHeight(Base)), p.Floor));
        Assert.True(road.Points.Min(p => p.Z) < 150 && road.Points.Max(p => p.Z) > 870);
    }

    [Fact]
    public void The_line_stays_in_the_middle_of_a_bent_road_and_its_paint_stays_near_it()
    {
        // Corners without rounding, as many generated highways have.
        Vector2[] bent = [new(300, 60), new(300, 400), new(380, 480), new(380, 560), new(500, 680), new(500, 960)];
        Paint(bent, 9);
        var road = Assert.Single(Roads().Through);
        var field = new TunnelField(new TunnelLine(road.Points), road.Width / 2 + TunnelCutting.Verge);
        for (int z = 330; z < 690; z++)
            for (int x = 200; x < 820; x++)
                if (_world.Roads![x, z] != 0) Assert.True(field.TryGet(x, z, out _), $"{x}, {z}");
        Assert.InRange(road.Width, 17, 18);
    }

    [Fact]
    public void Roads_that_cross_are_two_roads_and_side_roads_none()
    {
        Paint(North, 9);
        Paint(East, 4.5, RoadType.Gravel);
        // Ends at the first road, and one at nothing.
        Paint([new(512, 420), new(960, 420)], 3, RoadType.Gravel);
        Paint([new(100, 600), new(400, 600)], 3, RoadType.Gravel);
        Paint(North, 9);
        var roads = Roads();
        Assert.Equal(2, roads.Through.Count);
        Assert.Equal(2, roads.EndsInside.Count);
        Assert.Single(roads.Through, r => r.Surface == RoadType.Asphalt && r.Points.All(p => Math.Abs(p.X - 512.5f) < 1.5f));
        Assert.Single(roads.Through, r => r.Surface == RoadType.Gravel && r.Points.All(p => Math.Abs(p.Z - 512.5f) < 1.5f));
    }

    [Fact]
    public void A_road_that_joins_another_does_not_go_on_along_it()
    {
        Paint(North);
        Paint([new(250, 200), new(512, 462)]);
        var roads = Roads();
        Assert.All(Assert.Single(roads.Through).Points, p => Assert.InRange(p.X, 510, 515));
        Assert.All(Assert.Single(roads.EndsInside).Points, p => Assert.True(p.Z < 475));
    }

    /// <summary>Two roads that run gently into one, which goes on north: the walk follows it from both.</summary>
    [Fact]
    public void Two_roads_that_run_on_as_one_share_no_stretch()
    {
        foreach (int side in new[] { -92, 92 })
            Paint([.. Enumerable.Range(0, 29).Select(i => new Vector2(512.5f + side * MathF.Pow(1 - i / 28f, 2), 200 + 10 * i)), new(512.5f, 960)]);
        var roads = Roads();
        Assert.Contains(Assert.Single(roads.Through).Points, p => p.Z > 690);
        Assert.All(Assert.Single(roads.EndsInside).Points, p => Assert.True(p.Z < 500));
    }

    [Fact]
    public void A_road_along_the_edge_of_the_map_and_a_hairpin_are_followed_without_jumping()
    {
        (int, int)[] west = [(0, 330), (400, 330), (400, 690), (0, 690)];
        Paint([new(6, 60), new(6, 960)]);
        Assert.All(Assert.Single(Roads(west).Through).Points, p => Assert.InRange(p.X, 4, 8));
        // In at the south and out again there, 40 m to the side.
        List<Vector2> hairpin = [new(500, 60), new(500, 500), .. Enumerable.Range(1, 17).Select(i => new Vector2(520 - 20 * MathF.Cos(i * MathF.PI / 18), 500 + 20 * MathF.Sin(i * MathF.PI / 18))),
            new(540, 500), new(540, 60)];
        Paint(hairpin);
        var road = Assert.Single(Roads([(420, 330), (820, 330), (820, 690), (420, 690)]).Through);
        Assert.True(road.Points[0].Z < 330 && road.Points[^1].Z < 330);
        Assert.Contains(road.Points, p => p.Z > 510);
        Assert.InRange(new TunnelLine(road.Points).Length, 600, 1000);
    }

    // ---- a road that changes its surface ----

    private static readonly Vector2 Middle = new(512.5f, 512.5f);

    /// <summary>No tunnel lies over the change, and the range takes no asphalt away.</summary>
    private void AssertKeepsItsGap()
    {
        Assert.Empty(Roads().Through);
        int asphalt = Asphalt();
        var planner = Planner(out _, 60, null);
        // The panel offers the tunnel, and says why there is none.
        Assert.True(planner.HasRoads);
        var range = planner.Plan(_delta, Cancel);
        Assert.Contains("changes its surface", TunnelText.Range(range));
        Assert.Empty(range.Tunnels);
        Assert.Contains(TunnelRefusal.NoOpening, range.Gaps);
        Build(range);
        Assert.Equal(asphalt, Asphalt());

        int Asphalt() => _world.Roads!.Data.Count(p => p == (byte)RoadType.Asphalt);
    }

    /// <summary>The end that is found first must not matter.</summary>
    [Theory]
    [InlineData(0, 1, 4.5, 4.5)]
    [InlineData(0, -1, 4.5, 4.5)]
    [InlineData(1, 0, 4.5, 4.5)]
    [InlineData(-1, 0, 4.5, 4.5)]
    [InlineData(0, 1, 3, 9)]
    [InlineData(0, -1, 3, 9)]
    [InlineData(1, 0, 3, 9)]
    [InlineData(-1, 0, 3, 9)]
    [InlineData(0, 1, 9, 4.5)]
    [InlineData(0, -1, 9, 4.5)]
    public void Gravel_that_goes_on_as_asphalt_keeps_its_gap(int x, int z, double gravel, double asphalt)
    {
        var way = new Vector2(x, z);
        Paint([Middle - way * 450, Middle], gravel, RoadType.Gravel);
        Paint([Middle, Middle + way * 450], asphalt);
        AssertKeepsItsGap();
    }

    /// <summary>Only the last metres in the range are asphalt.</summary>
    [Theory]
    [InlineData(1, 160)]
    [InlineData(-1, 160)]
    [InlineData(1, 168)]
    [InlineData(-1, 168)]
    public void A_change_of_surface_near_the_side_of_the_range_keeps_its_gap(int side, int from)
    {
        var way = new Vector2(0, side);
        Paint([Middle - way * 450, Middle + way * from], 4.5, RoadType.Gravel);
        Paint([Middle + way * from, Middle + way * 450]);
        AssertKeepsItsGap();
    }

    [Theory]
    [InlineData(4.5, 12)]
    [InlineData(4.5, 150)]
    [InlineData(9, 12)]
    [InlineData(9, 150)]
    public void Gravel_with_a_stretch_of_asphalt_in_the_range_keeps_its_gap(double half, int length)
    {
        Paint(East, 4.5, RoadType.Gravel);
        Paint([Middle - new Vector2(length / 2, 0), Middle + new Vector2(length / 2, 0)], half);
        AssertKeepsItsGap();
    }

    [Fact]
    public void Asphalt_with_a_stretch_of_gravel_in_the_range_keeps_its_gap()
    {
        Paint(North);
        Paint([new(512.5f, 440), new(512.5f, 580)], 4.5, RoadType.Gravel);
        AssertKeepsItsGap();
    }

    /// <summary>Roads that only end inside the range give no choice.</summary>
    [Theory]
    [InlineData(RoadType.Asphalt, false)]
    [InlineData(RoadType.Gravel, false)]
    [InlineData(RoadType.Asphalt, true)]
    public void A_road_that_ends_inside_is_no_change_of_surface(RoadType type, bool atAnotherRoad)
    {
        Paint([new(512.5f, 60), new(512.5f, 512)], 4.5, type);
        // This one ends inside too.
        if (atAnotherRoad) Paint([new(400, 512.5f), new(960, 512.5f)], 4.5, RoadType.Gravel);
        var roads = Roads();
        Assert.False(roads.ChangesSurface);
        Assert.False(Planner(out _, 60, null).HasRoads);
    }

    /// <summary>The road that crosses the asphalt stretch goes through, but the gravel road still changes its surface.</summary>
    [Theory]
    [InlineData(4.5)]
    [InlineData(9)]
    public void A_road_across_the_stretch_of_asphalt_does_not_hide_the_change(double half)
    {
        Paint(North, 4.5, RoadType.Gravel);
        Paint([Middle - new Vector2(0, 72), Middle + new Vector2(0, 72)]);
        Paint(East, half);
        var through = Assert.Single(Roads().Through);
        Assert.All(through.Points, p => Assert.InRange(p.Z, 511, 514));
        Assert.DoesNotContain(Plan().Tunnels, t => t.Surface == RoadType.Gravel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Asphalt_that_joins_the_gravel_and_leaves_it_on_the_other_side_keeps_its_gap(bool east)
    {
        Vector2 At(float along, float aside) => Middle + (east ? new(along, aside) : new Vector2(aside, along));
        Paint(east ? East : North, 4.5, RoadType.Gravel);
        Paint([At(-100, -100), At(-100, 0), At(100, 0), At(100, 100)]);
        Assert.DoesNotContain(Plan().Tunnels, t => t.Line.Any(p => _world.Roads![(int)p.X, (int)p.Z] == (byte)RoadType.Asphalt));
    }

    /// <summary>The road across the asphalt is outside the range, where the change of surface isn't.</summary>
    [Fact]
    public void A_road_across_the_asphalt_outside_the_range_does_not_hide_the_change()
    {
        Paint([new(512.5f, 60), new(512.5f, 670)], 4.5, RoadType.Gravel);
        Paint([new(512.5f, 670), new(512.5f, 960)]);
        Paint([new(60, 780), new(960, 780)], 9);
        AssertKeepsItsGap();
    }

    /// <summary>The asphalt ends past the gravel road, so the crossing isn't kept open by a second tunnel road.</summary>
    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    [InlineData(30)]
    [InlineData(25)]
    public void Gravel_that_crosses_asphalt_keeps_its_line_and_its_tunnels(int degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        Paint(North, 4.5, RoadType.Gravel);
        Paint([Middle - new Vector2(sin, cos) * 440, Middle + new Vector2(sin, cos) * 60]);
        Assert.Equal(RoadType.Gravel, Assert.Single(Roads().Through).Surface);
        var range = Plan();
        Assert.Equal(2, range.Tunnels.Count);
        Assert.All(range.Tunnels, t => Assert.Equal(RoadType.Gravel, t.Surface));
    }

    [Theory]
    [InlineData(90)]
    [InlineData(45)]
    public void Gravel_and_asphalt_that_cross_both_go_through(int degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        Paint(North, 4.5, RoadType.Gravel);
        Paint([Middle - new Vector2(sin, cos) * 440, Middle + new Vector2(sin, cos) * 440]);
        var roads = Roads();
        Assert.Empty(roads.EndsInside);
        Assert.Single(roads.Through, r => r.Surface == RoadType.Asphalt);
        Assert.Single(roads.Through, r => r.Surface == RoadType.Gravel);
    }

    /// <summary>An asphalt road that ends on a gravel road is a junction, not a change of surface.</summary>
    [Theory]
    [InlineData(90)]
    [InlineData(30)]
    public void Asphalt_that_ends_on_a_gravel_road_leaves_it_its_tunnels(int degrees)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        Paint(North, 4.5, RoadType.Gravel);
        Paint([Middle - new Vector2(sin, cos) * 440, Middle]);
        Assert.Equal(RoadType.Gravel, Assert.Single(Roads().Through).Surface);
        Assert.Equal(2, Plan().Tunnels.Count);
    }

    // ---- the range ----

    [Fact]
    public void A_range_over_a_road_gets_a_tunnel_and_the_preview_is_what_Build_makes()
    {
        Paint(North);
        // The copy that is changed must not be the world.
        var (heights, paint, prefabs) = (_world.Height.Clone(), _world.Roads!.Clone(), _world.Prefabs.Count);
        var range = Plan();
        Assert.Equal((heights.Version, paint.Version), (_world.Height.Version, _world.Roads.Version));
        Assert.Equal(heights.Data, _world.Height.Data);
        Assert.Equal(paint.Data, _world.Roads.Data);
        Assert.Equal((prefabs, 0), (_world.Prefabs.Count, _tunnels.Count));
        var tunnel = Assert.Single(range.Tunnels);
        Assert.Empty(range.Gaps);
        Assert.InRange(tunnel.Length, 250, 330);

        Build(range);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                if (range.Patch.ReadHeight(heights, x, z) != _world.Height[x, z]) Assert.Fail($"The preview is different at {x}, {z}.");
                Assert.Equal(range.Patch.HidesRoad(x, z), paint[x, z] != _world.Roads[x, z]);
            }
        // The mountain is over the road, the road is open up to both portals.
        Assert.True(Over(512, 510) > 50);
        for (int z = 60; z < 960; z++)
            if (z < tunnel.Start.At - 1 || z > tunnel.End.At + 1) Assert.InRange(Over(512, z), -0.1, 1);
        Assert.Equal(0, _world.Roads[512, 510]);
        Assert.Equal(tunnel.Prefabs.Count, _world.Prefabs.Count);
        Assert.DoesNotContain(WorldValidator.Validate(_world, Library, null, _tunnels), i => i.Message.Contains("unnel"));
    }

    [Fact]
    public void Undo_and_redo_take_the_range_and_its_tunnels_as_one_step()
    {
        Paint(North);
        var (heights, paint) = (_world.Height.Clone(), _world.Roads!.Clone());
        Build(Plan());
        var (after, painted, pieces) = (_world.Height.Clone(), _world.Roads.Clone(), _world.Prefabs.Count);
        Assert.NotNull(_undo.Undo());
        Assert.False(_undo.CanUndo);
        Assert.Equal(heights.Data, _world.Height.Data);
        Assert.Equal(paint.Data, _world.Roads.Data);
        Assert.Empty(_world.Prefabs);
        Assert.Empty(_tunnels);
        Assert.NotNull(_undo.Redo());
        Assert.Equal(after.Data, _world.Height.Data);
        Assert.Equal(painted.Data, _world.Roads.Data);
        Assert.Equal((pieces, 1), (_world.Prefabs.Count, _tunnels.Count));
    }

    [Fact]
    public void A_failed_build_puts_everything_back()
    {
        Paint(North);
        var (heights, paint) = (_world.Height.Clone(), _world.Roads!.Clone());
        var range = Plan();
        Assert.False(_edits.Run(_world, "Mountain range", s =>
        {
            range.Apply(_world, _tunnels, s);
            throw new InvalidOperationException("stop");
        }));
        Assert.Equal(heights.Data, _world.Height.Data);
        Assert.Equal(paint.Data, _world.Roads.Data);
        Assert.Empty(_world.Prefabs);
        Assert.Empty(_tunnels);
    }

    [Fact]
    public void Planning_again_gives_the_same_range()
    {
        Paint(North);
        Paint(East, 3, RoadType.Gravel);
        var planner = Planner(out _, 60, null);
        var first = planner.Plan(_delta, Cancel);
        planner.Plan(MountainRange.Plan(_delta.Outline, new(Height: 120), Cancel), Cancel);
        var again = planner.Plan(_delta, Cancel);
        Assert.Equal(first.Tunnels.Count, again.Tunnels.Count);
        for (int i = 0; i < Size * Size; i++)
            if (first.Patch.ReadHeight(_world.Height, i % Size, i / Size) != again.Patch.ReadHeight(_world.Height, i % Size, i / Size)) Assert.Fail($"{i % Size}, {i / Size}");
    }

    /// <summary>The gap in the range where two tunnel roads cross stays open, with a tunnel on each side.</summary>
    [Fact]
    public void Two_roads_that_cross_keep_the_crossing_open()
    {
        Paint(North);
        Paint(East);
        var range = Plan();
        Assert.True(range.Tunnels.Count >= 2, TunnelText.Range(range));
        Build(range);
        for (int d = -20; d <= 20; d++)
        {
            Assert.InRange(Over(512 + d, 512), -0.1, 1);
            Assert.InRange(Over(512, 512 + d), -0.1, 1);
        }
        AssertOpenOrTunnel(i => (512, i));
        AssertOpenOrTunnel(i => (i, 512));
    }

    /// <summary>Along a road, each place is open or in a tunnel.</summary>
    private void AssertOpenOrTunnel(Func<int, (int X, int Z)> at, int from = 60, int to = 960)
    {
        TunnelLayout[] layouts = [.. _tunnels.Select(t => new TunnelLayout(t))];
        for (int i = from; i < to; i++)
        {
            var (x, z) = at(i);
            if (!layouts.Any(l => l.KeepsGround(x, z))) Assert.True(Over(x, z) <= 1, $"{Over(x, z):F1} m over the road at {x}, {z}");
        }
    }

    [Theory]
    [InlineData(4.5, RoadType.Asphalt)]
    [InlineData(3, RoadType.Gravel)]
    [InlineData(9, RoadType.Asphalt)]
    public void A_bent_road_gets_tunnels_with_its_own_width_and_surface(double half, RoadType type)
    {
        var points = Enumerable.Range(0, 91).Select(i => new Vector2(512 + 60 * MathF.Sin(i / 90f * 2 * MathF.PI), 60 + 10 * i)).ToList();
        Paint(points, half, type);
        var range = Plan();
        Assert.NotEmpty(range.Tunnels);
        Assert.All(range.Tunnels, t => Assert.Equal((type, true), (t.Surface, Math.Abs(t.Width - 2 * half) < 0.6)));
        Build(range);
        AssertOpenOrTunnel(i => ((int)(512 + 60 * MathF.Sin((i - 60) / 900f * 2 * MathF.PI)), i));
    }

    /// <summary>The record of the road itself, with corners that weren't rounded, never refuses its tunnel.</summary>
    [Fact]
    public void An_unrounded_highway_gets_its_tunnel()
    {
        List<Vector2> points = [new(400, 60), new(400, 512), new(960, 904)];
        var line = RoadOp.Centreline(points, 0);
        var road = new HighwayRoad { Type = RoadType.Asphalt, Radius = 3, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        var session = new EditSession("Road", _world);
        GroundCaptures.Run(captures =>
        {
            new RoadLayer(_world, Library, session, captures, BuildCounter.None).Lay(road, new RoadPath(points, RoadType.Asphalt, 3), line, [.. line.Select(_ => Base)]);
            return road;
        });
        _settings.PlacedRoads.Add(road);
        var range = Plan();
        Assert.True(range.Tunnels.Count == 1 && range.Gaps.Count == 0, TunnelText.Range(range));
        Build(range);
        Assert.True(TunnelTakeDown.RunsThrough(_tunnels[0], _settings.PlacedRoads, Size));
    }

    [Fact]
    public void A_road_along_the_edge_of_the_map_keeps_its_gap()
    {
        Paint([new(6, 60), new(6, 960)]);
        var range = Plan(trace: [(0, 330), (400, 330), (400, 690), (0, 690)]);
        Assert.Empty(range.Tunnels);
        Assert.Equal(0, Buried(range, _world, z => (6, z), 60, 960));
        Assert.All(range.Gaps, g => Assert.Equal(TunnelRefusal.OutsideMap, g));
    }

    [Fact]
    public void A_road_that_ends_in_the_range_keeps_its_gap_and_says_so()
    {
        Paint([new(512.5f, 60), new(512.5f, 520)]);
        var range = Plan();
        Assert.Empty(range.Tunnels);
        Assert.Equal([TunnelRefusal.NoOpening], range.Gaps);
        var gap = MountainRange.Prepare(_world, Library, _delta, cancel: Cancel);
        for (int i = 0; i < Size * Size; i += 3) Assert.Equal(gap.ReadHeight(_world.Height, i % Size, i / Size), range.Patch.ReadHeight(_world.Height, i % Size, i / Size));
    }

    [Theory]
    [InlineData(10, 1)]
    [InlineData(13.5, 0)]
    [InlineData(15, 0)]
    public void A_road_too_wide_for_a_tunnel_keeps_its_gap_and_says_so(double half, int tunnels)
    {
        Paint(North, half);
        var planner = Planner(out _, 60, null);
        Assert.True(planner.HasRoads);
        var range = planner.Plan(_delta, Cancel);
        Assert.Equal(tunnels, range.Tunnels.Count);
        Assert.Equal(tunnels == 0 ? [TunnelRefusal.TooWide] : [], range.Gaps);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.5)]
    public void Asphalt_with_wide_gravel_beside_it_gets_a_tunnel(double aside)
    {
        Paint([.. North.Select(p => p with { X = p.X + (float)aside })], half: 7.5 - aside, RoadType.Gravel);
        Paint(North);
        var range = Plan();
        Assert.True(range.Tunnels.Count == 1 && range.Gaps.Count == 0, TunnelText.Range(range));
    }

    [Fact]
    public void A_road_from_a_tunnel_outside_the_range_ends_inside_it()
    {
        Paint([new(512.5f, 60), new(512.5f, 520)]);
        Build(Plan(40, [(400, 120), (620, 120), (620, 280), (400, 280)]));
        Assert.Single(_tunnels);
        Assert.Equal([TunnelRefusal.NoOpening], Plan().Gaps);
    }

    /// <summary>A way in can take off all that the range had put on a tile.</summary>
    [Fact]
    public void A_tile_that_was_cut_back_to_the_old_ground_leaves_the_range()
    {
        var patch = MountainRange.Prepare(_world, Library, MountainRange.Plan(Outline(), new(), Cancel), cancel: Cancel);
        var copy = new World { Name = "copy", Size = Size, Height = _world.Height.Clone() };
        var session = new EditSession("Range", copy);
        patch.Apply(copy, session);
        var tile = patch.ChangedTiles[0];
        for (int z = tile.Z0; z < tile.Z1; z++)
            for (int x = tile.X0; x < tile.X1; x++) copy.Height[x, z] = _world.Height[x, z];
        var changed = patch.With(copy, session, new HashSet<(int X, int Z)>());
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (changed.ReadHeight(_world.Height, x, z) != copy.Height[x, z]) Assert.Fail($"Different at {x}, {z}.");
        Assert.DoesNotContain(tile, changed.ChangedTiles);
    }

    [Fact]
    public void A_hairpin_in_the_range_keeps_its_gap()
    {
        Paint([new(500, 60), new(500, 500), .. Enumerable.Range(1, 17).Select(i => new Vector2(514 - 14 * MathF.Cos(i * MathF.PI / 18), 500 + 14 * MathF.Sin(i * MathF.PI / 18))),
            new(528, 500), new(528, 60)]);
        var range = Plan();
        Assert.Empty(range.Tunnels);
        Assert.NotEmpty(range.Gaps);
        Assert.Equal(0, Buried(range, _world, z => (500, z), 60, 500) + Buried(range, _world, z => (528, z), 60, 500));
    }

    /// <summary>The road dips in the range and comes out between two ridges, so ground could stay on it before the portals.</summary>
    [Theory]
    [InlineData(1, 60)]
    [InlineData(2, 120)]
    [InlineData(3, 200)]
    [InlineData(4, 90)]
    public void No_ground_stays_on_the_road_in_front_of_a_portal(int seed, int height)
    {
        // Old hills beside a level road, and a wavy outline.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                _world.Height[x, z] = TerrainBrush.ToRaw(Base + Math.Clamp(Math.Abs(x - 512) - 8, 0, 12) * (1 + MathF.Sin(z / 31f + seed)) * 0.4f);
        Paint(North, 9);
        (int, int)[] trace = [.. Enumerable.Range(0, 40).Select(i => i * MathF.PI / 20)
            .Select(a => ((int)(512 + 300 * MathF.Cos(a)), (int)(512 + (200 + 60 * MathF.Sin(5 * a + seed)) * MathF.Sin(a))))];
        var outline = Outline(trace);
        _delta = MountainRange.Plan(outline, new(MountainRangeType.Mountains, MountainRangeFoothills.RockSteps, height, 80, 100, 100, 100, seed), Cancel);
        var before = _world.Height.Clone();
        var range = new MountainRangeTunnels(_world, Library, MountainRange.Protect(_world, Library, outline, cancel: Cancel), Roads(trace), []).Plan(_delta, Cancel);
        Build(range);
        TunnelLayout[] layouts = [.. _tunnels.Select(t => new TunnelLayout(t))];
        for (int z = 60; z < 960; z++)
            foreach (var (x, most) in new[] { (512, 1.0), (504, 2.5), (520, 2.5) })
                if (!layouts.Any(l => l.KeepsGround(x, z)))
                    Assert.True(World.HeightToMetres(_world.Height[x, z]) - World.HeightToMetres(before[x, z]) <= most + 0.1, $"{x}, {z}: {World.HeightToMetres(_world.Height[x, z])}");
    }

    [Fact]
    public void A_basin_gets_no_tunnels()
    {
        Paint(North);
        var range = Plan(-30);
        Assert.Empty(range.Tunnels);
        Assert.Empty(range.Gaps);
        Assert.Equal(World.MetresToHeight(Base), range.Patch.ReadHeight(_world.Height, 512, 512));
        Assert.True(range.Patch.ReadHeight(_world.Height, 300, 512) < World.MetresToHeight(Base - 10));
    }

    [Fact]
    public void A_cancelled_plan_leaves_the_next_one_right()
    {
        Paint(North);
        Paint(East);
        var planner = Planner(out _, 60, null);
        var whole = planner.Plan(_delta, Cancel);
        for (int after = 0; after < 200; after += 15)
        {
            using var stop = new CancellationTokenSource(after);
            try { planner.Plan(_delta, stop.Token); }
            catch (OperationCanceledException) { }
        }
        var again = planner.Plan(_delta, Cancel);
        Assert.Equal(whole.Tunnels.Count, again.Tunnels.Count);
        for (int i = 0; i < Size * Size; i++)
            if (whole.Patch.ReadHeight(_world.Height, i % Size, i / Size) != again.Patch.ReadHeight(_world.Height, i % Size, i / Size)) Assert.Fail($"{i % Size}, {i / Size}");
    }

    // ---- what stands there ----

    [Fact]
    public void A_POI_beside_the_way_in_keeps_its_ground()
    {
        Paint(North);
        GridRect shop = new(462, 330, 492, 360);
        _world.Prefabs.Add(new() { Name = "shop", Position = new(_world.GridToWorld(shop.X0), 40, _world.GridToWorld(shop.Z0)) });
        RoadSideSlope = 75;
        Build(Plan(120));
        Assert.True(TunnelBuffer.Overlaps(Assert.Single(_tunnels), shop));
        for (int z = shop.Z0; z < shop.Z1; z++)
            for (int x = shop.X0; x < shop.X1; x++) Assert.Equal(World.MetresToHeight(Base), _world.Height[x, z]);
    }

    /// <summary>South of the side road the range is too narrow for a tunnel, but its mountain there must not stop the tunnel to the north.</summary>
    [Fact]
    public void A_side_road_keeps_its_gap_beside_the_tunnel()
    {
        Paint(North);
        Paint([new(516, 385), new(960, 385)], 3, RoadType.Gravel);
        var paint = _world.Roads!.Clone();
        RoadSideSlope = 75;
        var range = Plan(120);
        Assert.Contains(TunnelRefusal.TooShort, range.Gaps);
        Assert.DoesNotContain(TunnelRefusal.BlockedApproach, range.Gaps);
        Build(range);
        Assert.InRange(Assert.Single(_tunnels).Length, 230, 280);
        AssertOpenOrTunnel(z => (512, z));
        for (int x = 522; x < 960; x++)
            for (int z = 380; z < 390; z++)
                if (paint[x, z] != 0) Assert.Equal((World.MetresToHeight(Base), paint[x, z]), (_world.Height[x, z], _world.Roads[x, z]));
    }

    /// <summary>A mountain may rise over a tunnel that stands, but its openings and the road to them stay open.</summary>
    [Fact]
    public void A_new_range_rises_over_a_standing_tunnel_and_leaves_its_openings_open()
    {
        Paint(North);
        Build(Plan(40, [(400, 440), (620, 440), (620, 600), (400, 600)]));
        var tunnel = Assert.Single(_tunnels);
        var (heights, delta) = (_world.Height.Clone(), 0f);
        var outline = Outline();
        var plan = MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: 50, SlopeWidth: 60), Cancel);
        var patch = MountainRange.Prepare(_world, Library, plan, cancel: Cancel);
        int middle = (tunnel.Start.At + tunnel.End.At) / 2;
        delta = World.HeightToMetres(patch.ReadHeight(heights, 512, middle)) - World.HeightToMetres(heights[512, middle]);
        Assert.True(delta > 10, $"The range rises {delta} m over the tunnel.");
        for (int z = 60; z < 960; z++)
            if (_world.Roads![512, z] != 0) Assert.Equal(heights[512, z], patch.ReadHeight(heights, 512, z));
        // A basin doesn't uncover it.
        var basin = MountainRange.Prepare(_world, Library, MountainRange.Plan(outline, new(MountainRangeType.Highland, Height: -30, SlopeWidth: 60), Cancel), cancel: Cancel);
        foreach (var box in new TunnelLayout(tunnel).Boxes)
            for (int z = box.Cells.Z0; z < box.Cells.Z1; z++)
                for (int x = box.Cells.X0; x < box.Cells.X1; x++) Assert.Equal(heights[x, z], basin.ReadHeight(heights, x, z));
        // The road ends at the tunnel, so the new range can't give it another one.
        var range = new MountainRangeTunnels(_world, Library, MountainRange.Protect(_world, Library, outline, cancel: Cancel), Roads(), _tunnels).Plan(plan, Cancel);
        Assert.All(range.Gaps, g => Assert.Equal(TunnelRefusal.OverlapsTunnel, g));
        Assert.NotEmpty(range.Gaps);
        Build(range);
        Assert.DoesNotContain(WorldValidator.Validate(_world, Library, null, _tunnels), i => i.Message.Contains("unnel"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Deleting_the_tunnel_and_the_road_leaves_the_mountain(bool tunnelFirst)
    {
        List<Vector2> points = [.. North];
        var road = new HighwayRoad { Type = RoadType.Asphalt, Radius = 5, Points = [.. points.Select(p => new[] { p.X, p.Y })] };
        GroundCaptures.Run(captures =>
        {
            new RoadLayer(_world, Library, new EditSession("Road", _world), captures, BuildCounter.None).Lay(road, new RoadPath(points, RoadType.Asphalt, 5),
                RoadOp.Centreline(points), [.. RoadOp.Centreline(points).Select(_ => Base)]);
            return road;
        });
        _settings.PlacedRoads.Add(road);
        Build(Plan());
        var stages = new GeneratorStages(_world, _settings, new(StampLibrary.Empty, null!, Library, BiomeTable.Vanilla), _bridges, tunnels: _tunnels);
        if (tunnelFirst)
        {
            Assert.True(_edits.Run(_world, "Delete", s => TunnelTakeDown.RemoveToSolidGround(_world, Library, _tunnels, _tunnels[0], s, _bridges, _settings)));
            // The road stays up to the mountain.
            Assert.Equal((byte)RoadType.Asphalt, _world.Roads![512, 300]);
        }
        Assert.True(_edits.Run(_world, "Remove", s => stages.Remove(GeneratorStage.Highways, s)));
        Assert.Empty(_tunnels);
        Assert.Empty(_world.Prefabs);
        // No paint of it stays, not even at the foot of the mountain.
        Assert.DoesNotContain(_world.Roads!.Data, p => p != 0);
        Assert.True(Over(512, 510) > 50);
    }

    [Fact]
    public void The_road_plan_stays_and_the_tunnels_are_saved()
    {
        Paint(North);
        var plan = new RoadPlan(1, true, [], [], []);
        _settings.RoadPlan = plan;
        Build(Plan());
        Assert.Same(plan, _settings.RoadPlan);

        string folder = Directory.CreateTempSubdirectory("range").FullName;
        try
        {
            string path = Path.Combine(folder, "range.7dmap");
            ProjectStore.Save(_world, path, new ProjectStore.ProjectSettings { Generator = _settings, Tunnels = _tunnels });
            var loaded = ProjectStore.Load(path, out var settings, out _);
            var tunnel = Assert.Single(settings.Tunnels);
            Assert.True(TunnelTool.IsSame(_tunnels[0], tunnel));
            Assert.Equal(_tunnels[0].Prefabs.Select(p => p.Name), tunnel.Prefabs.Select(p => p.Name));
            Assert.Equal(_world.Height.Data, loaded.Height.Data);

            // An export writes the pieces and their files.
            var (map, local) = (Path.Combine(folder, "map"), Path.Combine(folder, "LocalPrefabs"));
            TestWorlds.AddLevelFile(_world);
            WorldWriter.Write(_world, map);
            TunnelExport.WriteFiles(_tunnels, local);
            string prefabs = File.ReadAllText(Path.Combine(map, "prefabs.xml"));
            Assert.All(tunnel.Prefabs, p => Assert.Contains($"\"{p.Name}\"", prefabs));
            Assert.All(tunnel.Prefabs, p => Assert.NotEmpty(Directory.GetFiles(local, p.Name + ".tts", SearchOption.AllDirectories)));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    // ---- what the user sees ----

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_preview_hides_the_paint_between_the_portals(int level)
    {
        Paint(North);
        var range = Plan();
        var renderer = new MapRenderer(_world, BiomeTable.Vanilla);
        const int tile = MapRenderer.TileSize;
        var (shown, built) = (new uint[tile * tile], new uint[tile * tile]);
        // The tile with the middle of the tunnel.
        int tx = (512 >> level) / tile, ty = ((Size - 1 - 510) >> level) / tile;
        renderer.RenderTile(level, tx, ty, MapLayers.All, shown, range.Patch);
        Build(range);
        renderer.RenderTile(level, tx, ty, MapLayers.All, built);
        Assert.Equal(built, shown);
    }

    [Fact]
    public void The_panel_counts_the_tunnels_and_groups_the_reasons()
    {
        var patch = MountainRange.Prepare(_world, Library, MountainRange.Plan(Outline(), new(), Cancel), cancel: Cancel);
        Assert.Equal("No tunnels. The range must rise at least 9 m above the road.", TunnelText.Range(RangeWithTunnels.WithGaps(patch)));
        Assert.Equal("0 tunnels\n3 places get a road cut:\n• too short for a tunnel (2)\n• a POI is too close (1)",
            TunnelText.Range(RangeWithTunnels.WithGaps(patch, [TunnelRefusal.TooShort, TunnelRefusal.OverlapsPrefab, TunnelRefusal.TooShort])));
        Assert.Equal("Mountain range: 0 tunnels. 3 places get a road cut: too short for a tunnel (2); a POI is too close (1).",
            TunnelText.RangeMessage(RangeWithTunnels.WithGaps(patch, [TunnelRefusal.TooShort, TunnelRefusal.OverlapsPrefab, TunnelRefusal.TooShort])));
        Assert.Equal("Mountain range: No tunnels. The range must rise at least 9 m above the road.", TunnelText.RangeMessage(RangeWithTunnels.WithGaps(patch)));
        foreach (var reason in Enum.GetValues<TunnelRefusal>())
            Assert.DoesNotContain("Tunnel_", TunnelText.Range(RangeWithTunnels.WithGaps(patch, [reason])));
        Paint(North);
        Assert.Equal("1 tunnel", TunnelText.Range(Plan()));
    }
}
