using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>Deleting tunnels and restoring the mountain, including shared approaches.</summary>
public sealed class TunnelRemoveTests
{
    private static readonly PrefabLibrary Library = PrefabLibrary.Empty;

    public static TheoryData<string> Scenes => TunnelTests.Scenes;

    private static (World World, TunnelRoad Road, double Slope) SceneOf(string name)
    {
        var scene = TunnelTests.AllScenes.Single(s => s.Name == name);
        var (world, road) = TunnelTests.Build(scene);
        return (world, road, TunnelCutting.BankSlope + 2 * Math.Abs(scene.Grade));
    }

    private static (World World, List<PlacedTunnel> Tunnels) Built(World world, IEnumerable<TunnelPlan> plans)
    {
        var built = TunnelRoadTests.Copy(world);
        built.Water = world.Water?.Clone();
        List<PlacedTunnel> tunnels = [];
        foreach (var plan in plans) TunnelTool.Add(built, Library, tunnels, plan, new EditSession("T", built));
        return (built, tunnels);
    }

    private static void ToSolid(World world, List<PlacedTunnel> tunnels, PlacedTunnel tunnel) =>
        TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, tunnel, new EditSession("D", world));

    /// <summary>
    /// Builds the tunnels in every order and deletes them in every order. After each one the ground is that of a fresh build of the
    /// tunnels that are left.
    /// </summary>
    private static void AssertRemovesInAnyOrder(World world, TunnelRoad road, int count)
    {
        var plans = TunnelTool.Plan(world, Library, [], road).Where(p => p.Refusal is null).ToArray();
        Assert.Equal(count, plans.Length);
        foreach (var order in TunnelRoadTests.Orders(plans))
            foreach (var deleting in TunnelRoadTests.Orders(plans))
            {
                var (built, tunnels) = Built(world, order);
                var left = order.ToList();
                foreach (var plan in deleting)
                {
                    ToSolid(built, tunnels, tunnels.Single(t => TunnelTool.IsSame(t, plan.Tunnel!)));
                    left.Remove(plan);
                    var (fresh, _) = Built(world, left);
                    Assert.Equal(fresh.Height.Data, built.Height.Data);
                    TunnelTests.AssertNoNewSteps(built, world.Height, tunnels, TunnelCutting.BankSlope + 0.24);
                    for (int i = 0; i < built.Roads!.Data.Length; i++)
                        if (built.Roads.Data[i] != 0) Assert.Equal(fresh.Roads!.Data[i], built.Roads.Data[i]);
                    Assert.Equal(left.Count, tunnels.Count);
                    Assert.Equal(fresh.Prefabs.Count, built.Prefabs.Count);
                }
                Assert.Equal(world.Height.Data, built.Height.Data);
            }
    }

    /// <summary>The cells (x + z * size) that lose their road paint for good when <paramref name="delete"/> takes the tunnel out.</summary>
    internal static HashSet<int> DeleteAndFindLostPaint(World world, PlacedTunnel tunnel, Action delete)
    {
        var lost = GroundRecord.RoadRuns(tunnel.Grounds[2]).SelectMany(r => Enumerable.Range(r.X0 + r.Z * world.Size, r.Count)).ToHashSet();
        var before = world.Roads!.Clone();
        delete();
        for (int i = 0; i < before.Data.Length; i++)
            if (before.Data[i] != world.Roads.Data[i]) lost.Add(i);
        return lost;
    }

    // ---- solid ground ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Solid_ground_restores_legacy_banks_with_or_without_a_new_tunnel(bool withNeighbour)
    {
        const double legacySlope = 0.66;
        var (world, road) = TunnelTests.Blocks((30, 60, 8), (60, 120, 30), (120, 200, 8), (200, 300, 30));
        var plans = TunnelTool.Plan(world, Library, [], road);
        Assert.Equal(2, plans.Count);
        var legacy = plans[0].Tunnel!.Clone();
        var newOnly = TunnelRoadTests.Copy(world);
        var bare = world.Height.Clone();
        double floor = road.Points[0].Floor;
        var edits = new EditRunner(new UndoStack());
        List<PlacedTunnel> tunnels = [];
        Assert.True(edits.Run(world, "Load old tunnel", session =>
        {
            var instances = TunnelTool.InstancesOf(world, TunnelShape.Pieces(legacy));
            legacy.Prefabs = [.. instances.Select(PlacedPrefab.Of)];
            legacy.Grounds = [Approach(30, 60), Approach(120, 200), []];
            session.TouchList(world.Prefabs, p => p.Clone(), TunnelTool.BoundsOf(new(legacy)));
            world.Prefabs.AddRange(instances);
            session.TouchList(tunnels, t => t.Clone(), GridRect.Empty);
            tunnels.Add(legacy);

            byte[] Approach(int from, int to)
            {
                var area = new GridRect(220, from, 293, to);
                session.Touch(world.Height, area);
                var runs = new List<GroundRecord.GroundRun>();
                for (int z = from; z < to; z++)
                    for (int x = area.X0; x < area.X1; x++)
                    {
                        double bank = floor + legacySlope * Math.Max(0, Math.Abs(x - 256) - road.Width / 2.0 - TunnelCutting.Verge);
                        if (to == 200) bank = Math.Max(bank, floor + 8 - legacySlope * (to - 1 - z));
                        ushort height = TerrainBrush.ToRaw((float)bank);
                        ushort was = bare[x, z];
                        if (height >= was) continue;
                        runs.Add(new(4, z, x, 1, [was, height]));
                        world.Height[x, z] = height;
                    }
                return GroundRecord.WriteRuns(GroundRecord.Joined(runs));
            }
        }));
        var oldCells = legacy.Grounds.Take(2).SelectMany(GroundRecord.ChangedHeights).ToArray();
        Assert.NotEmpty(oldCells);

        var expected = bare;
        if (withNeighbour)
        {
            List<PlacedTunnel> referenceTunnels = [];
            Assert.True(new EditRunner(new UndoStack()).Run(newOnly, "Build reference tunnel",
                session => TunnelTool.Add(newOnly, Library, referenceTunnels, plans[1], session)));
            expected = newOnly.Height;
            // On the shared approach, the new tunnel's unimpeded bank rises at the Open Cutting slope.
            ushort newBank = TerrainBrush.ToRaw((float)(floor + OpenCutting.Slope * 1.5));
            Assert.Contains(Enumerable.Range(125, 70), z => Math.Abs(expected[265, z] - newBank) <= 1);
            Assert.True(edits.Run(world, "Build new tunnel", session => TunnelTool.Add(world, Library, tunnels, plans[1], session)));
            // Part of the old cutting is still needed, and part must come back up.
            Assert.Contains(oldCells, cell => expected[cell.X, cell.Z] < cell.After);
            Assert.Contains(oldCells, cell => expected[cell.X, cell.Z] > cell.After);
        }

        Assert.True(edits.Run(world, "Delete old tunnel",
            session => TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, legacy, session)));
        Assert.Equal(expected.Data, world.Height.Data);
        Assert.Equal(withNeighbour ? 1 : 0, tunnels.Count);
        Assert.Equal(tunnels.SelectMany(t => t.Prefabs).Select(p => p.Name), world.Prefabs.Select(p => p.Name));
        if (withNeighbour)
        {
            Assert.True(edits.Run(world, "Delete new tunnel",
                session => TunnelTakeDown.RemoveToSolidGround(world, Library, tunnels, tunnels[0], session)));
            Assert.Equal(bare.Data, world.Height.Data);
            Assert.Empty(world.Prefabs);
            Assert.Empty(tunnels);
        }
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void Solid_ground_is_the_ground_from_before_and_the_road_ends_at_the_mountain(string name)
    {
        var (world, road, _) = SceneOf(name);
        var (built, tunnels) = Built(world, TunnelTool.Plan(world, Library, [], road));
        var layout = new TunnelLayout(tunnels[0]);
        ToSolid(built, tunnels, tunnels[0]);
        Assert.Empty(tunnels);
        Assert.Empty(built.Prefabs);
        Assert.Equal(world.Height.Data, built.Height.Data);
        int removed = 0;
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
            {
                byte was = world.Roads![x, z], now = built.Roads![x, z];
                if (was == 0) Assert.Equal(0, now);
                // Paint is left on the open road only.
                double over = layout.Field.TryGet(x, z, out var cell) ? World.HeightToMetres(world.Height[x, z]) - cell.Floor : 0;
                if (was != 0 && over < 0.4) Assert.Equal(was, now);
                if (was != 0 && over > 0.6 && cell.Offset <= road.Width / 2) Assert.Equal(0, now);
                if (was != now) removed++;
            }
        Assert.True(removed > 100);
    }

    [Theory]
    [InlineData(30, 0)]
    [InlineData(60, 30)]
    [InlineData(150, 45)]
    [InlineData(300, 0)]
    public void Two_tunnels_of_one_road_can_go_in_any_order(double gap, double angle)
    {
        var (world, road) = TunnelRoadTests.Valley(angle, 0, (-gap / 2 - 70, -gap / 2), (gap / 2, gap / 2 + 70));
        AssertRemovesInAnyOrder(world, road, 2);
    }

    [Fact]
    public void A_shared_approach_has_no_wall_after_either_tunnel_is_deleted()
    {
        var (world, road) = TunnelTests.Blocks((60, 120, 30), (120, 200, 8), (200, 300, 30));
        AssertRemovesInAnyOrder(world, road, 2);
    }

    [Fact]
    public void Three_tunnels_of_a_sloping_road_can_go_in_any_order()
    {
        var (world, road) = TunnelRoadTests.Valley(30, -0.06, (-150, -90), (-50, 20), (50, 120));
        AssertRemovesInAnyOrder(world, road, 3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Tunnels_of_random_roads_can_go_in_any_order(int seed)
    {
        foreach (var (world, road, count, _) in TunnelRoadTests.RandomRoads(seed).Where(r => r.Count < 3)) AssertRemovesInAnyOrder(world, road, count);
    }

    [Fact]
    public void Two_tunnels_planned_apart_on_one_road_can_go_in_any_order()
    {
        var (world, road) = TunnelRoadTests.Valley(0, 0, (-90, -20), (20, 90));
        foreach (int first in new[] { 0, 1 })
        {
            var built = TunnelRoadTests.Copy(world);
            List<PlacedTunnel> tunnels = [];
            foreach (int which in new[] { first, 1 - first })
                TunnelTool.Add(built, Library, tunnels, TunnelTool.Plan(built, Library, tunnels, road).Single(p => p.Refusal is null && p.From < 240 == (which == 0)), new EditSession("T", built));
            ToSolid(built, tunnels, tunnels[0]);
            ToSolid(built, tunnels, tunnels[0]);
            Assert.Equal(world.Height.Data, built.Height.Data);
        }
    }

    [Fact]
    public void Later_edits_on_the_approaches_stay()
    {
        var (world, road, _) = SceneOf("straight");
        var (built, tunnels) = Built(world, TunnelTool.Plan(world, Library, [], road));
        var changed = GroundRecord.ChangedHeights(tunnels[0].Grounds[0]).First(c => world.Height[c.X, c.Z] - c.After > 500);
        built.Height[changed.X, changed.Z] = 12345;
        ToSolid(built, tunnels, tunnels[0]);
        Assert.Equal(12345, built.Height[changed.X, changed.Z]);
        built.Height[changed.X, changed.Z] = world.Height[changed.X, changed.Z];
        Assert.Equal(world.Height.Data, built.Height.Data);
    }

    [Fact]
    public void Undo_redo_and_a_failed_edit_put_everything_back()
    {
        var (world, road) = TunnelRoadTests.Valley(30, 0, (-90, -20), (20, 90));
        var (built, tunnels) = Built(world, TunnelTool.Plan(world, Library, [], road).Where(p => p.Refusal is null));
        var stack = new UndoStack();
        var edits = new EditRunner(stack);
        var (heights, roads) = (built.Height.Clone(), built.Roads!.Clone());
        var records = tunnels.Select(t => t.Clone()).ToList();
        var prefabs = built.Prefabs.Select(p => (p.Name, p.Position)).ToList();
        void Delete(EditSession s) => TunnelTakeDown.RemoveToSolidGround(built, Library, tunnels, tunnels[0], s);

        void AssertBefore()
        {
            Assert.Equal(heights.Data, built.Height.Data);
            Assert.Equal(roads.Data, built.Roads!.Data);
            Assert.Equal(prefabs, built.Prefabs.Select(p => (p.Name, p.Position)));
            Assert.Equal(records.Count, tunnels.Count);
            foreach (var (was, now) in records.Zip(tunnels))
            {
                Assert.True(TunnelTool.IsSame(was, now));
                Assert.Equal(was.Grounds, now.Grounds);
            }
        }

        Assert.False(edits.Run(built, "Delete", s => { Delete(s); throw new InvalidOperationException("stop"); }));
        AssertBefore();
        Assert.True(edits.Run(built, "Delete", Delete));
        var after = (built.Height.Clone(), built.Roads!.Clone());
        Assert.Single(tunnels);
        Assert.NotEqual(heights.Data, built.Height.Data);
        stack.Undo();
        AssertBefore();
        stack.Redo();
        Assert.Single(tunnels);
        Assert.Equal(after.Item1.Data, built.Height.Data);
        Assert.Equal(after.Item2.Data, built.Roads!.Data);
        stack.Undo();
    }
}
