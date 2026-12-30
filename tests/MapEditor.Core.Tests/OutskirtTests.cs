using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

public sealed class OutskirtTests : IDisposable
{
    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="9,40"/></property>
          </world>
          <township name="wilderness"/>
          <township name="town"/>
          <district name="residential">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="rural">
            <property name="spawn_weight" value="0.3"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """), 2048);

    private static TownshipType Town => Mixer.Townships.First(t => t.Name == "town");

    private readonly string _dir = Directory.CreateTempSubdirectory("outskirts").FullName;
    private readonly PrefabLibrary _library;

    internal PrefabLibrary Library => _library;

    public OutskirtTests() => _library = MakeLibrary(_dir);

    /// <summary>Street tiles, and POIs with real block files in <paramref name="dir"/>.</summary>
    internal static PrefabLibrary MakeLibrary(string dir)
    {
        var prefabs = new List<PrefabInfo>();
        foreach (string district in new[] { "residential", "rural", "gateway" })
            foreach (var shape in TownGenerator.ShapeNames)
                prefabs.Add(new PrefabInfo($"rwg_tile_{district}_{shape}", dir, new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null));
        // Houses with an open drive, and one behind a fence that no car gets into.
        for (int i = 0; i < 12; i++) Add($"house_{i:00}", "residential", 22 + i % 4 * 3, 24 + i % 3 * 5, fenced: false);
        for (int i = 0; i < 8; i++) Add($"farm_{i:00}", "rural", 30 + i % 4 * 5, 36, fenced: false);
        Add("fenced_01", "residential", 25, 25, fenced: true);
        return PrefabLibrary.Of(prefabs);

        void Add(string name, string district, int width, int depth, bool fenced)
        {
            string row = "...aaaa".PadRight(width, '.');
            PoiAccessTests.Write(dir, name, PoiAccessTests.Blocks([.. Enumerable.Repeat(row, depth)], fenced ? [new string('f', width)] : null));
            prefabs.Add(new PrefabInfo(name, dir, new Int3(width, 3, depth), -1, 2, 1, [district], null));
        }
    }

    public void Dispose() => Directory.Delete(_dir, true);

    public static TheoryData<OutskirtMethod> Methods => [.. Enum.GetValues<OutskirtMethod>()];

    /// <summary>A 3 x 3 town in the middle of rolling land, and its outskirts as planned.</summary>
    internal (World World, OutskirtPlan Plan, EditRunner Edits, UndoStack Undo) Planned(OutskirtMethod method, int seed = 5, float hills = 6, int pois = 60,
        TunnelRoom? tunnels = null)
    {
        var world = TestWorlds.Flat(2048, 60, roads: true);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
                world.Height[x, z] = World.MetresToHeight(60 + hills * MathF.Sin(x / 140f) * MathF.Cos(z / 170f));
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        List<(int, int)> core = [.. from dz in new[] { 5, 6, 7 } from dx in new[] { 5, 6, 7 } select (dx, dz)];
        var room = (from dz in Enumerable.Range(4, 5) from dx in Enumerable.Range(4, 5) select (dx, dz)).ToHashSet();
        var town = TownGenerator.PlanCells(world, _library, Mixer, BiomeTable.Vanilla, core, room,
            new TownOptions(Town, seed) { Organic = true });
        var site = new TownSite { Township = Town.Name, Seed = seed, Cells = [.. core.Select(c => new[] { c.Item1, c.Item2 })],
            Reserve = [.. town.Tiles.Where(t => t.IsGateway).Select(t => new[] { t.Cx, t.Cz })] };
        Assert.True(edits.Run(world, "Town", s => TownSiteStage.Build(world, _library, [new PlannedTown(site, town)], s)));
        var read = Assert.Single(HighwayStage.ReadTowns(world, _library, Mixer, [site]));
        var plan = OutskirtPlanner.Plan(world, _library, Mixer, BiomeTable.Vanilla, read, [], new OutskirtOptions(method, Town, seed) { MaxPois = pois, Tunnels = tunnels ?? TunnelRoom.None });
        return (world, plan, edits, undo);
    }

    /// <summary>The outskirts as the stage plans them, with its main streets drawn, and the ground from before those.</summary>
    internal (World World, OutskirtPlan Plan, Grid<ushort> Before) StagePlan(int seed, float hills, TunnelRoom? tunnels)
    {
        var (world, free, _, _) = Planned(OutskirtMethod.Flow, seed, hills);
        var before = world.Height.Clone();
        var plan = OutskirtStage.Plan(world, _library, Mixer, BiomeTable.Vanilla, Town, seed, [.. free.Tiles], [new GridRect(420, 420, 1540, 1540)], [],
            new EditSession("Main streets", world), tunnels: tunnels);
        return (world, Assert.IsType<OutskirtPlan>(plan), before);
    }

    private static bool Overlap(GridRect a, GridRect b) => a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;

    [Theory]
    [MemberData(nameof(Methods))]
    public void Every_method_puts_pois_round_the_town_clear_of_its_streets_and_tiles(OutskirtMethod method)
    {
        var (_, plan, _, _) = Planned(method);

        Assert.True(plan.Lots.Count >= 25, $"{plan.Lots.Count} POIs");
        foreach (var (lot, i) in plan.Lots.Select((l, i) => (l, i)))
        {
            Assert.All(plan.Lots.Skip(i + 1), other => Assert.False(Overlap(lot.Cells, other.Cells)));
            Assert.All(plan.Tiles, tile => Assert.False(Overlap(lot.Cells, tile)));
            Assert.All(plan.Streets, s => Assert.All(s.Line, p => Assert.True(Geometry.Distance(lot.Cells, p) >= s.Radius, $"{method}: a street runs under {lot.Poi.Name}")));
        }
        // On every side of the town, not all along one street.
        var centre = new Vector2(975, 975);
        Assert.Equal(4, plan.Lots.Select(l => (l.Cells.X0 > centre.X, l.Cells.Z0 > centre.Y)).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Every_poi_has_a_road_from_its_own_drive_to_a_street(OutskirtMethod method)
    {
        var (_, plan, _, _) = Planned(method);

        Assert.NotEmpty(plan.Lots);
        Assert.DoesNotContain(plan.Lots, l => l.Poi.Name == "fenced_01");
        foreach (var lot in plan.Lots)
        {
            Assert.NotEmpty(lot.Drives);
            int front = (_library.Find(lot.Poi.Name)!.FrontDirection(0) + lot.Poi.Rotation) & 3;
            foreach (var drive in lot.Drives)
            {
                // It meets the front where the drive is (3 to 7 m from the front's left end), and a street at the far end.
                var gate = drive.Line[0];
                float along = Vector2.Dot(gate - LotFinder.FrontCorner(lot.Cells, front), Along(front));
                Assert.InRange(along, 3, 7);
                Assert.True(Geometry.Distance(lot.Cells, gate) < 1.5f);
                Assert.Contains(plan.Streets, s => Enumerable.Range(1, s.Line.Count - 1).Any(i =>
                    Vector2.Distance(Geometry.NearestOn(s.Line[i - 1], s.Line[i], drive.Line[^1]), drive.Line[^1]) <= s.Radius));
            }
        }

        // To the right as seen from the street.
        static Vector2 Along(int front) => LotFinder.Way(front) is var way ? new Vector2(-way.Y, way.X) : default;
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Building_levels_every_lot_leaves_the_town_alone_and_can_be_undone(OutskirtMethod method)
    {
        var (world, plan, edits, undo) = Planned(method);
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        int prefabs = world.Prefabs.Count;

        Assert.True(edits.Run(world, "Outskirts", s => OutskirtBuilder.Apply(world, _library, plan, s)));

        Assert.Equal(prefabs + plan.Lots.Count + plan.Parts.Count, world.Prefabs.Count);
        foreach (var lot in plan.Lots)
            for (int z = lot.Cells.Z0; z < lot.Cells.Z1; z++)
                for (int x = lot.Cells.X0; x < lot.Cells.X1; x++)
                {
                    Assert.Equal(World.MetresToHeight(lot.Ground), world.Height[x, z]);
                    Assert.False(RoadPaint.IsRoad(world.Roads[x, z]));
                }
        foreach (var tile in plan.Tiles)
            for (int z = tile.Z0; z < tile.Z1; z++)
                for (int x = tile.X0; x < tile.X1; x++) Assert.Equal(height[x + z * world.Size], world.Height[x, z]);

        undo.Undo();

        Assert.Equal(height, world.Height.Data);
        Assert.Equal(roads, world.Roads!.Data);
        Assert.Equal(prefabs, world.Prefabs.Count);
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void On_steep_hills_the_streets_still_pass_every_poi_level_with_it(OutskirtMethod method)
    {
        var (world, plan, edits, _) = Planned(method, hills: 16);

        Assert.True(edits.Run(world, "Outskirts", s => OutskirtBuilder.Apply(world, _library, plan, s)));

        Assert.NotEmpty(plan.Lots);
        Assert.All(plan.Lots, l => Assert.InRange(PrefabPlacer.RoadMismatch(world, l.Cells, l.Ground), 0, PrefabPlacer.RoadStep));
    }

    [Theory]
    [MemberData(nameof(Methods))]
    public void Without_a_poi_beside_them_the_streets_out_of_the_town_still_go_on_a_little(OutskirtMethod method)
    {
        var (world, plan, _, _) = Planned(method, pois: 0);

        Assert.Empty(plan.Lots);
        var town = Assert.Single(HighwayStage.ReadTowns(world, _library, Mixer, []));
        Assert.NotEmpty(town.Exits);
        Assert.All(town.Exits, e => Assert.Contains(plan.Streets, s => s.Length > 8 && s.Line.Any(p => Vector2.Distance(p, e.Point) < 2)));
    }

    [Fact]
    public void The_same_seed_gives_the_same_outskirts_and_each_method_its_own()
    {
        static string Text(OutskirtPlan plan) => string.Join("|", plan.Lots.Select(l => $"{l.Poi.Name} {l.Cells}"));
        var plans = Enum.GetValues<OutskirtMethod>().ToDictionary(m => m, m => Text(Planned(m).Plan));

        Assert.All(plans, p => Assert.Equal(p.Value, Text(Planned(p.Key).Plan)));
        Assert.Equal(plans.Count, plans.Values.Distinct().Count());
    }

    [Fact]
    public void A_flow_field_closes_more_loops_than_building_by_building()
    {
        Assert.True(Planned(OutskirtMethod.Flow).Plan.Loops > Planned(OutskirtMethod.Buildings).Plan.Loops);
    }
}
