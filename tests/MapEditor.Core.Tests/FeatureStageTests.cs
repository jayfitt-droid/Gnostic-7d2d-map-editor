using System.Text.Json;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class FeatureStageTests : IDisposable
{
    private const int Size = 4096;
    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-features-").FullName;
    private readonly StampLibrary _stamps;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer><world name="any"><property name="world_size" value="0,99999"/>
          <property class="lakes"><property name="scale" value="1, 1"/><property name="count" value="1, 3, 5"/></property>
          <property class="rivers"><property name="scale" value="1, 1"/><property name="count" value="1, 2, 4"/></property>
          <property class="canyons"><property name="scale" value="1, 1"/><property name="count" value="1, 2, 3"/></property>
          <property class="craters"><property name="scale" value=".5, .75"/><property name="count" value="2, 4, 8"/></property>
        </world></rwgmixer>
        """), Size);

    public FeatureStageTests()
    {
        // Like the game's: lakes and canyons have no height of their own and dig by their alpha; craters have a bowl.
        WriteStamp("lake_01", 128, d => d < 1 ? (0, 0.5f * (1 - d), 20) : (0, 0, 0));
        WriteStamp("canyon_01", 128, d => d < 1 ? (0, 0.8f * (1 - d), 0) : (0, 0, 0));
        WriteStamp("crater_01", 128, d => d < 1 ? (20, 0.9f * (1 - d), 0) : (0, 0, 0));
        // A river running straight across, west edge to east edge, with water down its middle.
        WriteStamp("river_01", 128, (x, y) => Math.Abs(y - 64) < 12 ? (15, 1, Math.Abs(y - 64) < 6 ? 5 : 0) : (0, 0, 0));
        _stamps = StampLibrary.Load(_dir);
    }

    [Theory]
    [InlineData(FeatureKind.Lake)]
    [InlineData(FeatureKind.Crater)]
    [InlineData(FeatureKind.River)]
    public void Removing_a_feature_made_before_a_group_restores_the_original_ground_after_deletion(FeatureKind kind)
    {
        var world = WorldWithGround((x, z) => 32 + x * 0.025f + z * 0.013f, 1024);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        var heights = world.Height.Data.ToArray();
        var water = world.Water!.Data.ToArray();
        var roads = world.Roads.Data.ToArray();
        var edits = new EditRunner(new UndoStack());
        var features = new List<Feature>();
        Assert.True(edits.Run(world, "Lake", session => FeatureStage.PlaceByHand(world,
            kind, 512, 512, new FeatureOptions { LongRivers = false }, features, _stamps, Mixer, PrefabLibrary.Empty,
            [], null, 40, 8, session)));
        Assert.Single(features);
        var info = new PrefabInfo("shop", "", new Int3(20, 12, 20), 0, 0, 0, [], null);
        var library = PrefabLibrary.Of([info]);
        var group = new PoiGroup(new PoiGroupFile("rwg_group_lakeside.xml", "Test",
            [new("shop", new Int3(0, 41, 0), 0), new("shop", new Int3(30, 41, 0), 0)]), library);
        Assert.True(edits.Run(world, "Group", session => new PoiGroupPlacer(world, library).Place(group, 512, 512, 0, session)));
        ushort original = world.Height[512, 512];
        Assert.True(edits.Run(world, "Remove lake", session => FeatureStage.Remove(world, features, features, _stamps, session)));
        Assert.Empty(features);
        Assert.Equal(original, world.Height[512, 512]);
        Assert.Equal(2, world.Prefabs.Count);
        var selected = new PrefabGroup(world, library, [world.Prefabs[0]], []);
        Assert.True(edits.Run(world, "Delete group", session => Assert.Null(selected.Delete(session))));
        Assert.True(heights.AsSpan().SequenceEqual(world.Height.Data));
        Assert.True(water.AsSpan().SequenceEqual(world.Water.Data));
        Assert.True(roads.AsSpan().SequenceEqual(world.Roads.Data));
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void WriteStamp(string name, int size, Func<float, (float H, float A, float W)> byDistance) =>
        WriteStamp(name, size, (x, y) => byDistance(MathF.Sqrt(MathF.Pow(x - size / 2f, 2) + MathF.Pow(y - size / 2f, 2)) / (size / 2f)));

    private void WriteStamp(string name, int size, Func<int, int, (float H, float A, float W)> pixel, string? folder = null)
    {
        var bytes = new byte[size * size * 6];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var (h, a, w) = pixel(x, y);
                int o = (x + y * size) * 6;
                BitConverter.TryWriteBytes(bytes.AsSpan(o), (ushort)(h / 255 * 65535));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 2), (ushort)(a * 65535));
                BitConverter.TryWriteBytes(bytes.AsSpan(o + 4), (ushort)(w / 255 * 65535));
            }
        File.WriteAllBytes(Path.Combine(folder ?? _dir, name + ".raw"), bytes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void River_ends_belong_to_the_stamp_from_each_library(bool verticalFirst)
    {
        string name = verticalFirst ? "river_vertical_first" : "river_horizontal_first";
        string otherFolder = Directory.CreateDirectory(Path.Combine(_dir, "other")).FullName;
        WriteStamp(name, 128, (x, y) => Math.Abs(y - 64) < 6 ? (15, 1, 5) : (0, 0, 0));
        WriteStamp(name, 128, (x, y) => Math.Abs(x - 64) < 6 ? (15, 1, 5) : (0, 0, 0), otherFolder);
        var horizontal = StampLibrary.Load(_dir).Get(name);
        var vertical = StampLibrary.Load(otherFolder).Get(name);

        var first = FeatureStage.RiverEnds(verticalFirst ? vertical : horizontal);
        var second = FeatureStage.RiverEnds(verticalFirst ? horizontal : vertical);

        var (west, east) = Assert.IsType<((float X, float Y), (float X, float Y))>(verticalFirst ? second : first);
        Assert.True(MathF.Abs(west.X - east.X) > 50);
        Assert.InRange(MathF.Abs(west.Y - east.Y), 0, 1);
        var (south, north) = Assert.IsType<((float X, float Y), (float X, float Y))>(verticalFirst ? first : second);
        Assert.True(MathF.Abs(south.Y - north.Y) > 50);
        Assert.InRange(MathF.Abs(south.X - north.X), 0, 1);
    }

    private static World WorldWithGround(Func<int, int, float> ground, int size = Size)
    {
        var world = TestWorlds.Blank(size);
        world.Water = new Grid<byte>(size, size);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(ground(x, z));
        return world;
    }

    private static FeatureOptions Options(int lakes = 3, int rivers = 0, int canyons = 0, int craters = 0, int seed = 3) => new()
    {
        Seed = seed,
        Rows =
        [
            new FeatureRow { Kind = FeatureKind.Lake, Count = lakes, ScaleMin = 1, ScaleMax = 1 },
            new FeatureRow { Kind = FeatureKind.River, Count = rivers, ScaleMin = 1, ScaleMax = 1 },
            new FeatureRow { Kind = FeatureKind.Canyon, Count = canyons, ScaleMin = 1, ScaleMax = 1 },
            new FeatureRow { Kind = FeatureKind.Crater, Count = craters, ScaleMin = 1, ScaleMax = 1 },
        ],
    };

    private FeatureResult Run(World world, FeatureOptions options, List<Feature> features, IEnumerable<TownSite>? sites = null,
        TerrainType[]? plan = null, EditSession? session = null) =>
        FeatureStage.Run(world, options, features, _stamps, Mixer, PrefabLibrary.Empty, sites ?? [], plan, 35,
            session ?? new EditSession("Features", world));

    private static int Wet(World world) => world.Water!.Data.Count(w => w > 0);

    /// <summary>Checks the seeded lake and crater heights, water and records used to remove the stamps.</summary>
    [Fact]
    public void A_seeded_features_run_gives_the_same_world_and_records()
    {
        var world = TestWorlds.Flat(1200, water: true);
        var features = new List<Feature>();
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Generate features", session =>
            Run(world, Options(lakes: 2, craters: 2, seed: 3), features, session: session)));

        Assert.Contains(features, feature => feature.Drawn && feature.Kind == FeatureKind.Lake && feature.Water.Count > 0);
        Assert.Contains(features, feature => feature.Drawn && feature.Kind == FeatureKind.Crater);
        SeededFingerprint.Check(GeneratorStage.Features,
            ("heights", SeededFingerprint.Raster(world.Height), "B59358AE11257CF349E5443EFACDE1C386CCD482AAB3C5DE369A749EB022D7E6"),
            ("water", SeededFingerprint.Raster(world.Water!), "A7EE8327346B34B1416A9E4AA0422E779A990A2D7F73A07D2EE417506671D7FD"),
            ("feature records", SeededFingerprint.Record(features), "A14BD471293E9C29703DA05C4FC6B3EC26ED619F1601D07005CBBCBA30BD97E8"));
    }

    [Fact]
    public void Rwgmixer_gives_each_feature_its_default_count_and_scale()
    {
        var rows = FeatureStage.DefaultRows(Mixer);
        Assert.Equal([(FeatureKind.Lake, 3, 1f, 1f), (FeatureKind.River, 2, 1f, 1f), (FeatureKind.Canyon, 2, 1f, 1f), (FeatureKind.Crater, 4, 0.5f, 0.75f)],
            rows.Select(r => (r.Kind, r.Count, r.ScaleMin, r.ScaleMax)));
        // A kind left out of the options' rows comes from rwgmixer.
        var some = new FeatureOptions { Rows = [new FeatureRow { Kind = FeatureKind.Lake, Count = 9 }] };
        Assert.Equal([9, 2, 2, 4], FeatureStage.RowsFor(some, Mixer).Select(r => r.Count));
    }

    [Fact]
    public void Features_go_on_free_cells_away_from_towns_mountains_and_the_edge_and_the_same_seed_repeats()
    {
        int cells = Size / FeatureStage.Cell;
        // A town over the middle, and the terrain plan's mountains in the south-west 256 m tiles.
        var town = new TownSite { Township = "town", Cells = [.. Enumerable.Range(10, 6).SelectMany(x => Enumerable.Range(10, 6).Select(z => new[] { x, z }))] };
        int tiles = Size / TerrainStage.TileSize;
        var plan = new TerrainType[tiles * tiles];
        for (int tz = 0; tz < tiles / 2; tz++)
            for (int tx = 0; tx < tiles / 2; tx++)
                plan[tx + tz * tiles] = TerrainType.Mountains;

        var world = TestWorlds.Flat(Size, water: true);
        var features = new List<Feature>();
        var result = Run(world, Options(lakes: 4, canyons: 3, craters: 2), features, [town], plan);

        Assert.Empty(result.Shortfalls);
        Assert.Equal(9, features.Count);
        var townCells = town.AllCells.ToHashSet();
        var taken = new HashSet<(int, int)>();
        foreach (var f in features)
        {
            int cx = (int)(f.X / FeatureStage.Cell), cz = (int)(f.Z / FeatureStage.Cell);
            Assert.InRange(cx, 1, cells - 2);
            Assert.InRange(cz, 1, cells - 2);
            Assert.NotEqual(TerrainType.Mountains, plan[(int)f.X / TerrainStage.TileSize + (int)f.Z / TerrainStage.TileSize * tiles]);
            foreach (var c in f.Cells)
            {
                Assert.DoesNotContain((c[0], c[1]), townCells);
                Assert.True(taken.Add((c[0], c[1])), "Two features share a cell.");
            }
            Assert.True(f.Drawn);
        }
        // Lakes fill at RWG's 30 m; canyons and craters on dry ground stay dry.
        Assert.All(features.Where(f => f.Kind == FeatureKind.Lake), f => Assert.Equal(30, f.WaterLevel));
        Assert.All(features.Where(f => f.Kind != FeatureKind.Lake), f => Assert.Equal(0, f.WaterLevel));
        Assert.True(Wet(world) > 0);

        var again = new List<Feature>();
        Run(TestWorlds.Flat(Size, water: true), Options(lakes: 4, canyons: 3, craters: 2), again, [town], plan);
        Assert.Equal(features.Select(f => (f.Kind, f.X, f.Z, f.Rotation)), again.Select(f => (f.Kind, f.X, f.Z, f.Rotation)));
    }

    [Fact]
    public void What_doesnt_fit_is_reported()
    {
        var features = new List<Feature>();
        var result = Run(TestWorlds.Flat(Size, water: true), Options(lakes: 400), features);
        Assert.InRange(features.Count, 1, 399);
        Assert.Equal([$"Placed {features.Count} of 400 lakes."], result.Shortfalls);
    }

    [Fact]
    public void A_rerun_takes_the_last_features_out_exactly_and_keeps_features_placed_by_hand()
    {
        var world = WorldWithGround((x, z) => 38 + (x * 7 + z * 3) % 11);
        var ground = (ushort[])world.Height.Data.Clone();
        var features = new List<Feature>();
        var mixer = Mixer;
        var placed = FeatureStage.PlaceByHand(world, FeatureKind.Crater, 2000, 2000, Options(), features, _stamps, mixer,
            PrefabLibrary.Empty, [], null, 35, 11, new EditSession("Place", world));
        var withCrater = (ushort[])world.Height.Data.Clone();
        Run(world, Options(lakes: 3, canyons: 2), features);
        Assert.Equal(6, features.Count);
        Assert.NotEqual(withCrater, world.Height.Data);

        // Nothing asked for: the run takes its own features out and leaves the crater placed by hand.
        var result = Run(world, Options(lakes: 0), features);
        Assert.Equal(5, result.Removed);
        Assert.Equal(placed, features);
        Assert.Equal(withCrater, world.Height.Data);
        Assert.Equal(0, Wet(world));

        FeatureStage.Remove(world, features, features.ToList(), _stamps, new EditSession("Drop", world));
        Assert.Empty(features);
        Assert.Equal(ground, world.Height.Data);
    }

    [Fact]
    public void Undo_puts_back_the_ground_the_water_and_the_list()
    {
        var world = TestWorlds.Flat(Size, water: true);
        var features = new List<Feature>();
        var session = new EditSession("Features", world);
        Run(world, Options(lakes: 2), features, session: session);
        var step = session.ToStep();
        step.Swap();
        Assert.Empty(features);
        Assert.All(world.Height.Data, h => Assert.Equal(TerrainBrush.ToRaw(40), h));
        Assert.Equal(0, Wet(world));
        step.Swap();
        Assert.Equal(2, features.Count);
        Assert.True(Wet(world) > 0);
    }

    [Fact]
    public void A_crater_touching_water_fills_and_one_on_dry_ground_doesnt()
    {
        var world = TestWorlds.Flat(Size, water: true);
        // A pond at 30 m in the west half.
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size / 2; x++)
            {
                world.Height[x, z] = TerrainBrush.ToRaw(25);
                world.Water![x, z] = 30;
            }
        var features = new List<Feature>();
        Run(world, Options(lakes: 0, craters: 12, seed: 8), features);
        var wet = features.Where(f => f.X - f.Size < Size / 2).ToList();
        var dry = features.Where(f => f.X - f.Size * 0.8f > Size / 2).ToList();
        Assert.NotEmpty(wet);
        Assert.NotEmpty(dry);
        Assert.All(wet, f => Assert.Equal(30, f.WaterLevel));
        Assert.All(dry, f => Assert.Equal(0, f.WaterLevel));
    }

    [Fact]
    public void No_feature_starts_out_in_a_land_shapes_sea()
    {
        var world = TestWorlds.Flat(Size, water: true);
        int tiles = Size / TerrainStage.TileSize;
        // The west half is sea the terrain stage left bare; the east half is land.
        var plan = new TerrainType[tiles * tiles];
        for (int z = 0; z < tiles; z++)
            for (int x = tiles / 2; x < tiles; x++)
                plan[x + z * tiles] = TerrainType.Plains;
        for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size / 2; x++)
            {
                world.Height[x, z] = TerrainBrush.ToRaw(18);
                world.Water![x, z] = 30;
            }
        var features = new List<Feature>();
        Run(world, Options(lakes: 6, craters: 12, seed: 8), features, plan: plan);
        Assert.NotEmpty(features);
        Assert.All(features, f => Assert.True(f.X >= Size / 2, $"{f.Kind} starts at x {f.X}, in the sea"));
    }

    [Fact]
    public void Lakes_and_rivers_fill_to_the_configured_sea_level()
    {
        const byte seaLevel = 60;
        var world = TestWorlds.Flat(2048, 65, water: true);
        var settings = new GeneratorSettings { SeaLevel = seaLevel, Features = Options(lakes: 1, rivers: 1) };
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Features",
            session => new GeneratorStages(world, settings, data).Features(session)));

        Assert.Single(settings.PlacedFeatures, f => f.Kind == FeatureKind.Lake);
        Assert.Single(settings.PlacedFeatures, f => f.Kind == FeatureKind.River);
        Assert.All(settings.PlacedFeatures, f =>
        {
            Assert.Equal(seaLevel, f.WaterLevel);
            Assert.NotEmpty(f.Water);
        });
        Assert.Contains(seaLevel, world.Water!.Data);
        Assert.DoesNotContain(world.Water.Data, level => level is not (0 or seaLevel));
    }

    [Fact]
    public void Keeping_ground_fills_lakes_and_rivers_to_the_level_their_ground_was_made_for()
    {
        // Ground at 35 m, made for the game's 30 m sea: a 60 m sea level must not put a 60 m slab of water on it.
        var world = TestWorlds.Flat(2048, 35, water: true);
        var settings = new GeneratorSettings { SeaLevel = 60, KeepGroundHeight = true, Features = Options(lakes: 1, rivers: 1) };
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Features",
            session => new GeneratorStages(world, settings, data).Features(session)));

        Assert.Equal(2, settings.PlacedFeatures.Count);
        Assert.All(settings.PlacedFeatures, f => Assert.Equal(StampOp.DefaultWaterLevel, f.WaterLevel));
        Assert.DoesNotContain(world.Water!.Data, level => level is not (0 or StampOp.DefaultWaterLevel));
    }

    [Fact]
    public void Keeping_ground_preserves_the_depth_of_mountain_lakes_and_long_rivers()
    {
        var world = TestWorlds.Flat(2048, 90, water: true);
        var options = Options(lakes: 1, rivers: 1);
        options.MountainLakes = true;
        options.LongRivers = true;
        var settings = new GeneratorSettings { SeaLevel = 60, KeepGroundHeight = true, Features = options };
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Features",
            session => new GeneratorStages(world, settings, data).Features(session)));

        Assert.Contains(settings.PlacedFeatures, feature => feature.Kind == FeatureKind.Lake);
        Assert.Contains(settings.PlacedFeatures, feature => feature.Kind == FeatureKind.River);
        Assert.All(settings.PlacedFeatures, feature =>
        {
            Assert.Equal(85, feature.WaterLevel);
            Assert.NotEmpty(feature.Water);
        });
    }

    [Fact]
    public void A_low_sea_leaves_the_feature_floor_at_two_metres()
    {
        var world = TestWorlds.Flat(1024, 15, water: true);
        var settings = new GeneratorSettings { SeaLevel = 10, Features = Options(lakes: 1) };
        var data = new GeneratorData(_stamps, Mixer, PrefabLibrary.Empty, BiomeTable.Vanilla);
        Assert.True(new EditRunner(new UndoStack()).Run(world, "Features",
            session => new GeneratorStages(world, settings, data).Features(session)));

        Assert.Equal(TerrainBrush.ToRaw(2), world.Height.Data.Min());
    }

    [Fact]
    public void Mountain_lakes_hold_water_at_their_own_level_and_may_sit_on_mountains()
    {
        int tiles = Size / TerrainStage.TileSize;
        var allMountains = Enumerable.Repeat(TerrainType.Mountains, tiles * tiles).ToArray();

        var high = TestWorlds.Flat(Size, 100, water: true);
        var rwg = new List<Feature>();
        var result = Run(high, Options(lakes: 2), rwg, plan: allMountains);
        Assert.Empty(rwg);
        Assert.Single(result.Shortfalls);

        var options = Options(lakes: 2);
        options.MountainLakes = true;
        var own = new List<Feature>();
        Run(high, options, own, plan: allMountains);
        Assert.Equal(2, own.Count);
        // As far under the 100 m rim as RWG's 30 m sits under its 35 m base.
        Assert.All(own, f => Assert.Equal(95, f.WaterLevel));
        Assert.True(Wet(high) > 0);
    }

    [Fact]
    public void Long_rivers_run_downhill_with_their_water_stepping_down()
    {
        // Ground falling 1 m every 40 m from west to east, from 140 m to 38 m.
        var world = WorldWithGround((x, _) => 140 - x / 40f);
        var options = Options(lakes: 0, rivers: 1, seed: 4);
        options.LongRivers = true;
        options.RiverSegments = 6;
        var features = new List<Feature>();
        Run(world, options, features);

        var river = features.Where(f => f.Kind == FeatureKind.River).ToList();
        Assert.True(river.Count >= 3, $"Only {river.Count} river stamps.");
        Assert.All(features, f => Assert.Equal(1, f.Chain));
        for (int i = 1; i < river.Count; i++)
        {
            Assert.True(river[i].X > river[i - 1].X, "The river should head east, downhill.");
            Assert.True(river[i].WaterLevel <= river[i - 1].WaterLevel);
        }
        Assert.True(river[^1].WaterLevel < river[0].WaterLevel);
        Assert.All(river, f => Assert.NotEmpty(f.Water));
        Assert.All(river, f => Assert.DoesNotContain(f.Clipped, c => c[2] < 0));

        // Dropping one stamp takes the whole river.
        FeatureStage.Remove(world, features, [river[1]], _stamps, new EditSession("Drop", world));
        Assert.Empty(features);
        Assert.Equal(0, Wet(world));
    }

    private static World RiverRidge()
    {
        // A 60 m wide ridge across the first stamp's path, above a slope that falls to the east.
        return WorldWithGround((x, _) =>
        {
            int distance = Math.Abs(x - 320);
            float ridge = distance < 30 ? 2.5f * (1 + MathF.Cos(distance * MathF.PI / 30)) : 0;
            float slope = (Math.Clamp(x, 315, 500) - 315) / 5f + Math.Max(0, x - 500) / 40f;
            return 107 - slope + ridge;
        }, size: 1200);
    }

    private void PlaceRidgeRiver(World world, List<Feature> features, EditSession session, bool longRivers = true)
    {
        var options = Options(lakes: 0);
        options.LongRivers = longRivers;
        options.RiverSegments = 6;
        FeatureStage.PlaceByHand(world, FeatureKind.River, 300, 600, options, features, _stamps, Mixer,
            PrefabLibrary.Empty, [], null, 35, 4, session);
    }

    [Fact]
    public void A_long_river_cuts_a_channel_through_a_ridge()
    {
        var world = RiverRidge();
        var features = new List<Feature>();
        PlaceRidgeRiver(world, features, new EditSession("Place", world));

        var river = features.Where(f => f.Kind == FeatureKind.River && f.Chain != 0).ToList();
        Assert.True(river.Count > 1);
        var stamp = _stamps.Get("river_01");
        foreach (var f in river)
        {
            var rect = f.Reach(world.Size);
            float scale = f.Size / stamp.Size, centre = stamp.Size / 2f;
            float angle = -f.Rotation * MathF.PI / 180f;
            float cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            for (int z = rect.Z0; z < rect.Z1; z++)
                for (int x = rect.X0; x < rect.X1; x++)
                {
                    float dx = x - f.X, dz = z - f.Z;
                    float sx = (dx * cos + dz * sin) / scale + centre, sy = (-dx * sin + dz * cos) / scale + centre;
                    if (stamp.SampleWater(sx, sy) < 1e-5f) continue;
                    Assert.True(world.Water![x, z] > 0 || world.Height[x, z] / 257f - 0.5f <= f.WaterLevel,
                        $"Dry ground at ({x}, {z}) in the mask of a river stamp at ({f.X}, {f.Z}).");
                }
        }
        Assert.Contains(river.SelectMany(f => f.Clipped), c => c[2] < 0 && Math.Abs(c[0] - 320) < 30);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Removing_or_undoing_a_long_river_channel_restores_the_ground_and_water(bool undoPlacement)
    {
        var world = RiverRidge();
        var ground = (ushort[])world.Height.Data.Clone();
        var features = new List<Feature>();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Assert.True(runner.Run(world, "Place", session => PlaceRidgeRiver(world, features, session)));
        Assert.Contains(features.SelectMany(f => f.Clipped), c => c[2] < 0);
        Assert.True(Wet(world) > 0);

        if (undoPlacement)
            Assert.NotNull(undo.Undo());
        else
            Assert.True(runner.Run(world, "Remove", session => FeatureStage.Remove(world, features, [features[0]], _stamps, session)));

        Assert.Empty(features);
        Assert.Equal(ground, world.Height.Data);
        Assert.Equal(0, Wet(world));
    }

    [Fact]
    public void A_single_river_stamp_does_not_cut_a_channel()
    {
        var world = RiverRidge();
        var features = new List<Feature>();
        PlaceRidgeRiver(world, features, new EditSession("Place", world), longRivers: false);

        var river = Assert.Single(features);
        Assert.Equal(0, river.Chain);
        Assert.DoesNotContain(river.Clipped, c => c[2] < 0);
    }

    [Fact]
    public void A_terrain_run_takes_down_features_it_reaches_and_features_placed_by_hand_come_back_on_the_next_run()
    {
        var world = TestWorlds.Flat(Size, water: true);
        var features = new List<Feature>();
        FeatureStage.PlaceByHand(world, FeatureKind.Lake, 600, 600, Options(), features, _stamps, Mixer, PrefabLibrary.Empty, [], null, 35, 1,
            new EditSession("Place", world));
        Run(world, Options(lakes: 3), features);
        var placed = features.Single(f => f.ByHand);
        var far = features.Where(f => !f.ByHand && Math.Abs(f.X - 600) > 1200 && Math.Abs(f.Z - 600) > 1200).ToList();

        int down = FeatureStage.TakeDown(world, features, new GridRect(0, 0, 1000, 1000), _stamps, new EditSession("Terrain", world));
        Assert.True(down >= 1);
        Assert.Contains(placed, features);
        Assert.False(placed.Drawn);
        Assert.All(far, f => Assert.Contains(f, features));

        Run(world, Options(lakes: 1), features);
        Assert.True(placed.Drawn);
        Assert.NotEmpty(placed.Water);
    }

    [Fact]
    public void Removing_features_after_import_keeps_the_imported_ground_and_clears_lake_water()
    {
        var world = TestWorlds.Flat(1200, water: true);
        var settings = new GeneratorSettings();
        var features = settings.PlacedFeatures;
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Features", session => Run(world, Options(lakes: 1), features, session: session)));
        var lake = Assert.Single(features);
        Assert.True(lake.Drawn);
        Assert.NotEmpty(lake.Water);

        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;
        Assert.True(runner.Run(world, "Import Heightmap", session => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));
        Assert.True(runner.Run(world, "Remove features", session => FeatureStage.Remove(world, features, features, _stamps, session)));

        Assert.Equal(imported.Data, world.Height.Data);
        Assert.Equal(0, Wet(world));
        Assert.Empty(features);
    }

    [Fact]
    public void Undo_and_redo_height_import_restore_feature_records_ground_water_and_completion()
    {
        var world = TestWorlds.Flat(1200, metres: 10, water: true);
        var settings = new GeneratorSettings { Done = [GeneratorStage.Features] };
        var features = settings.PlacedFeatures;
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        Assert.True(runner.Run(world, "Place lake", session =>
            FeatureStage.PlaceByHand(world, FeatureKind.Lake, 600, 600, Options(), features, _stamps, Mixer,
                PrefabLibrary.Empty, [], null, 35, 1, session)));
        var lake = Assert.Single(features);
        Assert.True(lake.Drawn);
        Assert.NotEmpty(lake.Clipped);
        var run = lake.Water[0];
        var water = world.Water!;
        byte changedLevel = (byte)(lake.WaterLevel + 1);
        Assert.True(runner.Run(world, "Change water", session =>
        {
            session.Touch(water, new GridRect(run[1], run[0], run[1] + 1, run[0] + 1));
            water[run[1], run[0]] = changedLevel;
        }));
        var beforeHeight = (ushort[])world.Height.Data.Clone();
        var beforeWater = (byte[])water.Data.Clone();
        var beforeFeatures = JsonSerializer.Serialize(features);
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;

        Assert.True(runner.Run(world, "Import Heightmap", session => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));
        Assert.False(lake.Drawn);
        Assert.Empty(lake.Clipped);
        Assert.Empty(lake.Water);
        Assert.Equal(changedLevel, water[run[1], run[0]]);
        Assert.Equal(1, Wet(world));
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.Features));
        var afterWater = (byte[])water.Data.Clone();
        var afterFeatures = JsonSerializer.Serialize(features);

        Assert.NotNull(undo.Undo());
        Assert.Equal(beforeHeight, world.Height.Data);
        Assert.Equal(beforeWater, water.Data);
        Assert.Equal(beforeFeatures, JsonSerializer.Serialize(features));
        Assert.Equal(StageMark.Done, GeneratorPlan.Mark(settings, GeneratorStage.Features));

        Assert.NotNull(undo.Redo());
        Assert.Equal(imported.Data, world.Height.Data);
        Assert.Equal(afterWater, water.Data);
        Assert.Equal(afterFeatures, JsonSerializer.Serialize(features));
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.Features));
    }

    [Fact]
    public void A_hand_placed_lake_survives_import_and_draws_again_on_the_new_ground()
    {
        var world = TestWorlds.Flat(1200, water: true);
        var settings = new GeneratorSettings();
        var features = settings.PlacedFeatures;
        var options = Options(lakes: 0);
        options.MountainLakes = true;
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Place lake", session =>
            FeatureStage.PlaceByHand(world, FeatureKind.Lake, 600, 600, options, features, _stamps, Mixer,
                PrefabLibrary.Empty, [], null, 35, 1, session)));
        var lake = Assert.Single(features);
        Assert.True(lake.Drawn);
        Assert.NotEmpty(lake.Water);
        byte originalLevel = lake.WaterLevel;
        var imported = TestWorlds.Flat(world.Size, metres: 60).Height;

        Assert.True(runner.Run(world, "Import Heightmap", session => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, session)));
        Assert.Same(lake, Assert.Single(features));
        Assert.True(lake.ByHand);
        Assert.False(lake.Drawn);

        Assert.True(runner.Run(world, "Features", session => Run(world, options, features, session: session)));
        Assert.Same(lake, Assert.Single(features));
        Assert.True(lake.Drawn);
        Assert.NotEmpty(lake.Water);
        Assert.Equal(originalLevel + 20, lake.WaterLevel);
        Assert.True(world.Height[600, 600] < imported[600, 600]);
    }

    [Fact]
    public void Importing_identical_ground_clears_an_empty_features_mark_and_undo_restores_it()
    {
        var world = TestWorlds.Flat(128);
        var settings = new GeneratorSettings { RanEmpty = [GeneratorStage.Features] };
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        Assert.True(runner.Run(world, "Import Heightmap", session => HeightmapFile.ApplyImported(world, world.Height, settings, PrefabLibrary.Empty, session)));
        Assert.Equal(StageMark.NotRun, GeneratorPlan.Mark(settings, GeneratorStage.Features));
        Assert.NotNull(undo.Undo());
        Assert.Equal(StageMark.NothingPlaced, GeneratorPlan.Mark(settings, GeneratorStage.Features));
    }

    [Fact]
    public void A_hand_placed_long_river_that_does_not_fit_leaves_no_undo_step()
    {
        var world = TestWorlds.Flat(1200, water: true);
        var features = new List<Feature>();
        var options = Options(lakes: 0);
        options.LongRivers = true;
        var town = new TownSite { Township = "town", Cells = [[2, 4]] };
        var undo = new UndoStack();
        var runner = new EditRunner(undo);

        Assert.True(runner.Run(world, "Place river", session =>
        {
            var made = FeatureStage.PlaceByHand(world, FeatureKind.River, 375, 675, options, features, _stamps, Mixer,
                PrefabLibrary.Empty, [town], null, 38, 4, session);
            Assert.Empty(made);
        }));

        Assert.Empty(features);
        Assert.False(undo.CanUndo);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(0)]
    public void A_hand_placed_long_river_fills_at_the_current_ground_level_after_take_down(int rise)
    {
        var world = WorldWithGround((x, _) => 140 - x / 40f, size: 1200);
        var features = new List<Feature>();
        var options = Options(lakes: 0);
        options.LongRivers = true;
        options.RiverSegments = 6;
        var runner = new EditRunner(new UndoStack());
        Assert.True(runner.Run(world, "Place", session =>
            FeatureStage.PlaceByHand(world, FeatureKind.River, 300, 600, options, features, _stamps, Mixer,
                PrefabLibrary.Empty, [], null, 38, 4, session)));

        Assert.True(features.Count(f => f.Kind == FeatureKind.River) >= 3);
        Assert.Equal(FeatureKind.Lake, features[^1].Kind);
        Assert.All(features, f => Assert.Equal(1, f.Chain));
        byte[] originalLevels = features.Select(f => f.WaterLevel).ToArray();

        Assert.True(runner.Run(world, "Terrain", session =>
        {
            Assert.Equal(features.Count, FeatureStage.TakeDown(world, features, null, _stamps, session));
            if (rise == 0) return;
            session.Touch(world.Height, new GridRect(0, 0, world.Size, world.Size));
            ushort lift = TerrainBrush.ToRaw(rise);
            var height = world.Height.Data;
            for (int i = 0; i < height.Length; i++)
                height[i] += lift;
        }));
        Assert.All(features, f => Assert.False(f.Drawn));

        Assert.True(runner.Run(world, "Features", session => Run(world, options, features, session: session)));

        Assert.Equal(originalLevels.Length, features.Count);
        int tolerance = rise == 0 ? 0 : 1;
        for (int i = 0; i < features.Count; i++)
        {
            var f = features[i];
            Assert.True(f.Drawn);
            Assert.InRange(f.WaterLevel - originalLevels[i], rise - tolerance, rise + tolerance);
            Assert.NotEmpty(f.Water);
            if (i > 0) Assert.True(f.WaterLevel <= features[i - 1].WaterLevel);
        }
        Assert.True(features.Last(f => f.Kind == FeatureKind.River).WaterLevel < features[0].WaterLevel);
    }

    // ---- Loose prefabs on a feature that comes out (#814) ----

    private static readonly PrefabLibrary Loose = PrefabLibrary.Of(
    [
        new PrefabInfo("shop", "", new Int3(30, 12, 24), -2, 0, 0, [], null),
        new PrefabInfo("part_shed", "", new Int3(6, 4, 6), 0, 0, 0, [], null),
        new PrefabInfo("rwg_tile_downtown_cap", "", new Int3(150, 20, 150), 0, 0, 0, [], null),
    ]);

    private sealed record Site(World World, GeneratorSettings Settings, GeneratorStages Stages, UndoStack Undo, EditRunner Edits, ushort[] Ground);

    private Site OnUnevenGround(Func<int, int, float>? ground = null)
    {
        var world = WorldWithGround(ground ?? ((x, z) => 70 + x * 0.01f + 2 * MathF.Sin(z / 60f)), 1024);
        world.Biomes = TestWorlds.SplitBiomes(world.Size / 4, world.Size / 4, [BiomeLayout.ForestColor]);
        var settings = new GeneratorSettings();
        var undo = new UndoStack();
        return new(world, settings, new GeneratorStages(world, settings, new(_stamps, Mixer, Loose, BiomeTable.Vanilla)), undo,
            new EditRunner(undo), (ushort[])world.Height.Data.Clone());
    }

    /// <summary>Presses in a feature about 540 m wide.</summary>
    private Feature Press(Site s, FeatureKind kind, int x = 500, int z = 500, float baseHeight = 40)
    {
        var options = new FeatureOptions { Rows = [new FeatureRow { Kind = kind, Count = 1, ScaleMin = 3, ScaleMax = 3 }] };
        Assert.True(s.Edits.Run(s.World, "Place feature", session => FeatureStage.PlaceByHand(s.World, kind, x, z, options,
            s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, baseHeight, 1, session)));
        return s.Settings.PlacedFeatures[^1];
    }

    private static PrefabInstance Stand(Site s, int x, int z, string name = "shop", bool flatten = true)
    {
        var info = Loose.Find(name)!;
        PrefabInstance? placed = null;
        Assert.True(s.Edits.Run(s.World, "Place prefab", session => placed = Stand(s, info, x, z, session, flatten)));
        return placed!;
    }

    private static PrefabInstance Stand(Site s, PrefabInfo info, int x, int z, EditSession session, bool flatten = true)
    {
        int gx = s.World.GridToWorld(x), gz = s.World.GridToWorld(z);
        int ground = PrefabPlacer.MedianGround(s.World, PrefabPlacer.Footprint(s.World, info, gx, gz, 0));
        return PrefabPlacer.Place(s.World, info, new PrefabSpot(gx, PrefabPlacer.PrefabY(info, ground), gz, 0), flatten, session, library: Loose);
    }

    private static void Drop(Site s, params Feature[] which) =>
        Assert.True(s.Edits.Run(s.World, "Drop", session => s.Stages.DropFeatures(session, which)));

    private static float Metres(Site s, int x, int z) => World.HeightToMetres(s.World.Height[x, z]);

    private static void AssertLevel(Site s, PrefabInstance prefab)
    {
        int level = PrefabPlacer.GroundUnder(Loose.Find(prefab.Name)!, prefab.Position.Y);
        ushort raw = World.MetresToHeight(level);
        var f = PrefabPlacer.Footprint(s.World, prefab, Loose);
        for (int z = f.Z0; z < f.Z1; z++)
            for (int x = f.X0; x < f.X1; x++) Assert.Equal(raw, s.World.Height[x, z]);
    }

    /// <summary>No two neighbouring cells within 200 m of the prefab differ by more than <paramref name="most"/> metres.</summary>
    private static void AssertNoStep(Site s, PrefabInstance prefab, float most = 0.75f)
    {
        var f = PrefabPlacer.Footprint(s.World, prefab, Loose);
        var area = new GridRect(f.X0 - 200, f.Z0 - 200, f.X1 + 200, f.Z1 + 200).Clamp(s.World.Size - 1, s.World.Size - 1);
        float worst = 0;
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
                worst = Math.Max(worst, Math.Max(Math.Abs(Metres(s, x, z) - Metres(s, x + 1, z)), Math.Abs(Metres(s, x, z) - Metres(s, x, z + 1))));
        Assert.InRange(worst, 0, most);
    }

    private static int DifferentCells(Site s, GridRect? outside = null)
    {
        int count = 0;
        for (int i = 0; i < s.Ground.Length; i++)
            if (s.Ground[i] != s.World.Height.Data[i] && outside?.Contains(i % s.World.Size, i / s.World.Size) != true) count++;
        return count;
    }

    /// <summary>Metres east of the prefab where the ground is as it was before the feature.</summary>
    private static int SlopeWidth(Site s, PrefabInstance prefab)
    {
        var f = PrefabPlacer.Footprint(s.World, prefab, Loose);
        int z = (f.Z0 + f.Z1) / 2, x = s.World.Size - 1;
        while (x >= f.X1 && s.World.Height[x, z] == s.Ground[x + z * s.World.Size]) x--;
        return x - f.X1 + 1;
    }

    [Theory]
    [InlineData(FeatureKind.Lake)]
    [InlineData(FeatureKind.Crater)]
    public void A_poi_on_a_removed_feature_keeps_its_level_ground_with_a_slope_around_it(FeatureKind kind)
    {
        var s = OnUnevenGround();
        var feature = Press(s, kind);
        var shop = Stand(s, 485, 488);
        var position = shop.Position;
        var before = (ushort[])s.World.Height.Data.Clone();
        var water = (byte[])s.World.Water!.Data.Clone();

        Drop(s, feature);

        Assert.Equal(position, Assert.Single(s.World.Prefabs).Position);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        Assert.Equal(0, Wet(s.World));
        Assert.InRange(SlopeWidth(s, shop), 60, 90);
        Assert.Equal(0, DifferentCells(s, new GridRect(380, 380, 620, 620)));

        Assert.NotNull(s.Undo.Undo());
        Assert.Equal(before, s.World.Height.Data);
        Assert.Equal(water, s.World.Water.Data);
        Assert.Single(s.Settings.PlacedFeatures);
    }

    [Fact]
    public void The_slope_is_wider_for_a_larger_height_difference_and_no_shorter_than_the_normal_blend()
    {
        int Width(float baseHeight)
        {
            var s = OnUnevenGround((_, _) => 70);
            var feature = Press(s, FeatureKind.Lake, baseHeight: baseHeight);
            var shop = Stand(s, 485, 488);
            Drop(s, feature);
            AssertLevel(s, shop);
            return SlopeWidth(s, shop);
        }

        // The lake stamp digs half its base height in the middle.
        int shallow = Width(4), middle = Width(20), deep = Width(40);
        Assert.InRange(shallow, 12, PrefabPlacer.PoiBlend);
        Assert.InRange(middle, 32, 42);
        Assert.InRange(deep, 70, 82);
    }

    [Fact]
    public void Pieces_of_an_ungrouped_group_keep_their_ground_when_the_feature_goes()
    {
        var s = OnUnevenGround();
        var feature = Press(s, FeatureKind.Crater);
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new("shop", new Int3(0, 41, 0), 0), new("shop", new Int3(45, 41, 0), 0)]), Loose);
        Assert.True(s.Edits.Run(s.World, "Group", session => new PoiGroupPlacer(s.World, Loose).Place(group, 500, 500, 0, session)));
        Assert.True(s.Edits.Run(s.World, "Ungroup", session =>
            new PrefabGroup(s.World, Loose, [s.World.Prefabs[0]], []).Ungroup(session)));
        Assert.All(s.World.Prefabs, p => Assert.Null(p.Group));
        var levels = s.World.Prefabs.Select(p => s.World.Height[s.World.WorldToGrid(p.Position.X) + 5, s.World.WorldToGrid(p.Position.Z) + 5]).ToArray();

        Drop(s, feature);

        Assert.Equal(2, s.World.Prefabs.Count);
        for (int i = 0; i < 2; i++)
        {
            var f = PrefabPlacer.Footprint(s.World, s.World.Prefabs[i], Loose);
            for (int z = f.Z0; z < f.Z1; z++)
                for (int x = f.X0; x < f.X1; x++) Assert.Equal(levels[i], s.World.Height[x, z]);
            AssertNoStep(s, s.World.Prefabs[i]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_feature_placed_on_top_of_a_poi_comes_out_exactly(bool flatten)
    {
        var s = OnUnevenGround();
        Stand(s, 485, 488, flatten: flatten);
        Stand(s, 740, 480, flatten: flatten); // Partly outside the crater.
        var ground = (ushort[])s.World.Height.Data.Clone();
        var feature = Press(s, FeatureKind.Crater);
        Assert.NotEqual(ground, s.World.Height.Data);

        Drop(s, feature);

        Assert.Equal(ground, s.World.Height.Data);
    }

    [Fact]
    public void Features_without_a_poi_come_out_exactly()
    {
        var s = OnUnevenGround();
        var lake = Press(s, FeatureKind.Lake);
        var crater = Press(s, FeatureKind.Crater, 620, 560);
        Stand(s, 900, 900, flatten: false);

        Drop(s, lake, crater);

        Assert.Equal(s.Ground, s.World.Height.Data);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(120)]
    public void A_poi_at_the_edge_of_a_feature_keeps_its_ground_without_a_step_or_a_ditch(int inside)
    {
        var s = OnUnevenGround((_, _) => 70);
        var feature = Press(s, FeatureKind.Crater);
        int rim = Enumerable.Range(500, 400).First(x => s.World.Height[x, 500] == s.Ground[x + 500 * s.World.Size]);
        var shop = Stand(s, rim - inside, 488);
        int level = PrefabPlacer.GroundUnder(Loose.Find("shop")!, shop.Position.Y);
        Drop(s, feature);

        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        // Nothing of the crater is left as a ditch beside the POI.
        for (int x = 400; x < rim - inside; x++) Assert.InRange(Metres(s, x, 500), level - 0.05f, 70.5f);
    }

    [Fact]
    public void A_poi_on_two_overlapping_features_keeps_its_ground_when_both_go()
    {
        var s = OnUnevenGround();
        var lake = Press(s, FeatureKind.Lake, 460, 500);
        var crater = Press(s, FeatureKind.Crater, 560, 500);
        var shop = Stand(s, 495, 488);

        Drop(s, lake, crater);

        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        Assert.Equal(0, DifferentCells(s, new GridRect(330, 330, 690, 680)));
    }

    [Fact]
    public void Two_pois_close_together_both_keep_their_ground()
    {
        var s = OnUnevenGround();
        var lake = Press(s, FeatureKind.Lake);
        var a = Stand(s, 440, 488);
        var b = Stand(s, 530, 488);

        Drop(s, lake);

        AssertLevel(s, a);
        AssertLevel(s, b);
        AssertNoStep(s, a);
    }

    /// <summary>Stands a shop that belongs to the wilderness stage, with a record of the kind asked for.</summary>
    private static WildernessPoi StandWilderness(Site s, int x, int z, int order, byte kind)
    {
        var info = Loose.Find("shop")!;
        var poi = new WildernessPoi { Name = "shop", X = s.World.GridToWorld(x), Z = s.World.GridToWorld(z), Drawn = true, Order = order };
        Assert.True(s.Edits.Run(s.World, "Wilderness", session =>
        {
            var before = s.World.Height.Clone();
            var area = new GridRect(x - 25, z - 25, x + 60, z + 60);
            PrefabInstance? made = null;
            poi.Ground = GroundRecord.Capture(s.World, [area], () => made = Stand(s, info, x, z, session));
            if (kind != 4) poi.Ground = LegacyRecord(kind, before, s.World.Height, area);
            poi.Prefabs = [PlacedPrefab.Of(made!)];
            session.TouchList(s.Settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            s.Settings.PlacedWilderness.Add(poi);
        }));
        return poi;
    }

    private static byte[] LegacyRecord(byte kind, Grid<ushort> before, Grid<ushort> after, GridRect area)
    {
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(new System.IO.Compression.DeflateStream(bytes, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)))
        {
            for (int z = area.Z0; z < area.Z1; z++)
            {
                writer.Write(kind);
                writer.Write(z);
                writer.Write(area.X0);
                writer.Write(area.X1 - area.X0);
                for (int x = area.X0; x < area.X1; x++)
                    if (kind == 1) writer.Write((short)(before[x, z] - after[x, z]));
                    else writer.Write(before[x, z] - after[x, z]);
            }
            writer.Write((byte)0);
        }
        return bytes.ToArray();
    }

    [Theory]
    [InlineData((byte)4)]
    [InlineData((byte)1)]
    [InlineData((byte)3)]
    public void Removing_wilderness_pois_after_the_feature_leaves_the_ground_from_before_it(byte kind)
    {
        var s = OnUnevenGround();
        var lake = Press(s, FeatureKind.Lake);
        // Their level grounds and slopes meet.
        StandWilderness(s, 440, 488, 0, kind);
        StandWilderness(s, 492, 488, 1, kind);
        var before = (ushort[])s.World.Height.Data.Clone();
        var records = s.Settings.PlacedWilderness.Select(p => p.Ground).ToArray();

        Drop(s, lake);

        // The second POI's blend can reach the first one's cells, so only the second is wholly level.
        AssertLevel(s, s.World.Prefabs[1]);
        var after = (ushort[])s.World.Height.Data.Clone();
        Assert.True(s.Edits.Run(s.World, "Remove POIs", session => s.Stages.Remove(GeneratorStage.Wilderness, session)));
        Assert.Empty(s.World.Prefabs);
        Assert.Equal(s.Ground, s.World.Height.Data);

        Assert.NotNull(s.Undo.Undo());
        Assert.Equal(after, s.World.Height.Data);
        Assert.NotNull(s.Undo.Undo());
        Assert.Equal(before, s.World.Height.Data);
        Assert.Equal(records, s.Settings.PlacedWilderness.Select(p => p.Ground));
    }

    [Fact]
    public void Removing_a_wilderness_poi_leaves_the_ground_of_a_poi_placed_by_hand_beside_it()
    {
        var s = OnUnevenGround();
        var lake = Press(s, FeatureKind.Lake);
        var shop = Stand(s, 440, 488);
        StandWilderness(s, 510, 488, 0, 4);

        Drop(s, lake);
        Assert.True(s.Edits.Run(s.World, "Remove POIs", session => s.Stages.Remove(GeneratorStage.Wilderness, session)));

        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        Assert.InRange(SlopeWidth(s, shop), 60, 90);
    }

    [Fact]
    public void A_wilderness_poi_under_a_feature_keeps_its_record()
    {
        var s = OnUnevenGround();
        var poi = StandWilderness(s, 485, 488, 0, 4);
        var crater = Press(s, FeatureKind.Crater);

        Drop(s, crater);
        Assert.True(s.Edits.Run(s.World, "Remove POIs", session => s.Stages.Remove(GeneratorStage.Wilderness, session)));

        Assert.Equal(s.Ground, s.World.Height.Data);
    }

    [Fact]
    public void Planning_the_towns_again_leaves_no_pit_where_a_town_stood_on_a_feature()
    {
        var s = OnUnevenGround();
        var crater = Press(s, FeatureKind.Crater);
        crater.ByHand = false;
        Stand(s, 450, 450, "rwg_tile_downtown_cap");
        s.Settings.Sites.Add(new TownSite { Township = "town", Cells = [[3, 3]], Built = true });
        Assert.True(s.Edits.Run(s.World, "Replan", session => s.Stages.ReplanTowns(session, TestContext.Current.CancellationToken)));

        Assert.Empty(s.World.Prefabs);
        Assert.Empty(s.Settings.PlacedFeatures);
        // The levelled ground came back by the crater's whole depth: nothing in the middle is still at the crater's level.
        for (int z = 460; z < 590; z++)
            for (int x = 460; x < 590; x++) Assert.True(Metres(s, x, z) > 68, $"{Metres(s, x, z)} m at {x}, {z}");
    }

    [Fact]
    public void A_terrain_run_leaves_no_pit_outside_its_area_where_a_prefab_was_taken_down()
    {
        var s = OnUnevenGround();
        var crater = Press(s, FeatureKind.Crater);
        crater.ByHand = false;
        int edge = TerrainStage.RunRegion(new GridRect(0, 0, 1, 1), s.World.Size).X1;
        Stand(s, edge - 10, 350);
        var carved = (ushort[])s.World.Height.Data.Clone();
        Assert.True(Metres(s, edge + 30, 360) < 68);

        Assert.True(s.Edits.Run(s.World, "Terrain", session =>
            s.Stages.Terrain(session, area: new GridRect(0, 0, 1, 1), cancel: TestContext.Current.CancellationToken)));

        Assert.Empty(s.World.Prefabs);
        // Past the prefab's own blend the ground is as it was before the crater.
        for (int z = 0; z < s.World.Size; z++)
            for (int x = edge + 40; x < s.World.Size; x++) Assert.Equal(s.Ground[x + z * s.World.Size], s.World.Height[x, z]);
        Assert.NotNull(s.Undo.Undo());
        Assert.Equal(carved, s.World.Height.Data);
    }

    [Fact]
    public void A_poi_is_level_again_when_a_feature_placed_by_hand_comes_back_after_an_area_terrain_run()
    {
        var s = OnUnevenGround();
        Press(s, FeatureKind.Crater);
        int edge = TerrainStage.RunRegion(new GridRect(0, 0, 1, 1), s.World.Size).X1;
        var shop = Stand(s, edge + 60, 488);

        Assert.True(s.Edits.Run(s.World, "Terrain", session =>
            s.Stages.Terrain(session, area: new GridRect(0, 0, 1, 1), cancel: TestContext.Current.CancellationToken)));
        Assert.False(Assert.Single(s.Settings.PlacedFeatures).Drawn);
        Assert.Contains(shop, s.World.Prefabs);
        s.Settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];
        Assert.True(s.Edits.Run(s.World, "Features", session =>
            s.Stages.Features(session, cancel: TestContext.Current.CancellationToken)));

        Assert.True(Assert.Single(s.Settings.PlacedFeatures).Drawn);
        AssertLevel(s, shop);
    }

    [Fact]
    public void Dropping_overlapping_features_one_at_a_time_keeps_the_slope_gentle()
    {
        var s = OnUnevenGround((_, _) => 90);
        var first = Press(s, FeatureKind.Lake, 480, 500);
        var second = Press(s, FeatureKind.Lake, 520, 500);
        var shop = Stand(s, 485, 488);

        Drop(s, first);
        Drop(s, second);

        AssertLevel(s, shop);
        AssertNoStep(s, shop, 0.55f);
        Assert.InRange(SlopeWidth(s, shop), 120, 165);
    }

    [Fact]
    public void A_poi_on_a_generated_and_a_hand_placed_feature_is_level_after_an_area_terrain_run_and_a_features_run()
    {
        var s = OnUnevenGround();
        Press(s, FeatureKind.Crater);
        Press(s, FeatureKind.Lake, 520, 500).ByHand = false;
        int edge = TerrainStage.RunRegion(new GridRect(0, 0, 1, 1), s.World.Size).X1;
        var shop = Stand(s, edge + 60, 488);

        Assert.True(s.Edits.Run(s.World, "Terrain", session =>
            s.Stages.Terrain(session, area: new GridRect(0, 0, 1, 1), cancel: TestContext.Current.CancellationToken)));
        s.Settings.Features.Rows = [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];
        Assert.True(s.Edits.Run(s.World, "Features", session =>
            s.Stages.Features(session, cancel: TestContext.Current.CancellationToken)));

        Assert.True(Assert.Single(s.Settings.PlacedFeatures).Drawn);
        AssertLevel(s, shop);
    }

    [Fact]
    public void Removing_a_wilderness_poi_beside_a_later_prefab_leaves_no_step_after_its_features_go_one_at_a_time()
    {
        var s = OnUnevenGround((_, _) => 90);
        var first = Press(s, FeatureKind.Lake, 480, 500);
        var second = Press(s, FeatureKind.Lake, 520, 500);
        StandWilderness(s, 510, 488, 0, 4);
        // Its blend changes ground the wilderness POI's blend changed before.
        var shop = Stand(s, 455, 488);

        Drop(s, first);
        Drop(s, second);
        Assert.True(s.Edits.Run(s.World, "Remove POIs", session => s.Stages.Remove(GeneratorStage.Wilderness, session)));

        AssertLevel(s, shop);
        AssertNoStep(s, shop, 0.55f);
    }
}
