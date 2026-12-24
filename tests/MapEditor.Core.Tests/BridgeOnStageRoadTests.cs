using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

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

        public Site()
        {
            for (int z = 0; z < Size; z++)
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

        private HighwayRoad Lay(EditSession session, RoadType type, Vector2[] points)
        {
            var road = new HighwayRoad { Type = type };
            var path = new RoadPath([.. points], type, 5);
            return GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
                new RoadLayer(World, Library, session, captures).Lay(road, path, line, RoadOp.HeightProfile(World, line, type));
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
        for (int i = 0; i < Size * Size; i++)
        {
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
