using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>Taking wilderness POIs and highways out from under a town that was built over them (#841).</summary>
public sealed class TownOverPoiTests
{
    private const int Size = 900;
    private const string TileName = "rwg_tile_downtown_cap";

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("<rwgmixer><township name=\"town\"/></rwgmixer>"), Size);
    private static readonly PrefabInfo Shop = new("shop", "POIs", new Int3(30, 12, 30), -1, 0, 0, [], null);
    private static readonly PrefabInfo StreetTile = new(TileName, "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null);
    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
    [
        Shop, StreetTile,
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
    ]);

    /// <summary>The town's tile covers x and z from 300 to 450.</summary>
    private static readonly TownTile Tile = new(2, 2);

    /// <summary>A slope to the east with small waves: 40 m in the middle of the tile, 47.5 m at its east edge.</summary>
    private sealed class Site
    {
        public World World { get; } = TestWorlds.Flat(Size, roads: true);
        public GeneratorSettings Settings { get; } = new();
        public List<PlacedBridge> Bridges { get; } = [];
        public UndoStack Undo { get; } = new();
        public EditRunner Edits { get; }
        public GeneratorStages Stages { get; }

        public Site()
        {
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++)
                    World.Height[x, z] = World.MetresToHeight(40 + (x - 375) * 0.1f + 0.5f * MathF.Sin(z / 9f));
            // Halfway down the slope beside the POI at (360, 360), which stands at 40 m: the blend makes this line exactly 41 m.
            for (int z = 360; z < 390; z++) World.Height[394, z] = World.MetresToHeight(42);
            World.Biomes = new IndexedLayer(new Grid<byte>(Size / 4, Size / 4), [BiomeLayout.ForestColor]);
            Edits = new EditRunner(Undo);
            Stages = new GeneratorStages(World, Settings, new(StampLibrary.Empty, Mixer, Library, BiomeTable.Vanilla), Bridges);
        }

        public void Run(string name, Action<EditSession> edit) => Assert.True(Edits.Run(World, name, edit));

        /// <summary>A POI with its south-west corner at (x, z) on ground level at its middle, and a gravel road if there are points for one.</summary>
        public void Poi(int x, int z, params Vector2[] road) => Run("Wilderness", s =>
        {
            var pois = Settings.PlacedWilderness;
            s.TouchList(pois, p => p.Clone(), GridRect.Empty);
            s.TouchList(World.Prefabs, p => p.Clone(), GridRect.Empty);
            var pad = new GridRect(x, z, x + 30, z + 30);
            int ground = PrefabPlacer.MedianGround(World, pad);
            var shop = new PrefabInstance
            {
                Name = Shop.Name, Position = new(World.GridToWorld(x), PrefabPlacer.PrefabY(Shop, ground), World.GridToWorld(z)),
            };
            var poi = new WildernessPoi
            {
                Name = Shop.Name, X = shop.Position.X, Z = shop.Position.Z, Drawn = true,
                Order = 2 * pois.Count, RoadOrder = 2 * pois.Count + 1, Prefabs = [PlacedPrefab.Of(shop)],
            };
            poi.Ground = GroundRecord.Capture(World, [new GridRect(x - 12, z - 12, x + 42, z + 42)],
                () => PrefabPlacer.Flatten(World, pad, ground, 10, s, library: Library));
            World.Prefabs.Add(shop);
            if (road.Length > 0) poi.Road = Lay(s, RoadType.Gravel, road);
            pois.Add(poi);
        });

        public void Highway(params Vector2[] points) => Run("Highway", s =>
        {
            s.TouchList(Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            Settings.PlacedRoads.Add(Lay(s, RoadType.Asphalt, points));
        });

        private HighwayRoad Lay(EditSession session, RoadType type, Vector2[] points)
        {
            var road = new HighwayRoad { Type = type };
            var path = new RoadPath([.. points], type, 5);
            return GroundCaptures.Run(captures =>
            {
                var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
                new RoadLayer(World, Library, session, captures, BuildCounter.None).Lay(road, path, line, RoadOp.HeightProfile(World, line, type));
                return road;
            });
        }

        public static PrefabInstance TileAt(World world, int ground) => new()
        {
            Name = TileName, Position = new(world.GridToWorld(Tile.X0), PrefabPlacer.PrefabY(StreetTile, ground), world.GridToWorld(Tile.Z0)),
        };

        /// <summary>Builds a town of one tile as the Town tool does. Without <paramref name="pin"/>, as versions before #841 did.</summary>
        public void Town(int ground, bool pin = true, params RoadPath[] links)
        {
            var plan = new TownPlan { Township = Mixer.Townships.First(t => t.Name == "town"), Ground = ground };
            plan.Tiles.Add(new TownTile(Tile.Cx, Tile.Cz));
            plan.Prefabs.Add(TileAt(World, ground));
            plan.Removed.AddRange(World.Prefabs.Where(p => PrefabPlacer.Footprint(World, p, Library) is var r
                && r.X0 < Tile.Cells.X1 && r.X1 > Tile.Cells.X0 && r.Z0 < Tile.Cells.Z1 && r.Z1 > Tile.Cells.Z0));
            plan.Roads.AddRange(links);
            Run("Town", s =>
            {
                if (pin) DrawnTown.Build(World, Library, plan, Tile.Cells, Settings, new BridgeOwners(Bridges, Settings.PlacedRoads), s);
                else TownGenerator.Apply(World, Library, plan, s);
            });
        }

        public void DeleteTown() => Run("Delete town", s =>
        {
            s.TouchList(World.Prefabs, p => p.Clone(), GridRect.Empty);
            World.Prefabs.RemoveAll(p => p.Name == TileName);
        });

        public void Remove(GeneratorStage stage) => Run("Remove", s => Stages.Remove(stage, s));

        public Copy Take() => new([.. World.Height.Data], [.. World.Roads!.Data],
            [.. World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation))], Records());

        private byte[][] Records() =>
            [.. Settings.PlacedWilderness.SelectMany(p => new[] { p.Ground, p.Road?.Ground ?? [] }), .. Settings.PlacedRoads.Select(r => r.Ground)];

        public void AssertSame(Copy expected)
        {
            Assert.True(expected.Height.AsSpan().SequenceEqual(World.Height.Data), "The heights differ.");
            Assert.True(expected.Roads.AsSpan().SequenceEqual(World.Roads!.Data), "The road paint differs.");
            Assert.Equal(expected.Prefabs, World.Prefabs.Select(p => (p.Name, p.Position, p.Rotation)));
            Assert.Equal(expected.Records, Records());
        }

        /// <summary>The town's tile, and with <paramref name="blend"/> also its blend, has its heights from <paramref name="built"/>, and
        /// everything past the blend is as in <paramref name="original"/>.</summary>
        public void AssertTownStaysAndTheRestGoesBack(Copy built, Copy original, bool blend = true)
        {
            for (int i = 0; i < Size * Size; i++)
            {
                float distance = DistanceToTile(i);
                if (distance == 0 || blend && distance < PrefabPlacer.StreetTileBlend && built.Roads[i] == 0 && !NearRoad(built, i))
                    Assert.True(built.Height[i] == World.Height.Data[i], $"The town's ground changed at {i % Size}, {i / Size}.");
                else if (distance >= PrefabPlacer.StreetTileBlend)
                    Assert.True(original.Height[i] == World.Height.Data[i] && original.Roads[i] == World.Roads!.Data[i],
                        $"The old ground isn't back at {i % Size}, {i / Size}.");
            }
        }

        private static bool NearRoad(Copy copy, int i)
        {
            const int reach = PrefabPlacer.RoadClearance;
            for (int z = Math.Max(0, i / Size - reach); z <= Math.Min(Size - 1, i / Size + reach); z++)
                if (copy.Roads.AsSpan(z * Size + Math.Max(0, i % Size - reach), 2 * reach + 1).ContainsAnyExcept((byte)0)) return true;
            return false;
        }
    }

    private sealed record Copy(ushort[] Height, byte[] Roads, List<(string, Int3, int)> Prefabs, byte[][] Records);

    private static float DistanceToTile(int i)
    {
        int x = i % Size, z = i / Size;
        int dx = Math.Max(0, Math.Max(Tile.Cells.X0 - x, x - Tile.Cells.X1 + 1)), dz = Math.Max(0, Math.Max(Tile.Cells.Z0 - z, z - Tile.Cells.Z1 + 1));
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>How many cells the stages moved that the town left at the height they had.</summary>
    private static int Matches(Copy original, Copy before, Copy built, Func<float, bool> distance) => Enumerable.Range(0, Size * Size)
        .Count(i => original.Height[i] != before.Height[i] && before.Height[i] == built.Height[i] && distance(DistanceToTile(i)));

    // The POI's ground is at 40 m: a town at 40 m has the height of its whole footprint, one at 41 m only crosses its slope.
    [Theory]
    [InlineData(40, false, false)]
    [InlineData(41, false, false)]
    [InlineData(40, true, false)]
    [InlineData(41, true, false)]
    [InlineData(40, false, true)]
    [InlineData(41, false, true)]
    public void Ground_under_a_town_stays_level_when_the_pois_go(int level, bool runAgain, bool pin)
    {
        var s = new Site();
        var original = s.Take();
        s.Poi(360, 360);
        s.Poi(600, 600);
        var pois = s.Take();
        s.Town(level, pin);
        var built = s.Take();
        int matches = Matches(original, pois, built, d => d == 0);
        Assert.True(level == 40 ? matches > 800 : matches is >= 30 and < 100, $"{matches} cells match");

        // There are no wilderness prefabs here, so the run only takes the old ones out.
        if (runAgain) s.Run("Wilderness", session => s.Stages.Wilderness(session, cancel: TestContext.Current.CancellationToken));
        else s.Remove(GeneratorStage.Wilderness);

        Assert.Empty(s.Settings.PlacedWilderness);
        s.AssertTownStaysAndTheRestGoesBack(built, original);
        var removed = s.Take();
        s.Undo.Undo();
        s.AssertSame(built);
        s.Undo.Undo();
        s.AssertSame(pois);
        s.Undo.Redo();
        s.AssertSame(built);
        s.Undo.Redo();
        s.AssertSame(removed);

        // Without the town, the POIs' ground comes back in full.
        while (s.Undo.UndoName != "Wilderness" || s.World.Prefabs.Any(p => p.Name == TileName)) s.Undo.Undo();
        s.Remove(GeneratorStage.Wilderness);
        Assert.Equal(original.Height, s.World.Height.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ground_under_a_town_stays_level_when_the_highways_go(bool pin)
    {
        var s = new Site();
        var original = s.Take();
        s.Highway(new(120, 380), new(780, 370));
        var highway = s.Take();
        s.Town(41, pin);
        var built = s.Take();
        Assert.True(Matches(original, highway, built, d => d == 0) > 0);

        s.Remove(GeneratorStage.Highways);

        s.AssertTownStaysAndTheRestGoesBack(built, original, blend: pin);
        Assert.Equal(original.Roads, s.World.Roads!.Data);
        s.Undo.Undo();
        s.AssertSame(built);
    }

    [Fact]
    public void The_blend_around_a_town_stays_when_a_poi_in_it_goes()
    {
        var s = new Site();
        var original = s.Take();
        s.Poi(458, 360);
        var pois = s.Take();
        s.Town(50);
        var built = s.Take();
        // The POI stands at the town's level, so the blend finds its ground right as it is.
        Assert.True(Matches(original, pois, built, d => d is > 0 and < PrefabPlacer.StreetTileBlend) > 800);

        s.Remove(GeneratorStage.Wilderness);
        s.AssertTownStaysAndTheRestGoesBack(built, original);
        s.Undo.Undo();
        s.AssertSame(built);
        s.Undo.Undo();
        s.AssertSame(pois);
    }

    [Fact]
    public void A_highway_under_a_poi_beside_the_town_goes_back_when_both_go()
    {
        var s = new Site();
        var original = s.Take();
        s.Highway(new(480, 120), new(480, 780));
        // Placed without levelling the ground, so it stands over the road.
        var shop = new PrefabInstance { Name = Shop.Name, Position = new(s.World.GridToWorld(465), PrefabPlacer.PrefabY(Shop, 50), s.World.GridToWorld(360)) };
        s.Run("Place", e => { e.TouchList(s.World.Prefabs, p => p.Clone(), GridRect.Empty); s.World.Prefabs.Add(shop); });
        s.Town(58);
        var built = s.Take();
        s.Run("Delete", e => { e.TouchList(s.World.Prefabs, p => p.Clone(), GridRect.Empty); s.World.Prefabs.RemoveAll(p => p.Name == Shop.Name); });

        s.Remove(GeneratorStage.Highways);

        int moved = 0;
        for (int z = 360; z < 390; z++)
            for (int x = 465; x < 495; x++)
            {
                int i = x + z * Size;
                if (built.Roads[i] == 0) continue;
                if (built.Height[i] != original.Height[i]) moved++;
                Assert.Equal(original.Height[i], s.World.Height.Data[i]);
            }
        Assert.True(moved > 0);
    }

    /// <summary>The build takes the generated POIs down before the towns, so only the others can get a steep bank.</summary>
    [Fact]
    public void The_plan_warns_only_about_pois_that_are_there_when_the_towns_are_built()
    {
        var s = new Site();
        s.Poi(465, 310);
        IReadOnlyList<string> Warned(params TownTile[] tiles)
        {
            var plan = new TownPlan { Township = Mixer.Townships.First(t => t.Name == "town"), Ground = 90 };
            plan.Tiles.AddRange(tiles);
            return [.. s.Stages.PoisTooClose([new PlannedTown(new TownSite(), plan)]).Select(p => $"{p.Cells.X0}, {p.Cells.Z0}, {p.Gap} m")];
        }

        Assert.Empty(Warned(Tile));

        var shop = new PrefabInstance { Name = Shop.Name, Position = new(s.World.GridToWorld(465), PrefabPlacer.PrefabY(Shop, 50), s.World.GridToWorld(400)) };
        s.World.Prefabs.Add(shop);
        Assert.Equal(["465, 400, 15 m"], Warned(Tile));

        // On a tile, which the build leaves out. The POI then stands beside the other one.
        shop.Position = shop.Position with { X = s.World.GridToWorld(460) };
        Assert.Equal(["460, 400, 10 m"], Warned(Tile, new TownTile(3, 2)));

        // Without a tile that another POI is on too, the POI is beside nothing.
        s.World.Prefabs.Add(new() { Name = Shop.Name, Position = shop.Position with { X = s.World.GridToWorld(320) } });
        Assert.Empty(Warned(Tile, new TownTile(3, 2)));
    }

    [Theory]
    [InlineData(58, false)]
    [InlineData(58, true)]
    [InlineData(40, false)]
    [InlineData(40, true)]
    public void The_level_ground_of_a_poi_beside_a_higher_or_lower_town_stays_with_the_slope_when_the_poi_goes(int level, bool deleted)
    {
        var s = new Site();
        var original = s.Take();
        s.Poi(465, 360);
        var pois = s.Take();
        s.Town(level);
        var built = s.Take();
        for (int z = 360; z < 390; z++)
            for (int x = 465; x < 495; x++) Assert.Equal(pois.Height[x + z * Size], built.Height[x + z * Size]);
        if (deleted) s.DeleteTown();

        s.Remove(GeneratorStage.Wilderness);
        s.AssertTownStaysAndTheRestGoesBack(built, original);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(41)]
    public void The_ground_of_a_deleted_town_stays_level_when_the_pois_go(int level)
    {
        var s = new Site();
        var original = s.Take();
        s.Poi(360, 360);
        s.Town(level);
        var built = s.Take();
        s.DeleteTown();

        s.Remove(GeneratorStage.Wilderness);
        s.AssertTownStaysAndTheRestGoesBack(built, original);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(41)]
    public void A_link_road_over_an_old_gravel_road_keeps_its_paint_when_the_poi_goes(int level)
    {
        var s = new Site();
        var original = s.Take();
        s.Poi(360, 360, new(390, 375), new(700, 375));
        // The town clears the paint in the tile, and its own gravel road starts a little inside it.
        var link = new RoadPath([new(435, 375), new(445, 250), new(445, 120)], RoadType.Gravel, 5);
        s.Town(level, links: link);
        var built = s.Take();
        var linkCells = Enumerable.Range(0, Size * Size).Where(i => DistanceToTile(i) == 0 && built.Roads[i] != 0).ToList();
        Assert.True(linkCells.Count > 50);

        s.Remove(GeneratorStage.Wilderness);

        Assert.All(linkCells, i => Assert.Equal(built.Roads[i], s.World.Roads!.Data[i]));
        for (int i = 0; i < Size * Size; i++)
            if (DistanceToTile(i) == 0) Assert.Equal(built.Height[i], s.World.Height.Data[i]);
            else if (i % Size >= Tile.Cells.X1 + PrefabPlacer.StreetTileBlend)
                Assert.True(original.Height[i] == s.World.Height.Data[i] && s.World.Roads!.Data[i] == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Ground_under_a_town_from_an_old_project_stays_level_when_a_bridge_ramp_on_it_goes(bool rebuild)
    {
        var s = new Site();
        // The POI stands at the town's level, by the tile's east edge.
        s.Poi(418, 360);
        s.Town(PrefabPlacer.GroundUnder(Shop, s.World.Prefabs.Single().Position.Y), pin: false);
        var kit = BridgeKit.From(Library)!;
        PlacedBridge bridge = null!;
        s.Run("Bridge", session => bridge = BridgeTool.Add(s.World, kit, s.Bridges, new BridgeLine(false, 375, 455, 8), 52, session));
        var built = s.Take();

        s.Remove(GeneratorStage.Wilderness);
        if (rebuild) s.Run("Rebuild", session => BridgeTool.RebuildEvery(s.World, kit, s.Bridges, session, generator: s.Settings));
        else s.Run("Delete bridge", session => BridgeTool.Remove(s.World, s.Bridges, bridge, session, Library, s.Settings));

        for (int i = 0; i < Size * Size; i++)
            if (DistanceToTile(i) == 0) Assert.True(built.Height[i] == s.World.Height.Data[i], $"The town's ground changed at {i % Size}, {i / Size}.");
    }

    [Fact]
    public void A_highway_that_ends_on_a_street_tile_leaves_no_paint_behind()
    {
        var s = new Site();
        s.Town(41);
        var built = s.Take();
        s.Highway(new(440, 375), new(780, 375));
        Assert.Contains(Enumerable.Range(0, Size * Size), i => DistanceToTile(i) == 0 && s.World.Roads!.Data[i] != 0);

        s.Remove(GeneratorStage.Highways);
        s.AssertSame(built);
    }

    [Fact]
    public void A_road_from_an_old_save_that_graded_into_a_street_tile_goes_back_to_the_tiles_level()
    {
        // Before v2.4.0, roads and POIs changed the ground of the tiles they met.
        var s = new Site();
        s.Town(41);
        var built = s.Take();
        var tile = s.World.Prefabs.Single();
        s.World.Prefabs.Clear();
        s.Highway(new(400, 340), new(600, 400));
        s.Poi(425, 380, new(440, 375), new(700, 375));
        s.World.Prefabs.Insert(0, tile);
        Assert.Contains(Enumerable.Range(0, Size * Size), i => DistanceToTile(i) == 0 && s.World.Height.Data[i] != built.Height[i]);

        s.Remove(GeneratorStage.Highways);
        s.AssertSame(built);
    }
}
