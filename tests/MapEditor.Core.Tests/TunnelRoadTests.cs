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
    /// road. Between them the sides of a valley rise 0.9 per metre from the road's edge.
    /// </summary>
    private static (World World, TunnelRoad Road) Valley(double angle, double grade, params (double From, double To)[] ridges)
    {
        double sin = Math.Sin(angle * Math.PI / 180), cos = Math.Cos(angle * Math.PI / 180);
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                double px = x + 0.5 - Size / 2, pz = z + 0.5 - Size / 2, along = px * sin + pz * cos, aside = Math.Abs(px * cos - pz * sin);
                double ridge = ridges.Max(r => Math.Clamp(Math.Min(along - r.From, r.To - along) + 6, 0, 40));
                double side = along > ridges[0].From && along < ridges[^1].To ? Math.Clamp((aside - 6) * 0.9, 0, 30) : 0;
                world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + grade * along + Math.Max(ridge, side)));
                if (aside <= 4.5) world.Roads![x, z] = (byte)RoadType.Asphalt;
            }
        var points = Enumerable.Range(-60, 121).Select(i => 4.0 * i)
            .Select(s => new TunnelPoint((float)(Size / 2 + s * sin), (float)(Size / 2 + s * cos), (float)(Base + grade * s)));
        return (world, new([.. points], 9, 6, RoadType.Asphalt));
    }

    private static World Copy(World world)
    {
        var copy = new World { Name = "Copy", Size = world.Size, Height = world.Height.Clone(), Roads = world.Roads?.Clone() };
        copy.Prefabs.AddRange(world.Prefabs.Select(p => p.Clone()));
        return copy;
    }

    private static IEnumerable<T[]> Orders<T>(T[] items) => items.Length <= 1 ? [items]
        : items.SelectMany((item, i) => Orders<T>([.. items[..i], .. items[(i + 1)..]]).Select(rest => (T[])[item, .. rest]));

    /// <summary>
    /// Builds the tunnels in every order. After each one the ground has no new step and that over all the tunnels is as before.
    /// In the end every order gives the same ground and paint, and the records put everything back.
    /// </summary>
    private static World AssertBuildsInAnyOrder(World world, TunnelRoad road, int count, double slope = 0.66, PrefabLibrary? library = null,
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
        var built = AssertBuildsInAnyOrder(world, road, 2);
        // The road between them is level from verge to verge.
        for (double aside = -7; aside <= 7; aside++)
        {
            double angleOf = angle * Math.PI / 180;
            Assert.Equal(TerrainBrush.ToRaw(Base), built.Height[(int)(Size / 2 + aside * Math.Cos(angleOf)), (int)(Size / 2 - aside * Math.Sin(angleOf))]);
        }
    }

    [Theory]
    [InlineData(0, 0.08)]
    [InlineData(30, -0.06)]
    [InlineData(45, 0)]
    public void Three_tunnels_of_a_sloping_road_leave_no_steps_in_any_order(double angle, double grade)
    {
        var (world, road) = Valley(angle, grade, (-150, -90), (-50, 20), (50, 120));
        AssertBuildsInAnyOrder(world, road, 3, 0.66 + 2 * Math.Abs(grade));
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
        // This road starts right in front of the standing tunnel, so the way up to its cover is short.
        const double slope = 1.2;
        var next = road with { Points = [.. road.Points.SkipWhile(p => p.Z < Size / 2 - 17 * Math.Cos(Math.PI / 6))] };
        var expected = AssertBuildsInAnyOrder(world, next, 1, slope, standing: [standing]);
        Assert.Equal(expected.Height.Data, AssertBuildsInAnyOrder(world, next, 1, slope, library, standing: [standing]).Height.Data);
    }

    [Theory]
    [InlineData(28)]
    [InlineData(40)]
    [InlineData(60)]
    public void A_standing_tunnel_of_another_road_keeps_its_cover_without_a_step(double apart)
    {
        // The other road runs beside this one. Its tunnel goes on where this road is in an open cutting between two tunnels.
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
        // Only the one in the middle. Its approaches lie open in the valley.
        var plan = TunnelTool.Plan(world, PrefabLibrary.Empty, [], other).Where(p => p.Refusal is null).MinBy(p => Math.Abs(p.From + p.To - 480))!;
        var standing = TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("T", world));
        // Between the verge and the other tunnel's cover or road the ground can't be less steep than one even slope.
        double room = apart - 7.5 - 8;
        AssertBuildsInAnyOrder(world, road, 2, Math.Max(0.66, 24 / room) + 0.1, standing: [standing]);
    }

    [Theory]
    [InlineData(3, 0)]
    [InlineData(5, 0)]
    [InlineData(7, 0.08)]
    [InlineData(10, 0)]
    public void A_prefab_near_the_verge_gets_one_even_slope_up_to_it(int distance, double grade)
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
        double highest = Enumerable.Range(cabin.Z0, 20).Max(z => World.HeightToMetres(world.Height[cabin.X0, z]) - (Base + grade * (z + 0.5 - Size / 2)));
        var built = AssertBuildsInAnyOrder(world, road, 2, Math.Max(0.66, highest / distance) + 2 * grade + 0.05, library);
        for (int z = cabin.Z0; z < cabin.Z1; z++)
            for (int x = cabin.X0; x < cabin.X1; x++) Assert.Equal(world.Height[x, z], built.Height[x, z]);
        Assert.True(built.Height[verge + distance / 2, 256] < world.Height[verge + distance / 2, 256]);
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

    /// <summary>
    /// The upper approach lies far over the lower one, so each cutting changes the ground the other one starts from.
    /// </summary>
    [Theory]
    [InlineData(30, 0.1)]
    [InlineData(45, 0.1)]
    [InlineData(50, 0.06)]
    public void Two_approaches_that_reach_each_other_give_the_same_ground_in_any_order(double gap, double grade)
    {
        var points = ThereAndBack(gap, grade);
        double top = points[^1].Floor - Base;
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw((float)(Base + top * 0.7 * Math.Clamp((x - 200) / gap, 0, 1) + 8 + (z is >= 220 and < 290 ? 50 + top / 2 : 0)));
        // One even slope from the lower road to the highest ground beside the upper one, where the two are too near for banks.
        double highest = top * 1.2 + 58;
        AssertBuildsInAnyOrder(world, new(points, 9, 6, RoadType.Asphalt), 2, highest / (gap - 15) + 2 * grade);
    }

    /// <summary>
    /// A painted road that goes north through a ridge, turns and comes back through it beside itself. Where it starts and ends
    /// it lies 8 m under the ground.
    /// </summary>
    [Theory]
    [InlineData(19)]
    [InlineData(22)]
    [InlineData(27)]
    [InlineData(48)]
    public void The_roads_own_other_approach_is_not_held_like_another_road(double gap)
    {
        var points = ThereAndBack(gap, 0);
        var world = TestWorlds.Flat(Size, Base, roads: true);
        for (int z = 0; z < Size; z++) world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + (z < 180 ? 8 : z < 280 ? 40 : 0)));
        foreach (var (x, z, _) in new TunnelField(new TunnelLine(points), 4.5).Cells()) world.Roads![x, z] = (byte)RoadType.Asphalt;
        var built = AssertBuildsInAnyOrder(world, new(points, 9, 6, RoadType.Asphalt), 2);
        foreach (int middle in new[] { 200, (int)(200 + gap) })
            for (int x = middle - 7; x <= middle + 7; x++) Assert.Equal(TerrainBrush.ToRaw(Base), built.Height[x, 120]);
    }

    /// <summary>The road ends in a cutting, and the ground goes on rising to another road that crosses past its end.</summary>
    [Fact]
    public void A_road_that_crosses_past_the_end_of_the_line_keeps_its_ground()
    {
        var (world, road) = Valley(0, 0, (-160, -90));
        const int end = Size / 2 + 100, crossing = end + 30;
        for (int z = end - 8; z < Size; z++)
        {
            world.Height.Row(z).Fill(TerrainBrush.ToRaw(Base + Math.Min(40, z - end + 8)));
            world.Roads!.Row(z).Fill((byte)(z is >= crossing and < crossing + 8 ? RoadType.Gravel : z < end ? RoadType.Asphalt : RoadType.None));
        }
        road = road with { Points = [.. road.Points.Where(p => p.Z <= end)] };
        var before = world.Height.Clone();
        var plan = Assert.Single(TunnelTool.Plan(world, PrefabLibrary.Empty, [], road), p => p.Refusal is null);
        TunnelTool.Place(world, PrefabLibrary.Empty, plan, new EditSession("T", world));

        Assert.True(world.Height[Size / 2, end + 5] < before[Size / 2, end + 5]);
        for (int z = crossing; z < crossing + 8; z++)
            for (int x = Size / 2 - 20; x <= Size / 2 + 20; x++) Assert.Equal(before[x, z], world.Height[x, z]);
    }

    /// <summary>The road curves through the portal's plane again, so only a part of that plane is the portal's wall.</summary>
    [Fact]
    public void A_road_that_bends_back_over_the_portals_plane_leaves_no_spike()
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
        // The legs of the bend are too near each other for the banks, so the ground beside the tunnel is steeper there.
        AssertBuildsInAnyOrder(world, new(points, 18, 12, RoadType.Asphalt), 1, 2.75);
    }

    /// <summary>Random roads with two or three tunnels, bends and slopes, through uneven ground.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_roads_with_several_tunnels_are_sound_in_any_order(int seed)
    {
        var random = new Random(seed);
        int several = 0;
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
            if (count > 1) several++;
            AssertBuildsInAnyOrder(world, road, count, 0.66 + 3 * Math.Abs(grade));
        }
        Assert.True(several >= 3, $"Only {several} roads had several tunnels.");
    }
}
