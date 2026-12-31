using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>The option of the Town tool and the Town sites stage to use each POI once in a town, as far as that goes (#1061).</summary>
public sealed class AvoidRepeatPoisTests : IDisposable
{
    private const int Size = 6144;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world>
            <property name="world_size" value="0,99999"/>
            <property class="town"><property name="tiles" value="6,12"/><property name="count" value="4, 4, 4"/></property>
          </world>
          <township name="wilderness"/>
          <township name="town"><property name="outskirt_district" value="rural,0.3"/></township>
          <district name="residential">
            <property name="spawn_custom_size_prefabs" value="true"/>
            <property name="spawn_weight" value="1"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="rural">
            <property name="spawn_custom_size_prefabs" value="true"/>
            <property name="spawn_weight" value="0.3"/>
            <property name="required_township" value="town"/>
          </district>
          <district name="gateway"><property name="spawn_weight" value="0"/></district>
          <prefab_spawn_adjust partial_name="favourite_" bias="20"/>
          <prefab_spawn_adjust partial_name="capped_" bias="1" max_count="1"/>
        </rwgmixer>
        """), Size);

    private static TownshipType Town => Mixer.Townships.First(t => t.Name == "town");

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private readonly string _dir = Directory.CreateTempSubdirectory("repeats").FullName;
    private readonly EditRunner _edits = new(new UndoStack());

    public AvoidRepeatPoisTests() => _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);

    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>Street tiles with two lots and a light, a trader, and houses and farms that fit those lots and stand beside a street too.</summary>
    private PrefabLibrary Library(int houses, int farms, params string[] more)
    {
        var prefabs = new List<PrefabInfo>
        {
            new("part_light", _dir, new Int3(1, 5, 1), 0, 0, 0, ["part"], null),
            new("trader_test", _dir, new Int3(24, 20, 24), -1, 0, 1, ["trader"], null),
        };
        foreach (string district in new[] { "residential", "rural", "gateway" })
            foreach (var shape in TownGenerator.ShapeNames)
                prefabs.Add(new PrefabInfo($"rwg_tile_{district}_{shape}", _dir, new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null)
                {
                    Markers = district == "gateway" ? [] :
                    [
                        new PrefabMarker(new Int3(10, 12, 10), new Int3(25, 0, 25), MarkerType.POISpawn, "1"),
                        new PrefabMarker(new Int3(110, 12, 110), new Int3(25, 0, 25), MarkerType.POISpawn, "2"),
                        new PrefabMarker(new Int3(70, 12, 70), new Int3(1, 1, 1), MarkerType.PartSpawn, "light", Part: "part_light"),
                    ],
                });
        for (int i = 0; i < houses; i++) Add($"house_{i:00}", "residential", 22 + i % 4);
        for (int i = 0; i < farms; i++) Add($"farm_{i:00}", "rural", 22 + i % 4);
        foreach (string name in more) Add(name, name.Contains("farm") ? "rural" : "residential", 24);
        return PrefabLibrary.Of(prefabs);

        void Add(string name, string district, int width)
        {
            PoiAccessTests.Write(_dir, name, PoiAccessTests.Blocks([.. Enumerable.Repeat("...aaaa".PadRight(width, '.'), 24)], null));
            prefabs.Add(new PrefabInfo(name, _dir, new Int3(width, 3, 24), -1, 2, 1, [district], null) { DuplicateRepeatDistance = 600 });
        }
    }

    private static World Land(int size = Size)
    {
        var world = TestWorlds.Flat(size, 60, roads: true);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++) world.Height[x, z] = World.MetresToHeight(60 + 5 * MathF.Sin(x / 170f) + 4 * MathF.Cos(z / 130f));
        world.Biomes = new IndexedLayer(new Grid<byte>(size / 8, size / 8), [BiomeLayout.DesertColor]);
        return world;
    }

    private static GeneratorSettings Settings(int seed, bool organic, bool avoid)
    {
        var settings = new GeneratorSettings();
        settings.Towns.Seed = seed;
        settings.Towns.Rows = TownSiteStage.DefaultRows(Mixer);
        settings.Towns.Organic = organic;
        settings.Towns.AvoidRepeats = avoid;
        return settings;
    }

    /// <summary>The town sites stage, planned and built.</summary>
    private (World World, GeneratorSettings Settings) Built(PrefabLibrary library, int seed, bool organic)
    {
        var world = Land();
        var settings = Settings(seed, organic, avoid: false);
        var stages = new GeneratorStages(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, library, BiomeTable.Vanilla));
        Assert.True(_edits.Run(world, "Plan", s => stages.ReplanTowns(s, Cancel)));
        Assert.True(_edits.Run(world, "Build", s => stages.Towns(s, cancel: Cancel)));
        return (world, settings);
    }

    // The fingerprints are those of the code before the option.
    [Theory]
    [InlineData(1, false, "BDDA0A39738CEA4B63947F243AB59678805F71F1EB250818AC281EF84009F48B", "3CD765146FA536DC6109497762C4C941071B0319312753A7D9042E939C4DBA3A")]
    [InlineData(2, false, "2F8468F87C0D6F4FF47CB301495B90B89A7275B26D3A2B7300211D53E026B1F4", "DEFB6ED887599380F5D513D561F986015F9511F0CB3A1247B160F15AE4AB6BC3")]
    [InlineData(1, true, "58CDFFDE9FEC3F1FBEC18A12C445F953D5293A19E86C716F17E1CB199DD8A15D", "B4E1BC702A422B496D90FCB7FE15F8C8E5E2DC720CF8A9BFBFAF74BD59B6A026")]
    [InlineData(2, true, "8B0C102A6B29E6BA5AB74D44C44AB4E0DBE9741B2BED85AAEB1A4F941A318336", "AAF199AF1D97448F68EC7DD69225E356C40C138BDE9156515B45990ACCBCAA38")]
    [InlineData(3, true, "740F6933C44FD11C68842B347789B21F4867C6D07AC4A994C62247890B2F2DCF", "C94D75D10F26C1B7C8DDCB7ABB4003046AB756144FA763A67A552E337E649CC6")]
    public void Without_the_option_the_stage_builds_the_same_towns_as_before(int seed, bool organic, string prefabs, string heights)
    {
        var (world, settings) = Built(Library(20, 8), seed, organic);

        Assert.Equal(organic, settings.Sites.Any(s => s.Organic));
        SeededFingerprint.Check(GeneratorStage.TownSites, ("prefabs", SeededFingerprint.Record(world.Prefabs), prefabs),
            ("heights", SeededFingerprint.Raster(world.Height), heights));
    }

    private static readonly GridRect Box = new(600, 600, 1950, 1950);

    /// <summary>A town drawn with the Town tool, with its outskirts. The seed gives their method.</summary>
    private static TownPlan Drawn(World world, PrefabLibrary library, int seed, bool organic, bool avoid = false)
    {
        var town = TownGenerator.Plan(world, library, Mixer, BiomeTable.Vanilla, Box, new TownOptions(Town, seed) { Organic = organic, AvoidRepeats = avoid });
        if (organic) town.Outskirts = new OutskirtDraft(world, town, Box).Plan(library, Mixer, BiomeTable.Vanilla, Cancel);
        return town;
    }

    [Theory]
    [InlineData(1, false, "6DC685305B026F30C88414D587C60178E629267E08E3A5EF379BF2BA02BD1576")]
    [InlineData(1, true, "861BD4E94C0FB9B383EF3E6D5959611F35E52914370A4A940FAB3D63EF26B28B")]
    [InlineData(2, true, "EC78CA892E0779C51C0090784C2978ECE0B352F20274FFE55A90FFE4BBF4A0BA")]
    [InlineData(3, true, "A0181792FC1B2269EF102E12AC1FD756AD9EA902171703B290755E5277C5EB77")]
    [InlineData(4, true, "0FB13D37FA9BD7FBE74E8A77DA06B18C762E2DFA753F849492AA79DF0F18148E")]
    public void Without_the_option_the_tool_plans_the_same_town_as_before(int seed, bool organic, string prefabs)
    {
        var town = Drawn(Land(2560), Library(20, 8), seed, organic);

        SeededFingerprint.Check(GeneratorStage.TownSites, ("prefabs " + town.Outskirts?.Options.Method,
            SeededFingerprint.Record(town.Prefabs.Concat(town.Outskirts?.Lots.Select(l => l.Poi) ?? [])), prefabs));
    }

    // ---- one town ----

    /// <summary>The town's POIs in the order in which they were placed, the outskirts after the core.</summary>
    private static List<PrefabInstance> PoisOf(TownPlan town) =>
        [.. town.Prefabs.Where(p => IsPoi(p.Name)).Concat(town.Outskirts?.Lots.Select(l => l.Poi) ?? [])];

    private static bool IsPoi(string name) => name.Contains("house") || name.Contains("farm");

    /// <summary>The copies of each POI beyond the first, counted by name alone.</summary>
    private static int Repeats(IEnumerable<string> names) => names.Where(IsPoi).GroupBy(n => n).Sum(g => g.Count() - 1);

    private static int Unfilled(TownPlan town) =>
        town.Warnings.Where(w => w.EndsWith(" lots found no POI")).Sum(w => int.Parse(w.Split(' ')[0]));

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)] // Flow
    [InlineData(4, true)] // Buildings
    public void No_poi_repeats_while_another_fits(int seed, bool organic)
    {
        // The rules like these three better than any other POI, so without the option they come back at a distance.
        var library = Library(160, 60, "favourite_house_0", "favourite_house_1", "favourite_farm_0");
        var world = Land(2560);
        var off = Drawn(world, library, seed, organic);
        var on = Drawn(world, library, seed, organic, avoid: true);

        Assert.True(Repeats(PoisOf(off).Select(p => p.Name)) > 0);
        Assert.Equal(0, Repeats(PoisOf(on).Select(p => p.Name)));
        Assert.Equal(0, on.CountRepeats(library, on.Outskirts));
        Assert.Null(off.CountRepeats(library, off.Outskirts));
        if (!organic) return;
        Assert.NotEmpty(on.Outskirts!.Lots);
        Assert.Contains(on.Prefabs, p => IsPoi(p.Name));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void When_nothing_else_fits_the_poi_farthest_from_its_copies_repeats(int seed)
    {
        var library = Library(6, 4);
        var world = Land(2560);
        var town = Drawn(world, library, seed, organic: false, avoid: true);

        Assert.Equal(0, Unfilled(Drawn(world, library, seed, organic: false)));
        Assert.Equal(0, Unfilled(town));
        int repeats = 0;
        var placed = new Dictionary<string, List<Vector2>>();
        foreach (var poi in PoisOf(town))
        {
            var info = library.Find(poi.Name)!;
            var (width, depth) = info.Footprint(poi.Rotation);
            var at = new Vector2(poi.Position.X + width / 2f, poi.Position.Z + depth / 2f);
            float Nearest(string name) => placed[name].Min(p => Vector2.Distance(p, at));
            string kind = poi.Name[..^2];
            if (placed.ContainsKey(poi.Name))
            {
                repeats++;
                Assert.Equal(kind == "house_" ? 6 : 4, placed.Keys.Count(n => n.StartsWith(kind)));
                // The lot's middle, which the tool measures from, is within a few metres of the POI's.
                Assert.True(Nearest(poi.Name) > placed.Keys.Where(n => n.StartsWith(kind)).Max(Nearest) - 8, $"{poi.Name} repeats too near");
            }
            else placed[poi.Name] = [];
            placed[poi.Name].Add(at);
        }
        Assert.True(repeats > 20, $"{repeats} repeats");
        Assert.Equal(repeats, town.CountRepeats(library, null));
    }

    [Fact]
    public void A_poi_over_its_cap_in_the_world_repeats_only_when_no_other_fits()
    {
        var world = Land(2560);
        var both = Drawn(world, Library(1, 1, "capped_house", "capped_farm"), 1, organic: false, avoid: true);
        Assert.Single(both.Prefabs, p => p.Name == "capped_house");
        Assert.True(both.Prefabs.Count(p => p.Name == "house_00") > 10);

        // No lot stays empty for the cap, as without the option.
        var alone = Library(0, 0, "capped_house", "capped_farm");
        Assert.Equal(0, Unfilled(Drawn(world, alone, 1, organic: false)));
        var town = Drawn(world, alone, 1, organic: false, avoid: true);
        Assert.Equal(0, Unfilled(town));
        Assert.Equal(PoisOf(both).Count, PoisOf(town).Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void The_outskirts_get_as_many_pois_when_most_have_to_repeat(int seed)
    {
        var library = Library(40, 16);
        var world = Land(2560);
        var off = Drawn(world, library, seed, organic: true);
        var on = Drawn(world, library, seed, organic: true, avoid: true);

        int repeats = Repeats(PoisOf(on).Select(p => p.Name));
        Assert.True(repeats > 20, $"{repeats} repeats");
        Assert.InRange(on.Outskirts!.Lots.Count, off.Outskirts!.Lots.Count * 0.95, off.Outskirts.Lots.Count * 1.15);
        Assert.Equal(repeats, on.CountRepeats(library, on.Outskirts));
        Assert.Equal(PoisOf(on).Select(PlacedPrefab.Of).Select(Told), PoisOf(Drawn(world, library, seed, organic: true, avoid: true)).Select(PlacedPrefab.Of).Select(Told));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void The_pois_of_another_town_are_no_copies(int seed, bool organic)
    {
        var library = Library(40, 16);
        var alone = Drawn(Land(3072), library, seed, organic, avoid: true);
        var world = Land(3072);
        int i = 0;
        foreach (var info in library.All.Where(p => IsPoi(p.Name)))
            world.Prefabs.Add(new PrefabInstance { Name = info.Name, Position = new Int3(world.GridToWorld(2700 + i % 8 * 40), 60, world.GridToWorld(100 + i++ / 8 * 40)) });

        var beside = Drawn(world, library, seed, organic, avoid: true);

        Assert.Equal(PoisOf(alone).Select(PlacedPrefab.Of).Select(Told), PoisOf(beside).Select(PlacedPrefab.Of).Select(Told));
        Assert.Equal(alone.CountRepeats(library, alone.Outskirts), beside.CountRepeats(library, beside.Outskirts));
    }

    private static (string, int, int, int, int) Told(PlacedPrefab p) => (p.Name, p.X, p.Y, p.Z, p.Rotation);

    [Fact]
    public void Repeated_pois_are_told_with_their_copies_but_not_tiles_parts_or_traders()
    {
        var library = Library(3, 0);
        PrefabInstance At(string name, int x) => new() { Name = name, Position = new Int3(x, 60, 0) };
        PrefabInstance[] town = [At("house_00", 0), At("house_01", 1), At("HOUSE_00", 2), At("house_02", 3), At("house_01", 4), At("house_00", 5),
            At("trader_test", 6), At("trader_test", 7), At("part_light", 8), At("part_light", 9),
            At("rwg_tile_rural_cap", 10), At("rwg_tile_rural_cap", 11), At("not_installed", 12), At("not_installed", 13)];

        var repeated = RepeatedPois.In(town, library);

        Assert.Equal(["house_00", "house_01"], repeated.Select(r => r.Poi.Name));
        Assert.Equal([0, 2, 5], repeated[0].Copies.Select(p => p.Position.X));
        Assert.Equal([1, 4], repeated[1].Copies.Select(p => p.Position.X));
        Assert.Equal(3, RepeatedPois.Count(town, library));
        Assert.Equal(0, RepeatedPois.Count(town.Take(2), library));
    }

    // ---- the stage ----

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    public void The_stage_builds_the_repeats_its_plan_shows_and_counts_what_stands(int seed, bool organic)
    {
        var library = Library(40, 16, "favourite_house_0");
        var world = Land();
        var settings = Settings(seed, organic, avoid: true);
        settings.Towns.Traders = TraderMode.OnePerTown;
        var stages = new GeneratorStages(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, library, BiomeTable.Vanilla));
        IReadOnlyList<PlannedTown> plan = [];
        Assert.True(_edits.Run(world, "Plan", s => plan = stages.ReplanTowns(s, Cancel).Result.Towns));
        var shown = new Shown();
        stages.DraftOutskirts(plan)?.Plan(shown, Cancel);
        Assert.Equal(organic, shown.Outskirts.Count > 0);
        // Planned again for the map, as after an edit.
        var cells = TownCells.Build(world, BiomeTable.Vanilla, library, settings.TerrainPlan);
        Assert.Equal(plan.Select(t => PoisOf(t.Plan).Count), stages.PlanTowns(cells, settings.Sites, settings.Towns, Cancel).Select(t => PoisOf(t.Plan).Count));
        Assert.Equal(plan.SelectMany(t => t.Plan.Prefabs).Select(PlacedPrefab.Of).Select(Told),
            stages.PlanTowns(cells, settings.Sites, settings.Towns, Cancel).SelectMany(t => t.Plan.Prefabs).Select(PlacedPrefab.Of).Select(Told));

        TownBuildResult? built = null;
        Assert.True(_edits.Run(world, "Build", s => built = stages.Towns(s, cancel: Cancel).Result));

        // Every POI in the world is one of a town's: the cells tell which.
        int standing = settings.Sites.Sum(site => Repeats(world.Prefabs.Where(p => InTown(world, site, p)).Select(p => p.Name)));
        Assert.Equal(world.Prefabs.Count(p => IsPoi(p.Name)), settings.Sites.Sum(site => world.Prefabs.Count(p => IsPoi(p.Name) && InTown(world, site, p))));
        Assert.Equal(standing, built!.Repeats);
        // The map marks the same ones, with the first copy of each.
        var marked = TownPois.Of(world, library, settings).Repeated;
        Assert.Equal(standing, settings.Sites.Sum(site => Repeats(marked.Where(p => InTown(world, site, p)).Select(p => p.Name))));
        Assert.Equal(standing, plan.Sum(t => t.Plan.CountRepeats(library, shown.Outskirts.GetValueOrDefault(t))));
        Assert.Contains(world.Prefabs, p => p.Name == "trader_test");
        // Several towns have the same POIs.
        Assert.True(Repeats(world.Prefabs.Select(p => p.Name)) > standing);
        if (organic) Assert.True(standing > 0);
    }

    private static bool InTown(World world, TownSite site, PrefabInstance p) =>
        site.AllCells.Contains((world.WorldToGrid(p.Position.X + 10) / TownSiteStage.Cell, world.WorldToGrid(p.Position.Z + 10) / TownSiteStage.Cell));

    private sealed class Shown : IProgress<(PlannedTown Town, OutskirtPlan Outskirts)>
    {
        public Dictionary<PlannedTown, OutskirtPlan> Outskirts { get; } = new(ReferenceEqualityComparer.Instance);
        public void Report((PlannedTown Town, OutskirtPlan Outskirts) value) => Outskirts.Add(value.Town, value.Outskirts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Generate_all_uses_the_projects_setting_and_tells_the_count_only_with_it(bool avoid)
    {
        var world = Land();
        var settings = Settings(2, organic: true, avoid);
        string? summary = null;
        GeneratorRunner.Run(world, settings, new GeneratorData(StampLibrary.Empty, Mixer, Library(40, 16), BiomeTable.Vanilla), [GeneratorStage.TownSites], null,
            r => summary = r.Summary, cancel: Cancel);

        int repeats = settings.Sites.Sum(site => Repeats(world.Prefabs.Where(p => InTown(world, site, p)).Select(p => p.Name)));
        if (avoid) Assert.Contains($" traders, {ToolCardText.Repeats(repeats)} (seed ", summary);
        else Assert.DoesNotContain("repeat", summary);
    }

    // ---- settings and text ----

    [Fact]
    public void A_project_keeps_the_setting_and_an_old_one_loads_with_it_off()
    {
        var world = TestWorlds.Flat(1024);
        TownSiteOptions Reopened(bool avoid)
        {
            string path = Path.Combine(_dir, "repeats" + ProjectStore.Extension);
            var settings = new GeneratorSettings();
            settings.Towns.AvoidRepeats = avoid;
            ProjectStore.Save(world, path, new ProjectStore.ProjectSettings { Generator = settings });
            ProjectStore.Load(path, out var opened);
            return opened.Generator!.Towns;
        }

        Assert.True(Reopened(true).AvoidRepeats);
        Assert.False(Reopened(false).AvoidRepeats);
        // Off, it isn't saved, so a project without it is an old one.
        Assert.DoesNotContain("AvoidRepeats", JsonSerializer.Serialize(new TownSiteOptions()));
        Assert.False(JsonSerializer.Deserialize<TownSiteOptions>("""{"Seed":4,"Organic":true}""")!.AvoidRepeats);
        Assert.True(new TownSiteOptions { AvoidRepeats = true }.Clone().AvoidRepeats);
        Assert.False(JsonSerializer.Deserialize<TownPreset>("""{"Name":"Old","Organic":true}""")!.AvoidRepeats);
    }

    [Theory]
    [InlineData(0, "no POIs repeat")]
    [InlineData(1, "1 POI repeats")]
    [InlineData(12, "12 POIs repeat")]
    public void The_count_is_told_in_words(int repeats, string text)
    {
        Assert.Equal(text, ToolCardText.Repeats(repeats));
        Assert.Equal($"1 town planned: 4 street tiles, 9 POIs, 1 traders, {text}.", GenerateSettingsText.TownPlan(1, 4, 9, 1, [], repeats));
        var facts = new TownFactValues("Town", 4, 9, Tiles: 6, Pois: 20, Traders: 1, Parts: 3, Ground: 41, Replaced: 0, Roads: 0, RoadsOff: 0);
        Assert.Equal($"6 tiles · 20 POIs (1 trader) · 3 parts\n{text}\nGround 41 m", ToolCardText.Plain(ToolCardText.TownFacts(facts with { Repeats = repeats })));
    }
}
