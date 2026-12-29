using System.IO.Compression;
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

/// <summary>Removing generated roads while a Bridge tool bridge stands on them, then deleting the bridge (#842).</summary>
public sealed class BridgeOnStageRoadTests
{
    private const int Size = 768;

    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, [], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
    [
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        Shop,
    ]);
    private static readonly BridgeKit Kit = BridgeKit.From(Library)!;

    /// <summary>Along the test roads, which run east-west at z = 300.</summary>
    private static readonly BridgeLine Along = new(false, 300, 300, 8);

    /// <summary>Hills with a pond, one bridge list and the stages, as the app has them.</summary>
    private sealed class Site
    {
        public World World { get; } = TestWorlds.Flat(Size, roads: true, water: true);
        public GeneratorSettings Settings { get; } = new();
        public List<PlacedBridge> Bridges { get; } = [];
        public UndoStack Undo { get; } = new();
        public EditRunner Edits { get; }
        public GeneratorStages Stages { get; }

        public Site(bool hills = true)
        {
            for (int z = 0; hills && z < Size; z++)
                for (int x = 0; x < Size; x++)
                {
                    World.Height[x, z] = World.MetresToHeight(40 + 2.5f * MathF.Sin(x / 17f) + 1.5f * MathF.Cos(z / 9f));
                    if (x is >= 320 and < 350 && z is >= 270 and < 330) World.Water![x, z] = 39;
                }
            Edits = new EditRunner(Undo);
            var mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer/>"), Size);
            Stages = new GeneratorStages(World, Settings, new(StampLibrary.Empty, mixer, Library, BiomeTable.Vanilla), Bridges);
        }

        public void Run(string name, Action<EditSession> edit) => Assert.True(Edits.Run(World, name, edit));

        public void Highway(params Vector2[] points) => Run("Highway", s =>
        {
            s.TouchList(Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            Settings.PlacedRoads.Add(Lay(s, RoadType.Asphalt, points));
        });

        /// <summary>A wilderness POI at the end of its gravel road.</summary>
        public void Wilderness(params Vector2[] points) => Run("Wilderness", s =>
        {
            var pois = Settings.PlacedWilderness;
            s.TouchList(pois, p => p.Clone(), GridRect.Empty);
            s.TouchList(World.Prefabs, p => p.Clone(), GridRect.Empty);
            var end = points[^1];
            var pad = new GridRect((int)end.X, (int)end.Y - 15, (int)end.X + 30, (int)end.Y + 15);
            int ground = PrefabPlacer.MedianGround(World, pad);
            var shop = new PrefabInstance { Name = Shop.Name, Position = new(World.GridToWorld(pad.X0), ground, World.GridToWorld(pad.Z0)) };
            var poi = new WildernessPoi
            {
                Name = Shop.Name, X = shop.Position.X, Z = shop.Position.Z, Drawn = true,
                Order = 2 * pois.Count, RoadOrder = 2 * pois.Count + 1, Prefabs = [PlacedPrefab.Of(shop)],
            };
            var area = new GridRect(pad.X0 - 12, pad.Z0 - 12, pad.X1 + 12, pad.Z1 + 12);
            poi.Ground = GroundRecord.Capture(World, [area], () => PrefabPlacer.Flatten(World, pad, ground, 10, s, library: Library));
            World.Prefabs.Add(shop);
            poi.Road = Lay(s, RoadType.Gravel, points);
            pois.Add(poi);
        });

        /// <summary>A highway this many metres off the flat ground.</summary>
        public void WideHighway(float radius, float rise, params Vector2[] points) => Run("Highway", s =>
        {
            s.TouchList(Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            Settings.PlacedRoads.Add(Lay(s, RoadType.Asphalt, points, radius, rise));
        });

        private HighwayRoad Lay(EditSession session, RoadType type, Vector2[] points, float radius = 5, float rise = 0)
        {
            var road = new HighwayRoad { Type = type };
            var path = new RoadPath([.. points], type, radius);
            return GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
                new RoadLayer(World, Library, session, captures, BuildCounter.None).Lay(road, path, line, [.. RoadOp.HeightProfile(World, line, type).Select(h => h + rise)]);
                return road;
            });
        }

        /// <summary>Builds a bridge and checks that it changed ground the roads had changed.</summary>
        public PlacedBridge Bridge(BridgeLine line, int? y = null)
        {
            var before = Take();
            PlacedBridge made = null!;
            Run("Bridge", s => made = BridgeTool.Add(World, Kit, Bridges, line, y ?? BridgeTool.AutoY(World, line), s));
            Assert.Contains(Enumerable.Range(0, Size * Size), i => before.Roads[i] != 0 && World.Height.Data[i] != before.Height[i]);
            return made;
        }

        /// <summary>Builds a bridge that may leave the roads under it as they are.</summary>
        public PlacedBridge Build(BridgeLine line, int? y = null, bool old = false)
        {
            PlacedBridge made = null!;
            Run("Bridge", s => made = BridgeTool.Add(World, Kit, Bridges, line, y ?? BridgeTool.AutoY(World, line), s));
            if (old) made.StartRampLength = made.EndRampLength = null;
            return made;
        }

        public void Remove(GeneratorStage stage) => Run("Remove", s => Stages.Remove(stage, s));

        public void Delete(PlacedBridge bridge) => Run("Delete bridge", s => BridgeTool.Remove(World, Bridges, bridge, s, Library, Settings));

        public Copy Take() => new([.. World.Height.Data], [.. World.Roads!.Data], [.. World.Water!.Data],
            [.. World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation))]);

        public void AssertSame(Copy expected)
        {
            Assert.True(expected.Height.AsSpan().SequenceEqual(World.Height.Data), "The heights differ.");
            Assert.True(expected.Roads.AsSpan().SequenceEqual(World.Roads!.Data), "The road paint differs.");
            Assert.True(expected.Water.AsSpan().SequenceEqual(World.Water!.Data), "The water differs.");
            Assert.Equal(expected.Prefabs, World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
        }
    }

    private sealed record Copy(ushort[] Height, byte[] Roads, byte[] Water, List<(string, Int3, int)> Prefabs);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Heightmap_import_keeps_the_ramps_road_when_the_organic_town_goes(bool legacy)
    {
        var s = new Site(hills: false);
        var area = new GridRect(40, 265, 720, 335);
        var plan = new OutskirtPlan { Options = new(OutskirtMethod.Flow, new("town", [], false, false, null, 0), 1) };
        plan.Streets.Add(new(Straight(false), [40, 40], 5, RoadType.Asphalt));
        s.Run("Build organic town", e =>
        {
            var ground = GroundRecord.Capture(s.World, [area], () => OutskirtBuilder.Apply(s.World, Library, plan, e));
            e.TouchList(s.Settings.Sites, t => t.Clone(), area);
            s.Settings.Sites.Add(new TownSite
            {
                Township = "town", Cells = [[1, 1]], Built = true, Outskirts = new() { Area = area, Ground = ground },
            });
        });
        var bridge = s.Build(Along, 47);
        var ramps = RampRoad(bridge);
        if (legacy) bridge.StartRampLength = bridge.EndRampLength = null;
        // A shop beside the street stays, and mustn't put its old level into the new ground.
        s.Run("Place shop", e =>
        {
            e.TouchList(s.World.Prefabs, p => p.Clone(), GridRect.Empty);
            s.World.Prefabs.Add(new() { Name = Shop.Name, Position = new(s.World.GridToWorld(100), 44, s.World.GridToWorld(312)) });
            PrefabPlacer.Flatten(s.World, new(100, 312, 130, 342), 44, PrefabPlacer.PoiBlend, e, library: Library);
        });
        var built = s.Take();
        var imported = TestWorlds.Flat(Size, metres: 65).Height;
        imported[5, 9] = World.MetresToHeight(62);

        s.Run("Import Heightmap", e => HeightmapFile.ApplyImported(s.World, imported, s.Settings, Library, e, s.Bridges));

        Assert.Equal(imported.Data, s.World.Height.Data);
        Assert.False(Assert.Single(s.Settings.Sites).Built);
        Assert.NotEmpty(ramps);
        for (int i = 0; i < Size * Size; i++)
        {
            bool ramp = ramps.Contains(i);
            Assert.True(!ramp || RoadPaint.IsRoad(built.Roads[i]), $"Ramp cell {i % Size}, {i / Size} was never painted.");
            Assert.True(s.World.Roads!.Data[i] == (ramp ? built.Roads[i] : 0), $"Paint at {i % Size}, {i / Size} is wrong (ramp: {ramp}).");
        }
        s.Delete(bridge);
        Assert.All(s.World.Roads!.Data, p => Assert.Equal(0, p));
        Assert.Equal(imported.Data, s.World.Height.Data);
        Assert.NotNull(s.Undo.Undo());
        Assert.NotNull(s.Undo.Undo());
        Assert.True(Assert.Single(s.Settings.Sites).Built);
        Assert.Equal(legacy, Assert.Single(s.Bridges).StartRampLength is null);
        s.AssertSame(built);
    }

    [Fact]
    public void Heightmap_import_remembers_legacy_ramps_on_a_highway_without_a_town()
    {
        var s = new Site(hills: false);
        s.WideHighway(9, 0, Straight(false));
        var bridge = s.Build(Along, 47);
        var ramp = RampRoad(bridge);
        var built = s.Take();
        bridge.StartRampLength = bridge.EndRampLength = null;
        var imported = TestWorlds.Flat(Size, metres: 65).Height;

        s.Run("Import Heightmap", e => HeightmapFile.ApplyImported(s.World, imported, s.Settings, Library, e, s.Bridges));
        s.Remove(GeneratorStage.Highways);

        Assert.Equal(imported.Data, s.World.Height.Data);
        foreach (int i in ramp)
            Assert.True(built.Roads[i] == s.World.Roads!.Data[i], $"Ramp paint is missing at {i % Size}, {i / Size}.");
        s.Delete(bridge);
        Assert.All(s.World.Roads!.Data, p => Assert.Equal(0, p));
        Assert.Equal(imported.Data, s.World.Height.Data);
    }

    [Theory]
    [InlineData(GeneratorStage.Wilderness, false)]
    [InlineData(GeneratorStage.Wilderness, true)]
    [InlineData(GeneratorStage.Highways, false)]
    [InlineData(GeneratorStage.Highways, true)]
    public void Deleting_a_bridge_after_its_road_was_removed_puts_back_the_ground_from_before_the_road(GeneratorStage stage, bool across)
    {
        var s = new Site();
        var original = s.Take();
        if (stage == GeneratorStage.Highways) s.Highway(new(120, 300), new(640, 300));
        else s.Wilderness(new(120, 300), new(640, 300));
        var road = s.Take();
        var bridge = s.Bridge(across ? new(true, 380, 312, 8) : Along);
        var built = s.Take();

        s.Remove(stage);

        // The bridge stands as it was, and nothing is left of the road beside it.
        var banks = AssertRampsAndBanks(s, bridge, original, built);
        for (int i = 0; i < Size * Size; i++)
        {
            if (banks.Contains(i)) continue;
            // Where the ramp's bank ran on over the road's own bank, the old ground is back.
            if (BesideRamp(bridge, i) && s.World.Height.Data[i] == original.Height[i] && s.World.Roads!.Data[i] == original.Roads[i]) continue;
            bool bridges = built.Height[i] != road.Height[i] || built.Roads[i] != road.Roads[i];
            if (bridges && (s.World.Height.Data[i] != built.Height[i] || s.World.Roads!.Data[i] != built.Roads[i])
                || !bridges && (s.World.Height.Data[i] != original.Height[i] || s.World.Roads!.Data[i] != original.Roads[i]))
                Assert.Fail($"Cell {i % Size}, {i / Size} is wrong while the bridge stands.");
        }
        Assert.All(bridge.Prefabs, p => Assert.Contains(s.World.Prefabs, p.Matches));

        s.Delete(bridge);
        s.AssertSame(original);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_wilderness_road_over_a_highway_under_one_bridge_goes_back_all_the_way(bool wildernessFirst)
    {
        var s = new Site();
        var original = s.Take();
        s.Highway(new(120, 300), new(640, 300));
        s.Highway(new(340, 120), new(340, 600));
        var highways = s.Take();
        s.Wilderness(new(120, 290), new(350, 306), new(600, 296));
        var bridge = s.Bridge(Along);

        if (wildernessFirst)
        {
            s.Remove(GeneratorStage.Wilderness);
            s.Remove(GeneratorStage.Highways);
        }
        else s.Remove(GeneratorStage.Highways);
        s.Delete(bridge);
        s.AssertSame(original);

        // With only the wilderness removed, the highways stay as they were.
        while (s.Undo.UndoName != "Bridge") s.Undo.Undo();
        s.Remove(GeneratorStage.Wilderness);
        s.Delete(s.Bridges.Single());
        s.AssertSame(highways);
    }

    /// <summary>A town of one tile far from the bridges, in place of organic ones with these streets.</summary>
    private static TownPlan TownFor(params HighwayRoad[] streets)
    {
        var plan = new TownPlan
        {
            Township = new("town", [], false, false, null, 0), Ground = 41,
            Replaced = [.. streets.Select(r => new TownOutskirts { Area = new(100, 250, 650, 350), Ground = r.Ground })],
        };
        plan.Tiles.Add(new TownTile(0, 0, 500, 550));
        return plan;
    }

    /// <summary>Two streets of replaced organic towns (#956), side by side so that their banks and the ramp's overlap.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_bridge_on_the_streets_of_two_towns_puts_back_the_ground_from_before_both_once_they_are_replaced(bool between)
    {
        var clean = new Site();
        clean.Run("Town", e => TownGenerator.Apply(clean.World, Library, TownFor(), e));
        var s = new Site();
        s.Highway(new(120, 300), new(640, 300));
        if (between) s.Bridge(Along);
        s.Highway(new(120, 317), new(640, 317));
        if (!between) s.Bridge(Along);
        var streets = s.Settings.PlacedRoads.ToArray();
        s.Settings.PlacedRoads.Clear();
        var before = s.Take();
        var ramps = RampRoad(s.Bridges[0]);

        s.Run("Town", e => TownGenerator.Apply(s.World, Library, TownFor(streets), e, new BridgeOwners(s.Bridges, null)));

        int changed = ramps.Count(i => (before.Roads[i], before.Height[i]) != (s.World.Roads!.Data[i], s.World.Height.Data[i]));
        Assert.True(changed == 0, $"{changed} cells of the ramps changed");
        s.Delete(s.Bridges.Single());
        s.AssertSame(clean.Take());
    }

    [Fact]
    public void A_ramp_lays_no_bank_where_a_prefab_of_the_replaced_town_stood()
    {
        var s = new Site();
        var original = s.Take();
        s.Highway(new(120, 300), new(640, 300));
        // A POI beside the street, where the ramp's bank would be.
        var shop = new PrefabInstance { Name = Shop.Name, Position = new(s.World.GridToWorld(255), 40, s.World.GridToWorld(308)) };
        s.World.Prefabs.Add(shop);
        var under = new GridRect(255, 308, 285, 338);
        var street = s.Take();
        s.Bridge(Along);
        var before = s.Take();
        var cells = Enumerable.Range(0, Size * Size).Where(i => under.Contains(i % Size, i / Size) && street.Height[i] != original.Height[i]).ToList();
        Assert.True(cells.Count > 50);
        Assert.All(cells, i => Assert.Equal(street.Height[i], before.Height[i]));
        var plan = TownFor(s.Settings.PlacedRoads[0]);
        plan.Removed.Add(shop);
        s.Settings.PlacedRoads.Clear();

        s.Run("Town", e => TownGenerator.Apply(s.World, Library, plan, e, new BridgeOwners(s.Bridges, null)));

        Assert.DoesNotContain(shop, s.World.Prefabs);
        int wrong = cells.Count(i => s.World.Height.Data[i] != original.Height[i]);
        Assert.True(wrong == 0, $"{wrong} of {cells.Count} cells differ");
    }

    [Fact]
    public void Undo_of_the_removal_brings_back_the_bridge_records()
    {
        var s = new Site();
        var original = s.Take();
        s.Wilderness(new(120, 300), new(640, 300));
        var road = s.Take();
        var bridge = s.Bridge(Along);
        var built = s.Take();
        var records = bridge.Grounds.ToList();

        s.Remove(GeneratorStage.Wilderness);
        var removed = s.Take();
        Assert.NotEqual(records, s.Bridges.Single().Grounds);
        s.Undo.Undo();
        s.AssertSame(built);
        Assert.Equal(records, s.Bridges.Single().Grounds);

        s.Undo.Redo();
        s.AssertSame(removed);
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);

        s.Undo.Undo();
        s.Undo.Undo();
        s.Delete(s.Bridges.Single());
        s.AssertSame(road);
        s.Remove(GeneratorStage.Wilderness);
        s.AssertSame(original);
    }

    [Fact]
    public void A_stage_run_builds_the_bridge_again_without_keeping_the_road_it_took_out()
    {
        var s = new Site();
        var original = s.Take();
        s.World.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.ForestColor]);
        s.Highway(new(120, 300), new(640, 300));
        var highway = s.Take();
        s.Wilderness(new(120, 290), new(350, 306), new(600, 296));
        var bridge = s.Bridge(Along);

        // There are no wilderness prefabs here, so the run only takes the old ones out.
        StageRun<WildernessResult> run = null!;
        s.Run("Wilderness", session => run = s.Stages.Wilderness(session, cancel: TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), (run.Changes.Wilderness, run.Changes.BridgesRebuilt));
        var rebuilt = Assert.Single(s.Bridges);
        Assert.NotSame(bridge, rebuilt);
        s.Delete(rebuilt);
        s.AssertSame(highway);

        s.Undo.Undo();
        s.Remove(GeneratorStage.Highways);
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);
    }

    [Theory]
    [InlineData("012")]
    [InlineData("210")]
    [InlineData("102")]
    [InlineData("120")]
    public void Bridges_beside_and_over_each_other_on_one_road_put_it_all_back_in_any_delete_order(string order)
    {
        var s = new Site();
        var original = s.Take();
        s.Highway(new(60, 300), new(700, 300));
        s.Wilderness(new(120, 290), new(350, 306), new(600, 296));
        s.Bridge(new(false, 300, 200, 6));
        // The ramp of this one runs over the first one's.
        s.Bridge(new(true, 180, 312, 4));
        s.Bridge(new(false, 302, 440, 6));

        s.Remove(GeneratorStage.Highways);
        var bridges = s.Bridges.ToList();
        foreach (char c in order) s.Delete(bridges[c - '0']);
        s.AssertSame(original);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("10")]
    public void Road_paint_that_one_bridge_raised_and_a_newer_one_painted_over_goes_too(string order)
    {
        var s = new Site();
        var original = s.Take();
        s.Wilderness(new(120, 309), new(640, 309));
        var road = s.Take();
        // The footings reach past the deck, onto the road beside it.
        s.Bridge(new(false, 300, 200, 6), y: 46);
        var first = s.Take();
        s.Bridge(new(true, 213, 320, 4));
        Assert.Contains(Enumerable.Range(0, Size * Size), i => road.Roads[i] != 0 && first.Roads[i] == road.Roads[i]
            && first.Height[i] != road.Height[i] && s.World.Roads!.Data[i] != first.Roads[i]);

        s.Remove(GeneratorStage.Wilderness);
        var bridges = s.Bridges.ToList();
        foreach (char c in order) s.Delete(bridges[c - '0']);
        s.AssertSame(original);
    }

    /// <summary>The cells on the road of a ramp this long at each end of a bridge along x or z.</summary>
    private static HashSet<int> RampRoad(BridgeLine line, float startLength, float endLength)
    {
        var cells = new HashSet<int>();
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                float along = (line.AlongZ ? z : x) + 0.5f, across = (line.AlongZ ? x : z) + 0.5f - line.Line;
                bool atStart = along < line.Start;
                float length = atStart ? startLength : endLength, distance = atStart ? line.Start - along : along - line.End;
                float past = Math.Max(0, distance - length);
                if (length > 0 && distance > 0 && across * across + past * past <= 49) cells.Add(x + z * Size);
            }
        return cells;
    }

    /// <summary>
    /// Each ramp's road is as it was built, and the ground beside it slopes from the road to the ground from before the
    /// highways within a bank's width, with none of their paint. Returns the cells of the roads and banks.
    /// </summary>
    private static HashSet<int> AssertRampsAndBanks(Site s, PlacedBridge bridge, Copy original, Copy built)
    {
        var line = bridge.Where;
        var road = RampRoad(bridge);
        var cells = new HashSet<int>(road);
        foreach (int i in road)
            if (s.World.Roads!.Data[i] != built.Roads[i] || s.World.Height.Data[i] != built.Height[i])
                Assert.Fail($"Ramp cell {i % Size}, {i / Size} isn't as it was built.");
        foreach (bool atStart in new[] { true, false })
        {
            float length = (atStart ? bridge.StartRampLength : bridge.EndRampLength)!.Value;
            if (length == 0) continue;
            for (int i = 0; i < Size * Size; i++)
            {
                int x = i % Size, z = i / Size;
                float along = (line.AlongZ ? z : x) + 0.5f, across = (line.AlongZ ? x : z) + 0.5f - line.Line;
                float ahead = atStart ? line.Start - along : along - line.End;
                if (ahead < 0 && MathF.Abs(across) < 7) continue; // Under the deck.
                float nearest = Math.Clamp(ahead, 0.5f, length - 0.5f), past = ahead - Math.Clamp(ahead, 0, length);
                float fromEdge = MathF.Sqrt(across * across + past * past) - 7;
                if (road.Contains(i) || fromEdge >= 40) continue;
                int at = (int)(atStart ? line.Start - nearest : line.End + nearest);
                float ramp = Metres(built.Height[line.AlongZ ? line.Line + at * Size : at + line.Line * Size]);
                float before = Metres(original.Height[i]), now = Metres(s.World.Height.Data[i]);
                if (fromEdge >= Math.Clamp(2 * MathF.Abs(before - ramp) + 5, 10, 40)) continue;
                cells.Add(i);
                if (s.World.Roads!.Data[i] != original.Roads[i]) Assert.Fail($"Paint is left at {x}, {z} beside the ramp.");
                if (now < Math.Min(before, ramp) - 0.05f || now > Math.Max(before, ramp) + 0.05f)
                    Assert.Fail($"The bank at {x}, {z} is at {now}, not between the ramp ({ramp}) and the old ground ({before}).");
                if (fromEdge < 1 && MathF.Abs(now - ramp) > 0.6f) Assert.Fail($"There is a step beside the ramp at {x}, {z}.");
            }
        }
        return cells;

        static float Metres(ushort raw) => World.HeightToMetres(raw);
    }

    /// <summary>Outside the ramps and their banks everything is as it was before the highways.</summary>
    private static void AssertOnlyRampsAndBanks(Site s, Copy original, Copy built, params PlacedBridge[] bridges)
    {
        var cells = bridges.SelectMany(b => AssertRampsAndBanks(s, b, original, built)).ToHashSet();
        for (int i = 0; i < Size * Size; i++)
            if (!cells.Contains(i) && (s.World.Height.Data[i] != original.Height[i] || s.World.Roads!.Data[i] != original.Roads[i]))
                Assert.Fail($"Something is left at {i % Size}, {i / Size}.");
    }

    /// <summary>Whether a cell is ahead of a deck end, or beside the deck past its footings, where a ramp's banks can reach.</summary>
    private static bool BesideRamp(PlacedBridge bridge, int cell)
    {
        var line = bridge.Where;
        float along = (line.AlongZ ? cell / Size : cell % Size) + 0.5f, across = MathF.Abs((line.AlongZ ? cell % Size : cell / Size) + 0.5f - line.Line);
        float ahead = Math.Max(line.Start - along, along - line.End);
        float length = (along < line.Start ? bridge.StartRampLength : bridge.EndRampLength)!.Value;
        return across < 47 && ahead < length + 47 && (ahead > 3 || ahead > -40 && across > 14);
    }

    private static HashSet<int> RampRoad(PlacedBridge b) => RampRoad(b.Where, b.StartRampLength ?? 0, b.EndRampLength ?? 0);

    /// <summary>Every ramp cell is as it was, and no other cell has road paint.</summary>
    private static void AssertOnlyRamps(Site s, Copy built, HashSet<int> ramps)
    {
        Assert.NotEmpty(ramps);
        for (int i = 0; i < Size * Size; i++)
        {
            bool ramp = ramps.Contains(i);
            if (ramp && built.Roads[i] == 0) Assert.Fail($"Ramp cell {i % Size}, {i / Size} was never painted.");
            if (s.World.Roads!.Data[i] != (ramp ? built.Roads[i] : 0) || ramp && s.World.Height.Data[i] != built.Height[i])
                Assert.Fail($"Cell {i % Size}, {i / Size} is wrong (ramp: {ramp}).");
        }
    }

    /// <summary>A highway along <paramref name="alongZ"/> at line 300, longer than the bridge and its ramps.</summary>
    private static Vector2[] Straight(bool alongZ, float from = 60, float to = 700) =>
        alongZ ? [new(300, from), new(300, to)] : [new(from, 300), new(to, 300)];

    [Theory]
    [InlineData(false, 5, 0, null, false)]
    [InlineData(true, 5, 0, null, false)]
    [InlineData(false, 9, 0, null, false)]
    [InlineData(true, 9, 0, null, true)]
    [InlineData(false, 5, 0, null, true)]
    [InlineData(false, 9, 4, null, false)]
    [InlineData(true, 9, -4, null, false)]
    // The deck is 6 m up, so an old record's ramps are longer than the shortest one.
    [InlineData(false, 9, 0, 34, true)]
    [InlineData(true, 5, 0, 34, true)]
    public void A_ramp_that_looks_like_the_highway_under_it_keeps_all_its_road(bool alongZ, float radius, float rise, int? y, bool old)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(radius, rise, Straight(alongZ));
        var line = new BridgeLine(alongZ, 300, 300, 8);
        var lengths = Lengths(line, y);
        var bridge = s.Build(line, y, old);
        var built = s.Take();
        var ramps = RampRoad(line, lengths.Start, lengths.End);
        var records = bridge.Grounds.ToList();

        s.Remove(GeneratorStage.Highways);
        var removed = s.Take();
        AssertOnlyRamps(s, built, ramps);

        s.Undo.Undo();
        s.AssertSame(built);
        Assert.Equal(records, s.Bridges.Single().Grounds);
        s.Undo.Redo();
        s.AssertSame(removed);
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);

        (float Start, float End) Lengths(BridgeLine at, int? deck)
        {
            var plan = new BridgePlan(Kit, at.AlongZ, at.Line, at.Start, at.Pieces, deck ?? BridgeTool.AutoY(s.World, at));
            return (BridgeTool.PlanRamp(s.World, plan, true)!.Length, BridgeTool.PlanRamp(s.World, plan, false)!.Length);
        }
    }

    [Fact]
    public void A_ramp_keeps_its_road_when_the_highway_record_has_no_entry_for_unchanged_heights()
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(5, 0, Straight(false));
        // As v2.4.0 saved it: on flat ground, road entries only.
        var road = s.Settings.PlacedRoads.Single();
        road.Ground = RoadEntries(road.Ground);
        var bridge = s.Build(Along);
        var built = s.Take();

        s.Remove(GeneratorStage.Highways);
        AssertOnlyRamps(s, built, RampRoad(bridge));
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);

        static byte[] RoadEntries(byte[] ground)
        {
            using var reader = new BinaryReader(new DeflateStream(new MemoryStream(ground), CompressionMode.Decompress));
            using var ms = new MemoryStream();
            using (var writer = new BinaryWriter(new DeflateStream(ms, CompressionLevel.Optimal)))
            {
                while (reader.ReadByte() is not 0 and var kind)
                {
                    var header = reader.ReadBytes(12);
                    var values = reader.ReadBytes(BitConverter.ToInt32(header, 8) * (kind == 4 ? 4 : 2));
                    if (kind != 5) continue;
                    writer.Write(kind);
                    writer.Write(header);
                    writer.Write(values);
                }
                writer.Write((byte)0);
            }
            return ms.ToArray();
        }
    }

    [Theory]
    [InlineData(5, 4)]
    [InlineData(9, 4)]
    [InlineData(9, -4)]
    [InlineData(9, 10)]
    public void The_ground_beside_a_ramp_on_a_raised_highway_has_no_step(float radius, float rise)
    {
        var s = new Site(hills: false);
        s.WideHighway(radius, rise, Straight(false));
        var bridge = s.Build(Along);
        float before = Steepest();
        s.Remove(GeneratorStage.Highways);
        float after = Steepest();
        Assert.True(after <= before + 0.02f, $"There is a step of {after} m beside the ramp, up from {before} m.");

        float Steepest()
        {
            float worst = 0;
            for (int x = bridge.Start - (int)bridge.StartRampLength!; x < bridge.Start; x++)
                for (int z = 240; z < 360; z++)
                    worst = Math.Max(worst, MathF.Abs(World.HeightToMetres(s.World.Height[x, z + 1]) - World.HeightToMetres(s.World.Height[x, z])));
            return worst;
        }
    }

    [Theory]
    // Across the ramp, beside it, and both, so one cell of the bank has two highways under it.
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Raised_highways_across_and_beside_a_ramp_leave_only_its_own_bank(bool across, bool beside)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        if (across) s.WideHighway(9, 4, new(280, 120), new(280, 600));
        if (beside) s.WideHighway(9, 4, new(60, 318), new(700, 318));
        var bridge = s.Build(Along);
        var built = s.Take();

        s.Remove(GeneratorStage.Highways);
        var removed = s.Take();
        AssertOnlyRampsAndBanks(s, original, built, bridge);
        s.Undo.Undo();
        s.AssertSame(built);
        s.Undo.Redo();
        s.AssertSame(removed);
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);
    }

    [Fact]
    public void A_raised_highway_beside_a_ramp_level_with_the_ground_leaves_no_berm()
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(5, 4, new(60, 325), new(700, 325));
        var bridge = s.Build(Along, 28);
        var built = s.Take();
        Assert.Equal(original.Height[280 + 300 * Size], built.Height[280 + 300 * Size]);
        Assert.NotEqual(original.Height[280 + 312 * Size], built.Height[280 + 312 * Size]);

        s.Remove(GeneratorStage.Highways);
        Assert.True(original.Height.AsSpan().SequenceEqual(s.World.Height.Data), "Some of the highway's ground is left.");
        AssertOnlyRamps(s, built, RampRoad(bridge));
        s.Delete(bridge);
        s.AssertSame(original);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_older_record_on_uneven_ground_keeps_nothing_past_its_ramps_tip(bool roadDrawnOn)
    {
        var s = new Site();
        // A highway across the line, just past the round tip of the start's ramp.
        s.WideHighway(5, 0, new(244, 120), new(244, 600));
        var bridge = s.Build(Along, 32);
        float length = bridge.StartRampLength!.Value, end = bridge.EndRampLength!.Value;
        Assert.InRange(Along.Start - length - 7 - 249, 0, 3);
        if (roadDrawnOn)
            s.Run("Road", e => RoadOp.Draw(s.World, new RoadPath([new(Along.End + end, 300), new(Along.End + end + 60, 300)], RoadType.Asphalt, 5), e));
        var built = s.Take();
        bridge.StartRampLength = bridge.EndRampLength = null;

        s.Remove(GeneratorStage.Highways);
        Assert.Equal((length, end), (bridge.StartRampLength, bridge.EndRampLength));
        var ramps = RampRoad(bridge);
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Along.Start; x++)
                Assert.Equal(ramps.Contains(x + z * Size) ? built.Roads[x + z * Size] : 0, s.World.Roads![x, z]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(34)]
    public void Highways_end_to_end_under_an_older_record_leave_its_whole_ramps(int? y)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        // They meet under each ramp, and one more crosses it.
        s.WideHighway(9, 0, new(60, 300), new(285, 300));
        s.WideHighway(9, 0, new(285, 300), new(390, 300));
        s.WideHighway(9, 0, new(390, 300), new(700, 300));
        s.WideHighway(5, 0, new(290, 120), new(290, 600));
        var bridge = s.Build(Along, y);
        var ramps = RampRoad(bridge);
        bridge.StartRampLength = bridge.EndRampLength = null;
        var built = s.Take();

        s.Remove(GeneratorStage.Highways);
        AssertOnlyRamps(s, built, ramps);
        s.Undo.Undo();
        Assert.Null(s.Bridges.Single().StartRampLength);
        s.Undo.Redo();
        s.Delete(s.Bridges.Single());
        s.AssertSame(original);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("10")]
    public void A_ramp_under_a_newer_bridges_deck_keeps_its_road(string order)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(5, 0, Straight(false));
        var older = s.Build(Along);
        s.Build(new(true, 387, 264, 8), 36);
        var built = s.Take();

        s.Remove(GeneratorStage.Highways);
        foreach (int i in RampRoad(older)) Assert.Equal((built.Roads[i], built.Height[i]), (s.World.Roads!.Data[i], s.World.Height.Data[i]));
        var bridges = s.Bridges.ToList();
        foreach (char c in order) s.Delete(bridges[c - '0']);
        s.AssertSame(original);
    }

    [Fact]
    public void A_highway_cell_raised_before_the_bridge_keeps_the_ramps_paint()
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(9, 0, Straight(false));
        int raised = 285 + 304 * Size;
        s.Run("Edit", e =>
        {
            e.Touch(s.World.Height, new GridRect(280, 300, 290, 310));
            s.World.Height.Data[raised] += 2 * 257;
        });
        var bridge = s.Build(Along, 28);
        var built = s.Take();
        Assert.Equal(original.Height[raised], built.Height[raised]);

        s.Remove(GeneratorStage.Highways);
        AssertOnlyRamps(s, built, RampRoad(bridge));
        s.Delete(bridge);
        original.Height[raised] += 2 * 257;
        s.AssertSame(original);
    }

    [Fact]
    public void Paint_and_ground_changed_after_the_bridge_are_not_handed_on()
    {
        var s = new Site(hills: false);
        s.WideHighway(5, 0, Straight(false));
        s.Build(Along);
        int erased = 280 + 300 * Size, raised = 285 + 300 * Size;
        s.Run("Edit", e =>
        {
            e.Touch(s.World.Roads!, new GridRect(270, 290, 290, 310));
            e.Touch(s.World.Height, new GridRect(270, 290, 290, 310));
            s.World.Roads!.Data[erased] = 0;
            s.World.Height.Data[raised] += 300;
        });
        var edited = s.Take();
        s.Remove(GeneratorStage.Highways);
        Assert.Equal(0, s.World.Roads!.Data[erased]);
        s.Delete(s.Bridges.Single());
        Assert.Equal(0, s.World.Roads!.Data[erased]);
        Assert.Equal(edited.Height[raised], s.World.Height.Data[raised]);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("10")]
    public void Bridges_whose_ramps_share_flat_ground_each_keep_their_road(string order)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        s.WideHighway(5, 0, Straight(false));
        // The end ramp of the first and the start ramp of the second lie over each other.
        s.Build(new(false, 300, 150, 6));
        var first = s.Take();
        s.Build(new(false, 300, 244, 6));
        var built = s.Take();
        var bridges = s.Bridges.ToList();
        var roads = bridges.Select(RampRoad).ToList();

        s.Remove(GeneratorStage.Highways);
        AssertOnlyRamps(s, built, [.. roads[0], .. roads[1]]);
        s.Delete(bridges[order[0] - '0']);
        AssertOnlyRamps(s, order == "01" ? built : first, roads[order[1] - '0']);
        s.Delete(bridges[order[1] - '0']);
        s.AssertSame(original);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_ramp_keeps_its_road_when_an_older_bridge_under_it_moves_or_goes(bool move)
    {
        var s = new Site(hills: false);
        var original = s.Take();
        var older = s.Build(new(false, 300, 150, 6));
        var newer = s.Build(new(false, 300, 244, 6));
        var built = s.Take();
        if (move) s.Run("Move", e => BridgeTool.Replace(s.World, Kit, s.Bridges, older, new(false, 600, 150, 6), older.Y, e));
        else s.Delete(older);

        foreach (int i in RampRoad(newer)) Assert.Equal(built.Roads[i], s.World.Roads!.Data[i]);
        if (!move) AssertOnlyRamps(s, built, RampRoad(newer));
        foreach (var bridge in s.Bridges.ToList()) s.Delete(bridge);
        s.AssertSame(original);
    }

    [Fact]
    public void A_ramp_keeps_its_shoulder_when_the_wilderness_road_under_it_goes()
    {
        var s = new Site(hills: false);
        var original = s.Take();
        // The gravel road runs under the ramp's gravel shoulder.
        s.Wilderness(new(120, 304), new(640, 304));
        var bridge = s.Build(Along);
        var built = s.Take();
        s.Remove(GeneratorStage.Wilderness);
        AssertOnlyRamps(s, built, RampRoad(bridge));
        s.Delete(bridge);
        s.AssertSame(original);
    }

    [Fact]
    public void A_bridge_with_one_ramp_and_one_that_stops_at_a_prefab_keep_their_road()
    {
        var s = new Site(hills: false);
        s.World.Prefabs.Add(new PrefabInstance { Name = Shop.Name, Position = new(World_(350), 41, World_(320)) });
        var original = s.Take();
        s.WideHighway(9, 0, new(1, 300), new(760, 300));
        // This end is at the edge of the world, and the other ramp stops at the shop beside it.
        var bridge = s.Build(new(false, 300, 0, 37));
        Assert.Equal(0, bridge.StartRampLength);
        Assert.InRange(bridge.EndRampLength!.Value, 1, 29);
        var built = s.Take();
        s.Remove(GeneratorStage.Highways);
        AssertOnlyRamps(s, built, RampRoad(bridge));
        s.Delete(bridge);
        s.AssertSame(original);

        int World_(int grid) => s.World.GridToWorld(grid);
    }

    [Fact]
    public void A_placed_group_beside_the_road_and_the_bridge_stays_level_and_leaves_nothing_behind()
    {
        var s = new Site();
        var definition = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test", [new(Shop.Name, new(0, 41, 0), 0)]), Library);
        s.Run("Place", session => new PoiGroupPlacer(s.World, Library).Place(definition, 340, 330, 0, session));
        var placed = s.Take();
        s.Wilderness(new(120, 300), new(640, 300));
        var bridge = s.Bridge(Along);
        var site = PlacedGroupSites.Read(s.World, Library).Areas.ToArray();

        s.Remove(GeneratorStage.Wilderness);
        AssertLevel();
        s.Delete(bridge);
        AssertLevel();
        s.AssertSame(placed);

        void AssertLevel() => Assert.All(site, r => Assert.All(Enumerable.Range(r.X0, r.X1 - r.X0),
            x => Assert.Equal(s.World.Prefabs.First(p => p.Group is not null).Group!.Ground * 257, s.World.Height[x, r.Z0])));
    }
}
