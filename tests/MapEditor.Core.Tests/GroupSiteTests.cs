using System.Text.Json.Nodes;
using System.IO.Compression;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

/// <summary>POI groups from mods in the town sites stage (#805).</summary>
public sealed class GroupSiteTests
{
    private const int Size = 3000;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="4,6"/><property name="count" value="1, 3, 5"/><property name="distance" value="4"/></property>
          </world>
          <township name="town"><property name="biomes" value="desert"/></township>
          <district name="downtown"><property name="spawn_weight" value="1"/><property name="required_township" value="town"/></district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
          <prefab_spawn_adjust partial_name="trader_bob" biomeTags="desert" bias="20" min_count="1" max_count="1"/>
        </rwgmixer>
        """), Size);

    private static readonly PrefabLibrary Library = PrefabLibrary.Of([
        .. new[] { "downtown", "gateway" }.SelectMany(district => TownGenerator.ShapeNames.Select(shape =>
            new PrefabInfo($"rwg_tile_{district}_{shape}", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)
            {
                Markers = [new PrefabMarker(new Int3(10, 12, 10), new Int3(25, 0, 25), MarkerType.POISpawn, "1")],
            })),
        new("shop_01", "POIs", new Int3(24, 20, 25), -1, 0, 2, ["downtown"], null),
        new("trader_bob", "POIs", new Int3(24, 20, 24), -1, 0, 0, ["trader"], null),
        new("hall", "POIs", new Int3(150, 20, 90), -1, 0, 0, [], null),
        new("sign", "Parts", new Int3(2, 2, 2), 0, 0, 0, ["part"], null)]);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Two halls and a trader in an L, 300 m by 240 m.</summary>
    private static PoiGroup Mall(PoiGroupRules? rules = null, string mod = "Malls", int scale = 1,
        string name = "mall", string trader = "trader_bob") => new(
        new PoiGroupFile($"rwg_group_{name}.xml", mod,
        [
            new("hall", new Int3(0, 41, 0), 0), new("hall", new Int3(150 * scale, 41, 0), 0), new("hall", new Int3(0, 41, 150 * scale), 0),
            new(trader, new Int3(20, 41, 100), 0),
        ]) { Rules = rules }, Library);

    private static GeneratorData Data(params PoiGroup[] groups) => new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla) { Groups = groups };

    private static PoiGroupRequest Ask(PoiGroup group, int count = 1) => new(group.File.Key, group.File.Name, group.File.Mod, count);

    private static GeneratorSettings Settings(int towns, params PoiGroupRequest[] groups) => new()
    {
        Towns = new TownSiteOptions
        {
            Seed = 5, Groups = [.. groups],
            Rows = [new TownRow { Township = "town", Count = towns, MinTiles = 4, MaxTiles = 6, Distance = 4 }],
        },
    };

    private static World Desert(int size = Size)
    {
        var world = TestWorlds.Flat(size, water: true);
        world.Biomes = new IndexedLayer(new Grid<byte>(size / 10, size / 10), [BiomeLayout.DesertColor, BiomeLayout.SnowColor]);
        return world;
    }

    private static GroupSiteStage.Result Plan(World world, PoiGroup group, int count = 1, int seed = 5, TerrainType[]? terrain = null) =>
        GroupSiteStage.Plan(world, Data(group), new TownSiteOptions { Seed = seed, Groups = [Ask(group, count)] }, terrain, [], cancel: Cancel);

    private static void Run(World world, UndoStack undo, Action<EditSession> edit)
    {
        var edits = new EditRunner(undo);
        Exception? failed = null;
        edits.Failed += (_, e) => failed = e.Error;
        edits.Run(world, "Test", edit);
        if (failed is not null) throw failed;
    }

    /// <summary>Plans and builds, as the panel does.</summary>
    private static StageRun<TownBuildResult> Build(World world, GeneratorSettings settings, GeneratorData data, UndoStack? undo = null)
    {
        StageRun<TownBuildResult> run = null!;
        var stages = new GeneratorStages(world, settings, data);
        Run(world, undo ?? new(), s => stages.ReplanTowns(s, Cancel));
        Run(world, undo ?? new(), s => run = stages.Towns(s, cancel: Cancel));
        return run;
    }

    private static List<GridRect> Areas(GroupSite site, PoiGroup group) => [.. GroupSiteStage.Areas(site, group)];

    private static int Hills(int x, int z) => (int)(40 * 257 + 6 * 257 * Math.Sin(x / 130.0) * Math.Cos(z / 170.0));

    private static World Hilly(int size = Size)
    {
        var world = Desert(size);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++) world.Height[x, z] = (ushort)Hills(x, z);
        return world;
    }

    [Fact]
    public void The_property_file_gives_each_group_its_distance_and_biomes()
    {
        var rules = PoiGroupRules.Parse(
        [
            "READ ME: use rwg_group_mall_forest in the big mall; it needs poi_distance:49",
            "rwg_group_mall_forest;poi_distance:49;biome:forest,snow,desert,wasteland,burnt;region:default;road:asphalt",
            "  rwg_group_Port.xml ; poi_distance:300 ; biome:pine_forest ;",
            "rwg_group_any;poi_distance:abc;road:gravel",
            "rwg_group_note;see the other file",
            "rwg_group_alone", "", ";;",
        ]).ToDictionary(r => r.Name, r => r.Rules);

        Assert.Equal(["rwg_group_mall_forest", "rwg_group_Port", "rwg_group_any"], rules.Keys);
        Assert.Equal(49, rules["rwg_group_mall_forest"].Distance);
        Assert.Equal(["forest", "snow", "desert", "wasteland", "burntforest"], rules["rwg_group_mall_forest"].Biomes);
        Assert.Equal(300, rules["rwg_group_Port"].Distance);
        Assert.Equal(["forest"], rules["rwg_group_Port"].Biomes);
        Assert.Equal(0, rules["rwg_group_any"].Distance);
        Assert.Null(rules["rwg_group_any"].Biomes);
    }

    [Fact]
    public void A_scan_reads_the_rules_beside_each_group_and_a_bad_file_does_not_stop_it()
    {
        string root = Path.Combine(Path.GetTempPath(), "gnostic-groups-" + Guid.NewGuid().ToString("N"));
        try
        {
            string pois = Path.Combine(root, "Mods", "MyMod v2", "GroupPOIs");
            Directory.CreateDirectory(pois);
            string config = Directory.CreateDirectory(Path.Combine(root, "Data", "Config")).FullName;
            File.WriteAllText(Path.Combine(config, "biomes.xml"), "<biomes/>");
            File.WriteAllText(Path.Combine(config, "rwgmixer.xml"), "<rwgmixer/>");
            File.WriteAllText(Path.Combine(root, "Mods", "MyMod v2", "ModInfo.xml"), "<xml><Name value=\"MyMod\"/></xml>");
            File.WriteAllText(Path.Combine(pois, "rwg_group_mall.xml"), "<prefabs><decoration name=\"hall\" position=\"0,41,0\" rotation=\"0\"/></prefabs>");
            File.WriteAllText(Path.Combine(pois, "rwg_group_port.xml"), "<prefabs><decoration name=\"hall\" position=\"0,41,0\" rotation=\"0\"/></prefabs>");
            File.WriteAllBytes(Path.Combine(pois, "A bad RWG Groups.txt"), [0xff, 0xfe, 0, 1, 2, 3]);
            File.WriteAllText(Path.Combine(pois, "My rwg groups.TXT"), "RWG_GROUP_MALL;poi_distance:49;biome:snow");

            using (File.Open(Path.Combine(pois, "Locked Groups.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var files = PoiGroupFile.Scan(GameInstall.Open(root, Path.Combine(root, "user"))).Files;
                Assert.Equal(["rwg_group_mall|MyMod", "rwg_group_port|MyMod"], files.Select(f => f.Key));
                Assert.Equal(49, files[0].Rules!.Distance);
                Assert.Equal(["snow"], files[0].Rules!.Biomes);
                Assert.Null(files[1].Rules);
            }
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_group_takes_the_flattest_free_site()
    {
        var world = Hilly();
        for (int z = 1500; z < 2100; z++)
            for (int x = 1200; x < 1800; x++) world.Height[x, z] = 50 * 257;
        var group = Mall();

        var site = Assert.Single(Plan(world, group).Sites);

        Assert.All(Areas(site, group), r => Assert.True(r.X0 >= 1200 && r.X1 <= 1800 && r.Z0 >= 1500 && r.Z1 <= 2100, $"{r} is not on the flat land"));
    }

    [Fact]
    public void The_same_seed_gives_the_same_site_and_another_seed_another()
    {
        var group = Mall();
        var first = Plan(Desert(), group, count: 3);
        Assert.Equal(3, first.Sites.Count);
        Assert.Equal(first.Sites, Plan(Desert(), group, count: 3).Sites);
        Assert.NotEqual(first.Sites, Plan(Desert(), group, count: 3, seed: 6).Sites);
    }

    [Theory]
    [InlineData("water")]
    [InlineData("mountain")]
    [InlineData("radiation")]
    [InlineData("biome")]
    [InlineData("prefab")]
    [InlineData("bridge")]
    [InlineData("feature")]
    public void A_site_keeps_off_ground_the_group_can_not_have(string what)
    {
        var world = Desert(3072);
        // Everything but the south-west is out of bounds.
        const int free = 1200;
        TerrainType[]? terrain = null;
        List<PlacedBridge> bridges = [];
        List<Feature> features = [];
        var group = Mall(what == "biome" ? new(49, ["desert"]) : null);
        bool Outside(int x, int z) => x >= free || z >= free;
        switch (what)
        {
            case "water":
                for (int z = 0; z < world.Size; z++) for (int x = 0; x < world.Size; x++) if (Outside(x, z)) world.Water![x, z] = 45;
                break;
            case "mountain":
                terrain = new TerrainType[12 * 12];
                for (int i = 0; i < terrain.Length; i++)
                    terrain[i] = Outside(i % 12 * 256 + 255, i / 12 * 256 + 255) ? TerrainType.Mountains : TerrainType.Plains;
                break;
            case "radiation":
                world.Radiation = new Grid<byte>(96, 96);
                for (int z = 0; z < 96; z++) for (int x = 0; x < 96; x++) if (Outside(x * 32 + 31, z * 32 + 31)) world.Radiation[x, z] = 1;
                break;
            case "biome":
                var map = world.Biomes!.Indices;
                for (int z = 0; z < map.Height; z++) for (int x = 0; x < map.Width; x++) if (Outside(x * 10 + 9, z * 10 + 9)) map[x, z] = 1;
                break;
            case "prefab":
                for (int z = 0; z < world.Size; z += 200)
                    for (int x = 0; x < world.Size; x += 200)
                        if (Outside(x, z)) world.Prefabs.Add(new() { Name = "shop_01", Position = new(world.GridToWorld(x), 40, world.GridToWorld(z)) });
                break;
            case "feature":
                for (int z = 0; z < world.Size / 150; z++)
                    for (int x = 0; x < world.Size / 150; x++)
                        if (Outside(x * 150 + 149, z * 150 + 149)) features.Add(new() { Drawn = true, ByHand = true, Cells = [[x, z]] });
                break;
            case "bridge":
                for (int line = 100; line < world.Size; line += 200) bridges.Add(new() { AlongZ = false, Line = line, Start = 1250, Pieces = 145 });
                for (int line = 1300; line < world.Size; line += 200) bridges.Add(new() { AlongZ = false, Line = line, Start = 100, Pieces = 90 });
                break;
        }

        var result = GroupSiteStage.Plan(world, Data(group), new TownSiteOptions { Groups = [Ask(group)] }, terrain, [], bridges, features: features, cancel: Cancel);

        var site = Assert.Single(result.Sites);
        Assert.All(Areas(site, group), r => Assert.False(Outside(r.X1 - 1, r.Z1 - 1), $"{what}: {r}"));
    }

    [Fact]
    public void A_group_may_cross_a_border_between_two_biomes_its_file_allows()
    {
        // Strips of 200 m, so every site has two biomes under it.
        var world = Desert();
        var map = world.Biomes!.Indices;
        for (int z = 0; z < map.Height; z++) for (int x = 0; x < map.Width; x++) map[x, z] = (byte)(x / 20 % 2);

        Assert.Single(Plan(world, Mall(new(0, ["desert", "snow"]), trader: "sign")).Sites);
        Assert.Single(Plan(world, Mall(trader: "sign")).Sites);
        var one = Plan(world, Mall(new(0, ["desert"]), trader: "sign"));
        Assert.Empty(one.Sites);
        Assert.Equal("No room for Mall: no land in its biome (desert) is big enough, without water, mountains and radiation. \"Let towns cross biome borders\" lets part of it stand in another biome.", Assert.Single(one.Notes));
    }

    [Theory]
    [InlineData("mall_snow", "trader_bob", "snow")]
    [InlineData("mall_burnt", "sign", "burntforest")]
    [InlineData("mall_burnt_forest", "sign", "burntforest")]
    [InlineData("mall_forest", "sign", "forest")]
    [InlineData("airport_TraderBob", "trader_bob", "desert")]
    [InlineData("airport", "sign", "forest,snow,desert,wasteland,burntforest")]
    public void A_groups_biome_comes_from_its_name_then_its_trader_then_the_mods_file(string name, string trader, string expected)
    {
        var file = PoiGroupRules.Parse(["x;biome:forest,snow,desert,wasteland,burnt"]).Single().Rules;
        Assert.Equal(expected.Split(','), GroupBiomes.Of(Mall(file, name: name, trader: trader), Mixer).Tags!);
    }

    [Fact]
    public void A_group_stands_in_its_own_biome_and_crosses_a_border_only_when_towns_may()
    {
        // Snow with a strip of desert 200 m wide, so no site is wholly in the desert.
        var world = Desert();
        var map = world.Biomes!.Indices;
        for (int z = 0; z < map.Height; z++) for (int x = 0; x < map.Width; x++) map[x, z] = (byte)(x is >= 140 and < 160 ? 0 : 1);
        var group = Mall(new(0, ["desert", "snow"]));
        GroupSiteStage.Result At(bool cross) => GroupSiteStage.Plan(world, Data(group),
            new TownSiteOptions { Groups = [Ask(group)], CrossBorders = cross }, null, [], cancel: Cancel);

        Assert.Contains("Let towns cross biome borders", Assert.Single(At(false).Notes));
        var site = Assert.Single(At(true).Sites);
        var areas = Areas(site, group);
        int Width(GridRect r) => Math.Max(0, Math.Min(r.X1, 1600) - Math.Max(r.X0, 1400));
        Assert.True(areas.Sum(Width) * 2 >= areas.Sum(r => r.X1 - r.X0));

        // With room for the whole group in the desert, it doesn't cross.
        for (int z = 0; z < 60; z++) for (int x = 40; x < 260; x++) map[x, z + 100] = 0;
        Assert.All(Areas(Assert.Single(At(true).Sites), group), r => Assert.True(
            r.X0 >= 400 && r.X1 <= 2600 && r.Z0 >= 1000 && r.Z1 <= 1600));

        // Build accepts a site across the border too.
        world.Biomes!.Indices.Data.AsSpan().Fill(1);
        for (int z = 0; z < map.Height; z++) for (int x = 140; x < 160; x++) map[x, z] = 0;
        var settings = Settings(0, Ask(group));
        settings.Towns.CrossBorders = true;
        Assert.Equal(1, Build(world, settings, Data(group)).Result.Groups);
    }

    [Fact]
    public void Build_accepts_every_site_the_plan_puts_across_a_border()
    {
        // 126 m is six 25 m cells wide, with 1 m in the last: three cells outside are half the cells, but more than half the site.
        var library = PrefabLibrary.Of([new("hut", "POIs", new Int3(126, 20, 126), -1, 0, 0, [], null)]);
        var group = new PoiGroup(new PoiGroupFile("rwg_group_hut_desert.xml", "Huts", [new("hut", new Int3(0, 41, 0), 0)]), library);
        for (int seed = 1; seed <= 12; seed++)
        {
            var world = Desert(1500);
            var map = world.Biomes!.Indices;
            for (int z = 0; z < map.Height; z++) for (int x = 0; x < map.Width; x++) map[x, z] = (byte)(x is >= 75 and < 85 ? 0 : 1);
            var settings = Settings(0, Ask(group));
            settings.Towns.Seed = seed;
            settings.Towns.CrossBorders = true;
            var run = Build(world, settings, Data(group) with { Prefabs = library });
            Assert.Empty(run.Result.GroupNotes);
            Assert.Equal(1, run.Result.Groups);
        }
    }

    [Fact]
    public void A_group_is_left_out_when_every_site_needs_too_deep_a_cut()
    {
        // An even slope of 0.2 m per metre: at least 78 m over the width of the group.
        var world = Desert(1200);
        for (int z = 0; z < 1200; z++) for (int x = 0; x < 1200; x++) world.Height[x, z] = (ushort)(x * 0.2 * 257 + 5 * 257);
        var terrain = new TerrainType[4 * 4];
        var steep = Plan(world, Mall(scale: 2), terrain: terrain);
        Assert.Empty(steep.Sites);
        Assert.Equal("No room for Mall: every free site needs more than 30 m of cut or fill.", Assert.Single(steep.Notes));

        // The same slope at a third fits.
        for (int i = 0; i < world.Height.Data.Length; i++) world.Height.Data[i] = (ushort)((world.Height.Data[i] - 1285) / 3 + 1285);
        var gentle = Plan(world, Mall(scale: 2), terrain: terrain);
        var site = Assert.Single(gentle.Sites);
        var plan = new PoiGroupPlacer(world, Library).Plan(Mall(scale: 2), site.X, site.Z, site.Turn);
        Assert.InRange(Math.Max(plan.DeepestCut, plan.HighestFill), 1, GroupSiteStage.MaxCutOrFill);
    }

    [Theory]
    [InlineData(49)]
    [InlineData(400)]
    public void Groups_keep_the_distance_in_their_file_and_a_free_cell(int distance)
    {
        var world = Desert();
        world.Prefabs.Add(new() { Name = "shop_01", Position = new(0, 40, 0) });
        var group = Mall(new(distance, null));

        var result = Plan(world, group, count: 20);

        Assert.True(result.Sites.Count is > 1 and < 20, $"{result.Sites.Count} sites");
        Assert.Contains("no free site is left", Assert.Single(result.Notes));
        Assert.StartsWith($"No room for {20 - result.Sites.Count} of 20 Mall:", result.Notes[0]);
        var shop = new GridRect(1500, 1500, 1524, 1525);
        for (int i = 0; i < result.Sites.Count; i++)
        {
            var areas = Areas(result.Sites[i], group);
            Assert.All(areas, r => Assert.True(Gap(r, shop) >= distance));
            var cells = TownCells.Touched(areas);
            for (int j = 0; j < i; j++)
                Assert.True(cells.Min(a => TownCells.Touched(Areas(result.Sites[j], group)).Min(b => Math.Max(Math.Abs(a.Cx - b.Cx), Math.Abs(a.Cz - b.Cz))))
                    > Math.Max(1, (distance + 149) / 150));
        }

        static int Gap(GridRect a, GridRect b) => Math.Max(Math.Max(a.X0 - b.X1, b.X0 - a.X1), Math.Max(a.Z0 - b.Z1, b.Z0 - a.Z1));
    }

    [Fact]
    public void A_group_too_big_for_the_edge_margin_and_a_missing_group_say_why()
    {
        var world = Desert(600);
        var wide = Plan(world, Mall(scale: 3));
        Assert.Equal("No room for Mall: it is too big for the map inside the edge margin.", Assert.Single(wide.Notes));

        var settings = Settings(1, new PoiGroupRequest("rwg_group_port|Ports", "Port", "Ports", 2), Ask(Mall()));
        var map = Desert();
        var run = Build(map, settings, Data(Mall()));
        Assert.Equal("Port is not installed, so it was skipped.", Assert.Single(run.Result.GroupNotes.Concat(
            new GeneratorStages(map, settings, Data(Mall())).PlanTownSites(TownCells.Build(map, BiomeTable.Vanilla, Library, null), settings.Towns, [], Cancel)
                .SitePlan.GroupNotes)));
        Assert.Equal(1, run.Result.Groups);
        // The saved count waits for the mod.
        Assert.Equal(2, settings.Towns.Groups[0].Count);
    }

    [Fact]
    public void Towns_leave_a_free_cell_round_a_group_and_count_its_trader()
    {
        var world = Desert();
        var group = Mall();
        var settings = Settings(4, Ask(group, 2));

        var run = Build(world, settings, Data(group));

        Assert.Equal(2, run.Result.Groups);
        Assert.True(run.Result.Towns.Count >= 2);
        Assert.Empty(settings.GroupSites);
        var groups = TownOutput.Groups(world);
        Assert.Equal(2, groups.Count);
        var taken = TownCells.Touched(PlacedGroupSites.Read(world, Library).Areas);
        Assert.All(settings.Sites.SelectMany(s => s.AllCells), c =>
            Assert.All(taken, t => Assert.True(Math.Max(Math.Abs(t.Cx - c.Cx), Math.Abs(t.Cz - c.Cz)) > 1)));
        // The cap is one trader for the desert, and the groups bring two.
        Assert.Equal(2, world.Prefabs.Count(p => p.Name == "trader_bob"));

        var without = Desert();
        Build(without, Settings(4), Data(group));
        Assert.Equal(1, without.Prefabs.Count(p => p.Name == "trader_bob"));
    }

    [Fact]
    public void A_planned_groups_trader_counts_in_the_biomes_quota()
    {
        var world = Desert();
        var cells = TownCells.Build(world, BiomeTable.Vanilla, Library, null);
        TownSite[] towns = [new() { Township = "town", Cells = [[5, 5], [6, 5]] }];

        Assert.Equal(1, Assert.Single(TownSiteStage.TraderQuotas(world, Library, Mixer, cells, towns)!).Value);
        Assert.Empty(TownSiteStage.TraderQuotas(world, Library, Mixer, cells, towns, [new() { Name = "trader_bob" }])!);
    }

    [Fact]
    public void The_plan_shows_the_towns_that_build_makes()
    {
        var world = Desert();
        var group = Mall();
        var settings = Settings(3, Ask(group));
        var stages = new GeneratorStages(world, settings, Data(group));
        var cells = TownCells.Build(world, BiomeTable.Vanilla, Library, null);
        var plan = stages.PlanTownSites(cells, settings.Towns, [], Cancel);
        Run(world, new(), s => stages.ApplyTownPlan(s, plan.SitePlan, 5));
        var again = stages.PlanTowns(cells, settings.Sites, TraderMode.RwgCaps, Cancel);
        StageRun<TownBuildResult> run = null!;
        Run(world, new(), s => run = stages.Towns(s, cells, Cancel));

        static IEnumerable<string> Prefabs(IEnumerable<PlannedTown> towns) =>
            towns.SelectMany(t => t.Plan.Prefabs).Select(p => $"{p.Name} {p.Position} {p.Rotation}");
        Assert.Equal(Prefabs(plan.Towns), Prefabs(again));
        Assert.Equal(Prefabs(plan.Towns), Prefabs(run.Result.Towns));
        Assert.DoesNotContain(run.Result.Towns.SelectMany(t => t.Plan.Prefabs), p => p.Name == "trader_bob");
    }

    [Fact]
    public void Groups_alone_plan_build_come_down_and_undo()
    {
        var world = Hilly();
        var before = world.Height.Data.ToArray();
        var group = Mall();
        var data = Data(group);
        var settings = Settings(0, Ask(group, 2));
        Assert.False(GeneratorPlan.IsOff(settings, Mixer, GeneratorStage.TownSites));
        Assert.True(GeneratorPlan.IsOff(Settings(0, Ask(group, 0)), Mixer, GeneratorStage.TownSites));
        var stages = new GeneratorStages(world, settings, data);
        var undo = new UndoStack();

        Run(world, undo, s => stages.ReplanTowns(s, Cancel));
        Assert.Equal(2, settings.GroupSites.Count);
        Assert.True(TownOutput.HasPlanned(settings));
        Assert.False(GeneratorPlan.IsComplete(settings, GeneratorStage.TownSites));
        Assert.Empty(world.Prefabs);
        var planned = settings.GroupSites.ToList();

        Run(world, undo, s => stages.Towns(s, cancel: Cancel));
        Assert.Equal(8, world.Prefabs.Count);
        Assert.Contains(GeneratorStage.TownSites, settings.Done);
        Assert.True(GeneratorStages.TownRerollNeedsTakeDown(settings, world));
        Assert.All(GroupSiteStage.Areas(planned[0], group), r => Assert.Equal(TownOutput.Groups(world)
            .Single(g => g.Stage!.Key == planned[0].Key && world.Prefabs.Any(p => p.Group == g && planned[0].Bounds.Contains(world.WorldToGrid(p.Position.X), world.WorldToGrid(p.Position.Z)))).Ground * 257, world.Height[r.X0, r.Z0]));
        var built = world.Height.Data.ToArray();

        Assert.NotNull(undo.Undo());
        Assert.Empty(world.Prefabs);
        Assert.Equal(before, world.Height.Data);
        Assert.Equal(planned, settings.GroupSites);
        Assert.NotNull(undo.Redo());
        Assert.Equal(built, world.Height.Data);
        Assert.Empty(settings.GroupSites);

        StageRun<TownPlanResult> replan = null!;
        settings.Towns.Groups = [];
        Run(world, undo, s => replan = stages.ReplanTowns(s, Cancel));
        Assert.Equal(2, replan.Changes.Groups);
        Assert.Empty(world.Prefabs);
        Assert.Equal(before, world.Height.Data);
        Assert.NotNull(undo.Undo());
        Assert.Equal(built, world.Height.Data);
        Assert.Equal(2, TownOutput.Groups(world).Count);
    }

    [Fact]
    public void Clear_plan_drops_the_planned_groups_and_undo_brings_them_back()
    {
        var world = Desert();
        var settings = Settings(0, Ask(Mall()));
        var stages = new GeneratorStages(world, settings, Data(Mall()));
        var undo = new UndoStack();
        Run(world, undo, s => stages.ReplanTowns(s, Cancel));
        var site = Assert.Single(settings.GroupSites);
        Run(world, undo, stages.ClearTownPlan);
        Assert.Empty(settings.GroupSites);
        undo.Undo();
        Assert.Equal(site, Assert.Single(settings.GroupSites));
    }

    [Fact]
    public void Taking_down_the_towns_follows_a_moved_group_and_leaves_the_users_own()
    {
        var world = Hilly();
        var before = world.Height.Data.ToArray();
        var group = Mall();
        var settings = Settings(0, Ask(group, 2));
        settings.Towns.EdgeMargin = 0.2f;
        var data = Data(group);
        Build(world, settings, data);
        PrefabGroup Select(PlacedPoiGroup g) => new(world, Library, world.Prefabs.Where(p => p.Group == g), []);
        PlacedPoiGroup Stage(int i) => TownOutput.Groups(world)[i];

        // One placed by hand, one copy, one ungrouped: all the user's own.
        var hand = new PoiGroupPlacer(world, Library);
        Run(world, new(), s => hand.Place(group, 300, 300, 0, s));
        var copy = PrefabClipboard.Capture(world, Library, [world.Prefabs.First(p => p.Group == Stage(0))], [], _ => false, out _);
        var pending = PrefabClipboard.Parse(copy.Serialize())!.PreparePaste(world, Library, _ => false, out _);
        var (px, pz) = pending.DeltaTo(world.GridToWorld(2700), world.GridToWorld(300));
        Run(world, new(), s => Assert.Null(pending.Paste(px, pz, 0, false, s).Problem));
        Assert.Equal(2, TownOutput.Groups(world).Count);
        Run(world, new(), s => Select(Stage(1)).Ungroup(s));
        Assert.Single(TownOutput.Groups(world));

        // The other one stays the stage's own wherever it goes.
        var (mx, mz) = Select(Stage(0)).DeltaTo(world.GridToWorld(300), world.GridToWorld(2700));
        int turn = Stage(0).Stage!.Turn;
        Run(world, new(), s => Assert.Null(Select(Stage(0)).Apply(mx, mz, 1, false, true, s)));
        Assert.Equal(turn + 1 & 3, Stage(0).Stage!.Turn);
        Run(world, new(), s => Select(Stage(0)).NudgeHeight(3, s));
        Run(world, new(), s => s.TouchList(world.Prefabs, p => p.Clone(), GridRect.Empty));
        var corner = world.Prefabs.First(p => p.Group == Stage(0)).Position;
        world.Prefabs.Add(new() { Name = "sign", Position = corner });
        Assert.Equal(17, world.Prefabs.Count);

        settings.Towns.Groups = [];
        Run(world, new(), s => Assert.Equal(1, new GeneratorStages(world, settings, data).ReplanTowns(s, Cancel).Changes.Groups));

        Assert.Equal(12, world.Prefabs.Count);
        Assert.Equal(2, world.Prefabs.Where(p => p.Group is not null).Select(p => p.Group).Distinct().Count());
        for (int z = 2400; z < 3000; z++)
            for (int x = 0; x < 600; x++) Assert.Equal(before[z * Size + x], world.Height[x, z]);
    }

    [Fact]
    public void A_group_whose_site_was_taken_since_the_plan_is_left_out_with_a_reason()
    {
        var world = Desert();
        var group = Mall();
        var settings = Settings(1, Ask(group, 2));
        var stages = new GeneratorStages(world, settings, Data(group));
        Run(world, new(), s => stages.ReplanTowns(s, Cancel));
        var shop = settings.GroupSites[0];
        world.Prefabs.Add(new() { Name = "shop_01", Position = new(world.GridToWorld(shop.Bounds.X0 + 20), 40, world.GridToWorld(shop.Bounds.Z0 + 20)) });
        var wet = settings.GroupSites[1].Bounds;
        for (int z = wet.Z0; z < wet.Z1; z++) for (int x = wet.X0; x < wet.X1; x++) world.Water![x, z] = 60;

        StageRun<TownBuildResult> run = null!;
        Run(world, new(), s => run = stages.Towns(s, cancel: Cancel));

        Assert.Equal(0, run.Result.Groups);
        Assert.Equal(["Mall was skipped: a prefab now stands on its site.", "Mall was skipped: its site now has water."], run.Result.GroupNotes);
        Assert.Single(run.Result.Towns);
        Assert.Contains(world.Prefabs, p => p.Name == "shop_01" && p.Position.X == world.GridToWorld(shop.Bounds.X0 + 20));
    }

    [Fact]
    public void A_group_is_left_out_when_the_biome_under_its_site_changed_since_the_plan()
    {
        var world = Desert();
        var group = Mall(new(0, ["desert"]));
        var settings = Settings(0, Ask(group));
        var stages = new GeneratorStages(world, settings, Data(group));
        Run(world, new(), s => stages.ReplanTowns(s, Cancel));
        Assert.Single(settings.GroupSites);
        world.Biomes!.Indices.Data.AsSpan().Fill(1);

        StageRun<TownBuildResult> run = null!;
        Run(world, new(), s => run = stages.Towns(s, cancel: Cancel));

        Assert.Equal(0, run.Result.Groups);
        Assert.Empty(world.Prefabs);
        Assert.Equal("Mall was skipped: its site is not in the right biome now.", Assert.Single(run.Result.GroupNotes));
    }

    [Fact]
    public void Land_too_low_for_the_groups_pieces_says_so()
    {
        var world = Desert();
        world.Height.Data.AsSpan().Fill(257);

        Assert.Equal("No room for Mall: the group would put a prefab under 2 m.", Assert.Single(Plan(world, Mall()).Notes));

        // Higher land is used, also when it is rougher than all the low land.
        for (int z = 1500; z < 2300; z++) for (int x = 1500; x < 2300; x++) world.Height[x, z] = (ushort)((20 + x % 200 / 40) * 257);
        var group = Mall();
        var site = Assert.Single(Plan(world, group).Sites);
        Assert.InRange(new PoiGroupPlacer(world, Library).Plan(group, site.X, site.Z, site.Turn).Ground, 20, 24);
    }

    [Fact]
    public void New_terrain_in_an_area_takes_down_only_the_groups_it_reaches()
    {
        var world = Desert(3072);
        var group = Mall();
        var data = Data(group);
        var settings = Settings(0, Ask(group, 2));
        settings.Terrain.BaseHeight = 40;
        Build(world, settings, data);
        settings.GroupSites = [new(group.File.Key, "Mall", 300, 300, 0, 300, 240), new("rwg_group_gone|X", "Gone", 2800, 2800, 0, 300, 240)];
        var stages = new GeneratorStages(world, settings, data);
        var hit = TownOutput.Groups(world)[0];
        var first = PlacedGroupSites.Footprint(world, world.Prefabs.First(p => p.Group == hit), Library);
        var area = new GridRect(first.X0 / 256, first.Z0 / 256, first.X0 / 256 + 1, first.Z0 / 256 + 1);
        int reached = TownOutput.GroupsUnder(world, Library, TerrainStage.RunRegion(area, world.Size)).Count;
        int planned = stages.GroupSitesUnder(TerrainStage.RunRegion(area, world.Size)).Count;
        var undo = new UndoStack();
        var heights = world.Height.Data.ToArray();

        StageRun<TerrainRunResult> run = null!;
        Run(world, undo, s => run = stages.Terrain(s, area: area, cancel: Cancel));

        Assert.True(reached >= 1);
        Assert.Equal(reached, run.Changes.Groups);
        Assert.Equal(planned, run.Result.GroupSitesCleared);
        Assert.Equal(2 - reached, TownOutput.Groups(world).Count);
        Assert.Equal(2 - planned, settings.GroupSites.Count);
        undo.Undo();
        Assert.Equal(heights, world.Height.Data);
        Assert.Equal(2, TownOutput.Groups(world).Count);
        Assert.Equal(2, settings.GroupSites.Count);

        Run(world, new(), s => new PoiGroupPlacer(world, Library).Place(group, 2700, 400, 0, s));
        Run(world, undo, s => run = stages.Terrain(s, cancel: Cancel));
        Assert.Equal(2, run.Changes.Groups);
        Assert.Equal(2, run.Result.GroupSitesCleared);
        Assert.Empty(TownOutput.Groups(world));
        Assert.Equal(4, world.Prefabs.Count(p => p.Group is not null));
        Assert.DoesNotContain(GeneratorStage.TownSites, settings.Done);
    }

    [Fact]
    public void An_imported_heightmap_takes_the_groups_down_and_keeps_their_sites()
    {
        var world = Hilly();
        var group = Mall();
        var settings = Settings(0, Ask(group, 2));
        Build(world, settings, Data(group));
        var bounds = world.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!).ToDictionary(g => g.Key.Stage!.Turn + "," + PlacedGroupSites.For(world, Library, g).Bounds, _ => 0).Keys;
        var imported = TestWorlds.Flat(Size, 70).Height;

        HeightmapImportResult result = default;
        Run(world, new(), s => result = HeightmapFile.ApplyImported(world, imported, settings, Library, s));

        Assert.Equal(2, result.GroupsTakenDown);
        Assert.Empty(world.Prefabs);
        Assert.All(world.Height.Data, h => Assert.Equal(70 * 257, h));
        Assert.Equal(bounds, settings.GroupSites.Select(s => s.Turn + "," + s.Bounds));
        Assert.All(settings.GroupSites, s => Assert.Equal("Mall", s.Name));
        StageRun<TownBuildResult> run = null!;
        Run(world, new(), s => run = new GeneratorStages(world, settings, Data(group)).Towns(s, cancel: Cancel));
        Assert.Equal(2, run.Result.Groups);
        Assert.Equal(70, TownOutput.Groups(world)[0].Ground);
    }

    [Fact]
    public void The_runner_places_groups_and_replaces_them_on_a_second_run()
    {
        var world = Desert();
        var group = Mall();
        var settings = Settings(0, Ask(group, 2), new PoiGroupRequest("rwg_group_port|Ports", "Port", "Ports", 1));
        var data = Data(group);
        var report = Assert.Single(GeneratorRunner.Run(world, settings, data, [GeneratorStage.TownSites], cancel: Cancel));
        Assert.Contains("2 POI groups", report.Summary);
        Assert.EndsWith("Port is not installed, so it was skipped.", report.Summary);

        report = Assert.Single(GeneratorRunner.RunAgain(world, settings, data, [], [GeneratorStage.TownSites], cancel: Cancel));
        Assert.Equal(2, report.Changes.Groups);
        Assert.Equal(2, TownOutput.Groups(world).Count);
    }

    [Fact]
    public void A_project_keeps_the_list_the_plan_and_the_stages_groups()
    {
        string path = Path.Combine(Path.GetTempPath(), "gnostic-groups-" + Guid.NewGuid().ToString("N") + ".7dmap");
        try
        {
            var world = Desert(3072);
            TestWorlds.AddLevelFile(world);
            var group = Mall();
            var settings = Settings(0, Ask(group));
            Build(world, settings, Data(group));
            Run(world, new(), s => new PoiGroupPlacer(world, Library).Place(group, 2700, 400, 0, s));
            settings.GroupSites = [new(group.File.Key, "Mall", 400, 400, 1, 240, 300)];
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = settings });

            var loaded = ProjectStore.Load(path, out var project, out _);
            Assert.Equal(settings.Towns.Groups, project.Generator!.Towns.Groups);
            Assert.Equal(settings.GroupSites, project.Generator.GroupSites);
            Assert.Equal(new PoiGroupOrigin(group.File.Key, TownOutput.Groups(world)[0].Stage!.Turn), Assert.Single(TownOutput.Groups(loaded)).Stage);
            Assert.Equal(2, loaded.Prefabs.Select(p => p.Group).Distinct().Count());

            // Damaged entries are fixed or dropped, and a group without its key is the user's.
            Edit(path, manifest =>
            {
                var generator = manifest["Settings"]?["Generator"] ?? manifest["Generator"]!;
                generator["Towns"]!["Groups"] = JsonNode.Parse("""[null,{"Key":" ","Count":1},{"Key":"rwg_group_mall|M","Count":500},{"Key":"RWG_group_mall|m","Count":2}]""");
                generator["GroupSites"] = JsonNode.Parse("""[null,{"Key":"a|b","X":9999,"Z":5,"Width":10,"Depth":10},{"Key":"rwg_group_mall|M","X":400,"Z":400,"Turn":5,"Width":300,"Depth":240}]""");
                foreach (var g in manifest["Groups"]!.AsArray()) if (g!["Stage"] is { } stage) stage["Key"] = null;
            });
            loaded = ProjectStore.Load(path, out project, out _);
            Assert.Equal(new PoiGroupRequest("rwg_group_mall|M", "Mall", "", PoiGroupRequest.MaxCount), Assert.Single(project.Generator!.Towns.Groups));
            Assert.Equal(new GroupSite("rwg_group_mall|M", "Mall", 400, 400, 1, 300, 240), Assert.Single(project.Generator.GroupSites));
            Assert.Empty(TownOutput.Groups(loaded));
            Assert.Equal(2, loaded.Prefabs.Select(p => p.Group).Distinct().Count());

            // A project from before the list has no groups.
            Edit(path, manifest =>
            {
                var generator = (manifest["Settings"]?["Generator"] ?? manifest["Generator"])!.AsObject();
                generator["Towns"]!.AsObject().Remove("Groups");
                generator.Remove("GroupSites");
                foreach (var g in manifest["Groups"]!.AsArray()) g!.AsObject().Remove("Stage");
            });
            loaded = ProjectStore.Load(path, out project, out _);
            Assert.Empty(project.Generator!.Towns.Groups);
            Assert.Empty(project.Generator.GroupSites);
            Assert.False(TownOutput.HasGroups(loaded));
        }
        finally { File.Delete(path); }

        static void Edit(string path, Action<JsonNode> edit)
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var entry = zip.GetEntry("project.json")!;
            JsonNode manifest;
            using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
            edit(manifest);
            entry.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("project.json").Open());
            writer.Write(manifest.ToJsonString());
        }
    }

    [Fact]
    public void The_list_shows_installed_groups_and_saved_ones_without_their_mod()
    {
        PoiGroupFile File(string name, string mod) => new($"C:/x/{mod}/{name}.xml", mod, []);
        PoiGroupFile[] installed = [File("rwg_group_mall", "Malls 2"), File("rwg_group_port", "Ports"), File("rwg_group_port", "Other ports")];
        PoiGroupRequest[] saved =
        [
            new("rwg_group_mall|Malls 1", "Mall", "Malls 1", 2), // The mod's name changed in an update.
            new("rwg_group_port|Gone", "Port", "Gone", 1), // Two mods have this file, so neither is it.
            new("RWG_GROUP_PORT|ports", "Port", "Ports", 3),
        ];
        var rows = PoiGroupRequest.Rows(saved, installed);
        Assert.Equal([("Malls 2", 2, 0), ("Ports", 3, 1), ("Other ports", 0, 2), ("Gone", 1, -1)],
            rows.Select(r => (r.Request.Mod, r.Request.Count, r.Installed)));
        Assert.Equal(["Malls 2", "Ports", "Gone"], PoiGroupRequest.Save(rows.Select(r => r.Request)).Select(r => r.Mod));

        // The exact name wins, so an old name of the same mod does not add to its count.
        PoiGroupRequest[] both = [new("rwg_group_mall|Malls 1", "Mall", "Malls 1", 2), new("rwg_group_mall|Malls 2", "Mall", "Malls 2", 1)];
        Assert.Equal([-1, 0], PoiGroupRequest.FindAll(both, [installed[0].Key]));
    }

    [Fact]
    public void Presets_leave_the_group_list_alone()
    {
        var settings = Settings(2, Ask(Mall(), 3));
        Assert.Empty(settings.ToPreset("P").Towns.Groups);
        TownPreset.From(new TownSiteOptions { Groups = [Ask(Mall(), 1)] }, "T").ApplyTo(settings.Towns, Mixer);
        settings.Apply(GeneratorPreset.GameDefaults, Mixer);
        Assert.Equal([Ask(Mall(), 3)], settings.Towns.Groups);
    }

    [Fact]
    public void Texts_mention_groups_only_when_there_are_any()
    {
        TownRow[] rows = [new() { Count = 2, MinTiles = 2, MaxTiles = 4 }];
        PoiGroupRequest[] groups = [new("a|b", "A", "b", 2), new("c|d", "C", "d", 1)];
        Assert.Equal("2 towns requested", GenerateSettingsText.TownEstimate(rows, []).Count);
        Assert.Equal("2 towns and 3 POI groups requested", GenerateSettingsText.TownEstimate(rows, groups).Count);
        Assert.Equal("3 POI groups requested", GenerateSettingsText.TownEstimate([], groups).Count);
        Assert.Equal(["Off", "1 group", "3 groups"], new[] { groups[..0], groups[1..], groups }.Select(GenerateSettingsText.PoiGroupList));

        GroupSite[] sites = [new("a|b", "Mall", 0, 0, 0, 1, 1), new("a|b", "Mall", 0, 0, 0, 1, 1), new("c|d", "Port", 0, 0, 0, 1, 1)];
        Assert.Equal("No towns planned.", GenerateSettingsText.TownPlan(0, 0, 0, 0, []));
        Assert.Equal("1 town planned: 4 street tiles, 9 POIs, 1 traders.", GenerateSettingsText.TownPlan(1, 4, 9, 1, []));
        Assert.Equal("1 town and 3 POI groups planned: 4 street tiles, 9 POIs, 1 traders in the towns.", GenerateSettingsText.TownPlan(1, 4, 9, 1, sites));
        Assert.Equal("3 POI groups planned: 2 Mall, Port.", GenerateSettingsText.TownPlan(0, 0, 0, 0, sites));

        const string laterStages = "• Generated lakes, rivers, canyons and craters\n• Any highways, wilderness POIs and spawns placed by Generate";
        var replan = GenerateSettingsText.ReplanTownsQuestion(0, 0, reroll: false);
        Assert.Equal(("Plan the towns again?", laterStages), (replan.Heading, replan.Box));
        Assert.Equal("Undo (Ctrl+Z) puts everything back.", replan.Line);
        Assert.Equal("Features you placed by hand stay.", replan.Body);
        replan = GenerateSettingsText.ReplanTownsQuestion(2, 1, reroll: true);
        Assert.Equal(("Re-roll the towns?", "• 2 built towns and 1 built POI group\n" + laterStages), (replan.Heading, replan.Box));
        Assert.Equal("Features and POI groups you placed by hand stay.", replan.Body);
        Assert.Equal("1 planned POI group isn't built yet. Roads join only built towns and POI groups.",
            RoadTownQuestion.Build([], hasBuiltTowns: false, buildPlan: false, plannedGroups: 1)!.Content.Line);

        TerrainRunQuestionInput Input(IReadOnlyList<TownSite>? area, int built, int planned, bool stay = false) =>
            new("Valley", 0, false, area, false, false, false, false, false, stay) { BuiltGroups = built, PlannedGroups = planned };
        Assert.Null(TerrainRunQuestion.Build(Input(null, 0, 0)));
        Assert.Equal("• 2 built POI groups will be taken down and the town plan cleared.", TerrainRunQuestion.Build(Input(null, 2, 1))!.Box);
        Assert.Contains("All planned POI groups will be cleared", TerrainRunQuestion.Build(Input(null, 0, 1))!.Box);
        Assert.Equal("Other placed groups and prefabs on them will stay.", TerrainRunQuestion.Build(Input(null, 1, 0, stay: true))!.Body);
        Assert.Equal("In or near the area:\n• 1 built POI group will be taken down for good.\n• 2 planned POI groups will be dropped.",
            TerrainRunQuestion.Build(Input([], 1, 2))!.Box);
    }
}
