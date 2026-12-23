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
}
