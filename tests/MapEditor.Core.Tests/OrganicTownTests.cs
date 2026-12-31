using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Organic towns in the Towns stage and the Town tool (#699).</summary>
public sealed class OrganicTownTests : IDisposable
{
    private const int Size = 6144;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="6,12"/><property name="count" value="4, 4, 4"/></property>
            <property class="oldwest"><property name="tiles" value="4,6"/><property name="count" value="2, 2, 2"/></property>
          </world>
          <township name="wilderness"/>
          <township name="town"><property name="outskirt_district" value="rural,0.3"/></township>
          <township name="oldwest"/>
          <district name="residential">
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town,oldwest"/>
          </district>
          <district name="rural">
            <property name="spawn_weight" value="0.3"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
        </rwgmixer>
        """), Size);

    private readonly string _dir = Directory.CreateTempSubdirectory("organic").FullName;
    private readonly PrefabLibrary _library;
    private readonly UndoStack _undo = new();
    private readonly EditRunner _edits;

    public OrganicTownTests()
    {
        _library = OutskirtTests.MakeLibrary(_dir);
        _edits = new EditRunner(_undo);
        _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private static World Land(Func<int, float>? ground = null)
    {
        var world = TestWorlds.Flat(Size, 60, roads: true);
        for (int z = 0; ground is not null && z < Size; z++) Array.Fill(world.Height.Data, World.MetresToHeight(ground(z)), z * Size, Size);
        world.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.DesertColor]);
        return world;
    }

    private (GeneratorSettings Settings, GeneratorStages Stages) Stages(World world, bool organic, int seed = 3)
    {
        var settings = new GeneratorSettings();
        settings.Towns.Seed = seed;
        settings.Towns.Rows = TownSiteStage.DefaultRows(Mixer);
        settings.Towns.Organic = organic;
        return (settings, new GeneratorStages(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, _library, BiomeTable.Vanilla)));
    }

    private void Run(World world, Action<EditSession> work) => Assert.True(_edits.Run(world, "Test", work));

    private static bool Inside(GridRect r, GridRect of) => r.X0 >= of.X0 && r.Z0 >= of.Z0 && r.X1 <= of.X1 && r.Z1 <= of.Z1;

    [Fact]
    public void The_option_makes_some_towns_organic_but_never_a_township_without_outskirts()
    {
        var world = Land();
        var organic = new List<TownSite>();
        int plain = 0;
        foreach (int seed in new[] { 1, 2, 3, 4 })
        {
            var (settings, stages) = Stages(world, organic: true, seed);
            Run(world, s => stages.ReplanTowns(s));
            foreach (var site in settings.Sites.Where(t => t.Organic))
            {
                var others = settings.Sites.Where(o => o != site).SelectMany(o => o.AllCells).ToHashSet();
                Assert.DoesNotContain(site.AllCells, others.Contains);
            }
            organic.AddRange(settings.Sites.Where(s => s.Organic));
            plain += settings.Sites.Count(s => !s.Organic && s.Township == "town");
        }

        Assert.InRange(organic.Count, 4, 12);
        Assert.True(plain >= 3, $"{plain} towns of street tiles");
        Assert.All(organic, s => Assert.Equal("town", s.Township));
        Assert.Equal(Enum.GetValues<OutskirtMethod>().Length, organic.Select(s => OrganicTown.StyleFor(s.Seed)).Distinct().Count());
    }

    [Fact]
    public void Without_the_option_no_town_is_organic()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);

        Run(world, s => stages.ReplanTowns(s));

        Assert.NotEmpty(settings.Sites);
        Assert.DoesNotContain(settings.Sites, s => s.Organic);
    }

    [Fact]
    public void The_stage_builds_outskirts_saves_them_and_takes_them_down_again()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: true);
        var bare = (ushort[])world.Height.Data.Clone();
        Run(world, s => stages.ReplanTowns(s));
        int tilesOnly = 0;
        Run(world, s => tilesOnly = stages.Towns(s).Result.Towns.Sum(t => t.Plan.Prefabs.Count));

        var towns = settings.Sites.Where(s => s.Organic).ToList();
        Assert.NotEmpty(towns);
        foreach (var town in towns)
        {
            Assert.NotNull(town.Outskirts);
            Assert.True(town.Outskirts.Prefabs.Count >= 15, $"{town.Outskirts.Prefabs.Count} POIs");
            Assert.NotEmpty(town.Outskirts.Gates);
        }
        Assert.Equal(tilesOnly + towns.Sum(t => t.Outskirts!.Prefabs.Count), world.Prefabs.Count);

        string path = Path.Combine(_dir, "organic" + ProjectStore.Extension);
        ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = settings });
        ProjectStore.Load(path, out var opened);
        var saved = opened.Generator!.Sites.Where(s => s.Organic).ToList();
        Assert.Equal(towns.Select(t => (t.Outskirts!.Area, t.Outskirts.Style, t.Outskirts.Prefabs.Count, t.Outskirts.Ground.Length)),
            saved.Select(t => (t.Outskirts!.Area, t.Outskirts.Style, t.Outskirts.Prefabs.Count, t.Outskirts.Ground.Length)));
        Assert.Equal(towns.SelectMany(t => t.Outskirts!.Gates), saved.SelectMany(t => t.Outskirts!.Gates));

        var built = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        int prefabs = world.Prefabs.Count;
        Run(world, s => stages.ReplanTowns(s));
        Assert.Empty(world.Prefabs);
        Assert.DoesNotContain(world.Roads.Data, RoadPaint.IsRoad);
        _undo.Undo();
        Assert.Equal(prefabs, world.Prefabs.Count);
        Assert.Equal(built, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);
        while (_undo.CanUndo) _undo.Undo();
        Assert.Equal(bare, world.Height.Data);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void The_stage_builds_the_streets_its_plan_shows(int seed)
    {
        var world = Land();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) world.Height[x, z] = World.MetresToHeight(60 + 9 * MathF.Sin(x / 170f) + 7 * MathF.Cos(z / 130f));
        var (settings, stages) = Stages(world, organic: true, seed);
        IReadOnlyList<PlannedTown> plan = [];
        Run(world, s => plan = stages.ReplanTowns(s).Result.Towns);
        var height = (ushort[])world.Height.Data.Clone();
        var shown = new Shown();

        stages.DraftOutskirts(plan)!.Plan(shown, TestContext.Current.CancellationToken);

        Assert.Equal(height, world.Height.Data);
        Assert.Empty(world.Prefabs);
        Assert.Equal(settings.Sites.Count(s => s.Organic), shown.Towns.Count);
        Assert.NotEmpty(shown.Towns);
        Run(world, s => stages.Towns(s));
        foreach (var (town, outskirts) in shown.Towns)
            Assert.Equal(outskirts.Lots.Select(l => l.Poi).Concat(outskirts.Parts).Select(PlacedPrefab.Of).Select(Told), town.Site.Outskirts!.Prefabs.Select(Told));

        Assert.Null(stages.DraftOutskirts([.. plan.Where(t => !t.Site.Organic)]));

        static (string, int, int, int, int) Told(PlacedPrefab p) => (p.Name, p.X, p.Y, p.Z, p.Rotation);
    }

    [Fact]
    public void Planned_streets_count_the_POIs_of_the_other_planned_towns()
    {
        var world = Land();
        var (_, stages) = Stages(world, organic: true, seed: 2);
        IReadOnlyList<PlannedTown> plan = [];
        Run(world, s => plan = stages.ReplanTowns(s).Result.Towns);
        var other = plan.First(t => !t.Site.Organic).Plan;
        var before = Names();
        var at = other.Tiles[0].Cells;

        // A POI that stands elsewhere already is a worse choice.
        for (int i = 0; i < 5; i++)
            other.Prefabs.Add(new PrefabInstance { Name = before[0], Position = new Int3(world.GridToWorld(at.X0), 59, world.GridToWorld(at.Z0)) });

        Assert.NotEqual(before, Names());

        List<string> Names()
        {
            var shown = new Shown();
            stages.DraftOutskirts(plan)!.Plan(shown, TestContext.Current.CancellationToken);
            return [.. shown.Towns.SelectMany(t => t.Outskirts.Lots).Select(l => l.Poi.Name)];
        }
    }

    private sealed class Shown : IProgress<(PlannedTown Town, OutskirtPlan Outskirts)>
    {
        public List<(PlannedTown Town, OutskirtPlan Outskirts)> Towns { get; } = [];
        public void Report((PlannedTown Town, OutskirtPlan Outskirts) value) => Towns.Add(value);
    }

    [Fact]
    public void Highways_leave_an_organic_town_from_its_main_streets_and_go_round_it()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: true);
        Run(world, s => stages.ReplanTowns(s));
        Run(world, s => stages.Towns(s));
        Run(world, s => stages.Highways(s));

        Assert.NotEmpty(settings.PlacedRoads);
        var areas = settings.Sites.Select(s => s.Outskirts?.Area).OfType<GridRect>().ToList();
        Assert.NotEmpty(areas);
        foreach (var p in settings.PlacedRoads.SelectMany(r => Geometry.Resample([.. r.Points.Select(p => new Vector2(p[0], p[1]))], 5)))
            Assert.DoesNotContain(areas, a => p.X > a.X0 + 15 && p.X < a.X1 - 15 && p.Y > a.Z0 + 15 && p.Y < a.Z1 - 15);
        Assert.Contains(settings.Sites.SelectMany(s => s.Outskirts?.Gates ?? []),
            g => settings.PlacedRoads.Any(r => r.Points.Any(p => Vector2.Distance(new(p[0], p[1]), new(g.EndX, g.EndZ)) < 12)));
    }

    // ---- the Town tool ----

    private static readonly GridRect Box = new(1500, 1500, 2550, 2550);

    private TownPlan Drawn(World world, GridRect box, int seed = 4)
    {
        var town = TownGenerator.Plan(world, _library, Mixer, BiomeTable.Vanilla, box,
            new TownOptions(OrganicTown.TownshipIn(world, BiomeTable.Vanilla, Mixer, box)!, seed) { Organic = true });
        town.Outskirts = new OutskirtDraft(world, town, box).Plan(_library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken);
        return town;
    }

    /// <summary>Makes the drawn town one of the Towns stage, with all of its box as its land, so that the stage can take it down.</summary>
    internal static void MakeStageTown(GeneratorSettings settings)
    {
        var town = Assert.Single(settings.DrawnOutskirts);
        const int cell = TownSiteStage.Cell;
        Assert.True(town.Area.X0 % cell == 0 && town.Area.Z0 % cell == 0);
        List<int[]> tiles = [.. town.Tiles.Select(t => new[] { t[0] / cell, t[1] / cell })];
        settings.Sites.Add(new()
        {
            Township = "town", Built = true, Cells = tiles, Outskirts = town,
            Land = [.. from z in Enumerable.Range(town.Area.Z0 / cell, (town.Area.Z1 - town.Area.Z0) / cell)
                from x in Enumerable.Range(town.Area.X0 / cell, (town.Area.X1 - town.Area.X0) / cell)
                where !tiles.Any(t => t[0] == x && t[1] == z) select new[] { x, z }],
        });
        town.Tiles = [];
        settings.DrawnOutskirts.Clear();
    }

    [Fact]
    public void The_tool_builds_what_its_preview_shows_and_the_preview_changes_nothing()
    {
        var world = Land();
        var house = new PrefabInstance { Name = "house_00", Position = new Int3(world.GridToWorld(3000), 59, world.GridToWorld(3000)) };
        world.Prefabs.Add(house);
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        var town = Drawn(world, Box);

        var shown = town.Outskirts!;

        Assert.Same(house, Assert.Single(world.Prefabs));
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(roads, world.Roads!.Data);
        Assert.True(shown.Lots.Count >= 30, $"{shown.Lots.Count} POIs");
        Assert.All(shown.Lots, l => Assert.True(Inside(l.Cells, Box)));
        Assert.Equal(4, shown.MainStreets.Count);

        var settings = new GeneratorSettings();
        var drawn = settings.DrawnOutskirts;
        Run(world, s => DrawnTown.Build(world, _library, town, Box, settings, null, s));
        Assert.All(shown.Lots, l => Assert.Contains(l.Poi, world.Prefabs));
        Assert.All(shown.MainStreets, m => Assert.True(RoadPaint.IsRoad(world.Roads![(int)m.Points[^1].X, (int)m.Points[^1].Y])));
        Assert.Equal(1 + town.Prefabs.Count + shown.Lots.Count + shown.Parts.Count, world.Prefabs.Count);
        Assert.Equal(4, Assert.Single(drawn).Gates.Count);

        _undo.Undo();
        Assert.Empty(drawn);
        Assert.Single(world.Prefabs);
        Assert.Equal(height, world.Height.Data);
    }

    /// <summary>
    /// Builds a bridge and then an organic town in <see cref="Box"/> with no link roads, checks that the bridge and its ramps
    /// keep their ground and paint, that no wall stands at their edge, that no side street comes near them and that Undo puts
    /// everything back. Gives the world as it was built.
    /// </summary>
    private (World World, TownPlan Town, GridRect[] Bridge) TownByBridge(BridgeLine line, int rise, int seed, Func<int, float>? ground = null, GridRect? within = null)
    {
        var box = within ?? Box;
        var library = PrefabLibrary.Of([.. _library.All,
            new PrefabInfo(BridgeOp.Tile, _dir, new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
            new PrefabInfo(BridgeOp.End, _dir, new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null)]);
        var world = Land(ground);
        var bridges = new List<PlacedBridge>();
        int foot = (int)MathF.Round(World.HeightToMetres(world.Height[(int)line.At(line.Start).X, (int)line.At(line.Start).Y]));
        Run(world, s => BridgeTool.Add(world, BridgeKit.From(library)!, bridges, line, foot + rise - BridgeOp.Deck, s, wrecks: false));
        var owners = new BridgeOwners(bridges, null);
        var areas = owners.Areas(world, library).ToArray();
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        int prefabs = world.Prefabs.Count;
        var town = TownGenerator.Plan(world, library, Mixer, BiomeTable.Vanilla, box, new TownOptions(OrganicTown.TownshipIn(world, BiomeTable.Vanilla, Mixer, box)!, seed)
        {
            Organic = true, ConnectRoads = false, Bridges = owners,
        });
        town.Outskirts = new OutskirtDraft(world, town, box).Plan(library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken);

        var settings = new GeneratorSettings();
        Run(world, s => DrawnTown.Build(world, library, town, box, settings, owners, s));

        Assert.NotEmpty(town.Outskirts!.Lots);
        float most = 0;
        int repainted = 0;
        foreach (var r in areas)
            for (int z = r.Z0; z < r.Z1; z++)
                for (int x = r.X0; x < r.X1; x++)
                {
                    int i = x + z * Size;
                    most = Math.Max(most, MathF.Abs(World.HeightToMetres(world.Height.Data[i]) - World.HeightToMetres(height[i])));
                    if (roads[i] != 0 && roads[i] != world.Roads.Data[i]) repainted++;
                }
        Assert.True(most == 0 && repainted == 0, $"The bridge's ground changed by up to {most} m, and {repainted} cells of its road");
        var (wall, x0, z0) = WorstWall();
        Assert.True(wall <= 0.25f, $"A new step of {wall} m at {x0}, {z0}, beside the bridge");
        foreach (var street in town.Outskirts.Streets)
            Assert.DoesNotContain(Geometry.Resample([.. street.Line], 2), p => areas.Any(r => Geometry.Distance(r, p) < street.Radius + 2));

        var built = new World { Name = "Built", Size = Size, Height = world.Height.Clone(), Roads = world.Roads.Clone() };
        _undo.Undo();
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);
        Assert.Equal(prefabs, world.Prefabs.Count);
        return (built, town, areas);

        // The most that a step between the bridge's own ground and the ground beside it grew.
        (float Step, int X, int Z) WorstWall()
        {
            (float Step, int X, int Z) worst = default;
            foreach (var r in areas)
                for (int z = r.Z0 - 1; z <= r.Z1; z++)
                    for (int x = r.X0 - 1; x <= r.X1; x++)
                        foreach (int next in new[] { 1, Size })
                        {
                            int i = x + z * Size, j = i + next;
                            if (areas.Any(a => a.Contains(x, z)) == areas.Any(a => a.Contains(j % Size, j / Size))) continue;
                            float grew = Step(world.Height.Data, i, j) - Step(height, i, j);
                            if (grew > worst.Step) worst = (grew, x, z);
                        }
            return worst;
        }

        static float Step(ushort[] heights, int i, int j) => MathF.Abs(World.HeightToMetres(heights[i]) - World.HeightToMetres(heights[j]));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void A_main_street_joins_the_ramp_of_a_bridge_without_changing_it(int rise)
    {
        // The box ends about half-way up the ramp, straight ahead of the north gateway.
        int middle = (int)Drawn(Land(), Box, seed: 1).Outskirts!.MainStreets.MaxBy(s => s.Points[^1].Y)!.Points[^1].X;
        var line = new BridgeLine(true, middle, Box.Z1 + rise * 8, 6);

        var (world, town, bridge) = TownByBridge(line, rise, seed: 1);

        Assert.Empty(town.Roads);
        var street = Assert.Single(town.Outskirts!.MainStreets, s => bridge.Any(r => r.Contains((int)s.Points[^1].X, (int)s.Points[^1].Y)));
        Assert.True(World.HeightToMetres(world.Height[middle, Box.Z1 - 1]) > 60 + rise / 4f, "The street doesn't reach up the ramp");
        // One road without a step from the gateway to the deck.
        for (int z = (int)street.Points[0].Y; z < line.Start - 1; z++)
        {
            Assert.True(RoadPaint.IsRoad(world.Roads![middle, z]), $"No road at {z}");
            for (int x = middle - 6; x <= middle + 6; x++)
                Assert.InRange(MathF.Abs(World.HeightToMetres(world.Height[x, z + 1]) - World.HeightToMetres(world.Height[x, z])), 0, 0.25f);
        }
    }

    [Theory]
    [InlineData(0f, 1)]
    [InlineData(0.25f, 1)]
    [InlineData(0.5f, 1)]
    [InlineData(0.75f, 1)]
    [InlineData(0.5f, 2)]
    public void On_a_gentle_slope_a_main_street_meets_the_foot_of_a_ramp_without_a_step(float above, int seed)
    {
        float Ground(int z) => 60 + above + (z - Box.Z0) * 0.005f;
        int middle = (int)Drawn(Land(Ground), Box, seed).Outskirts!.MainStreets.MaxBy(s => s.Points[^1].Y)!.Points[^1].X;
        var line = new BridgeLine(true, middle, Box.Z1 + 24, 6);

        var (world, town, bridge) = TownByBridge(line, 3, seed, Ground);

        var street = Assert.Single(town.Outskirts!.MainStreets, s => bridge.Any(r => r.Contains((int)s.Points[^1].X, (int)s.Points[^1].Y)));
        // Beyond the edge of the gateway, which is level on its own.
        for (int z = (int)street.Points[0].Y + 1; z < line.Start - 1; z++)
            for (int x = middle - 6; x <= middle + 6; x++)
                Assert.InRange(MathF.Abs(World.HeightToMetres(world.Height[x, z + 1]) - World.HeightToMetres(world.Height[x, z])), 0, 0.15f);
    }

    [Theory]
    // The box ends short of the ramp's side, or inside it.
    [InlineData(5, 6)]
    [InlineData(8, 6)]
    [InlineData(-4, 6)]
    // The bank of a high ramp reaches further.
    [InlineData(25, 12)]
    public void A_main_street_leaves_no_wall_beside_a_ramp(int gap, int rise)
    {
        int middle = (int)Drawn(Land(), Box, seed: 1).Outskirts!.MainStreets.MaxBy(s => s.Points[^1].Y)!.Points[^1].X;

        var (_, town, bridge) = TownByBridge(new BridgeLine(false, Box.Z1 + gap + BridgeOp.Width / 2, middle + 15, 4), rise, seed: 1);

        Assert.DoesNotContain(town.Outskirts!.MainStreets.SelectMany(s => Geometry.Resample(s.Points, 2)), p => bridge.Any(r => Geometry.Distance(r, p) < 19));
    }

    [Fact]
    public void No_side_street_joins_the_part_of_a_main_street_that_is_a_ramp()
    {
        // The foot of this ramp lies deep in the outskirts, where a side street looks for another to end on.
        var (_, town, bridge) = TownByBridge(new BridgeLine(true, 1875, 1422, 6), 7, seed: 21, within: new(1500, 1500, 2650, 2650));

        Assert.Single(town.Outskirts!.MainStreets, s => bridge.Any(r => r.Contains((int)s.Points[^1].X, (int)s.Points[^1].Y)));
    }

    [Fact]
    public void A_main_street_goes_round_a_bridge_in_its_way()
    {
        var (_, town, _) = TownByBridge(new BridgeLine(false, 2510, 1895, 6), 6, seed: 1);

        var north = Assert.Single(town.Outskirts!.MainStreets, s => s.Points[1].Y > s.Points[0].Y + 10);
        Assert.True(north.Points.Count > 2);
    }

    [Theory]
    // Beside the side streets and lots.
    [InlineData(false, 1676, 2228, 2, 1)]
    [InlineData(true, 1624, 1638, 2, 2)]
    // Across the way of the north main street.
    [InlineData(false, 2510, 1895, 6, 1)]
    public void The_outskirts_keep_off_a_bridge_and_its_ramps(bool alongZ, int across, int start, int pieces, int seed)
    {
        var (_, town, bridge) = TownByBridge(new BridgeLine(alongZ, across, start, pieces), 6, seed);

        var streets = town.Outskirts!.Streets.Select(s => (s.Line, s.Radius)).Concat(town.Outskirts.MainStreets.Select(s => (Line: s.Points, s.Radius)));
        foreach (var (line, radius) in streets)
            Assert.DoesNotContain(Geometry.Resample([.. line], 2), p => bridge.Any(r => Geometry.Distance(r, p) < radius));
    }

    [Fact]
    public void Without_street_furniture_and_props_the_outskirts_get_none_either()
    {
        // A light on every street tile, and a car on every POI.
        var library = PrefabLibrary.Of(
        [
            .. _library.All.Select(p => p with
            {
                Markers = [new PrefabMarker(new Int3(10, p.IsStreetTile ? 12 : 1, 10), new Int3(1, 1, 1), MarkerType.PartSpawn, "prop", Part: p.IsStreetTile ? "part_light" : "part_car")],
            }),
            new PrefabInfo("part_light", _dir, new Int3(1, 4, 1), 0, 0, 0, ["part"], null),
            new PrefabInfo("part_car", _dir, new Int3(3, 2, 5), 0, 0, 0, ["part"], null),
        ]);
        var (with, built) = Build(addParts: true);
        var (without, bare) = Build(addParts: false);

        Assert.NotEmpty(with.Parts);
        Assert.Contains(built.Prefabs, p => p.Name == "part_light");
        Assert.Contains(built.Prefabs, p => p.Name == "part_car");
        Assert.Empty(without.Parts);
        Assert.DoesNotContain(bare.Prefabs, p => library.Find(p.Name) is { IsPart: true });
        // Only the props differ.
        Assert.NotEmpty(without.Lots);
        Assert.Equal(Told(with), Told(without));
        Assert.Equal(built.Roads!.Data, bare.Roads!.Data);
        Assert.Equal(built.Height.Data, bare.Height.Data);

        (OutskirtPlan Plan, World World) Build(bool addParts)
        {
            var world = Land();
            var town = TownGenerator.Plan(world, library, Mixer, BiomeTable.Vanilla, Box,
                new TownOptions(OrganicTown.TownshipIn(world, BiomeTable.Vanilla, Mixer, Box)!, 4) { Organic = true, AddParts = addParts });
            town.Outskirts = new OutskirtDraft(world, town, Box).Plan(library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken);
            var settings = new GeneratorSettings();
            Run(world, s => DrawnTown.Build(world, library, town, Box, settings, null, s));
            return (town.Outskirts!, world);
        }
    }

    /// <summary>The lots, gates and streets of a plan, as text to compare.</summary>
    private static List<string> Told(OutskirtPlan p) =>
    [
        .. p.Lots.Select(l => $"{l.Poi.Name} {l.Poi.Position} {l.Poi.Rotation} {l.Ground}"), .. p.Gates.Select(g => $"{g}"),
        .. p.Streets.SelectMany(s => s.Line.Zip(s.Heights, (at, height) => $"{at} {height} {s.Radius}")),
    ];

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void A_draft_plans_what_the_whole_world_would_give(int seed)
    {
        var world = Land();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) world.Height[x, z] = World.MetresToHeight(60 + 9 * MathF.Sin(x / 170f) + 7 * MathF.Cos(z / 130f));
        Run(world, s => RoadOp.Draw(world, new RoadPath([new(200, 2025), new(1200, 2025)], RoadType.Asphalt, 6), s, library: _library));
        var town = Drawn(world, Box, seed);
        Assert.NotEmpty(town.Roads);

        OutskirtPlan? whole = null;
        Run(world, s =>
        {
            TownGenerator.Apply(world, _library, town, s);
            whole = OutskirtStage.Plan(world, _library, Mixer, BiomeTable.Vanilla, town.Township, town.Seed, [.. town.Tiles.Select(t => t.Cells)], [Box], town.Roads, s, TestContext.Current.CancellationToken);
        });

        Assert.NotEmpty(whole!.Lots);
        Assert.Equal(Told(whole), Told(town.Outskirts!));
    }

    [Fact]
    public void A_draft_keeps_what_it_was_made_from_and_can_be_stopped()
    {
        var world = Land();
        Run(world, s => RoadOp.Draw(world, new RoadPath([new(200, 2025), new(1200, 2025)], RoadType.Asphalt, 6), s, library: _library));
        world.Water = new Grid<byte>(Size, Size);
        var town = Drawn(world, Box);
        Assert.NotEmpty(town.Roads);
        var draft = new OutskirtDraft(world, town, Box);
        // The user goes on while it plans.
        Array.Fill(world.Height.Data, World.MetresToHeight(200));
        Array.Fill(world.Water!.Data, (byte)220);
        world.Biomes!.Palette[0] = BiomeLayout.SnowColor;
        world.Prefabs.Add(new PrefabInstance { Name = "house_00", Position = new Int3(world.GridToWorld(1700), 59, world.GridToWorld(1700)) });
        town.Roads.Clear();

        var plan = draft.Plan(_library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken)!;

        Assert.Equal(3, plan.MainStreets.Count);
        Assert.Equal(town.Outskirts!.Lots.Select(l => (l.Poi.Name, l.Poi.Position)), plan.Lots.Select(l => (l.Poi.Name, l.Poi.Position)));
        Assert.ThrowsAny<OperationCanceledException>(() => draft.Plan(_library, Mixer, BiomeTable.Vanilla, new CancellationToken(canceled: true)));
    }

    // ---- the layers that previews share (#962) ----

    /// <summary>A plan as text to compare, with its main streets and props.</summary>
    private static List<string> AllOf(OutskirtPlan p) =>
        [.. Told(p), .. p.MainStreets.SelectMany(s => s.Points).Select(at => $"{at}"), .. p.Parts.Select(o => $"{o.Name} {o.Position} {o.Rotation}")];

    private TownPlan TilesIn(World world, GridRect box, int seed) => TownGenerator.Plan(world, _library, Mixer, BiomeTable.Vanilla, box,
        new TownOptions(OrganicTown.TownshipIn(world, BiomeTable.Vanilla, Mixer, box)!, seed) { Organic = true });

    /// <summary>Plans outskirts on a full copy of the world, with no draft.</summary>
    private List<string> OnFullCopy(World world, TownPlan town, GridRect box)
    {
        var copy = world.Clone();
        var session = new EditSession("Test", copy);
        TownGenerator.Apply(copy, _library, town, session);
        return AllOf(OutskirtStage.Plan(copy, _library, Mixer, BiomeTable.Vanilla, town.Township, town.Seed, [.. town.Tiles.Select(t => t.Cells)], [box],
            town.Roads, session, TestContext.Current.CancellationToken, town.AddParts, town.BridgeAreas, town.Ramps)!);
    }

    /// <summary>A pool with one set of layers, held here so that no garbage collection frees it.</summary>
    private sealed class HeldLayers
    {
        private readonly ushort[] _height;
        private readonly byte[] _roads, _water;
        public GroundLayerPool Pool { get; } = new();

        public HeldLayers()
        {
            var layers = new GroundLayers(Size);
            (_height, _roads, _water) = (layers.Height().Data, layers.Roads().Data, layers.Water().Data);
            Pool.Return(layers);
        }

        /// <summary>Whether the pool has the set back, with nothing left on it.</summary>
        public void AssertBackAndEmpty()
        {
            var layers = Pool.Take(Size);
            Assert.Same(_height, layers.Height().Data);
            Assert.Same(_roads, layers.Roads().Data);
            Assert.Same(_water, layers.Water().Data);
            Assert.False(_height.AsSpan().ContainsAnyExcept((ushort)0), "Heights are left");
            Assert.False(_roads.AsSpan().ContainsAnyExcept((byte)0), "Roads are left");
            Assert.False(_water.AsSpan().ContainsAnyExcept((byte)0), "Water is left");
            Pool.Return(layers);
        }
    }

    [Fact]
    public void Previews_on_the_same_layers_plan_what_a_full_copy_of_the_world_gives()
    {
        var held = new HeldLayers();
        var dry = Hills();
        Run(dry, s => RoadOp.Draw(dry, new RoadPath([new(200, 2025), new(1200, 2025)], RoadType.Asphalt, 6), s, library: _library));
        var wet = dry.Clone();
        wet.Water = new Grid<byte>(Size, Size);
        for (int z = Box.Z0; z < Box.Z1; z++) wet.Water.Row(z)[(Box.X1 - 150)..Box.X1].Fill(120);
        var roadless = Hills();
        roadless.Roads = null;
        var beside = new GridRect(1900, 1700, 2950, 2750);

        var onWet = Preview(wet, Box, 4);
        Assert.NotEqual(onWet, Preview(dry, Box, 4));
        Preview(dry, Box, 1);
        Preview(roadless, Box, 4);
        Preview(dry, beside, 5);
        // One that fails after the tiles are in, and one that is stopped before the second town.
        var failing = new OutskirtDraft(wet, TilesIn(wet, Box, 4), Box) { Layers = held.Pool };
        Assert.ThrowsAny<Exception>(() => failing.Plan(_library, null!, BiomeTable.Vanilla, TestContext.Current.CancellationToken));
        held.AssertBackAndEmpty();
        Assert.Equal(onWet, Preview(wet, Box, 4));
        var (_, stages) = Stages(dry, organic: true);
        IReadOnlyList<PlannedTown> towns = [];
        Run(dry, s => towns = stages.ReplanTowns(s).Result.Towns);
        using var stop = new CancellationTokenSource();
        var draft = stages.DraftOutskirts(towns)!;
        draft.Layers = held.Pool;
        Assert.ThrowsAny<OperationCanceledException>(() => draft.Plan(new StopAtFirst(stop), stop.Token));
        held.AssertBackAndEmpty();
        Preview(dry, Box, 4);

        List<string> Preview(World world, GridRect box, int seed)
        {
            var town = TilesIn(world, box, seed);
            var plan = AllOf(new OutskirtDraft(world, town, box) { Layers = held.Pool }.Plan(_library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken)!);
            Assert.NotEmpty(plan);
            Assert.Equal(OnFullCopy(world, town, box), plan);
            held.AssertBackAndEmpty();
            return plan;
        }
    }

    private sealed class StopAtFirst(CancellationTokenSource stop) : IProgress<(PlannedTown Town, OutskirtPlan Outskirts)>
    {
        public void Report((PlannedTown Town, OutskirtPlan Outskirts) value) => stop.Cancel();
    }

    [Fact]
    public void The_map_plans_the_same_streets_again_on_the_same_layers()
    {
        var held = new HeldLayers();
        var world = Hills();
        var first = Shows(3);
        Assert.NotEqual(first, Shows(2));
        Assert.Equal(first, Shows(3));

        List<string> Shows(int seed)
        {
            var (_, stages) = Stages(world, organic: true, seed);
            IReadOnlyList<PlannedTown> towns = [];
            Run(world, s => towns = stages.ReplanTowns(s).Result.Towns);
            var shown = new Shown();
            var draft = stages.DraftOutskirts(towns)!;
            draft.Layers = held.Pool;
            draft.Plan(shown, TestContext.Current.CancellationToken);
            held.AssertBackAndEmpty();

            var copy = world.Clone();
            var session = new EditSession("Test", copy);
            foreach (var town in towns) TownGenerator.Apply(copy, _library, town.Plan, session);
            var whole = new List<string>();
            foreach (var town in towns.Where(TownsDraft.HasOutskirts))
            {
                var plan = OutskirtStage.Plan(copy, _library, Mixer, BiomeTable.Vanilla, town.Plan.Township, town.Site.Seed,
                    [.. town.Plan.Tiles.Select(t => t.Cells)], TownsDraft.LandOf(town.Site), [], session, TestContext.Current.CancellationToken)!;
                whole.AddRange(AllOf(plan));
                OutskirtBuilder.Apply(copy, _library, plan, session);
            }
            Assert.NotEmpty(whole);
            List<string> all = [.. shown.Towns.SelectMany(t => AllOf(t.Outskirts))];
            Assert.Equal(whole, all);
            return all;
        }
    }

    [Fact]
    public void A_set_of_layers_is_never_used_twice_at_once_and_only_for_its_own_map_size()
    {
        var pool = new GroundLayerPool();
        var ground = new GroundCopy(TestWorlds.Flat(512, 60, roads: true), [new(100, 100, 200, 200)], 10);
        var other = new GroundCopy(TestWorlds.Flat(1024, 60, roads: true), [new(100, 100, 200, 200)], 10);
        var first = ground.Open(pool, TestContext.Current.CancellationToken);
        var second = ground.Open(pool, TestContext.Current.CancellationToken);
        var (cells, more) = (first.World.Height.Data, second.World.Height.Data);
        Assert.NotSame(cells, more);
        second.Dispose();
        first.Dispose();
        // Again, so that a set can't get to two plans.
        second.Dispose();

        using (var next = ground.Open(pool, TestContext.Current.CancellationToken))
        {
            Assert.Same(cells, next.World.Height.Data);
            using var beside = ground.Open(pool, TestContext.Current.CancellationToken);
            Assert.NotSame(cells, beside.World.Height.Data);
        }
        using (var bigger = other.Open(pool, TestContext.Current.CancellationToken)) Assert.Equal(1024 * 1024, bigger.World.Height.Data.Length);
        GC.KeepAlive(more);
    }

    [Fact]
    public void Layers_that_could_not_be_cleared_are_not_used_again()
    {
        var pool = new GroundLayerPool();
        var ground = new GroundCopy(TestWorlds.Flat(512, 60, roads: true), [new(100, 100, 200, 200)], 10);
        var lease = ground.Open(pool, TestContext.Current.CancellationToken);
        var cells = lease.World.Height.Data;
        lease.Session.TouchState(this, () => null, _ => throw new InvalidOperationException());
        lease.Dispose();

        using var next = ground.Open(pool, TestContext.Current.CancellationToken);
        Assert.NotSame(cells, next.World.Height.Data);
    }

    [Fact]
    public void A_dry_copy_has_no_water_layer_and_gives_the_same_plan()
    {
        var world = Hills();
        world.Water = new Grid<byte>(Size, Size);
        world.Water[Box.X1 + 1000, Box.Z1 + 1000] = 100;
        var held = new HeldLayers();

        using (var dry = new GroundCopy(world, [Box], OutskirtDraft.Margin).Open(held.Pool, TestContext.Current.CancellationToken)) Assert.Null(dry.World.Water);
        using (var wet = new GroundCopy(world, [new(Box.X0, Box.Z0, Box.X1 + 1100, Box.Z1 + 1100)], 0).Open(held.Pool, TestContext.Current.CancellationToken))
            Assert.Equal(100, wet.World.Water![Box.X1 + 1000, Box.Z1 + 1000]);

        var town = TilesIn(world, Box, 4);
        var plan = new OutskirtDraft(world, town, Box) { Layers = held.Pool }.Plan(_library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken)!;
        Assert.NotEmpty(plan.Lots);
        Assert.Equal(OnFullCopy(world, town, Box), AllOf(plan));
        held.AssertBackAndEmpty();
    }

    [Fact]
    public void Generated_towns_and_highways_keep_off_a_drawn_town_until_it_is_deleted()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        var town = Drawn(world, Box);
        Run(world, s => DrawnTown.Build(world, _library, town, Box, settings, null, s));

        Run(world, s => stages.ReplanTowns(s));
        Assert.NotEmpty(settings.Sites);
        Assert.All(settings.Sites, s => Assert.False(Touching(s.Bounds, Box)));
        Run(world, s => stages.Towns(s));
        Run(world, s => stages.Highways(s));
        Assert.DoesNotContain(settings.PlacedRoads.SelectMany(r => Geometry.Resample([.. r.Points.Select(p => new Vector2(p[0], p[1]))], 5)),
            p => p.X > Box.X0 + 15 && p.X < Box.X1 - 15 && p.Y > Box.Z0 + 15 && p.Y < Box.Z1 - 15);

        Assert.Contains(stages.ReadRoadTowns(), t => t.Outskirts == Box);
        world.Prefabs.Clear();
        Assert.DoesNotContain(stages.ReadRoadTowns(), t => t.Outskirts == Box);

        static bool Touching(GridRect a, GridRect b) => a.X0 < b.X1 && b.X0 < a.X1 && a.Z0 < b.Z1 && b.Z0 < a.Z1;
    }

    [Fact]
    public void A_link_road_is_a_way_out_of_the_outskirts_too()
    {
        var world = Land();
        Run(world, s => RoadOp.Draw(world, new RoadPath([new(200, 2025), new(1200, 2025)], RoadType.Asphalt, 6), s, library: _library));
        var town = Drawn(world, Box);
        Assert.NotEmpty(town.Roads);
        var settings = new GeneratorSettings();
        var drawn = settings.DrawnOutskirts;
        Run(world, s => DrawnTown.Build(world, _library, town, Box, settings, null, s));

        var gates = Assert.Single(drawn).Gates;
        Assert.Equal(4, gates.Count);
        // Every one at the edge of the box, on a road.
        Assert.All(gates, g => Assert.True(Math.Min(Math.Min(g.EndX - Box.X0, Box.X1 - g.EndX), Math.Min(g.EndZ - Box.Z0, Box.Z1 - g.EndZ)) < 3));
        Assert.All(gates, g => Assert.True(RoadPaint.IsRoad(world.Roads![(int)g.EndX, (int)g.EndZ])));
    }

    private void Draw(World world, TownPlan town, GridRect box, GeneratorSettings settings) =>
        Run(world, s => DrawnTown.Build(world, _library, town, box, settings, null, s));

    private static List<string> Prefabs(World world) => [.. world.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}").Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_town_drawn_where_an_organic_one_was_taken_down_has_nothing_left_of_it(bool linked)
    {
        World Land()
        {
            var land = OrganicTownTests.Land();
            if (linked) Run(land, s => RoadOp.Draw(land, new RoadPath([new(600, 300), new(600, 3600)], RoadType.Asphalt, 6), s, library: _library));
            return land;
        }

        // The level ground of the first town's centre stays, as under any town. Nothing else does.
        var clean = Land();
        var tiles = Drawn(clean, Box);
        tiles.Roads.Clear();
        Run(clean, s => TownGenerator.Apply(clean, _library, tiles, s));
        clean.Prefabs.Clear();
        Draw(clean, Drawn(clean, Box, seed: 5), Box, new GeneratorSettings());

        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        var old = Drawn(world, Box);
        Assert.Equal(linked, old.Roads.Count > 0);
        Draw(world, old, Box, settings);
        MakeStageTown(settings);
        var first = Prefabs(world);
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        Run(world, s => stages.ReplanTowns(s));
        Assert.Empty(world.Prefabs);
        Draw(world, Drawn(world, Box, seed: 5), Box, settings);

        Assert.Equal(Prefabs(clean), Prefabs(world));
        Assert.Equal(clean.Roads!.Data, world.Roads.Data);
        Assert.Equal(clean.Height.Data, world.Height.Data);
        Assert.Single(settings.DrawnOutskirts);

        _undo.Undo();
        _undo.Undo();
        Assert.Equal(first, Prefabs(world));
        Assert.Equal(roads, world.Roads.Data);
        Assert.Equal(height, world.Height.Data);
        Assert.True(Assert.Single(settings.Sites).Built);
    }

    /// <summary>
    /// An organic town in <see cref="Box"/> on hills with a bridge built on the outer end of its north main street, all as the tools
    /// do it. <see cref="Streetless"/> has the ground and roads with the town's tiles, but not yet its streets.
    /// </summary>
    private sealed class TownUnderBridge
    {
        private readonly OrganicTownTests _test;
        public World World { get; } = Hills();
        public PrefabLibrary Library { get; }
        public List<PlacedBridge> Bridges { get; } = [];
        public GeneratorSettings Settings { get; } = new();
        public (ushort[] Height, byte[] Roads) Streetless { get; private set; }

        public TownUnderBridge(OrganicTownTests test, bool bridge = true)
        {
            _test = test;
            Library = PrefabLibrary.Of([.. test._library.All,
                new PrefabInfo(BridgeOp.Tile, test._dir, new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
                new PrefabInfo(BridgeOp.End, test._dir, new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null)]);
            var town = Build(Box, seed: 1);
            MakeStageTown(Settings);
            if (!bridge) return;
            var street = town.Outskirts!.MainStreets.MaxBy(s => s.Points[^1].Y)!;
            Assert.Equal(2, street.Points.Count);
            AddBridge((int)street.Points[^1].X);
        }

        /// <summary>North from a little past the first town's box, 4 m above the ground there. Its ramp runs down the street.</summary>
        private void AddBridge(int middle)
        {
            var line = new BridgeLine(true, middle, Box.Z1 + 10, 6);
            int y = (int)MathF.Round(World.HeightToMetres(World.Height[middle, line.Start])) + 4 - BridgeOp.Deck;
            _test.Run(World, s => BridgeTool.Add(World, BridgeKit.From(Library)!, Bridges, line, y, s, wrecks: false));
        }

        public TownPlan Plan(GridRect box, int seed, bool organic = true)
        {
            var bridges = new BridgeOwners(Bridges, null);
            var township = organic ? OrganicTown.TownshipIn(World, BiomeTable.Vanilla, Mixer, box)! : Mixer.Townships.First(t => t.Name == "oldwest");
            var town = TownGenerator.Plan(World, Library, Mixer, BiomeTable.Vanilla, box, new TownOptions(township, seed) { Organic = organic, ConnectRoads = false, Bridges = bridges });
            if (organic) town.Outskirts = new OutskirtDraft(World, town, box).Plan(Library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken);
            return town;
        }

        public TownPlan Build(GridRect box, int seed, bool organic = true)
        {
            var town = Plan(box, seed, organic);
            _test.Run(World, s =>
            {
                TownGenerator.Apply(World, Library, town, s, new BridgeOwners(Bridges, null));
                if (Settings.Sites.Count == 0) Streetless = ([.. World.Height.Data], [.. World.Roads!.Data]);
                OutskirtStage.BuildDrawn(World, Library, town, box, Settings.DrawnOutskirts, BuildCounter.None, s);
            });
            return town;
        }

        /// <summary>Takes the first town down under the bridge.</summary>
        public void TakeTownDown() => _test.Run(World, s =>
        {
            s.TouchList(Settings.Sites, t => t.Clone(), GridRect.Empty);
            Assert.Equal(1, TownSiteStage.TakeDown(World, Library, Settings.Sites, null, s, leaving: null, standing: Bridges));
        });

        public void DeleteBridge() => _test.Run(World, s => BridgeTool.Remove(World, Bridges, Bridges.Single(), s, Library));

        /// <summary>The cells of the painted road of the ramp on the main street.</summary>
        public List<int> RampRoad()
        {
            var ramp = RampCover.Of(World, Library, Bridges.Single(), []).First();
            return [.. Cells(ramp.Area).Where(i => ramp.PartAt(i % Size, i / Size) == RampPart.Road)];
        }

        public (ushort[] Height, byte[] Roads, List<string> Prefabs, List<byte[]> Records) Take() =>
            ([.. World.Height.Data], [.. World.Roads!.Data], Prefabs(World), [.. Bridges.SelectMany(b => b.Grounds)]);

        public static IEnumerable<int> Cells(GridRect r) =>
            from z in Enumerable.Range(r.Z0, r.Z1 - r.Z0) from x in Enumerable.Range(r.X0, r.X1 - r.X0) select x + z * Size;
    }

    /// <summary>What is built in this part of <see cref="Box"/> ends short of the bridge.</summary>
    private static readonly GridRect Smaller = new(1500, 1500, 2400, 2400);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_bridge_ramp_on_a_main_street_stays_whole_when_the_town_goes_and_another_is_drawn(bool organic)
    {
        var site = new TownUnderBridge(this);
        var (world, bridge) = (site.World, site.Bridges.Single());
        var road = site.RampRoad();
        var street = GroundRecord.RoadRuns(site.Settings.Sites.Single().Outskirts!.Ground).SelectMany(r => Enumerable.Range(r.X0 + r.Z * Size, r.Count)).ToHashSet();
        var ramp = GroundRecord.RoadRuns(bridge.Grounds[1]).SelectMany(r => Enumerable.Range(r.X0 + r.Z * Size, r.Count)).ToHashSet();
        // Most of the ramp's road looked the same as the street, so its record doesn't have the paint.
        Assert.True(road.Count(i => street.Contains(i) && !ramp.Contains(i)) > 1000);
        var before = site.Take();

        site.TakeTownDown();

        AssertRampStands(before, world, road);
        var town = site.Build(Smaller, seed: 5, organic);
        Assert.Equal(organic, town.Outskirts is { Lots.Count: > 0 });
        var after = site.Take();
        AssertRampStands(before, world, road);
        _undo.Undo();
        _undo.Undo();
        AssertSame(before, site.Take());
        Assert.Same(before.Records[1], site.Bridges.Single().Grounds[1]);
        _undo.Redo();
        _undo.Redo();
        AssertSame(after, site.Take());

        site.DeleteBridge();

        // As if there never was a bridge, and past the new town as before the streets of the old one.
        var other = new TownUnderBridge(this, bridge: false);
        other.TakeTownDown();
        other.Build(Smaller, seed: 5, organic);
        AssertSame(other.Take(), site.Take());
        var changed = OutskirtStage.Reach(Smaller);
        foreach (int i in TownUnderBridge.Cells(new(1300, 1300, 2750, 2750)).Where(i => !changed.Contains(i % Size, i / Size)))
            if ((site.Streetless.Height[i], site.Streetless.Roads[i]) != (world.Height.Data[i], world.Roads!.Data[i])) Assert.Fail($"The old street is still at {i % Size}, {i / Size}");
    }

    [Fact]
    public void A_poi_beside_the_ramp_keeps_its_level_ground_when_the_town_goes()
    {
        var site = new TownUnderBridge(this);
        var world = site.World;
        var road = site.RampRoad();
        var info = site.Library.Find("house_00")!;
        int x0 = site.Bridges.Single().Line + 7 + 14, z0 = 2500;
        PrefabInstance poi = null!;
        Run(world, s =>
        {
            var area = new GridRect(x0, z0, x0 + info.Size.X, z0 + info.Size.Z);
            int ground = PrefabPlacer.MedianGround(world, area) + 2;
            poi = PrefabPlacer.Place(world, info, new PrefabSpot(world.GridToWorld(x0), PrefabPlacer.PrefabY(info, ground), world.GridToWorld(z0), 0), true, s, library: site.Library);
        });
        var kept = PrefabPlacer.Footprint(world, poi, site.Library);
        ushort level = world.Height[kept.X0, kept.Z0];
        Assert.DoesNotContain(TownUnderBridge.Cells(kept), i => world.Height.Data[i] != level);
        var before = site.Take();

        site.TakeTownDown();

        Assert.Contains(poi, world.Prefabs);
        Assert.DoesNotContain(TownUnderBridge.Cells(kept), i => world.Height.Data[i] != level);
        AssertRampStands(before, world, road);
        site.DeleteBridge();
        Assert.DoesNotContain(TownUnderBridge.Cells(kept), i => world.Height.Data[i] != level);
        Assert.DoesNotContain(road, i => RoadPaint.IsRoad(world.Roads!.Data[i]));
    }

    private static void AssertRampStands((ushort[] Height, byte[] Roads, List<string> Prefabs, List<byte[]> Records) before, World world, List<int> road)
    {
        int heights = road.Count(i => world.Height.Data[i] != before.Height[i]), paint = road.Count(i => world.Roads!.Data[i] != before.Roads[i]);
        Assert.True(heights + paint == 0, $"{heights} heights and {paint} road cells of the ramp changed");
    }

    private static void AssertSame((ushort[] Height, byte[] Roads, List<string> Prefabs, List<byte[]> Records) expected,
        (ushort[] Height, byte[] Roads, List<string> Prefabs, List<byte[]> Records) actual)
    {
        int heights = expected.Height.Zip(actual.Height).Count(c => c.First != c.Second), roads = expected.Roads.Zip(actual.Roads).Count(c => c.First != c.Second);
        int first = Enumerable.Range(0, Size * Size).FirstOrDefault(i => expected.Height[i] != actual.Height[i] || expected.Roads[i] != actual.Roads[i]);
        Assert.True(heights + roads == 0, $"{heights} heights and {roads} road cells differ, the first at {first % Size}, {first / Size}");
        Assert.Equal(expected.Prefabs, actual.Prefabs);
        Assert.Equal(expected.Records, actual.Records);
    }

    [Fact]
    public void An_organic_town_beside_another_leaves_that_one_and_its_land_alone()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        var drawn = settings.DrawnOutskirts;
        Draw(world, Drawn(world, Box), Box, settings);
        int before = world.Prefabs.Count;
        var beside = new GridRect(Box.X1 - 150, Box.Z0, Box.X1 + 900, Box.Z1);
        var town = Drawn(world, beside, seed: 5);
        Draw(world, town, beside, settings);

        Assert.Equal([Box, beside], drawn.Select(o => o.Area));
        Assert.True(world.Prefabs.Count > before);
        Run(world, s => stages.ReplanTowns(s));
        Run(world, s => stages.Towns(s));
        Run(world, s => stages.Highways(s));
        Assert.NotEmpty(settings.PlacedRoads);
        foreach (var p in settings.PlacedRoads.SelectMany(r => Geometry.Resample([.. r.Points.Select(p => new Vector2(p[0], p[1]))], 5)))
            Assert.False(p.X > Box.X0 + 15 && p.X < Box.X1 - 15 && p.Y > Box.Z0 + 15 && p.Y < Box.Z1 - 15, $"A highway runs through the first town at {p}");
    }

    [Fact]
    public void Another_town_on_the_land_of_a_deleted_one_is_not_that_town()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        Draw(world, Drawn(world, Box), Box, settings);
        Assert.Contains(stages.AllSites(), t => t.Built && t.Outskirts?.Area == Box);

        world.Prefabs.Clear();
        world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_residential_t", Position = new Int3(world.GridToWorld(Box.X0 + 40), 48, world.GridToWorld(Box.Z0 + 40)) });

        Assert.DoesNotContain(stages.AllSites(), t => t.Outskirts is not null);
    }

    [Fact]
    public void New_terrain_forgets_a_drawn_town()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        Draw(world, Drawn(world, Box), Box, settings);

        Run(world, s => stages.Terrain(s));

        Assert.Empty(settings.DrawnOutskirts);
        _undo.Undo();
        Assert.Single(settings.DrawnOutskirts);
    }

    [Fact]
    public void Repainting_biomes_keeps_the_biome_of_a_drawn_towns_outskirts()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: false);
        Draw(world, Drawn(world, Box), Box, settings);
        settings.BiomeMode = TerrainBiomeMode.OneBiome;
        settings.OneBiomeColor = BiomeLayout.SnowColor;

        Run(world, s => stages.RepaintBiomes(s));

        uint At(int x, int z) => world.Biomes!.Palette[world.Biomes.Indices[x / 8, z / 8]];
        Assert.Equal(BiomeLayout.SnowColor, At(5000, 5000));
        Assert.All(settings.DrawnOutskirts[0].Prefabs, p => Assert.Equal(BiomeLayout.DesertColor, At(world.WorldToGrid(p.X), world.WorldToGrid(p.Z))));
    }

    [Fact]
    public void The_outskirts_of_a_generated_town_go_with_the_next_plan_also_when_its_tiles_were_deleted_by_hand()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: true);
        Run(world, s => stages.ReplanTowns(s));
        Run(world, s => stages.Towns(s));
        var outskirts = settings.Sites.Where(t => t.Organic).SelectMany(t => t.Outskirts!.Prefabs).ToList();
        Assert.NotEmpty(outskirts);
        world.Prefabs.RemoveAll(p => !outskirts.Any(o => o.Matches(p)));
        TownSiteStage.MarkBuilt(world, _library, settings.Sites);

        Run(world, s => stages.ReplanTowns(s));

        Assert.Empty(world.Prefabs);
        Assert.DoesNotContain(world.Roads!.Data, RoadPaint.IsRoad);
    }

    [Fact]
    public void Taking_outskirts_down_puts_back_all_the_ground_they_changed()
    {
        var world = Land();
        // Records hold blocks of 64 m: here the banks end just past the edge of one.
        var box = new GridRect(1515, 1515, 2565, 2565);
        // Steep ground from the edge of the land on, where the banks of the main streets reach furthest.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                world.Height[x, z] = World.MetresToHeight(60 + Math.Min(120, 10 * Geometry.Distance(box, new Vector2(x, z))));
        var town = Drawn(world, box);
        Run(world, s => TownGenerator.Apply(world, _library, town, s));
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();

        OutskirtStage.Result? built = null;
        Run(world, s => built = OutskirtStage.Build(world, _library, Mixer, BiomeTable.Vanilla, town.Township, 4, [.. town.Tiles.Select(t => t.Cells)], [box], [], s));
        Assert.NotEmpty(built!.Plan.MainStreets);
        Assert.NotEqual(height, world.Height.Data);
        Run(world, s => OutskirtStage.TakeDown(world, built.Built, s,
            new GroundTakeDown(world, _library, s, PlacedGroupSites.Read(world), standing: null, kept: null)));

        Assert.Equal(roads, world.Roads.Data);
        Assert.Equal(height, world.Height.Data);
    }

    [Fact]
    public void Between_steep_hills_no_street_of_the_town_ends_at_nothing()
    {
        foreach (int seed in new[] { 1, 2, 3, 4, 5, 6 })
        {
            var world = Land();
            // Slopes that no street climbs begin just outside the core.
            var core = new GridRect(1800, 1800, 2250, 2250);
            for (int z = 1500; z < 2550; z++)
                for (int x = 1500; x < 2550; x++)
                {
                    float away = Geometry.Distance(core, new Vector2(x, z));
                    if (away > 24) world.Height[x, z] = World.MetresToHeight(60 + Math.Min(120, 1.5f * (away - 24)));
                }
            var town = Drawn(world, Box, seed);
            Assert.NotEmpty(town.Tiles);
            var settings = new GeneratorSettings();
            Run(world, s => DrawnTown.Build(world, _library, town, Box, settings, null, s));

            var built = Assert.Single(HighwayStage.ReadTowns(world, _library, Mixer, []));
            foreach (var exit in from t in built.Tiles where !t.Gateway from d in Enumerable.Range(0, 4) where (t.Exits & 1 << d) != 0 select new HighwayStage.Exit(t, d))
            {
                var outside = exit.Point + HighwayStage.Outward(exit.Dir) * 6;
                bool tile = built.Tiles.Any(t => t.Rect.Contains((int)outside.X, (int)outside.Y));
                Assert.True(tile || RoadPaint.IsRoad(world.Roads![(int)outside.X, (int)outside.Y]), $"Seed {seed}: a street ends at {exit.Point}");
            }
        }
    }

    [Fact]
    public void A_main_street_bends_round_a_hill_straight_ahead()
    {
        var world = Land();
        var box = new GridRect(1500, 1500, 2850, 2850);
        var town = Drawn(world, box);
        // In front of the north gateway, wider than its street and short of the edge of the box.
        var gateway = town.Tiles.Where(t => t.IsGateway).MaxBy(t => t.Z0)!;
        int middle = gateway.X0 + 75, near = gateway.Z0 + 260;
        for (int z = near; z < near + 100; z++)
            for (int x = middle - 100; x < middle + 100; x++)
            {
                float up = Math.Min(Math.Min(x - middle + 100, middle + 100 - x), Math.Min(z - near, near + 100 - z)) / 30f;
                world.Height[x, z] = World.MetresToHeight(60 + 40 * Math.Clamp(up, 0, 1));
            }
        var outskirts = new OutskirtDraft(world, town, box).Plan(_library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken)!;

        Assert.Equal(town.Tiles.Count(t => t.IsGateway), outskirts.MainStreets.Count);
        Assert.Contains(outskirts.MainStreets, s => s.Points.Count > 2);
        Assert.All(outskirts.MainStreets.SelectMany(s => Geometry.Resample(s.Points, 5)), p => Assert.True(world.Height[(int)p.X, (int)p.Y] < World.MetresToHeight(75)));
    }

    [Fact]
    public void Taking_a_town_down_takes_the_driveways_just_past_its_edge()
    {
        var world = Land();
        var library = PrefabLibrary.Of([.. _library.All, new PrefabInfo("part_driveway_01", _dir, new Int3(12, 1, 1), 0, 0, 0, ["part"], null)]);
        PrefabInstance At(string name, int x, int z) => new() { Name = name, Position = new Int3(world.GridToWorld(x), 48, world.GridToWorld(z)) };
        world.Prefabs.AddRange([At("rwg_tile_residential_straight", 1500, 1500), At("part_driveway_01", 1560, 1650), At("part_driveway_01", 1560, 1670)]);
        var site = new TownSite { Township = "town", Cells = [[10, 10]], Built = true };

        Run(world, s => TownSiteStage.TakeDown(world, library, [site], null, s));

        Assert.Equal(world.GridToWorld(1670), Assert.Single(world.Prefabs).Position.Z);
    }

    /// <summary>Hills, so that the streets and lots of outskirts change the ground.</summary>
    private static World Hills()
    {
        var world = Land();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++) world.Height[x, z] = World.MetresToHeight(60 + 9 * MathF.Sin(x / 170f) + 7 * MathF.Cos(z / 130f));
        return world;
    }

    /// <summary>Places a street tile on a cell as the Place tool does, and a house on it that is not in a lot.</summary>
    private (PrefabInstance Tile, PrefabInstance House, ushort Level) PlaceTile(World world, (int Cx, int Cz) cell)
    {
        var info = _library.Find("rwg_tile_residential_straight")!;
        var house = _library.Find("house_00")!;
        var area = new GridRect(cell.Cx, cell.Cz, cell.Cx + 1, cell.Cz + 1).Scale(TownSiteStage.Cell);
        int ground = PrefabPlacer.MedianGround(world, area);
        PrefabInstance tile = null!, loose = null!;
        Run(world, s =>
        {
            tile = PrefabPlacer.Place(world, info, new PrefabSpot(world.GridToWorld(area.X0), PrefabPlacer.PrefabY(info, ground), world.GridToWorld(area.Z0), 0), true, s, library: _library);
            loose = PrefabPlacer.Place(world, house, new PrefabSpot(world.GridToWorld(area.X0 + 60), PrefabPlacer.PrefabY(house, ground), world.GridToWorld(area.Z0 + 20), 0), false, s, library: _library);
        });
        Assert.Equal(area, PrefabPlacer.Footprint(world, tile, _library));
        return (tile, loose, World.MetresToHeight(ground));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    public void Planning_again_keeps_a_street_tile_placed_by_hand_in_the_outskirts(int seed, bool raised)
    {
        var world = Hills();
        var (settings, stages) = Stages(world, organic: true, seed);
        Run(world, s => stages.ReplanTowns(s));
        var bare = (ushort[])world.Height.Data.Clone();
        Run(world, s => stages.Towns(s));
        var built = world.Prefabs.Select(p => PrefabPlacer.Footprint(world, p, _library)).ToList();
        // Of the free land, the cell whose ground the outskirts changed most: there the record has most to put back.
        int Changed((int Cx, int Cz) c)
        {
            int count = 0;
            for (int z = c.Cz * TownSiteStage.Cell; z < (c.Cz + 1) * TownSiteStage.Cell; z++)
                for (int x = c.Cx * TownSiteStage.Cell; x < (c.Cx + 1) * TownSiteStage.Cell; x++)
                    if (world.Height[x, z] != bare[x + z * Size]) count++;
            return count;
        }
        var cell = settings.Sites.Where(s => s.Organic).SelectMany(s => s.Land!).Select(c => (Cx: c[0], Cz: c[1]))
            .Where(c => new GridRect(c.Cx, c.Cz, c.Cx + 1, c.Cz + 1).Scale(TownSiteStage.Cell) is var r
                && !built.Any(f => f.X0 < r.X1 && f.X1 > r.X0 && f.Z0 < r.Z1 && f.Z1 > r.Z0))
            .MaxBy(Changed);
        Assert.True(Changed(cell) > 1000, $"{Changed(cell)} cells changed");
        var (tile, house, level) = PlaceTile(world, cell);
        // Page Up leaves the ground as it is.
        if (raised) Run(world, s => PrefabPlacer.Move(world, _library, tile, new PrefabSpot(tile.Position.X, tile.Position.Y + 1, tile.Position.Z, tile.Rotation), false, s));
        var before = Prefabs(world);
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();

        Run(world, s => stages.ReplanTowns(s));

        Assert.Equal(new[] { tile, house }.Select(Told).Order(), world.Prefabs.Select(Told).Order());
        // A street keeps its paint only where the ground was changed after it, here by the tile.
        for (int i = 0; i < world.Roads.Data.Length; i++)
            if (RoadPaint.IsRoad(world.Roads.Data[i])) Assert.Equal(cell, (i % Size / TownSiteStage.Cell, i / Size / TownSiteStage.Cell));
        for (int z = cell.Cz * TownSiteStage.Cell; z < (cell.Cz + 1) * TownSiteStage.Cell; z++)
            for (int x = cell.Cx * TownSiteStage.Cell; x < (cell.Cx + 1) * TownSiteStage.Cell; x++)
                Assert.Equal(level, world.Height[x, z]);
        Assert.DoesNotContain(settings.Sites.SelectMany(s => s.AllCells), c => c == cell);
        AssertNoStep(world, new GridRect(cell.Cx, cell.Cz, cell.Cx + 1, cell.Cz + 1).Scale(TownSiteStage.Cell), built.Where(f => f.X1 - f.X0 == TownSiteStage.Cell));

        _undo.Undo();
        Assert.Equal(before, Prefabs(world));
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);
        Assert.Contains(settings.Sites, s => s.Built && s.Outskirts is not null);

        static string Told(PrefabInstance p) => $"{p.Name} {p.Position} {p.Rotation}";
    }

    /// <summary>The level ground of a town's own tiles in <paramref name="except"/> stays too, at its own height, and other blends ease in over 6 m beside it.</summary>
    private static void AssertNoStep(World world, GridRect kept, IEnumerable<GridRect>? except = null)
    {
        var steepest = KeptGroundTests.SteepestAt(world, new(kept.X0 - 60, kept.Z0 - 60, kept.X1 + 60, kept.Z1 + 60), except);
        Assert.True(steepest.Step < KeptGroundTests.NoStep, $"A step of {steepest} m beside {kept}");
    }

    /// <summary>
    /// Turns or moves a POI of the outskirts, or puts another in its place, then runs <paramref name="takeDown"/>. The ground must
    /// be level under the POI, and past its slope as without it.
    /// </summary>
    private void EditAndTakeDown(World world, IReadOnlyList<PlacedPrefab> outskirts, ushort[] bare, string edit, Func<GridRect, bool> usable, Action takeDown)
    {
        // The POI on the ground that comes back furthest from level.
        var poi = PlacedPrefab.FindMatches(world.Prefabs, outskirts).Select(m => m.Prefab).Where(p => usable(PrefabPlacer.Footprint(world, p, _library)))
            .MaxBy(p => Most(PrefabPlacer.Footprint(world, p, _library)))!;
        Assert.True(Most(PrefabPlacer.Footprint(world, poi, _library)) > World.MetresToHeight(1.5f));
        Run(world, s =>
        {
            if (edit == "replace") poi = PrefabPlacer.Replace(world, _library, poi, _library.Find("fenced_01")!, true, s).Prefab;
            else PrefabPlacer.Move(world, _library, poi, new PrefabSpot(poi.Position.X + (edit == "move" ? 9 : 0), poi.Position.Y, poi.Position.Z,
                edit.StartsWith("turn") ? poi.Rotation + 1 & 3 : poi.Rotation), true, s);
            // Page Up leaves the ground as it is.
            if (edit.EndsWith("raise")) PrefabPlacer.Move(world, _library, poi, new PrefabSpot(poi.Position.X, poi.Position.Y + 1, poi.Position.Z, poi.Rotation), false, s);
        });
        var kept = PrefabPlacer.Footprint(world, poi, _library);
        ushort level = world.Height[kept.X0, kept.Z0];
        var height = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        var before = Prefabs(world);

        // What the take-down gives without the POI.
        Run(world, s => PrefabPlacer.Delete(world, _library, poi, s));
        takeDown();
        var without = (ushort[])world.Height.Data.Clone();
        var paint = (byte[])world.Roads.Data.Clone();
        _undo.Undo();
        _undo.Undo();
        Assert.Equal(before, Prefabs(world));

        takeDown();

        Assert.Contains($"{poi.Name} {poi.Position} {poi.Rotation}", Prefabs(world));
        Assert.Equal(paint, world.Roads.Data);
        AssertNoStep(world, kept);
        var slope = new GridRect(kept.X0 - 50, kept.Z0 - 50, kept.X1 + 50, kept.Z1 + 50);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
                if (kept.Contains(x, z)) Assert.Equal(level, world.Height[x, z]);
                else if (!slope.Contains(x, z) && without[x + z * Size] != world.Height[x, z]) Assert.Fail($"The ground differs at {x}, {z}");
        _undo.Undo();
        Assert.Equal(before, Prefabs(world));
        Assert.Equal(height, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);

        int Most(GridRect r) => (from z in Enumerable.Range(r.Z0, r.Z1 - r.Z0) from x in Enumerable.Range(r.X0, r.X1 - r.X0)
            select Math.Abs(world.Height[x, z] - bare[x + z * Size])).Max();
    }

    /// <summary>A POI beside a planned town keeps its ground, also one of the outskirts that was replaced and stays (#1082).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Built_towns_leave_the_ground_of_the_pois_beside_them(bool replaced)
    {
        var world = Hills();
        var (settings, stages) = Stages(world, organic: replaced);
        Run(world, s => stages.ReplanTowns(s));
        var info = _library.Find("fenced_01")!;
        var pois = new List<PrefabInstance>();
        if (replaced)
        {
            Run(world, s => stages.Towns(s));
            var tiles = world.Prefabs.Where(p => _library.Find(p.Name)!.IsStreetTile).Select(p => PrefabPlacer.Footprint(world, p, _library)).ToList();
            foreach (var old in PlacedPrefab.FindMatches(world.Prefabs, settings.Sites.SelectMany(t => t.Outskirts?.Prefabs ?? [])).Select(m => m.Prefab)
                .Where(p => !_library.Find(p.Name)!.IsPart && tiles.Any(t => Beside(t, PrefabPlacer.Footprint(world, p, _library)))).ToList())
                Run(world, s => pois.Add(PrefabPlacer.Replace(world, _library, old, info, true, s).Prefab));
            // The sites stay, so the towns are built again where they were.
            Run(world, s =>
            {
                s.TouchList(settings.Sites, t => t.Clone(), GridRect.Empty);
                TownSiteStage.TakeDown(world, _library, settings.Sites, null, s);
            });
        }
        else
            foreach (var c in settings.Sites.SelectMany(t => t.Core.Select(c => (c.Cx + 1, c.Cz)).Except(t.Core).Take(1)).ToList())
            {
                var area = new GridRect(c.Item1 * 150 + 30, c.Cz * 150 + 60, c.Item1 * 150 + 55, c.Cz * 150 + 85);
                int ground = PrefabPlacer.MedianGround(world, area) - 6;
                Run(world, s => pois.Add(PrefabPlacer.Place(world, info, new PrefabSpot(world.GridToWorld(area.X0), PrefabPlacer.PrefabY(info, ground), world.GridToWorld(area.Z0), 0), true, s, library: _library)));
            }
        var before = (ushort[])world.Height.Data.Clone();

        List<PlannedTown> towns = [];
        Run(world, s => towns = stages.Towns(s).Result.Towns);

        var levels = towns.SelectMany(t => t.Plan.Tiles.Select(c => (c.Cells, t.Plan.Ground))).ToList();
        int near = 0;
        foreach (var poi in pois)
        {
            Assert.Contains(poi, world.Prefabs);
            var cells = PrefabPlacer.Footprint(world, poi, _library);
            if (levels.Any(t => Beside(t.Cells, cells))) near++;
            int changed = 0, most = 0;
            foreach (int i in TownUnderBridge.Cells(cells))
                if (before[i] != world.Height.Data[i]) (changed, most) = (changed + 1, Math.Max(most, Math.Abs(before[i] - world.Height.Data[i])));
            Assert.True(changed == 0, $"{changed} cells under {cells} changed, up to {World.HeightToMetres((ushort)most)} m");
        }
        Assert.True(near >= 3, $"{near} of {pois.Count} POIs are beside a town");
        foreach (var (tile, ground) in levels)
            Assert.DoesNotContain(TownUnderBridge.Cells(tile), i => world.Height.Data[i] != World.MetresToHeight(ground));
        _undo.Undo();
        Assert.Equal(before, world.Height.Data);

        static bool Beside(GridRect tile, GridRect poi) => tile.X0 - 60 < poi.X1 && tile.X1 + 60 > poi.X0 && tile.Z0 - 60 < poi.Z1 && tile.Z1 + 60 > poi.Z0;
    }

    [Theory]
    [InlineData("turn")]
    [InlineData("move")]
    [InlineData("replace")]
    [InlineData("turn, raise")]
    public void Planning_again_keeps_the_level_ground_of_an_edited_poi(string edit)
    {
        var world = Hills();
        var (settings, stages) = Stages(world, organic: true);
        Run(world, s => stages.ReplanTowns(s));
        var bare = (ushort[])world.Height.Data.Clone();
        Run(world, s => stages.Towns(s));

        EditAndTakeDown(world, [.. settings.Sites.SelectMany(s => s.Outskirts?.Prefabs ?? [])], bare, edit, _ => true,
            () => Run(world, s => stages.ReplanTowns(s)));
    }

    /// <summary>The heights after the built towns are taken down, with nothing done for the prefabs that stay.</summary>
    private ushort[] TakenDownBare(World world, GeneratorSettings settings)
    {
        var towns = settings.Sites.Where(s => s.Built).ToList();
        Run(world, s =>
        {
            s.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty);
            var gone = TownSiteStage.PrefabsOf(world, _library, towns);
            world.Prefabs.RemoveAll(gone.Contains);
            foreach (var town in towns.Where(t => t.Outskirts is not null))
                GroundRecord.Restore(world, town.Outskirts!.Ground, s, tiles: new StreetTileLevels(world, _library));
        });
        var heights = (ushort[])world.Height.Data.Clone();
        _undo.Undo();
        return heights;
    }

    [Theory]
    [InlineData(4284, 1163, 9, 0)]
    [InlineData(4244, 1575, 0, 1)]
    public void Planning_again_leaves_a_road_drawn_from_an_edited_poi_as_it_was(int atX, int atZ, int move, int turn)
    {
        var world = Hills();
        var (settings, stages) = Stages(world, organic: true, 3);
        Run(world, s => stages.ReplanTowns(s));
        Run(world, s => stages.Towns(s));
        var poi = world.Prefabs.Single(p => _library.Find(p.Name) is { IsStreetTile: false } && PrefabPlacer.Footprint(world, p, _library) is var r && r.X0 == atX && r.Z0 == atZ);
        Run(world, s => PrefabPlacer.Move(world, _library, poi, new PrefabSpot(poi.Position.X + move, poi.Position.Y, poi.Position.Z, poi.Rotation + turn & 3), true, s));
        var kept = PrefabPlacer.Footprint(world, poi, _library);
        var from = new Vector2(kept.X1 + 4, (kept.Z0 + kept.Z1) / 2);
        var paint = (byte[])world.Roads!.Data.Clone();
        Run(world, s => RoadOp.Draw(world, new RoadPath([from, from + new Vector2(60, 20), from + new Vector2(130, 70)], RoadType.Gravel, 4), s, library: _library));
        var road = Enumerable.Range(0, Size * Size).Where(i => RoadPaint.IsRoad(world.Roads.Data[i]) && !RoadPaint.IsRoad(paint[i])).ToHashSet();
        var built = (ushort[])world.Height.Data.Clone();
        var bare = TakenDownBare(world, settings);

        Run(world, s => stages.ReplanTowns(s));

        Assert.NotEmpty(road);
        // What the records leave of the road stays, and it gets no steeper.
        Assert.All(road, i => Assert.True(bare[i] != built[i] || world.Height.Data[i] == built[i], $"The road moved at {i % Size}, {i / Size}"));
        float before = StepOn(bare), after = StepOn(world.Height.Data);
        Assert.True(after < before + 0.05f, $"A step of {after} m on the road, {before} m without the POI");

        float StepOn(ushort[] heights) => World.HeightToMetres((ushort)road.SelectMany(i => new[] { i + 1, i + Size }.Where(road.Contains).Select(j => Math.Abs(heights[i] - heights[j]))).Max());
    }

    [Theory]
    [InlineData(1, 3080, 750)]
    [InlineData(3, 2320, 3000)]
    [InlineData(3, 3530, 1875)]
    public void Planning_again_leaves_the_ground_of_a_town_drawn_beside_an_organic_one_alone(int seed, int x, int z)
    {
        var world = Hills();
        var (settings, stages) = Stages(world, organic: true, seed);
        Run(world, s => stages.ReplanTowns(s));
        Run(world, s => stages.Towns(s));
        var beside = TownGenerator.Plan(world, _library, Mixer, BiomeTable.Vanilla, new(x, z, x + 600, z + 600),
            new TownOptions(Mixer.Townships.First(t => t.Name == "oldwest"), seed));
        // More than two tiles are levelled with a blend of 110 m.
        Assert.True(beside.Tiles.Count > 2);
        Run(world, s => TownGenerator.Apply(world, _library, beside, s));
        var bare = TakenDownBare(world, settings);

        Run(world, s => stages.ReplanTowns(s));

        Assert.True(bare.AsSpan().SequenceEqual(world.Height.Data), "The ground of the town changed");
    }

    [Theory]
    [InlineData("turn")]
    [InlineData("move")]
    [InlineData("replace")]
    public void Planning_again_keeps_the_level_ground_of_an_edited_poi_by_a_main_street(string edit)
    {
        var world = Hills();
        var bare = (ushort[])world.Height.Data.Clone();
        var (settings, stages) = Stages(world, organic: false);
        var town = Drawn(world, Box);
        Draw(world, town, Box, settings);
        MakeStageTown(settings);
        // Clear of the town's tiles and their blend of 110 m.
        var tiles = town.Tiles.Select(t => t.Cells).ToList();

        EditAndTakeDown(world, settings.Sites[0].Outskirts!.Prefabs, bare, edit,
            r => tiles.All(t => r.X0 - t.X1 > 130 || t.X0 - r.X1 > 130 || r.Z0 - t.Z1 > 130 || t.Z0 - r.Z1 > 130),
            () => Run(world, s => stages.ReplanTowns(s)));
    }

    [Theory]
    [InlineData(1650)]
    [InlineData(1690)]
    public void Taking_a_town_down_leaves_the_parts_of_a_kept_tile_beside_it(int tileAt)
    {
        var world = Land();
        var library = PrefabLibrary.Of([.. _library.All, new PrefabInfo("part_driveway_01", _dir, new Int3(12, 1, 1), 0, 0, 0, ["part"], null)]);
        PrefabInstance At(string name, int x, int z) => new() { Name = name, Position = new Int3(world.GridToWorld(x), 48, world.GridToWorld(z)) };
        // The kept tile stands right at the town's edge, or 40 m from it with a driveway of the town between them.
        PrefabInstance[] kept = [At("rwg_tile_residential_straight", 1500, tileAt), At("part_driveway_01", 1560, tileAt), At("part_driveway_01", 1560, tileAt + 60)];
        world.Prefabs.AddRange([At("rwg_tile_residential_straight", 1500, 1500), At("part_driveway_01", 1560, 1600), At("part_driveway_01", 1560, 1649), .. kept]);
        if (tileAt > 1650) world.Prefabs.Add(At("part_driveway_01", 1560, 1650));
        var site = new TownSite { Township = "town", Cells = [[10, 10]], Land = [[10, 11], [10, 12]], Built = true };

        Run(world, s => TownSiteStage.TakeDown(world, library, [site], null, s));

        Assert.Equal(kept, world.Prefabs);
    }

    // ---- what blocks the Town tool (#1036) ----

    private const string TownInTheWay = "another town is in the way", RoadInTheWay = "an asphalt road is in the way";

    private static GridRect CellAt(int x, int z) => new(x, z, x + 150, z + 150);

    [Fact]
    public void All_the_land_of_a_drawn_town_blocks_another_town_while_it_stands()
    {
        var world = Land();
        var settings = new GeneratorSettings();
        Draw(world, Drawn(world, Box), Box, settings);
        string? InTheWay(GridRect selection) => TownObstacles.Find(world, _library, settings, selection);
        // Land with no street or tile on it, so that only the town's record can tell.
        var bare = new GridRect(Box.X0, Box.Z0, Box.X0 + 5, Box.Z0 + 5);
        Assert.True(world.Roads!.Data.AsSpan().Contains((byte)RoadType.Asphalt));
        Assert.DoesNotContain(TownUnderBridge.Cells(bare), i => world.Roads.Data[i] == (byte)RoadType.Asphalt);

        Assert.Equal(TownInTheWay, InTheWay(Box));
        Assert.Equal(TownInTheWay, InTheWay(new(Box.X0 - 145, Box.Z0 - 145, Box.X0 + 5, Box.Z0 + 5)));
        Assert.Null(InTheWay(CellAt(Box.X0 - 150, Box.Z0 - 150)));

        // Its streets are still there without the tiles, and then its land is free.
        world.Prefabs.RemoveAll(p => _library.Find(p.Name)!.IsStreetTile);
        Assert.Equal(RoadInTheWay, InTheWay(Box));
        Assert.Null(InTheWay(bare));
        Array.Clear(world.Roads.Data);
        Assert.Null(InTheWay(Box));
    }

    [Fact]
    public void The_land_of_a_generated_town_blocks_another_town_until_all_of_it_is_deleted()
    {
        var world = Land();
        var (settings, stages) = Stages(world, organic: true);
        Run(world, s => stages.ReplanTowns(s));
        var site = settings.Sites.First(s => s.Organic);
        var land = site.Land!.Select(c => CellAt(c[0] * 150, c[1] * 150)).ToList();
        string? InTheWay(GridRect selection) => TownObstacles.Find(world, _library, settings, selection);
        // A plan isn't in the way.
        Assert.All(land, c => Assert.Null(InTheWay(c)));

        Run(world, s => stages.Towns(s));
        Assert.All(land, c => Assert.Equal(TownInTheWay, InTheWay(c)));

        // As when it is deleted by hand: the site still says that it is built.
        var streets = (byte[])world.Roads!.Data.Clone();
        Array.Clear(world.Roads.Data);
        world.Prefabs.RemoveAll(p => _library.Find(p.Name)!.IsStreetTile);
        Assert.All(land, c => Assert.Equal(TownInTheWay, InTheWay(c)));
        world.Prefabs.RemoveAll(p => !_library.Find(p.Name)!.IsPart);
        Assert.True(site.Built);
        Assert.All(land, c => Assert.Null(InTheWay(c)));
        // A newer town on its cells isn't that town.
        var (cx, cz) = site.Core.First();
        var tile = CellAt(cx * 150, cz * 150);
        world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_mod_cap", Position = new Int3(world.GridToWorld(tile.X0), 28, world.GridToWorld(tile.Z0)) });
        Assert.Equal(TownInTheWay, InTheWay(tile));
        Assert.All(land.Where(c => c != tile), c => Assert.Null(InTheWay(c)));
        world.Prefabs.Clear();
        streets.CopyTo(world.Roads.Data, 0);
        Assert.Contains(land, c => InTheWay(c) == RoadInTheWay);
    }

    [Fact]
    public void The_tiles_and_streets_of_an_organic_town_in_an_opened_world_block_another_town()
    {
        var world = Land();
        var town = Drawn(world, Box);
        Draw(world, town, Box, new GeneratorSettings());
        string? InTheWay(GridRect selection) => TownObstacles.Find(world, _library, new GeneratorSettings(), selection);

        Assert.Equal(TownInTheWay, InTheWay(town.Tiles[0].Cells));
        Assert.Equal("another town and an asphalt road are in the way", InTheWay(Box));
        var end = town.Outskirts!.MainStreets[0].Points[^1];
        Assert.Equal(RoadInTheWay, InTheWay(new((int)end.X - 20, (int)end.Y - 20, (int)end.X + 20, (int)end.Y + 20)));
    }

    [Fact]
    public void A_box_too_small_for_outskirts_says_so()
    {
        var world = Land();

        Assert.NotEmpty(Drawn(world, new GridRect(1500, 1500, 2400, 2400)).Tiles);
        var plan = Drawn(world, new GridRect(1500, 1500, 2250, 2400));
        Assert.Empty(plan.Tiles);
        Assert.Equal(["an organic town needs at least 6 \u00d7 6 tiles"], plan.Warnings);
    }
}
