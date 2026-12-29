using System.Numerics;
using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>A lake placed by hand on the streets of an organic town, once the town goes (#952).</summary>
public abstract class LakeOnOrganicTownTests : IDisposable
{
    private protected const int Size = 6144;

    private protected static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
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

    /// <summary>The box of the towns drawn with the Town tool.</summary>
    private protected static readonly GridRect Box = new(1500, 1500, 2550, 2550);

    private protected readonly string _dir = Directory.CreateTempSubdirectory("lake-on-town").FullName;
    private protected readonly PrefabLibrary _library;
    private protected readonly StampLibrary _stamps;

    protected LakeOnOrganicTownTests()
    {
        _library = OutskirtTests.MakeLibrary(_dir);
        string stamps = Directory.CreateDirectory(Path.Combine(_dir, "stamps")).FullName;
        // Dug by its alpha, deepest in the middle, and full of water. The canyon is the same, but dry.
        WriteStamp(stamps, "lake_01", 20);
        WriteStamp(stamps, "canyon_01", 0);
        _stamps = StampLibrary.Load(stamps);
    }

    public void Dispose() => Directory.Delete(_dir, true);

    private protected static void WriteStamp(string folder, string name, float water)
    {
        const int size = 128;
        var bytes = new byte[size * size * 6];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = MathF.Sqrt(MathF.Pow(x - size / 2f, 2) + MathF.Pow(y - size / 2f, 2)) / (size / 2f);
                if (d >= 1) continue;
                int o = (x + y * size) * 6;
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(0.5f * (1 - d) * 65535));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 4), (ushort)(water / 255 * 65535));
            }
        File.WriteAllBytes(Path.Combine(folder, name + ".raw"), bytes);
    }

    /// <summary>A world on uneven ground a little above the lakes' level, with the tools and stages to edit it.</summary>
    private protected sealed class Site
    {
        private readonly LakeOnOrganicTownTests _test;
        private readonly EditRunner _edits;
        public World World { get; } = TestWorlds.Flat(Size, 37, water: true, roads: true);
        public GeneratorSettings Settings { get; } = new();
        public GeneratorStages Stages { get; }
        public UndoStack Undo { get; } = new();

        public Site(LakeOnOrganicTownTests test, int seed)
        {
            _test = test;
            for (int z = 0; z < Size; z++)
                for (int x = 0; x < Size; x++) World.Height[x, z] = World.MetresToHeight(37 + 3 * MathF.Sin(x / 90f) + 2.5f * MathF.Cos(z / 70f));
            World.Biomes = new IndexedLayer(new Grid<byte>(Size / 8, Size / 8), [BiomeLayout.DesertColor]);
            Settings.Towns.Seed = seed;
            Settings.Towns.Rows = TownSiteStage.DefaultRows(Mixer);
            Settings.Towns.Organic = true;
            Settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];
            Stages = new GeneratorStages(World, Settings, new GeneratorData(test._stamps, Mixer, test._library, BiomeTable.Vanilla), []);
            _edits = new EditRunner(Undo);
            _edits.Failed += (_, e) => throw new InvalidOperationException("The edit failed.", e.Error);
        }

        public void Run(Action<EditSession> work) => Assert.True(_edits.Run(World, "Test", work));
        public void PlanAgain() => Run(s => Stages.ReplanTowns(s));

        public void BuildTowns()
        {
            PlanAgain();
            Run(s => Stages.Towns(s));
        }

        /// <summary>Presses in a feature about 540 m wide.</summary>
        public Feature Press(Vector2 at, FeatureKind kind = FeatureKind.Lake, bool byHand = true)
        {
            var options = new FeatureOptions { Rows = [new FeatureRow { Kind = kind, Count = 1, ScaleMin = 3, ScaleMax = 3 }] };
            Run(s => FeatureStage.PlaceByHand(World, kind, at.X, at.Y, options, Settings.PlacedFeatures, _test._stamps, Mixer, _test._library,
                Stages.AllSites(), null, 40, 1, s, stages: Settings));
            Settings.PlacedFeatures[^1].ByHand = byHand;
            return Settings.PlacedFeatures[^1];
        }

        public void Drop() => Run(s => Stages.DropFeatures(s, [.. Settings.PlacedFeatures]));

        public TownPlan Plan(int seed, bool organic = true, GridRect? area = null)
        {
            var box = area ?? Box;
            var township = organic ? OrganicTown.TownshipIn(World, BiomeTable.Vanilla, Mixer, box)! : Mixer.Townships.First(t => t.Name == "oldwest");
            var town = TownGenerator.Plan(World, _test._library, Mixer, BiomeTable.Vanilla, box, new TownOptions(township, seed)
            {
                Organic = organic, ConnectRoads = false, Drawn = Settings.DrawnOutskirts, Features = new(Settings.PlacedFeatures, _test._stamps),
            });
            if (organic)
                town.Outskirts = new OutskirtDraft(World, town, box).Plan(_test._library, Mixer, BiomeTable.Vanilla, TestContext.Current.CancellationToken);
            return town;
        }

        public TownPlan Draw(int seed, bool organic = true, GridRect? area = null)
        {
            var town = Plan(seed, organic, area);
            Run(s => DrawnTown.Build(World, _test._library, town, area ?? Box, Settings, null, s));
            return town;
        }

        /// <summary>Takes the drawn towns away, the newest first, with the ground and roads they changed. The level ground of their tiles stays.</summary>
        public void TakeDrawnDown() => Run(s =>
        {
            s.TouchList(Settings.DrawnOutskirts, o => o.Clone(), GridRect.Empty);
            foreach (var town in Enumerable.Reverse(Settings.DrawnOutskirts)) OutskirtStage.TakeDown(World, town, s,
                new GroundTakeDown(World, _test._library, s, PlacedGroupSites.Read(World), standing: null, kept: null));
            Settings.DrawnOutskirts.Clear();
            World.Prefabs.Clear();
        });

        /// <summary>Lays a highway on a low bank, as the stage does.</summary>
        public void LayHighway(Vector2 from, Vector2 to) => Run(s =>
        {
            s.TouchList(Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            var road = new HighwayRoad { Type = RoadType.Asphalt, Radius = 7, Points = [[from.X, from.Y], [to.X, to.Y]] };
            var path = new RoadPath([from, to], RoadType.Asphalt, 7);
            var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(path.Type));
            float[] profile = [.. RoadOp.HeightProfile(World, line, path.Type).Select(h => h + 4)];
            Settings.PlacedRoads.Add(GroundCaptures.Run(captures =>
            {
                new RoadLayer(World, _test._library, s, captures, BuildCounter.None).Lay(road, path, line, profile);
                return road;
            }));
        });

        public Snapshot Take() => new([.. World.Height.Data], [.. World.Roads!.Data], [.. World.Water!.Data],
            [.. World.Prefabs.Select(p => $"{p.Name} {p.Position} {p.Rotation}")],
            JsonSerializer.Serialize(new { Settings.PlacedFeatures, Settings.PlacedRoads, Settings.DrawnOutskirts, Settings.Sites }));
    }

    private protected sealed record Snapshot(ushort[] Height, byte[] Roads, byte[] Water, List<string> Prefabs, string Records);

    private protected static void AssertSame(Snapshot expected, Snapshot actual)
    {
        AssertSameGrids(expected, actual);
        Assert.Equal(expected.Prefabs, actual.Prefabs);
        Assert.Equal(expected.Records, actual.Records);
    }

    private protected static void AssertSameGrids(Snapshot expected, Snapshot actual, Func<int, int, bool>? except = null)
    {
        for (int i = 0; i < expected.Height.Length; i++)
            if ((expected.Height[i], expected.Roads[i], expected.Water[i]) != (actual.Height[i], actual.Roads[i], actual.Water[i])
                && except?.Invoke(i % Size, i / Size) != true)
                Assert.Fail($"At {i % Size}, {i / Size}: height, road and water are {(actual.Height[i], actual.Roads[i], actual.Water[i])}, not {(expected.Height[i], expected.Roads[i], expected.Water[i])}");
    }

    /// <summary>The same ground, roads, water and records of the water as in <paramref name="alone"/>, whose lake never had a town on it.</summary>
    private protected static void AssertAsAlone(Site alone, Site s)
    {
        AssertSameGrids(alone.Take(), s.Take());
        Assert.Equal(alone.Settings.PlacedFeatures.Select(Cells), s.Settings.PlacedFeatures.Select(Cells));

        static HashSet<(int, int)> Cells(Feature f)
        {
            var cells = f.Water.SelectMany(r => Enumerable.Range(r[1], r[2] - r[1]).Select(x => (x, r[0]))).ToList();
            Assert.Equal(cells.Count, cells.Distinct().Count());
            return [.. cells];
        }
    }

    private protected static int Wet(World world) => world.Water!.Data.Count(w => w > 0);

    /// <summary>The town keeps the lake out of a strip that it fills in <paramref name="alone"/>.</summary>
    private protected static void AssertDryStrip(Site alone, Site s)
    {
        int dry = Enumerable.Range(0, Size * Size).Count(i => alone.World.Water!.Data[i] > 0 && s.World.Water!.Data[i] == 0);
        Assert.True(dry > 50, $"{dry} cells");
    }

    /// <summary>Undoes the last edit and does it again: each gives back exactly what was there.</summary>
    private protected static void AssertUndoAndRedo(Snapshot before, Site s)
    {
        var after = s.Take();
        Assert.NotNull(s.Undo.Undo());
        AssertSame(before, s.Take());
        Assert.NotNull(s.Undo.Redo());
        AssertSame(after, s.Take());
    }

    /// <summary>On a street of the outskirts, where its bank is highest, well away from the street tiles.</summary>
    private protected Vector2 OnStreet(Site s, IEnumerable<TownOutskirts> towns)
    {
        var tiles = s.World.Prefabs.Where(p => _library.Find(p.Name) is { IsStreetTile: true }).Select(p => PrefabPlacer.Footprint(s.World, p, _library)).ToList();
        var whole = new GridRect(0, 0, Size, Size);
        var best = towns.SelectMany(t => GroundRecord.HeightsIn(t.Ground, [whole], Size))
            .Where(c => RoadPaint.IsRoad(s.World.Roads!.Data[c.Key]))
            .OrderByDescending(c => c.Value.After - c.Value.Before).ThenBy(c => c.Key)
            .Select(c => new Vector2(c.Key % Size, c.Key / Size)).First(p => tiles.All(t => Geometry.Distance(t, p) > 150));
        // The bank crosses the slope of the lake's bed, where it stands out of the water.
        return best + new Vector2(110, 0);
    }
}

/// <summary>The town goes with a new plan.</summary>
public sealed class LakeOnPlannedTownTests : LakeOnOrganicTownTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Planning_the_towns_again_leaves_a_lake_on_a_street_as_if_the_town_was_never_there(int seed)
    {
        var s = new Site(this, seed);
        s.BuildTowns();
        var at = OnStreet(s, s.Settings.Sites.Select(t => t.Outskirts).OfType<TownOutskirts>());
        var alone = new Site(this, seed);
        alone.BuildTowns();
        alone.PlanAgain();
        alone.Press(at);

        s.Press(at);
        AssertDryStrip(alone, s);
        var before = s.Take();
        s.PlanAgain();

        AssertAsAlone(alone, s);
        AssertUndoAndRedo(before, s);
        s.Drop();
        alone.Drop();
        AssertSameGrids(alone.Take(), s.Take());
        Assert.Equal(0, Wet(s.World));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_lake_on_a_highway_and_a_town_street_is_full_once_both_go(int seed)
    {
        var s = new Site(this, seed);
        s.BuildTowns();
        var at = OnStreet(s, s.Settings.Sites.Select(t => t.Outskirts).OfType<TownOutskirts>());
        var alone = new Site(this, seed);
        alone.BuildTowns();
        alone.PlanAgain();
        alone.Press(at);

        s.LayHighway(at + new Vector2(-400, -60), at + new Vector2(400, 60));
        s.Press(at);
        AssertDryStrip(alone, s);
        var before = s.Take();
        s.PlanAgain();

        Assert.Empty(s.Settings.PlacedRoads);
        AssertAsAlone(alone, s);
        AssertUndoAndRedo(before, s);
    }

    [Fact]
    public void Planning_again_fills_a_lake_placed_by_hand_but_leaves_no_water_of_one_that_goes()
    {
        var s = new Site(this, 1);
        s.BuildTowns();
        var at = OnStreet(s, s.Settings.Sites.Select(t => t.Outskirts).OfType<TownOutskirts>());
        s.Press(at, byHand: false);
        var alone = new Site(this, 1);
        alone.BuildTowns();
        alone.PlanAgain();

        s.PlanAgain();

        Assert.Empty(s.Settings.PlacedFeatures);
        AssertSameGrids(alone.Take(), s.Take());
    }
}

/// <summary>A new town takes the place of a drawn one.</summary>
public sealed class LakeOnDrawnTownTests : LakeOnOrganicTownTests
{
    [Theory]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [InlineData(6, true)]
    [InlineData(4, true, 2191, 1636)] // The new streets would run over the strip if their plan had no water on it.
    public void A_town_drawn_over_the_old_one_leaves_a_lake_on_its_street_full(int seed, bool organic, int x = 0, int z = 0)
    {
        var s = new Site(this, 1);
        s.Draw(seed);
        var at = x > 0 ? new Vector2(x, z) : OnStreet(s, s.Settings.DrawnOutskirts);
        // The lake placed when the old town was gone, and then the new town.
        var alone = new Site(this, 1);
        alone.Draw(seed);
        alone.TakeDrawnDown();
        alone.Press(at);
        s.Press(at);
        AssertDryStrip(alone, s);
        alone.Draw(5, organic);

        var before = s.Take();
        var town = s.Plan(5, organic);
        // Planning changes nothing.
        AssertSame(before, s.Take());
        Assert.Single(town.Replaced);
        s.Draw(5, organic);

        AssertAsAlone(alone, s);
        Assert.Equal(alone.Take().Prefabs, s.Take().Prefabs);
        AssertUndoAndRedo(before, s);
    }

    [Fact]
    public void A_new_town_gets_no_street_tile_where_the_water_comes_back()
    {
        // The old town raised the ground of a whole cell of the box, so it is dry until that town goes.
        var cell = new GridRect(Box.X0 + 150, Box.Z0 + 150, Box.X0 + 300, Box.Z0 + 300);
        TownPlan Plan(bool raised)
        {
            var s = new Site(this, 1);
            s.Run(session =>
            {
                var tile = new PrefabInstance { Name = "rwg_tile_residential_t", Position = new Int3(s.World.GridToWorld(2100), 25, s.World.GridToWorld(2100)) };
                session.TouchList(s.World.Prefabs, p => p.Clone(), GridRect.Empty);
                s.World.Prefabs.Add(tile);
                var block = new GridRect(cell.X0 - 5, cell.Z0 - 5, cell.X1 + 5, cell.Z1 + 5);
                s.Settings.DrawnOutskirts.Add(new() { Area = Box, Tiles = [[2100, 2100]], Ground = !raised ? [] : GroundRecord.Capture(s.World, [block], () =>
                {
                    session.Touch(s.World.Height, block);
                    for (int z = block.Z0; z < block.Z1; z++) s.World.Height.Row(z)[block.X0..block.X1].Fill(World.MetresToHeight(65));
                }) });
            });
            s.Press(new((cell.X0 + cell.X1) / 2f, (cell.Z0 + cell.Z1) / 2f));
            Assert.Equal(!raised, WetGround.InTile(s.World, cell));
            var town = s.Plan(5, organic: false);
            Assert.Single(town.Replaced);
            return town;
        }

        var alone = Plan(false);
        var town = Plan(true);

        Assert.Contains(alone.Warnings, w => w.EndsWith("cells left out for water"));
        Assert.Equal(alone.Warnings, town.Warnings);
        Assert.Equal(alone.Tiles.Select(t => t.Cells), town.Tiles.Select(t => t.Cells));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_drawn_town_and_a_highway_come_off_a_dropped_lake_whichever_was_first(bool townFirst)
    {
        Snapshot Build(bool withLake)
        {
            var s = new Site(this, 1);
            // Across the outskirts, clear of the street tiles.
            Vector2 from = new(1300, 1560), to = new(2750, 1600);
            if (townFirst) s.Draw(4);
            s.LayHighway(from, to);
            if (!townFirst) s.Draw(4);
            var town = GroundRecord.HeightsIn(s.Settings.DrawnOutskirts[0].Ground, [new(0, 0, Size, Size)], Size);
            var road = s.Settings.PlacedRoads[0].Ground;
            Assert.Equal(!townFirst, GroundRecord.IsBuiltOn(town, road, Size));
            var shared = GroundRecord.HeightsIn(road, [new(0, 0, Size, Size)], Size).Keys.Where(town.ContainsKey).ToList();
            Assert.True(shared.Count > 200, $"{shared.Count} cells");
            var cell = shared.MaxBy(key => Math.Abs(town[key].After - town[key].Before));
            if (withLake) s.Press(new(cell % Size + 60, cell / Size));
            // The newest first, as each found the ground of the other.
            if (townFirst) RemoveHighways();
            s.TakeDrawnDown();
            if (!townFirst) RemoveHighways();
            if (withLake) s.Drop();
            return s.Take();

            void RemoveHighways() => s.Run(session => s.Stages.Remove(GeneratorStage.Highways, session));
        }

        var without = Build(false);
        AssertSameGrids(without, Build(true));
        Assert.DoesNotContain(without.Roads, RoadPaint.IsRoad);
    }

    [Theory]
    [InlineData(4, 5)]
    [InlineData(6, 4)]
    public void Two_drawn_towns_side_by_side_come_off_a_dropped_lake_when_the_first_stands_on_a_highway(int first, int second)
    {
        Snapshot Build(bool withLake)
        {
            var s = new Site(this, 1);
            // Under the first town only.
            s.LayHighway(new(2400, 1300), new(2380, 2750));
            s.Draw(first);
            s.Draw(second, area: new(Box.X1, Box.Z0, Box.X1 + 1050, Box.Z1));
            GridRect[] whole = [new(0, 0, Size, Size)];
            var older = s.Settings.DrawnOutskirts[0].Ground;
            var newer = GroundRecord.HeightsIn(s.Settings.DrawnOutskirts[1].Ground, whole, Size);
            Assert.True(GroundRecord.IsBuiltOn(newer, older, Size));
            var shared = GroundRecord.HeightsIn(older, whole, Size).Keys.Where(newer.ContainsKey).ToList();
            Assert.True(shared.Count > 100, $"{shared.Count} cells");
            var cell = shared.MaxBy(key => Math.Abs(newer[key].After - newer[key].Before));
            // On the edge of both towns, and wide enough to reach the highway under the first.
            if (withLake) s.Press(new(2450, cell / Size));
            s.TakeDrawnDown();
            s.Run(session => s.Stages.Remove(GeneratorStage.Highways, session));
            if (withLake) s.Drop();
            return s.Take();
        }

        AssertSameGrids(Build(false), Build(true));
    }
}

/// <summary>The lake goes too, or something else stays.</summary>
public sealed class DroppedLakeOnTownTests : LakeOnOrganicTownTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_lake_placed_and_dropped_while_the_town_stands_leaves_nothing_once_the_town_goes(int seed)
    {
        var s = new Site(this, seed);
        s.PlanAgain();
        s.Run(session => s.Stages.Towns(session));
        var at = OnStreet(s, s.Settings.Sites.Select(t => t.Outskirts).OfType<TownOutskirts>());
        var built = s.Take();
        s.Press(at);
        s.Drop();
        AssertSameGrids(built, s.Take());
        var without = new Site(this, seed);
        without.BuildTowns();
        without.PlanAgain();

        s.PlanAgain();

        AssertSameGrids(without.Take(), s.Take());
    }

    [Fact]
    public void The_pois_of_a_town_drawn_on_a_canyon_leave_no_slope_when_the_canyon_goes_first()
    {
        // The canyon reaches the corner of the outskirts, not the street tiles.
        Vector2 corner = new(2490, 2490);
        var without = new Site(this, 1);
        without.Draw(4);
        without.TakeDrawnDown();
        var s = new Site(this, 1);
        s.Press(corner, FeatureKind.Canyon);
        s.Draw(4);
        var tiles = s.World.Prefabs.Where(p => _library.Find(p.Name) is { IsStreetTile: true }).Select(p => PrefabPlacer.Footprint(s.World, p, _library)).ToList();
        Assert.Contains(s.Settings.DrawnOutskirts[0].Prefabs, p => Vector2.Distance(new(s.World.WorldToGrid(p.X), s.World.WorldToGrid(p.Z)), corner) < 270);

        s.Drop();
        s.TakeDrawnDown();

        // The level ground of the tiles stays, and its blend of 110 m was laid on the canyon's slope.
        AssertSameGrids(without.Take(), s.Take(), (x, z) => tiles.Any(t => Geometry.Distance(t, new(x, z)) < 112));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_poi_that_stays_in_the_lake_keeps_its_ground_dry_and_level(bool drawn)
    {
        var s = new Site(this, 1);
        if (drawn) s.Draw(4);
        else s.BuildTowns();
        IEnumerable<TownOutskirts> towns = drawn ? s.Settings.DrawnOutskirts : s.Settings.Sites.Select(t => t.Outskirts).OfType<TownOutskirts>();
        var at = OnStreet(s, towns);
        s.Press(at);
        var info = _library.Find("house_00")!;
        // On the dry strip, 3 m above the water.
        int x0 = (int)at.X - 115, z0 = (int)at.Y - 10;
        PrefabInstance poi = null!;
        s.Run(session => poi = PrefabPlacer.Place(s.World, info, new PrefabSpot(s.World.GridToWorld(x0), PrefabPlacer.PrefabY(info, 34), s.World.GridToWorld(z0), 0), true, session, library: _library));
        var kept = PrefabPlacer.Footprint(s.World, poi, _library);
        ushort level = s.World.Height[kept.X0, kept.Z0];
        int wet = Wet(s.World);
        var before = s.Take();

        if (drawn) Replace();
        else s.PlanAgain();

        Assert.Contains(poi, s.World.Prefabs);
        Assert.True(Wet(s.World) > wet);
        for (int z = kept.Z0; z < kept.Z1; z++)
            for (int x = kept.X0; x < kept.X1; x++)
            {
                Assert.Equal((level, before.Water[x + z * Size]), (s.World.Height[x, z], s.World.Water![x, z]));
                Assert.False(WetGround.At(s.World, x, z));
            }
        // No water stands in the ground that slopes down from it either.
        for (int z = kept.Z0 - 40; z < kept.Z1 + 40; z++)
            for (int x = kept.X0 - 40; x < kept.X1 + 40; x++)
                if (s.World.Water![x, z] > 0 && before.Water[x + z * Size] == 0) Assert.True(WetGround.At(s.World, x, z), $"Water under the ground at {x}, {z}");
        AssertUndoAndRedo(before, s);

        void Replace()
        {
            // An ordinary town leaves what is outside its tiles. An organic one would take the POI's land.
            var town = s.Plan(5, organic: false);
            Assert.DoesNotContain(poi, town.Removed);
            s.Run(session => DrawnTown.Build(s.World, _library, town, Box, s.Settings, null, session));
        }
    }
}

/// <summary>A lake placed by hand that waits to be drawn again while the Town tool builds over its place (#953).</summary>
public sealed class WaitingLakeUnderDrawnTownTests : LakeOnOrganicTownTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_town_drawn_over_a_waiting_lake_drops_it_and_keeps_its_ground(bool organic)
    {
        var s = new Site(this, 1);
        // The lakes are about 540 m wide, and the second is well outside the box. In the corner of the box are only outskirts.
        var town = s.Plan(4, organic);
        var tile = town.Tiles[0].Centre;
        s.Press(organic ? new(Box.X0 - 100, Box.Z0 - 100) : tile);
        s.Press(new(4500, 4500));
        s.Run(session => FeatureStage.TakeDown(s.World, s.Settings.PlacedFeatures, null, _stamps, session, _library));
        Assert.All(s.Settings.PlacedFeatures, f => Assert.False(f.Drawn));
        if (organic) Assert.DoesNotContain(s.Settings.PlacedFeatures[0].Cells, c => town.Tiles.Any(t => t.X0 == c[0] * 150 && t.Z0 == c[1] * 150));

        // A plan alone drops nothing.
        town = s.Plan(4, organic);
        Assert.Equal(2, s.Settings.PlacedFeatures.Count);
        var cell = town.Tiles[0].Cells;
        var roads = s.World.Roads!;
        s.Run(session =>
        {
            session.Touch(roads, cell);
            roads[cell.X0, cell.Z0] = (byte)RoadType.Asphalt;
        });
        var roadPlan = s.Settings.RoadPlan = new RoadPlan(1, true, [], [], []);
        var before = s.Take();
        var previousEdit = s.Undo.Position;
        DrawnTown.Result result = default;
        s.Run(session => result = DrawnTown.Build(s.World, _library, town, Box, s.Settings, null, session));
        Assert.False(result.Changed.IsEmpty);
        Assert.Null(s.Settings.RoadPlan);
        Assert.Equal(1, result.FeaturesDropped);
        Assert.Equal(4500, Assert.Single(s.Settings.PlacedFeatures).X);
        Assert.Equal(organic ? 1 : 0, s.Settings.DrawnOutskirts.Count);
        Assert.False(RoadPaint.IsRoad(roads[cell.X0, cell.Z0]));
        Assert.NotEmpty(s.World.Prefabs);

        var built = s.Take();
        Assert.False(before.Height.AsSpan().SequenceEqual(built.Height));
        Assert.NotNull(s.Undo.Undo());
        Assert.Same(previousEdit, s.Undo.Position);
        Assert.Same(roadPlan, s.Settings.RoadPlan);
        AssertSame(before, s.Take());
        Assert.NotNull(s.Undo.Redo());
        Assert.Null(s.Settings.RoadPlan);
        AssertSame(built, s.Take());

        s.Run(session => s.Stages.Features(session, cancel: TestContext.Current.CancellationToken));
        AssertSameGrids(built, s.Take(), s.Settings.PlacedFeatures[^1].Reach(Size).Contains);
        var other = Assert.Single(s.Settings.PlacedFeatures);
        Assert.Equal((4500, true), (other.X, other.Drawn));
    }

    [Fact]
    public void An_empty_drawn_town_plan_leaves_the_world_and_generator_state_alone()
    {
        var s = new Site(this, 1);
        var town = s.Plan(4);
        s.Press(new(Box.X0 - 100, Box.Z0 - 100));
        s.Run(session => FeatureStage.TakeDown(s.World, s.Settings.PlacedFeatures, null, _stamps, session, _library));
        var waiting = Assert.Single(s.Settings.PlacedFeatures);
        Assert.False(waiting.Drawn);
        town.Tiles.Clear();
        var roadPlan = s.Settings.RoadPlan = new RoadPlan(1, true, [], [], []);
        var before = s.Take();
        var previousEdit = s.Undo.Position;

        s.Run(session =>
        {
            var result = DrawnTown.Build(s.World, _library, town, Box, s.Settings, null, session);
            Assert.Equal(GridRect.Empty, result.Changed);
            Assert.Equal(0, result.FeaturesDropped);
        });

        Assert.Same(previousEdit, s.Undo.Position);
        Assert.Same(roadPlan, s.Settings.RoadPlan);
        Assert.Same(waiting, Assert.Single(s.Settings.PlacedFeatures));
        AssertSame(before, s.Take());
    }

    [Fact]
    public void A_town_drawn_over_a_lake_on_the_map_leaves_it_there()
    {
        var s = new Site(this, 1);
        var lake = s.Press(new(2025, 2025));
        var town = s.Plan(4, organic: false);
        s.Run(session => Assert.Equal(0, DrawnTown.Build(s.World, _library, town, Box, s.Settings, null, session).FeaturesDropped));

        Assert.Same(lake, Assert.Single(s.Settings.PlacedFeatures));
    }
}

/// <summary>New terrain reaches the town or the lake.</summary>
public sealed class LakeOnTownTerrainTests : LakeOnOrganicTownTests
{
    /// <summary>The organic site that stands furthest into the world, so that there is room for a terrain run beside it.</summary>
    private static TownSite Town(Site s) => s.Settings.Sites.Where(t => t.Outskirts is not null).MinBy(t => Vector2.Distance(Middle(t.Outskirts!.Area), new(Size / 2, Size / 2)))!;

    private static Vector2 Middle(GridRect r) => new((r.X0 + r.X1) / 2f, (r.Z0 + r.Z1) / 2f);

    private static void NewTerrain(Site s, GridRect tiles) =>
        s.Run(session => s.Stages.Terrain(session, new TerrainOptions { Seed = 1 }, tiles, cancel: TestContext.Current.CancellationToken));

    [Fact]
    public void New_terrain_under_one_side_of_a_town_leaves_the_lake_on_its_other_side_full()
    {
        var s = new Site(this, 1);
        s.BuildTowns();
        var town = Town(s);
        var area = town.Outskirts!.Area;
        // One tile at the west side of the town, with the lake in the east.
        int tx = area.X0 / TerrainStage.TileSize, tz = (int)Middle(area).Y / TerrainStage.TileSize;
        var tile = new GridRect(tx, tz, tx + 1, tz + 1);
        var region = TerrainStage.RunRegion(tile, Size);
        var heights = GroundRecord.HeightsIn(town.Outskirts.Ground, [new(region.X1 + 300, 0, Size, Size)], Size);
        int cell = heights.Where(c => RoadPaint.IsRoad(s.World.Roads!.Data[c.Key])).MaxBy(c => c.Value.After - c.Value.Before).Key;
        Vector2 at = new(cell % Size + 110, cell / Size);
        var alone = new Site(this, 1);
        alone.BuildTowns();
        NewTerrain(alone, tile);
        alone.Press(at);
        s.Press(at);
        Assert.True(s.Settings.PlacedFeatures[0].Reach(Size).X0 >= region.X1);
        AssertDryStrip(alone, s);
        var before = s.Take();

        NewTerrain(s, tile);

        Assert.True(s.Settings.PlacedFeatures[0].Drawn);
        AssertAsAlone(alone, s);
        AssertUndoAndRedo(before, s);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_lake_that_new_terrain_beside_the_town_takes_out_leaves_the_town_whole(bool drawAgain)
    {
        var s = new Site(this, 1);
        s.BuildTowns();
        var town = Town(s);
        // The town's own bounds are not in the run, but the lake on its edge is.
        var bounds = town.Bounds;
        int tx = (bounds.X0 - TerrainStage.Feather) / TerrainStage.TileSize - 1;
        int cell = GroundRecord.HeightsIn(town.Outskirts!.Ground, [new(bounds.X0, 0, bounds.X0 + 200, Size)], Size)
            .Where(c => RoadPaint.IsRoad(s.World.Roads!.Data[c.Key])).MaxBy(c => c.Value.After - c.Value.Before).Key;
        Vector2 at = new(cell % Size - 60, cell / Size);
        var tile = new GridRect(tx, cell / Size / TerrainStage.TileSize, tx + 1, cell / Size / TerrainStage.TileSize + 1);
        var region = TerrainStage.RunRegion(tile, Size);
        Assert.True(region.X1 <= bounds.X0);
        var without = new Site(this, 1);
        without.BuildTowns();
        NewTerrain(without, tile);
        without.PlanAgain();
        s.Press(at);

        NewTerrain(s, tile);
        Assert.False(s.Settings.PlacedFeatures[0].Drawn);
        if (drawAgain)
        {
            s.Run(session => s.Stages.Features(session, cancel: TestContext.Current.CancellationToken));
            Assert.True(s.Settings.PlacedFeatures[0].Drawn);
        }
        s.PlanAgain();

        if (drawAgain)
        {
            var lake = s.Settings.PlacedFeatures[0];
            without.Run(session => without.Settings.PlacedFeatures.Add(new() { Kind = lake.Kind, Stamp = lake.Stamp, X = lake.X, Z = lake.Z, Size = lake.Size, Rotation = lake.Rotation, BaseHeight = lake.BaseHeight, Cells = lake.Cells, ByHand = true }));
            without.Run(session => without.Stages.Features(session, cancel: TestContext.Current.CancellationToken));
            Assert.Equal(lake.WaterLevel, without.Settings.PlacedFeatures[0].WaterLevel);
        }
        AssertSameGrids(without.Take(), s.Take());
    }
}
