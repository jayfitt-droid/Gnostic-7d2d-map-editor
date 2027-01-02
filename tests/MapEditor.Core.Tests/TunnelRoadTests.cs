using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>The open cuttings of roads with several tunnels, and those beside other tunnels and prefabs.</summary>
public sealed class TunnelRoadTests
{
    private const int Size = 512;
    private const float Base = 60;

    /// <summary>
    /// A straight road through the middle of the map with a ridge at each of the <paramref name="ridges"/>, in metres along the
    /// road. Between them the sides of a valley rise 1.7 per metre from the road's edge.
    /// </summary>
    internal static (World World, TunnelRoad Road) Valley(double angle, double grade, params (double From, double To)[] ridges)
    {
        double sin = Math.Sin(angle * Math.PI / 180), cos = Math.Cos(angle * Math.PI / 180);
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double px = x + 0.5 - Size / 2, pz = z + 0.5 - Size / 2, along = px * sin + pz * cos, aside = Math.Abs(px * cos - pz * sin);
                double ridge = ridges.Max(r => Math.Clamp(Math.Min(along - r.From, r.To - along) + 6, 0, 40));
                double side = along > ridges[0].From && along < ridges[^1].To ? Math.Clamp((aside - 6) * 1.7, 0, 30) : 0;
                world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + grade * along + Math.Max(ridge, side)));
                if (aside <= 4.5) world.Roads![x, z] = (byte)RoadType.Asphalt;
            }
        var points = Enumerable.Range(-60, 121).Select(i => 4.0 * i)
            .Select(s => new TunnelPoint((float)(Size / 2 + s * sin), (float)(Size / 2 + s * cos), (float)(Base + grade * s)));
        return (world, new([.. points], 9, 6, RoadType.Asphalt));
    }

    internal static World Copy(World world)
    {
        var copy = new World { Name = "Copy", Size = world.Size, Height = world.Height.Clone(), Roads = world.Roads?.Clone() };
        copy.Prefabs.AddRange(world.Prefabs.Select(p => p.Clone()));
        return copy;
    }

    internal static IEnumerable<T[]> Orders<T>(T[] items) => items.Length <= 1 ? [items]
        : items.SelectMany((item, i) => Orders<T>([.. items[..i], .. items[(i + 1)..]]).Select(rest => (T[])[item, .. rest]));

    /// <summary>
    /// Builds the tunnels in every order. After each one the ground has no new step and that over all the tunnels is as before.
    /// In the end every order gives the same ground and paint, and the records put everything back.
    /// </summary>
    private static World AssertBuildsInAnyOrder(World world, TunnelRoad road, int count, double slope = TunnelCutting.BankSlope, PrefabLibrary? library = null,
        IReadOnlyList<PlacedTunnel>? standing = null)
    {
        library ??= PrefabLibrary.Empty;
        standing ??= [];
        var plans = TunnelTool.Plan(world, library, standing, road).Where(p => p.Refusal is null).ToArray();
        Assert.Equal(count, plans.Length);
        PlacedTunnel[] all = [.. standing, .. plans.Select(p => p.Tunnel!)];
        var covers = all.Select(t => new TunnelLayout(t)).ToArray();
        World? first = null;
        foreach (var order in Orders(plans))
        {
            var built = Copy(world);
            List<PlacedTunnel> tunnels = [.. standing];
            foreach (var plan in order)
            {
                TunnelTool.Add(built, library, tunnels, plan, new EditSession("T", built));
                TunnelTests.AssertNoNewSteps(built, world.Height, all, slope);
            }
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    if (covers.Any(c => c.KeepsGround(x, z))) Assert.Equal(world.Height[x, z], built.Height[x, z]);
            first ??= built;
            Assert.Equal(first.Height.Data, built.Height.Data);
            Assert.Equal(first.Roads!.Data, built.Roads!.Data);

            var back = Copy(built);
            foreach (var ground in tunnels.Skip(standing.Count).SelectMany(t => t.Grounds).Reverse()) GroundRecord.Restore(back, ground, new EditSession("Back", back));
            Assert.Equal(world.Height.Data, back.Height.Data);
            Assert.Equal(world.Roads!.Data, back.Roads!.Data);
        }
        return first!;
    }

    public static TheoryData<double, double> GapsAndAngles
    {
        get
        {
            var data = new TheoryData<double, double>();
            foreach (double gap in new double[] { 20, 40, 80, 160 })
                foreach (double angle in new double[] { 0, 30, 45 }) data.Add(gap, angle);
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(GapsAndAngles))]
    public void Two_tunnels_leave_no_steps_between_them_in_any_order(double gap, double angle)
    {
        var (world, road) = Valley(angle, 0, (-gap / 2 - 70, -gap / 2), (gap / 2, gap / 2 + 70));
        AssertBuildsInAnyOrder(world, road, 2);
    }

    [Theory]
    [InlineData(0, 0.08)]
    [InlineData(30, -0.06)]
    [InlineData(45, 0)]
    public void Three_tunnels_of_a_sloping_road_leave_no_steps_in_any_order(double angle, double grade)
    {
        var (world, road) = Valley(angle, grade, (-150, -90), (-50, 20), (50, 120));
        AssertBuildsInAnyOrder(world, road, 3, TunnelCutting.BankSlope + 2 * Math.Abs(grade));
    }

    /// <summary>
    /// The library knows the prefabs of a standing tunnel once their files are written. Their boxes stick out into the road
    /// in front of a slanted portal, but only the ground over the tunnel stays.
    /// </summary>
    [Fact]
    public void Known_prefabs_of_a_standing_tunnel_do_not_hold_the_ground_of_their_whole_boxes()
    {
        var (world, road) = Valley(30, 0, (-90, -20), (20, 90));
        var standing = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road)[0].Tunnel!;
        var pieces = TunnelShape.Pieces(standing);
        world.Prefabs.AddRange(pieces.Select(p => new PrefabInstance { Name = p.Name, Position = new(world.GridToWorld(p.X), p.Y, world.GridToWorld(p.Z)) }));
        var library = PrefabLibrary.Of([.. pieces.DistinctBy(p => p.Name)
            .Select(p => new PrefabInfo(p.Name, "Tunnels", p.File.Size, TunnelShape.YOffset, 0, 0, ["part"], null))]);
        // This road runs through the standing tunnel and on to the next ridge; the standing tunnel is skipped while the second builds.
        const double slope = TunnelCutting.BankSlope;
        var expected = AssertBuildsInAnyOrder(world, road, 1, slope, standing: [standing]);
        Assert.Equal(expected.Height.Data, AssertBuildsInAnyOrder(world, road, 1, slope, library, standing: [standing]).Height.Data);
    }

    [Theory]
    [InlineData(28)]
    public void A_standing_tunnel_of_another_road_is_refused_inside_its_buffer(double apart)
    {
        // The other road runs beside this one; its hill and cutting reach into this road's buffer.
        var (world, road) = Valley(0, 0, (-120, -40), (40, 120));
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double aside = Math.Abs(x + 0.5 - Size / 2 - apart), along = Math.Abs(z + 0.5 - Size / 2);
                double hill = Math.Min(24, (30 - along) * 1.5 + 6) - Math.Max(0, aside - 9) * 1.2;
                world.Height[x, z] = Math.Max(world.Height[x, z], TerrainBrush.ToRaw((float)(Base + Math.Max(0, hill))));
                if (aside <= 4.5) world.Roads![x, z] = (byte)RoadType.Gravel;
            }
        var other = road with { Points = [.. road.Points.Select(p => p with { X = (float)(p.X + apart) })] };
        Assert.DoesNotContain(TunnelTool.Plan(world, PrefabLibrary.Empty, [], other), p => p.Refusal == TunnelRefusal.OverlapsRoad);
        // The other road's paint is far enough from the pieces, but a standing tunnel of another road in the buffer refuses this road's tunnels.
        Array.Clear(world.Roads!.Data);
        var plan = TunnelTool.Plan(world, PrefabLibrary.Empty, [], other).Where(p => p.Refusal is null).MinBy(p => Math.Abs(p.From + p.To - 480))!;
        var standing = TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("T", world));
        Assert.All(TunnelTool.Plan(world, PrefabLibrary.Empty, [standing], road), p => Assert.Equal(TunnelRefusal.OverlapsTunnel, p.Refusal));
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(5, 0)]
    [InlineData(7, 0.08)]
    [InlineData(10, 0)]
    public void A_prefab_near_the_verge_keeps_its_ground_beside_the_approach(int distance, double grade)
    {
        var library = PrefabLibrary.Of([new PrefabInfo("cabin", "POIs", new Int3(20, 10, 20), 0, 0, 0, [], null)]);
        var (world, road) = Valley(0, grade, (-110, -40), (40, 110));
        const int verge = Size / 2 + 8;
        // The ground stands 12 m over the road from the verge on, on both sides of the cabin.
        for (int z = Size / 2 - 40; z < Size / 2 + 40; z++)
            for (int x = verge; x < Size; x++)
                world.Height[x, z] = Math.Max(world.Height[x, z], TerrainBrush.ToRaw((float)(Base + grade * (z + 0.5 - Size / 2) + 12)));
        var cabin = new GridRect(verge + distance, 246, verge + distance + 20, 266);
        world.Prefabs.Add(new() { Name = "cabin", Position = new Int3(world.GridToWorld(cabin.X0), 72, world.GridToWorld(cabin.Z0)) });
        var plans = TunnelTool.Plan(world, library, [], road);
        Assert.Equal(2, plans.Count);
        var (before, tunnels) = (world.Height.Clone(), new List<PlacedTunnel>());
        foreach (var plan in plans) TunnelTool.Add(world, library, tunnels, plan, new EditSession("T", world));
        Assert.Contains(tunnels, t => TunnelBuffer.Overlaps(t, cabin));
        for (int z = cabin.Z0; z < cabin.Z1; z++)
            Assert.True(before.Row(z)[cabin.X0..cabin.X1].SequenceEqual(world.Height.Row(z)[cabin.X0..cabin.X1]));
    }

    /// <summary>A road north at x 200, round a half circle at z 350 and back beside itself. It climbs all the way.</summary>
    private static List<TunnelPoint> ThereAndBack(double gap, double grade)
    {
        var points = new List<TunnelPoint>();
        for (int z = 60; z <= 350; z += 5) Add(200.5, z);
        for (int i = 1; i < 18; i++) Add(200.5 + gap / 2 * (1 - Math.Cos(Math.PI * i / 18)), 350 + gap / 2 * Math.Sin(Math.PI * i / 18));
        for (int z = 350; z >= 60; z -= 5) Add(200.5 + gap, z);
        return points;

        void Add(double x, double z)
        {
            double rise = points.Count == 0 ? 0 : grade * Math.Sqrt(Math.Pow(x - points[^1].X, 2) + Math.Pow(z - points[^1].Z, 2));
            points.Add(new((float)x, (float)z, (float)((points.Count == 0 ? Base : points[^1].Floor) + rise)));
        }
    }

    /// <summary>A hairpin whose legs lie in each other's buffer is refused.</summary>
    [Theory]
    [InlineData(30, 0.1)]
    [InlineData(45, 0.1)]
    public void Two_approaches_of_a_hairpin_inside_each_others_buffer_are_refused(double gap, double grade)
    {
        var points = ThereAndBack(gap, grade);
        double top = points[^1].Floor - Base;
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + top * 0.7 * Math.Clamp((x - 200) / gap, 0, 1) + 8 + (z is >= 220 and < 290 ? 50 + top / 2 : 0)));
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], new(points, 9, 6, RoadType.Asphalt))
            .Where(p => p.Refusal != TunnelRefusal.TooShort).ToArray();
        Assert.Equal(2, plans.Length);
        Assert.All(plans, p => Assert.Equal(TunnelRefusal.OverlapsRoad, p.Refusal));
    }

    /// <summary>A painted hairpin whose return leg enters the tunnel's buffer is refused.</summary>
    [Theory]
    [InlineData(19)]
    [InlineData(22)]
    [InlineData(23)]
    public void A_hairpins_return_leg_in_the_buffer_is_refused(double gap)
    {
        var points = ThereAndBack(gap, 0);
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++) world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + (z < 180 ? 8 : z < 280 ? 40 : 0)));
        foreach (var (x, z, _) in new TunnelField(new TunnelLine(points), 4.5).Cells()) world.Roads![x, z] = (byte)RoadType.Asphalt;
        var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], new(points, 9, 6, RoadType.Asphalt))
            .Where(p => p.Refusal != TunnelRefusal.TooShort).ToArray();
        Assert.Equal(2, plans.Length);
        Assert.All(plans, p => Assert.Equal(TunnelRefusal.OverlapsRoad, p.Refusal));
    }

    /// <summary>A crossing beyond the local approach is independent of the tunnel.</summary>
    [Fact]
    public void A_road_that_crosses_far_past_the_approach_is_allowed()
    {
        var (world, road) = Valley(0, 0, (-160, -90));
        const int end = Size / 2 + 100, crossing = end + 30;
        for (int z = end - 8; z < Size; z++)
        {
            world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + Math.Min(40, z - end + 8)));
            world.Roads!.Row(z).Fill((byte)(z is >= crossing and < crossing + 8 ? RoadType.Gravel : z < end ? RoadType.Asphalt : RoadType.None));
        }
        road = road with { Points = [.. road.Points.Where(p => p.Z <= end)] };
        var plan = Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road));
        Assert.Null(plan.Refusal);
    }

    /// <summary>A road that bends sharply back over its own portal's plane is refused by the buffer.</summary>
    [Fact]
    public void A_road_that_bends_back_over_the_portals_plane_is_refused()
    {
        const double radius = 21.2, grade = 0.087;
        var points = new List<TunnelPoint>();
        double x0 = 256.5, z0 = 256.5, turn = 1.3;
        for (int s = -170; s <= 170; s += 5)
        {
            // Straight, a part of a circle, and straight on. The road runs south in the middle.
            double inside = Math.Clamp(s / radius, -turn, turn), rest = s - inside * radius;
            double forward = radius * Math.Sin(inside) + rest * Math.Cos(inside), side = radius * (1 - Math.Cos(inside)) + rest * Math.Sin(inside);
            points.Add(new((float)(x0 - side), (float)(z0 - forward), (float)(Base + grade * s)));
        }
        var world = TestWorlds.Flat(Size, Base, roads: true);
        var field = new TunnelField(new TunnelLine(points), 90);
        double foot = 144.6 * Math.PI / 180;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double ground = field.TryGet(x, z, out var cell) ? cell.Floor : Base;
                double from = Math.Abs((x + 0.5 - Size / 2) * Math.Sin(foot) + (z + 0.5 - Size / 2) * Math.Cos(foot)), t = Math.Clamp((41.9 - from) / 40, 0, 1);
                world.Height[x, z] = TerrainBrush.ToRaw((float)(ground + 40 * t * t * (3 - 2 * t)));
            }
        var plan = Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], new(points, 18, 12, RoadType.Asphalt)));
        Assert.Equal(TunnelRefusal.OverlapsRoad, plan.Refusal);
    }

    /// <summary>Random roads with two or three tunnels, bends and slopes, through uneven ground.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_roads_with_several_tunnels_are_sound_in_any_order(int seed)
    {
        int several = 0;
        foreach (var (world, road, count, slope) in RandomRoads(seed))
        {
            if (count > 1) several++;
            AssertBuildsInAnyOrder(world, road, count, slope);
        }
        Assert.True(several >= 3, $"Only {several} roads had several tunnels.");
    }

    /// <summary>Roads through uneven ground, with how many tunnels each can have and the steepest slope to allow.</summary>
    internal static IEnumerable<(World World, TunnelRoad Road, int Count, double Slope)> RandomRoads(int seed)
    {
        var random = new Random(seed);
        for (int i = 0; i < 10; i++)
        {
            double Next(double from, double to) => from + random.NextDouble() * (to - from);
            double angle = Next(0, 360) * Math.PI / 180, bend = random.Next(3) == 0 ? 0 : Next(0.2, 0.7), length = Next(50, 90);
            double grade = random.Next(3) == 0 ? 0 : Next(-0.06, 0.06), first = Next(0, 7), second = Next(0, 7), waves = Next(17, 26);
            float width = new[] { 4.5f, 6, 9, 12 }[random.Next(4)];
            var points = new List<TunnelPoint>();
            double x0 = Size / 2 - 210 * Math.Sin(angle), z0 = Size / 2 - 210 * Math.Cos(angle);
            for (int s = 0; s <= 420; s++)
            {
                if (s % 3 == 0) points.Add(new((float)x0, (float)z0, (float)(Base + grade * (s - 210))));
                double heading = angle + bend * Math.Sin(s / length);
                (x0, z0) = (x0 + Math.Sin(heading), z0 + Math.Cos(heading));
            }
            var world = TestWorlds.Flat(Size, Base, roads: true);
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                {
                    // Open ground at both ends of the road.
                    double reach = Math.Clamp((200 - Math.Sqrt(Math.Pow(x - Size / 2, 2) + Math.Pow(z - Size / 2, 2))) / 40, 0, 1);
                    double hills = 6 + 26 * Math.Sin(x / waves + first) * Math.Cos(z / (waves + 4) + second);
                    world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + Math.Max(-20, hills) * reach));
                }
            foreach (var (x, z, _) in new TunnelField(new TunnelLine(points), width / 2.0).Cells())
                if ((uint)x < Size && (uint)z < Size) world.Roads![x, z] = (byte)RoadType.Asphalt;
            var road = new TunnelRoad(points, width, 6, RoadType.Asphalt);
            var plans = TunnelTool.Plan(world, PrefabLibrary.Empty, [], road);
            int count = plans.Count(p => p.Refusal is null);
            if (count is < 1 or > 3 || plans.Any(p => p.Refusal is not (null or TunnelRefusal.TooShort))) continue;
            yield return (world, road, count, TunnelCutting.BankSlope + 3 * Math.Abs(grade));
        }
    }
}
