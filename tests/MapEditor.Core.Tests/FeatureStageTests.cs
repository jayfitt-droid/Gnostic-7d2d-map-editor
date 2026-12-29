using System.Numerics;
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
    public void Feature_edits_beside_a_long_river_undo_and_redo_exactly()
    {
        var world = RiverRidge();
        var features = new List<Feature>();
        var undo = new UndoStack();
        var runner = new EditRunner(undo);
        List<(ushort[] Height, byte[] Water, string Features)> states = [Take()];
        // Copies made on the way, as a save in the background holds them: later edits must not reach them.
        List<(List<Feature> Features, string Records)> copies = [];

        Edit("Place river", session => PlaceRidgeRiver(world, features, session));
        Edit("Place crater", session => PlaceCrater(150, 200, session));
        Edit("Place second crater", session => PlaceCrater(150, 1000, session));
        Edit("Remove crater", session => FeatureStage.Remove(world, features, [features.First(f => f.Kind == FeatureKind.Crater)], _stamps, session));
        Edit("Take down", session => Assert.True(FeatureStage.TakeDown(world, features, null, _stamps, session) > 2));
        Assert.All(features, f => Assert.False(f.Drawn));
        Edit("Draw again", session => Run(world, Options(lakes: 0), features, session: session));
        Assert.All(features, f => Assert.True(f.Drawn));
        Edit("Remove river", session => FeatureStage.Remove(world, features, [features.First(f => f.Chain != 0)], _stamps, session));

        for (int round = 0; round < 2; round++)
        {
            for (int i = states.Count - 2; i >= 0; i--)
            {
                Assert.NotNull(undo.Undo());
                AssertState(i);
            }
            Assert.False(undo.CanUndo);
            for (int i = 1; i < states.Count; i++)
            {
                Assert.NotNull(undo.Redo());
                AssertState(i);
            }
        }
        Assert.All(copies, c => Assert.Equal(c.Records, JsonSerializer.Serialize(c.Features)));

        void PlaceCrater(float x, float z, EditSession session) => FeatureStage.PlaceByHand(world, FeatureKind.Crater, x, z,
            Options(lakes: 0), features, _stamps, Mixer, PrefabLibrary.Empty, [], null, 35, 4, session);

        void Edit(string name, Action<EditSession> edit)
        {
            Assert.True(runner.Run(world, name, edit));
            states.Add(Take());
            copies.Add((features.Select(f => f.Clone()).ToList(), JsonSerializer.Serialize(features)));
        }

        (ushort[] Height, byte[] Water, string Features) Take() =>
            (world.Height.Data.ToArray(), world.Water!.Data.ToArray(), JsonSerializer.Serialize(features));

        void AssertState(int i)
        {
            Assert.True(states[i].Height.AsSpan().SequenceEqual(world.Height.Data), $"The heights of state {i} are not back.");
            Assert.True(states[i].Water.AsSpan().SequenceEqual(world.Water!.Data), $"The water of state {i} is not back.");
            Assert.Equal(states[i].Features, JsonSerializer.Serialize(features));
        }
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
        new PrefabInfo(BridgeOp.Tile, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
        new PrefabInfo(BridgeOp.End, "POIs", new Int3(14, 14, 9), -1, 0, 0, ["rwgonly"], null),
    ]);

    private sealed record Site(World World, GeneratorSettings Settings, GeneratorStages Stages, UndoStack Undo, EditRunner Edits, ushort[] Ground)
    {
        public List<PlacedBridge> Bridges { get; init; } = [];
    }

    private Site OnUnevenGround(Func<int, int, float>? ground = null)
    {
        var world = WorldWithGround(ground ?? ((x, z) => 70 + x * 0.01f + 2 * MathF.Sin(z / 60f)), 1024);
        world.Biomes = TestWorlds.SplitBiomes(world.Size / 4, world.Size / 4, [BiomeLayout.ForestColor]);
        var settings = new GeneratorSettings();
        var undo = new UndoStack();
        var bridges = new List<PlacedBridge>();
        return new(world, settings, new GeneratorStages(world, settings, new(_stamps, Mixer, Loose, BiomeTable.Vanilla), bridges), undo,
            new EditRunner(undo), (ushort[])world.Height.Data.Clone()) { Bridges = bridges };
    }

    /// <summary>Presses in a feature about 540 m wide.</summary>
    private Feature Press(Site s, FeatureKind kind, int x = 500, int z = 500, float baseHeight = 40)
    {
        var options = new FeatureOptions { Rows = [new FeatureRow { Kind = kind, Count = 1, ScaleMin = 3, ScaleMax = 3 }] };
        Assert.True(s.Edits.Run(s.World, "Place feature", session => FeatureStage.PlaceByHand(s.World, kind, x, z, options,
            s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, baseHeight, 1, session, stages: s.Settings, bridges: s.Bridges)));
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
    private static void AssertNoStep(Site s, PrefabInstance prefab, float most = 0.75f) => Assert.InRange(WorstStep(s, prefab), 0, most);

    private static float WorstStep(Site s, PrefabInstance prefab)
    {
        var f = PrefabPlacer.Footprint(s.World, prefab, Loose);
        var area = new GridRect(f.X0 - 200, f.Z0 - 200, f.X1 + 200, f.Z1 + 200).Clamp(s.World.Size - 1, s.World.Size - 1);
        float worst = 0;
        for (int z = area.Z0; z < area.Z1; z++)
            for (int x = area.X0; x < area.X1; x++)
                worst = Math.Max(worst, Math.Max(Math.Abs(Metres(s, x, z) - Metres(s, x + 1, z)), Math.Abs(Metres(s, x, z) - Metres(s, x, z + 1))));
        return worst;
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

    // ---- Loose prefabs on a feature placed by hand, out of the world after a terrain run (#820) ----

    private static readonly GridRect Corner = new(0, 0, 1, 1);
    private static readonly GridRect CornerRegion = TerrainStage.RunRegion(Corner, 1024);

    private static void NewTerrain(Site s, GridRect? area = null, int seed = 1) =>
        Assert.True(s.Edits.Run(s.World, "Terrain", session => s.Stages.Terrain(session, new TerrainOptions { Seed = seed },
            area ?? Corner, cancel: TestContext.Current.CancellationToken)));

    /// <summary>Runs the features stage without any generated features.</summary>
    private static void DrawAgain(Site s)
    {
        s.Settings.Features.Rows = NoneGenerated();
        Assert.True(s.Edits.Run(s.World, "Features", session =>
            s.Stages.Features(session, cancel: TestContext.Current.CancellationToken)));
    }

    private static List<FeatureRow> NoneGenerated() => [.. FeatureStage.Order.Select(kind => new FeatureRow { Kind = kind, Count = 0 })];

    private static void AssertSameOutside(ushort[] expected, Site s, GridRect region)
    {
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] != s.World.Height.Data[i] && !region.Contains(i % s.World.Size, i / s.World.Size))
                Assert.Fail($"{expected[i]} became {s.World.Height.Data[i]} at {i % s.World.Size}, {i / s.World.Size}");
    }

    private static ushort[] Heights(Site s) => (ushort[])s.World.Height.Data.Clone();

    [Theory]
    [InlineData(FeatureKind.Crater, 60)]
    [InlineData(FeatureKind.Lake, 60)]
    [InlineData(FeatureKind.Crater, 1)] // The slope reaches into the terrain run's blend band.
    [InlineData(FeatureKind.Lake, 1)]
    public void A_poi_on_a_feature_placed_by_hand_stays_level_when_new_terrain_takes_the_feature_out(FeatureKind kind, int fromEdge)
    {
        var s = OnUnevenGround();
        var feature = Press(s, kind);
        var shop = Stand(s, CornerRegion.X1 + fromEdge, 300);
        var before = Heights(s);

        NewTerrain(s);

        Assert.False(feature.Drawn);
        Assert.NotEmpty(feature.Held!);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        var held = Heights(s);

        Drop(s, feature);
        Assert.Empty(s.Settings.PlacedFeatures);
        Assert.Equal(held, s.World.Height.Data);
        Assert.NotNull(s.Undo.Undo());

        DrawAgain(s);
        feature = Assert.Single(s.Settings.PlacedFeatures);
        Assert.True(feature.Drawn);
        Assert.Null(feature.Held);
        AssertSameOutside(before, s, CornerRegion);
        AssertNoStep(s, shop);

        Drop(s, feature);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void New_terrain_twice_holds_the_poi_again_or_puts_the_ground_back_if_it_is_gone(bool deletePoi)
    {
        var s = OnUnevenGround();
        var crater = Press(s, FeatureKind.Crater);
        var shop = Stand(s, CornerRegion.X1 + 1, 300);
        var before = Heights(s);

        NewTerrain(s);
        if (deletePoi)
            Assert.True(s.Edits.Run(s.World, "Delete", session =>
            {
                session.TouchList(s.World.Prefabs, p => p.Clone(), GridRect.Empty);
                s.World.Prefabs.Clear();
            }));
        int taken = -1;
        Assert.True(s.Edits.Run(s.World, "Terrain", session => taken = s.Stages.Terrain(session, new TerrainOptions { Seed = 2 }, Corner,
            cancel: TestContext.Current.CancellationToken).Changes.Features));

        Assert.Equal(0, taken);
        if (deletePoi) Assert.Null(crater.Held);
        else
        {
            Assert.NotEmpty(crater.Held!);
            AssertLevel(s, shop);
            AssertNoStep(s, shop);
        }
        DrawAgain(s);
        AssertSameOutside(before, s, CornerRegion);
        if (!deletePoi) AssertNoStep(s, shop);
    }

    [Fact]
    public void A_poi_deleted_while_its_feature_is_out_leaves_no_mark_when_the_feature_comes_back()
    {
        var s = OnUnevenGround();
        Press(s, FeatureKind.Crater);
        Stand(s, CornerRegion.X1 + 60, 300);
        var before = Heights(s);
        NewTerrain(s);
        s.World.Prefabs.Clear();

        DrawAgain(s);

        AssertSameOutside(before, s, CornerRegion);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public void A_poi_on_two_features_stays_level_when_one_goes_while_both_are_out(int gone, bool generated)
    {
        var s = OnUnevenGround();
        Press(s, FeatureKind.Crater, 480, 460);
        Press(s, FeatureKind.Lake, 560, 520);
        var shop = Stand(s, CornerRegion.X1 + 80, 470);
        var before = Heights(s);
        if (generated) s.Settings.PlacedFeatures[gone].ByHand = false;

        NewTerrain(s);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        if (!generated) Drop(s, s.Settings.PlacedFeatures[gone]);
        AssertLevel(s, shop);
        DrawAgain(s);

        var left = Assert.Single(s.Settings.PlacedFeatures);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        Drop(s, left);
        AssertLevel(s, shop);
        AssertNoStep(s, shop);
        for (int i = generated ? 2 : 3; i > 0; i--) Assert.NotNull(s.Undo.Undo());
        if (generated) return;
        // With both still there, everything comes back.
        DrawAgain(s);
        AssertSameOutside(before, s, CornerRegion);
    }

    [Theory]
    [InlineData(2, true, true)]
    [InlineData(8, true, true)]
    [InlineData(25, true, true)]
    [InlineData(2, false, true)]
    [InlineData(8, false, true)]
    [InlineData(25, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, false, false)]
    public void A_poi_in_a_crater_beside_the_wall_of_a_canyon_gets_no_cliff_when_both_come_out(int gap, bool canyonByHand, bool craterByHand)
    {
        // 15 m deep with a flat floor, and a wall about 4 m wide.
        WriteStamp("canyon_01", 128, d => d < 60 / 64f ? (0, 0.375f, 0) : (0, 0, 0));
        var s = OnUnevenGround();
        var canyon = Press(s, FeatureKind.Canyon, 380);
        int edge = Enumerable.Range(380, 400).First(x => s.World.Height[x, 500] == s.Ground[x + 500 * s.World.Size]);
        var crater = Press(s, FeatureKind.Crater, 640);
        var shop = Stand(s, edge + gap, 488);
        var before = Heights(s);
        Drop(s, canyon, crater);
        float most = WorstStep(s, shop) + 0.05f;
        Assert.InRange(most, 0, 0.75f);
        Assert.NotNull(s.Undo.Undo());
        s.Settings.PlacedFeatures[0].ByHand = canyonByHand;
        s.Settings.PlacedFeatures[1].ByHand = craterByHand;

        NewTerrain(s);

        AssertLevel(s, shop);
        AssertNoStep(s, shop, most);
        if (!canyonByHand || !craterByHand)
        {
            DrawAgain(s);
            AssertLevel(s, shop);
            return;
        }
        NewTerrain(s, seed: 2);
        AssertLevel(s, shop);
        AssertNoStep(s, shop, most);
        DrawAgain(s);
        AssertLevel(s, shop);
        AssertSameOutside(before, s, CornerRegion);
        Assert.NotNull(s.Undo.Undo());
        for (int gone = 0; gone < 2; gone++)
        {
            Drop(s, s.Settings.PlacedFeatures[gone]);
            DrawAgain(s);
            AssertLevel(s, shop);
            Drop(s, s.Settings.PlacedFeatures[0]);
            AssertLevel(s, shop);
            for (int i = 0; i < 3; i++) Assert.NotNull(s.Undo.Undo());
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(8)]
    [InlineData(25)]
    public void New_terrain_that_reaches_only_one_of_two_features_that_are_out_leaves_no_cliff(int gap)
    {
        WriteStamp("canyon_01", 128, d => d < 60 / 64f ? (0, 0.375f, 0) : (0, 0, 0));
        var s = OnUnevenGround();
        var canyon = Press(s, FeatureKind.Canyon, 480);
        int edge = Enumerable.Range(480, 400).First(x => s.World.Height[x, 500] == s.Ground[x + 500 * s.World.Size]);
        var crater = Press(s, FeatureKind.Crater, 790);
        // Both come out together, as the stamps of a long river do.
        canyon.Chain = crater.Chain = 1;
        Assert.True(canyon.Reach(s.World.Size).X0 < CornerRegion.X1 && crater.Reach(s.World.Size).X0 >= CornerRegion.X1);
        var shop = Stand(s, edge + gap, 488);
        var before = Heights(s);

        NewTerrain(s);
        AssertLevel(s, shop);
        float most = WorstStep(s, shop) + 0.05f;
        Assert.InRange(most, 0, 0.75f);
        NewTerrain(s, seed: 2);

        AssertLevel(s, shop);
        AssertNoStep(s, shop, most);
        DrawAgain(s);
        AssertSameOutside(before, s, CornerRegion);
    }

    [Fact]
    public void A_poi_on_a_feature_that_lowers_the_ground_and_one_that_raises_it_is_level_when_either_goes()
    {
        for (int gone = 0; gone < 2; gone++)
        {
            var s = OnUnevenGround();
            // The crater stamp is 20 m high, so on a base of 2 m it raises the ground.
            Press(s, FeatureKind.Lake, 460, 460, baseHeight: 30);
            Press(s, FeatureKind.Crater, 560, 460, baseHeight: 2);
            var shop = Stand(s, CornerRegion.X1 + 80, 448);
            var before = Heights(s);

            NewTerrain(s);
            AssertLevel(s, shop);
            AssertNoStep(s, shop);
            Drop(s, s.Settings.PlacedFeatures[gone]);
            DrawAgain(s);
            AssertLevel(s, shop);
            // The two nearly cancel out at the POI, so the slope is only as wide as a normal blend.
            AssertNoStep(s, shop, 1.3f);

            Assert.NotNull(s.Undo.Undo());
            Assert.NotNull(s.Undo.Undo());
            DrawAgain(s);
            AssertSameOutside(before, s, CornerRegion);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_poi_in_a_long_river_placed_by_hand_stays_level_and_every_step_undoes(bool pastTheEndOfAStamp)
    {
        var s = OnUnevenGround((x, _) => 85 - x / 40f);
        s.World.Water = new Grid<byte>(s.World.Size, s.World.Size);
        s.World.Roads = new Grid<byte>(s.World.Size, s.World.Size);
        Assert.True(s.Edits.Run(s.World, "River", session => FeatureStage.PlaceByHand(s.World, FeatureKind.River, 225, 375,
            new FeatureOptions { LongRivers = true, RiverSegments = 4, Rows = [new FeatureRow { Kind = FeatureKind.River, Count = 1, ScaleMin = 1, ScaleMax = 1 }] },
            s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, 38, 4, session, stages: s.Settings, bridges: s.Bridges)));
        var river = s.Settings.PlacedFeatures;
        Assert.True(river.Count > 2, $"{river.Count} stamps");
        Assert.All(river, f => Assert.Equal(1, f.Chain));
        var ground = Heights(s);
        // On the river's lowered ground outside the run's region.
        int spot = Enumerable.Range(0, ground.Length).Where(i => i % 1024 is > 390 and < 900 && i / 1024 is > 100 and < 900)
            .MaxBy(i => s.Ground[i] - ground[i]);
        var (standX, standZ) = (spot % 1024 - 15, spot / 1024 - 12);
        if (pastTheEndOfAStamp)
        {
            // The stamps are 180 m long, and each starts inside the one before it.
            var (from, to) = (new Vector2(river[1].X, river[1].Z), new Vector2(river[2].X, river[2].Z));
            var spotPast = from + Vector2.Normalize(to - from) * 112;
            (standX, standZ) = ((int)spotPast.X - 15, (int)spotPast.Y - 12);
            Assert.True(s.Ground[(int)spotPast.X + (int)spotPast.Y * 1024] > ground[(int)spotPast.X + (int)spotPast.Y * 1024]);
        }
        var shop = Stand(s, Math.Max(CornerRegion.X1 + 1, standX), standZ);
        var before = Heights(s);
        var water = (byte[])s.World.Water!.Data.Clone();

        // The test stamp has upright banks. What is left of them when the river is dropped while it is drawn is the measure.
        Drop(s, river[0]);
        float banks = WorstStep(s, shop) + 0.75f;
        Assert.NotNull(s.Undo.Undo());
        s.Settings.Features.Rows = NoneGenerated();

        RunAndUndo(s,
            () =>
            {
                NewTerrain(s);
                Assert.All(river, f => Assert.False(f.Drawn));
                Assert.Contains(river, f => f.Held is { Count: > 0 });
                AssertLevel(s, shop);
                AssertNoStep(s, shop, banks);
            },
            () =>
            {
                NewTerrain(s, seed: 2);
                AssertLevel(s, shop);
            },
            () =>
            {
                DrawAgain(s);
                Assert.All(river, f => Assert.Null(f.Held));
                AssertLevel(s, shop);
                AssertSameOutside(before, s, CornerRegion);
            },
            () =>
            {
                Drop(s, river[0]);
                Assert.Empty(river);
                AssertLevel(s, shop);
                AssertNoStep(s, shop, banks);
            });
        Assert.Equal(before, s.World.Height.Data);
        Assert.Equal(water, s.World.Water!.Data);
    }

    [Fact]
    public void Held_ground_is_saved_with_the_project()
    {
        var s = OnUnevenGround();
        Press(s, FeatureKind.Crater);
        Stand(s, CornerRegion.X1 + 60, 300);
        var before = Heights(s);
        NewTerrain(s);
        string path = Path.Combine(_dir, "held" + ProjectStore.Extension);
        ProjectStore.Save(s.World, path, new ProjectStore.ProjectSettings { Generator = s.Settings });

        var world = ProjectStore.Load(path, out var saved);
        var settings = saved.Generator!;
        Assert.NotEmpty(Assert.Single(settings.PlacedFeatures).Held!);
        var loaded = new Site(world, settings, new GeneratorStages(world, settings, new(_stamps, Mixer, Loose, BiomeTable.Vanilla)),
            s.Undo, s.Edits, s.Ground);
        DrawAgain(loaded);

        AssertSameOutside(before, loaded, CornerRegion);
    }

    [Fact]
    public void Importing_a_heightmap_forgets_the_ground_held_for_a_feature_that_is_out()
    {
        var s = OnUnevenGround();
        var crater = Press(s, FeatureKind.Crater);
        Stand(s, CornerRegion.X1 + 60, 300);
        NewTerrain(s);
        var held = crater.Held;
        Assert.NotEmpty(held!);

        var imported = TestWorlds.Flat(s.World.Size, metres: 60).Height;
        Assert.True(s.Edits.Run(s.World, "Import", session => HeightmapFile.ApplyImported(s.World, imported, s.Settings, Loose, session)));
        Assert.Null(crater.Held);
        Assert.NotNull(s.Undo.Undo());
        Assert.Same(held, Assert.Single(s.Settings.PlacedFeatures).Held);
        Assert.NotNull(s.Undo.Redo());
        Assert.Null(Assert.Single(s.Settings.PlacedFeatures).Held);
    }

    [Fact]
    public void A_poi_under_a_feature_placed_by_hand_is_not_held()
    {
        var s = OnUnevenGround();
        var shop = Stand(s, CornerRegion.X1 + 60, 300);
        var ground = Heights(s);
        var crater = Press(s, FeatureKind.Crater);
        var before = Heights(s);

        NewTerrain(s);
        Assert.Null(crater.Held);
        AssertSameOutside(ground, s, CornerRegion);
        AssertLevel(s, shop);

        // New terrain finds it level now. The crater still goes on top of it.
        NewTerrain(s, seed: 2);
        DrawAgain(s);
        AssertSameOutside(before, s, CornerRegion);
    }

    [Fact]
    public void A_poi_raised_from_a_crater_floor_is_level_after_each_terrain_and_features_run()
    {
        // The crater digs down to the terrain floor, so drawn on its own it goes below the POI.
        var s = OnUnevenGround((x, _) => 14 + x * 0.004f);
        var crater = Press(s, FeatureKind.Crater, baseHeight: 45);
        Assert.NotEmpty(crater.Clipped);
        int middle = 480;
        var info = Loose.Find("shop")!;
        PrefabInstance shop = null!;
        Assert.True(s.Edits.Run(s.World, "Raised", session => shop = PrefabPlacer.Place(s.World, info,
            new PrefabSpot(s.World.GridToWorld(middle), PrefabPlacer.PrefabY(info, 6), s.World.GridToWorld(middle), 0), true, session, library: Loose)));
        AssertLevel(s, shop);

        ushort[]? first = null;
        for (int round = 0; round < 2; round++)
        {
            NewTerrain(s);
            AssertLevel(s, shop);
            DrawAgain(s);
            AssertLevel(s, shop);
            AssertNoStep(s, shop);
            if (first is null) first = Heights(s);
            else AssertSameOutside(first, s, CornerRegion);
        }
        s.World.Prefabs.Clear();
        Drop(s, crater);
        // Without the POI, all that is left is the ground its own blend changed.
        for (int z = 0; z < 1024; z++)
            for (int x = 384; x < 1024; x++)
                if (x < middle - 30 || z < middle - 30 || x > middle + 60 || z > middle + 60)
                    Assert.Equal(s.Ground[x + z * 1024], s.World.Height[x, z]);
    }

    // ---- Roads and bridges under and on a feature placed by hand (#811) ----

    /// <summary>The grids and everything with a ground record.</summary>
    private sealed record Snapshot(ushort[] Height, byte[] Roads, byte[] Water, string Records);

    private static Snapshot Take(Site s) => new((ushort[])s.World.Height.Data.Clone(), (byte[])s.World.Roads!.Data.Clone(),
        (byte[])s.World.Water!.Data.Clone(), JsonSerializer.Serialize(new { s.Settings, s.Bridges }));

    private static void AssertGrids(Snapshot expected, Site s)
    {
        Assert.Equal(expected.Height, s.World.Height.Data);
        Assert.Equal(expected.Roads, s.World.Roads!.Data);
        Assert.Equal(expected.Water, s.World.Water!.Data);
    }

    /// <summary>Low ground, so that a lake or river in it fills.</summary>
    private Site OnLowGround()
    {
        var s = OnUnevenGround((x, z) => 45 + x * 0.004f + MathF.Sin(z / 60f));
        s.World.Water = new Grid<byte>(s.World.Size, s.World.Size);
        s.World.Roads = new Grid<byte>(s.World.Size, s.World.Size);
        return s;
    }

    /// <summary>Runs the steps, then undoes them one by one: each undo puts back the grids and the records.</summary>
    private static void RunAndUndo(Site s, params Action[] steps)
    {
        var before = new Stack<Snapshot>();
        foreach (var step in steps)
        {
            before.Push(Take(s));
            step();
        }
        while (before.TryPop(out var expected))
        {
            Assert.NotNull(s.Undo.Undo());
            AssertGrids(expected, s);
            Assert.Equal(expected.Records, Take(s).Records);
        }
    }

    /// <summary>Lays a road on a low bank, as a stage does.</summary>
    private static HighwayRoad Lay(Site s, EditSession session, Vector2 from, Vector2 to, RoadType type = RoadType.Asphalt, float bank = 3)
    {
        float radius = type == RoadType.Asphalt ? 7 : 3;
        var road = new HighwayRoad { Type = type, Radius = radius, Points = [[from.X, from.Y], [to.X, to.Y]] };
        var path = new RoadPath([from, to], type, radius);
        var line = RoadOp.Centreline(path.Points, RoadOp.CornerRounding(type));
        float[] profile = [.. RoadOp.HeightProfile(s.World, line, type).Select(h => h + bank)];
        return GroundCaptures.Run(captures =>
        {
            new RoadLayer(s.World, Loose, session, captures, BuildCounter.None).Lay(road, path, line, profile);
            return road;
        });
    }

    private static void LayHighways(Site s, params (Vector2 From, Vector2 To)[] roads) => LayHighways(s, 3, roads);

    private static void LayHighways(Site s, float bank, params (Vector2 From, Vector2 To)[] roads) =>
        Assert.True(s.Edits.Run(s.World, "Highways", session =>
        {
            session.TouchList(s.Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            foreach (var (from, to) in roads) s.Settings.PlacedRoads.Add(Lay(s, session, from, to, bank: bank));
        }));

    /// <summary>Two highways that cross on the feature.</summary>
    private static void LayCrossing(Site s) =>
        LayHighways(s, (new(60, 470), new(960, 540)), (new(480, 60), new(560, 960)));

    private static void RemoveStage(Site s, GeneratorStage stage) =>
        Assert.True(s.Edits.Run(s.World, "Remove " + stage, session => s.Stages.Remove(stage, session)));

    private static void DropAll(Site s) => Drop(s, [.. s.Settings.PlacedFeatures]);

    public static TheoryData<FeatureKind, bool, bool> FeatureOrders()
    {
        var data = new TheoryData<FeatureKind, bool, bool>();
        foreach (var kind in FeatureStage.Order)
            foreach (bool roadsFirstIn in new[] { true, false })
                foreach (bool roadsFirstOut in new[] { true, false }) data.Add(kind, roadsFirstIn, roadsFirstOut);
        return data;
    }

    [Theory]
    [MemberData(nameof(FeatureOrders))]
    public void Crossing_highways_and_a_feature_come_out_exactly_in_either_order(FeatureKind kind, bool roadsFirstIn, bool roadsFirstOut)
    {
        var s = OnLowGround();
        var start = Take(s);
        Action place = () => Press(s, kind), lay = () => LayCrossing(s), drop = () => DropAll(s), clear = () => RemoveStage(s, GeneratorStage.Highways);

        RunAndUndo(s,
            roadsFirstIn ? lay : place,
            roadsFirstIn ? place : lay,
            roadsFirstOut ? clear : drop,
            () =>
            {
                (roadsFirstOut ? drop : clear)();
                AssertGrids(start, s);
            });
        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(FeatureKind.Lake)]
    [InlineData(FeatureKind.River)]
    [InlineData(FeatureKind.Canyon)]
    [InlineData(FeatureKind.Crater)]
    public void Highways_that_go_from_under_a_feature_leave_the_feature_in_the_ground_from_before_them(FeatureKind kind)
    {
        var alone = OnLowGround();
        Press(alone, kind);
        var s = OnLowGround();
        LayCrossing(s);
        Press(s, kind);
        RemoveStage(s, GeneratorStage.Highways);

        Assert.Equal(alone.World.Height.Data, s.World.Height.Data);
        Assert.DoesNotContain(s.World.Roads!.Data, cell => cell != 0);
    }

    [Theory]
    [InlineData(140, true)]
    [InlineData(140, false)]
    [InlineData(50, true)]
    [InlineData(50, false)]
    public void A_highway_and_a_long_river_come_out_exactly_in_either_order(int west, bool roadsFirstOut)
    {
        // From 50 m the overlapping parts dig to the floor.
        var s = OnUnevenGround((x, _) => west - x / 40f);
        s.World.Water = new Grid<byte>(s.World.Size, s.World.Size);
        s.World.Roads = new Grid<byte>(s.World.Size, s.World.Size);
        var start = Take(s);
        LayHighways(s, (new(400, 60), new(480, 960)));
        var options = Options(lakes: 0);
        options.LongRivers = true;
        options.RiverSegments = 4;
        Assert.True(s.Edits.Run(s.World, "River", session => FeatureStage.PlaceByHand(s.World, FeatureKind.River, 225, 525, options,
            s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, 38, 4, session, stages: s.Settings, bridges: s.Bridges)));
        Assert.True(s.Settings.PlacedFeatures.Count > 1);
        Assert.True(Wet(s.World) > 0);

        if (roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);
        Drop(s, s.Settings.PlacedFeatures[0]);
        if (!roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);

        Assert.Empty(s.Settings.PlacedFeatures);
        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_highway_with_a_generated_bridge_and_a_crater_come_out_exactly(bool roadsFirstIn, bool roadsFirstOut)
    {
        var s = OnLowGround();
        var start = Take(s);
        void Build() => Assert.True(s.Edits.Run(s.World, "Highways", session =>
        {
            session.TouchList(s.Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            var built = BridgeOp.Build(s.World, new BridgePlan(BridgeKit.From(Loose)!, false, 500, 455, 10, 45), session);
            Assert.NotEmpty(built.Ground);
            s.Settings.PlacedRoads.Add(new HighwayRoad
            {
                Kind = HighwayKind.Bridge, Type = RoadType.Asphalt, Points = [[455, 500], [545, 500]], Ground = built.Ground, Prefabs = built.Prefabs,
            });
            s.Settings.PlacedRoads.Add(Lay(s, session, new(60, 500), new(455, 500)));
            s.Settings.PlacedRoads.Add(Lay(s, session, new(545, 500), new(960, 500)));
        }));

        if (roadsFirstIn) Build();
        Press(s, FeatureKind.Crater);
        if (!roadsFirstIn) Build();
        if (roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);
        DropAll(s);
        if (!roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);

        Assert.Empty(s.World.Prefabs);
        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void A_tool_bridge_over_a_highway_and_a_crater_come_out_exactly(bool bridgeFirstIn, bool bridgeFirstOut)
    {
        var s = OnLowGround();
        var start = Take(s);
        LayHighways(s, (new(400, 60), new(400, 960)));
        void Build() => Assert.True(s.Edits.Run(s.World, "Bridge", session =>
        {
            // The deck stands clear of the ground, so its ramps are long banks. One crosses the highway.
            var line = new BridgeLine(false, 500, 455, 10);
            BridgeTool.Add(s.World, BridgeKit.From(Loose)!, s.Bridges, line, BridgeTool.AutoY(s.World, line) + 5, session, generator: s.Settings);
        }));
        void Clear() => Assert.True(s.Edits.Run(s.World, "Remove bridge", session =>
            BridgeTool.Remove(s.World, s.Bridges, Assert.Single(s.Bridges), session, Loose, s.Settings)));

        RunAndUndo(s,
            bridgeFirstIn ? Build : () => Press(s, FeatureKind.Crater),
            bridgeFirstIn ? () => Press(s, FeatureKind.Crater) : Build,
            bridgeFirstOut ? Clear : () => DropAll(s),
            bridgeFirstOut ? () => DropAll(s) : Clear,
            () =>
            {
                RemoveStage(s, GeneratorStage.Highways);
                Assert.Empty(s.World.Prefabs);
                AssertGrids(start, s);
            });
    }

    /// <summary>A wilderness POI with a gravel road to the highway at x 800.</summary>
    private static void BuildWilderness(Site s, int x)
    {
        var poi = StandWilderness(s, x, 488, 1, 4);
        Assert.True(s.Edits.Run(s.World, "Gravel road", session =>
        {
            session.TouchList(s.Settings.PlacedWilderness, p => p.Clone(), GridRect.Empty);
            poi = s.Settings.PlacedWilderness[^1];
            poi.Road = Lay(s, session, new(x + 30, 500), new(800, 500), RoadType.Gravel, 1.5f);
            poi.RoadOrder = 2;
        }));
    }

    [Theory]
    [InlineData(90, true)]
    [InlineData(90, false)]
    [InlineData(440, true)]
    [InlineData(440, false)]
    public void A_crater_over_a_gravel_road_and_a_highway_comes_out_exactly(int x, bool poiFirstOut)
    {
        var s = OnLowGround();
        var start = Take(s);
        LayHighways(s, (new(700, 60), new(700, 960)));
        BuildWilderness(s, x);
        Press(s, FeatureKind.Crater);

        if (poiFirstOut) RemoveStage(s, GeneratorStage.Wilderness);
        DropAll(s);
        if (!poiFirstOut) RemoveStage(s, GeneratorStage.Wilderness);
        RemoveStage(s, GeneratorStage.Highways);

        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Ground_edited_by_hand_on_a_highway_before_a_crater_is_kept(bool roadsFirstOut)
    {
        var s = OnLowGround();
        LayCrossing(s);
        var edited = new GridRect(498, 498, 508, 508);
        ushort raised = TerrainBrush.ToRaw(60);
        Assert.True(s.Edits.Run(s.World, "Edit", session =>
        {
            session.Touch(s.World.Height, edited);
            for (int z = edited.Z0; z < edited.Z1; z++) s.World.Height.Row(z)[edited.X0..edited.X1].Fill(raised);
        }));
        Press(s, FeatureKind.Crater);

        if (roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);
        DropAll(s);
        if (!roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);

        for (int z = edited.Z0; z < edited.Z1; z++)
            for (int x = edited.X0; x < edited.X1; x++) Assert.Equal(raised, s.World.Height[x, z]);
        Assert.Equal(0, DifferentCells(s, edited));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_slope_a_wilderness_poi_holds_over_a_highway_goes_with_the_poi(bool withBridge)
    {
        Site Build(bool withPoi)
        {
            var s = OnLowGround();
            var lake = Press(s, FeatureKind.Lake);
            LayHighways(s, (new(555, 60), new(555, 960)));
            if (withPoi) StandWilderness(s, 485, 488, 0, 4);
            if (withBridge)
                Assert.True(s.Edits.Run(s.World, "Bridge", session =>
                {
                    var line = new BridgeLine(true, 540, 560, 6);
                    BridgeTool.Add(s.World, BridgeKit.From(Loose)!, s.Bridges, line, BridgeTool.AutoY(s.World, line) + 3, session, generator: s.Settings);
                }));
            Drop(s, lake);
            if (withBridge)
                Assert.True(s.Edits.Run(s.World, "Remove bridge", session =>
                    BridgeTool.Remove(s.World, s.Bridges, s.Bridges[0], session, Loose, s.Settings)));
            return s;
        }

        var without = Build(false);
        var s = Build(true);
        var start = OnLowGround();
        // The slope reaches the highway, past the POI's own ground.
        Assert.NotEqual(without.World.Height[555, 500], s.World.Height[555, 500]);
        // It stays under the bridge's ramp when the bridge goes first.
        for (int z = 505; z < 525; z++)
            for (int x = 535; x < 545; x++) Assert.True(s.World.Height[x, z] < without.World.Height[x, z] - 257, $"No slope at {x}, {z}");

        RemoveStage(s, GeneratorStage.Wilderness);
        AssertGrids(Take(without), s);
        RemoveStage(s, GeneratorStage.Highways);
        AssertGrids(Take(start), s);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_crater_on_a_bank_taller_than_the_ground_it_leaves_comes_out_exactly(bool roadsFirstOut)
    {
        // The ground under the bank would go below the floor, and below 0, with the crater's full depth.
        var s = OnUnevenGround((_, _) => 6);
        s.World.Water = new Grid<byte>(s.World.Size, s.World.Size);
        s.World.Roads = new Grid<byte>(s.World.Size, s.World.Size);
        var start = Take(s);
        Assert.True(s.Edits.Run(s.World, "Highways", session =>
        {
            session.TouchList(s.Settings.PlacedRoads, r => r.Clone(), GridRect.Empty);
            s.Settings.PlacedRoads.Add(Lay(s, session, new(60, 500), new(960, 500), bank: 12));
        }));
        var crater = Press(s, FeatureKind.Crater);
        Assert.Contains(crater.Clipped, c => s.World.Height[c[0], c[1]] > TerrainBrush.ToRaw(2));
        crater = JsonSerializer.Deserialize<Feature>(JsonSerializer.Serialize(crater))!;
        s.Settings.PlacedFeatures[0] = crater;

        if (roadsFirstOut)
        {
            RemoveStage(s, GeneratorStage.Highways);
            var alone = OnUnevenGround((_, _) => 6);
            Press(alone, FeatureKind.Crater);
            Assert.Equal(alone.World.Height.Data, s.World.Height.Data);
        }
        DropAll(s);
        if (!roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);

        AssertGrids(start, s);
    }

    public static TheoryData<int, string> BankOrders()
    {
        var data = new TheoryData<int, string>();
        foreach (int bank in new[] { 2, 5 })
            foreach (string order in new[] { "ABR", "ARB", "BAR", "BRA", "RAB", "RBA", "FR", "RF" }) data.Add(bank, order);
        return data;
    }

    /// <summary>A and B are the canyons, F is both at once, R the roads.</summary>
    [Theory]
    [MemberData(nameof(BankOrders))]
    public void Two_overlapping_canyons_on_a_highway_bank_come_out_exactly_in_every_order(int bank, string order)
    {
        var s = OnLowGround();
        var start = Take(s);
        LayHighways(s, bank, (new(60, 470), new(960, 540)));
        var a = Press(s, FeatureKind.Canyon);
        var b = Press(s, FeatureKind.Canyon, 600);
        Assert.Contains(s.World.Height.Data, h => h == TerrainBrush.ToRaw(2));

        // Undo replaces the list, so the features are looked up by place.
        Action Step(char step) => step switch
        {
            'A' => () => Drop(s, s.Settings.PlacedFeatures.Single(f => f.X == a.X)),
            'B' => () => Drop(s, s.Settings.PlacedFeatures.Single(f => f.X == b.X)),
            'F' => () => DropAll(s),
            _ => () => RemoveStage(s, GeneratorStage.Highways),
        };
        RunAndUndo(s, [.. order[..^1].Select(Step), () =>
        {
            Step(order[^1])();
            AssertGrids(start, s);
        }]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void Features_roads_a_poi_and_a_bridge_in_a_random_order_come_out_exactly(int seed)
    {
        var rand = new Random(seed);
        var s = OnLowGround();
        var start = Take(s);
        var log = new List<string>();

        // The stages build highways before POIs, and tool bridges stand on both. The features go in anywhere between.
        var steps = new List<(string Name, Action Run)>
        {
            ("highways", () => LayHighways(s, 1 + rand.Next(7), (new(60, 400 + rand.Next(200)), new(960, 400 + rand.Next(200))),
                (new(400 + rand.Next(200), 60), new(400 + rand.Next(200), 960)))),
            ("poi", () => BuildWilderness(s, 200 + rand.Next(300))),
            ("bridge", () => Assert.True(s.Edits.Run(s.World, "Bridge", session =>
            {
                var line = new BridgeLine(false, 420 + rand.Next(160), 440 + rand.Next(60), 10);
                BridgeTool.Add(s.World, BridgeKit.From(Loose)!, s.Bridges, line, BridgeTool.AutoY(s.World, line) + 1 + rand.Next(5), session,
                    generator: s.Settings);
            }))),
        };
        int features = 2 + rand.Next(3);
        for (int i = 0; i < features; i++)
        {
            var kind = FeatureStage.Order[rand.Next(FeatureStage.Order.Length)];
            int x = 350 + rand.Next(300), z = 350 + rand.Next(300);
            steps.Insert(rand.Next(steps.Count + 1), ($"{kind} {x},{z}", () => Press(s, kind, x, z)));
        }
        foreach (var (name, run) in steps)
        {
            log.Add(name);
            run();
        }

        // Newest first for what the stages built, with the features going anywhere between.
        var standing = new Queue<(string Name, Action Run)>(
        [
            ("bridge out", () => Assert.True(s.Edits.Run(s.World, "Remove bridge", session =>
                BridgeTool.Remove(s.World, s.Bridges, Assert.Single(s.Bridges), session, Loose, s.Settings)))),
            ("poi out", () => RemoveStage(s, GeneratorStage.Wilderness)),
            ("highways out", () => RemoveStage(s, GeneratorStage.Highways)),
        ]);
        while (standing.Count + s.Settings.PlacedFeatures.Count > 0)
        {
            int pick = rand.Next(standing.Count + s.Settings.PlacedFeatures.Count);
            if (pick < standing.Count)
            {
                var (name, run) = standing.Dequeue();
                log.Add(name);
                run();
            }
            else
            {
                var feature = s.Settings.PlacedFeatures[pick - standing.Count];
                log.Add($"{feature.Kind} {feature.X},{feature.Z} out");
                Drop(s, feature);
            }
        }

        int heights = DifferentCells(s);
        int paint = s.World.Roads!.Data.Zip(start.Roads).Count(c => c.First != c.Second);
        int water = s.World.Water!.Data.Zip(start.Water).Count(c => c.First != c.Second);
        Assert.True(heights + paint + water == 0, $"Left {heights} heights, {paint} paint, {water} water: {string.Join("; ", log)}");
        Assert.Empty(s.World.Prefabs);
    }

    [Fact]
    public void A_crater_an_older_version_placed_on_a_highway_still_comes_out_first_exactly()
    {
        var s = OnLowGround();
        var start = Take(s);
        LayCrossing(s);
        // The older version left the roads' records as they were.
        var options = new FeatureOptions { Rows = [new FeatureRow { Kind = FeatureKind.Crater, Count = 1, ScaleMin = 3, ScaleMax = 3 }] };
        Assert.True(s.Edits.Run(s.World, "Place feature", session => FeatureStage.PlaceByHand(s.World, FeatureKind.Crater, 500, 500, options,
            s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, 40, 1, session)));

        DropAll(s);
        RemoveStage(s, GeneratorStage.Highways);

        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_crater_over_a_highway_beside_a_placed_group_comes_out_exactly(bool roadsFirstOut)
    {
        var s = OnLowGround();
        var start = Take(s);
        LayHighways(s, (new(60, 540), new(960, 540)));
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new("shop", new Int3(0, 41, 0), 0), new("shop", new Int3(45, 41, 0), 0)]), Loose);
        Assert.True(s.Edits.Run(s.World, "Group", session => new PoiGroupPlacer(s.World, Loose).Place(group, 110, 500, 0, session)));
        var crater = Press(s, FeatureKind.Crater, 540);
        Assert.True(crater.Reach(s.World.Size).X0 < PrefabPlacer.Footprint(s.World, s.World.Prefabs[1], Loose).X1 + PrefabPlacer.PoiBlend);

        if (roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);
        DropAll(s);
        if (!roadsFirstOut) RemoveStage(s, GeneratorStage.Highways);
        Assert.True(s.Edits.Run(s.World, "Delete group", session =>
            new PrefabGroup(s.World, Loose, [s.World.Prefabs[0]], []).Delete(session)));

        Assert.Empty(s.World.Prefabs);
        AssertGrids(start, s);
    }

    // ---- Roads, POIs and bridges that kept a feature's water out (#825) ----

    /// <summary>Lake or river water where the feature has it: its cells, without how the runs are split.</summary>
    private static HashSet<(int, int)> Cells(Feature f)
    {
        var cells = f.Water.SelectMany(r => Enumerable.Range(r[1], r[2] - r[1]).Select(x => (x, r[0]))).ToList();
        Assert.Equal(cells.Count, cells.Distinct().Count());
        return [.. cells];
    }

    /// <summary>The same water, records of it and ground as in <paramref name="alone"/>, which never had anything on the feature.</summary>
    private static void AssertAsAlone(Site alone, Site s)
    {
        Assert.Equal(alone.World.Height.Data, s.World.Height.Data);
        AssertWaterAsAlone(alone, s);
    }

    private static void AssertWaterAsAlone(Site alone, Site s)
    {
        Assert.Equal(alone.World.Water!.Data, s.World.Water!.Data);
        Assert.Equal(alone.Settings.PlacedFeatures.Select(Cells), s.Settings.PlacedFeatures.Select(Cells));
    }

    private static void AssertDryStrip(Site alone, Site s) =>
        Assert.InRange(Wet(s.World), 1, Wet(alone.World) - 100);

    private static void AddBridge(Site s, BridgeLine line, int raise = 5) => Assert.True(s.Edits.Run(s.World, "Bridge", session =>
        BridgeTool.Add(s.World, BridgeKit.From(Loose)!, s.Bridges, line, BridgeTool.AutoY(s.World, line) + raise, session, generator: s.Settings)));

    private void RemoveBridge(Site s) => Assert.True(s.Edits.Run(s.World, "Remove bridge", session =>
        BridgeTool.Remove(s.World, s.Bridges, Assert.Single(s.Bridges), session, Loose, s.Settings, _stamps)));

    private static void RunHighways(Site s) => Assert.True(s.Edits.Run(s.World, "Generate highways", session =>
        s.Stages.Highways(session, cancel: TestContext.Current.CancellationToken)));

    private static void Set<T>(Site s, Grid<T> grid, GridRect area, T value) where T : unmanaged =>
        Assert.True(s.Edits.Run(s.World, "By hand", session =>
        {
            session.Touch(grid, area);
            for (int z = area.Z0; z < area.Z1; z++) grid.Row(z)[area.X0..area.X1].Fill(value);
        }));

    private Site Alone(FeatureKind kind)
    {
        var s = OnLowGround();
        Press(s, kind);
        return s;
    }

    [Theory]
    [InlineData(FeatureKind.Lake, false)]
    [InlineData(FeatureKind.Lake, true)]
    [InlineData(FeatureKind.River, false)]
    [InlineData(FeatureKind.River, true)]
    public void A_feature_placed_on_a_highway_is_full_once_the_highway_goes(FeatureKind kind, bool runAgain)
    {
        var alone = Alone(kind);
        var s = OnLowGround();
        var start = Take(s);
        RunAndUndo(s,
            () => LayHighways(s, kind == FeatureKind.Lake ? 6 : 10, (new(60, 470), new(960, 540))),
            () =>
            {
                Press(s, kind);
                AssertDryStrip(alone, s);
            },
            () =>
            {
                if (runAgain) RunHighways(s);
                else RemoveStage(s, GeneratorStage.Highways);
                AssertAsAlone(alone, s);
            },
            () =>
            {
                DropAll(s);
                AssertGrids(start, s);
            });
        AssertGrids(start, s);
    }

    [Theory]
    [InlineData(FeatureKind.Lake)]
    [InlineData(FeatureKind.River)]
    public void A_feature_placed_on_a_tool_bridge_is_full_once_the_bridge_goes(FeatureKind kind)
    {
        var alone = Alone(kind);
        var s = OnLowGround();
        var start = Take(s);
        RunAndUndo(s,
            () => AddBridge(s, new(false, 500, 455, 10), kind == FeatureKind.Lake ? 5 : 14),
            () =>
            {
                Press(s, kind);
                AssertDryStrip(alone, s);
            },
            () =>
            {
                RemoveBridge(s);
                AssertAsAlone(alone, s);
            },
            () =>
            {
                DropAll(s);
                AssertGrids(start, s);
            });
    }

    [Theory]
    [InlineData("move")]
    [InlineData("rebuild")]
    [InlineData("highways")]
    public void A_bridge_that_is_built_again_leaves_the_lake_full_where_it_stood(string how)
    {
        var alone = Alone(FeatureKind.Lake);
        var s = OnLowGround();
        if (how == "highways") LayHighways(s, 4, (new(480, 60), new(560, 960)));
        AddBridge(s, new(false, 500, 455, 10));
        Press(s, FeatureKind.Lake);
        AssertDryStrip(alone, s);
        var kit = BridgeKit.From(Loose)!;

        RunAndUndo(s,
            () =>
            {
                if (how == "highways") RunHighways(s);
                else
                    Assert.True(s.Edits.Run(s.World, how, session =>
                    {
                        if (how == "rebuild") BridgeTool.RebuildEvery(s.World, kit, s.Bridges, session, generator: s.Settings, stamps: _stamps);
                        else BridgeTool.Replace(s.World, kit, s.Bridges, s.Bridges[0], new(false, 560, 455, 10), 50, session, generator: s.Settings, stamps: _stamps);
                    }));
                Assert.Single(s.Bridges);
                AssertWaterAsAlone(alone, s);
            },
            () =>
            {
                RemoveBridge(s);
                AssertAsAlone(alone, s);
            });
    }

    [Theory]
    [InlineData(440, false)] // The POI in the lake.
    [InlineData(90, false)] // Only its road.
    [InlineData(440, true)]
    public void A_lake_placed_on_a_wilderness_poi_and_its_road_is_full_once_they_go(int x, bool withHighways)
    {
        var alone = Alone(FeatureKind.Lake);
        var s = OnLowGround();
        var start = Take(s);
        BuildWilderness(s, x);
        Press(s, FeatureKind.Lake);
        AssertDryStrip(alone, s);

        RunAndUndo(s,
            () =>
            {
                RemoveStage(s, withHighways ? GeneratorStage.Highways : GeneratorStage.Wilderness);
                AssertAsAlone(alone, s);
            },
            () =>
            {
                DropAll(s);
                AssertGrids(start, s);
            });
    }

    [Fact]
    public void Water_and_ground_edited_by_hand_stay_when_the_highway_goes()
    {
        var alone = Alone(FeatureKind.Lake);
        var s = OnLowGround();
        LayHighways(s, 6, (new(60, 500), new(960, 500)));
        Press(s, FeatureKind.Lake);
        int bank = Enumerable.Range(465, 35).First(x => s.World.Water![x, 500] == 0 && alone.World.Water![x, 500] > 0);
        GridRect island = new(bank, 498, bank + 6, 504), erased = new(490, 525, 510, 530);
        Assert.Equal(100, CountWet(erased));
        Set(s, s.World.Height, island, TerrainBrush.ToRaw(60));
        Set(s, s.World.Water!, erased, (byte)0);

        // The second highway raises the ground the water was taken off, and goes too.
        LayHighways(s, 16, (new(60, 540), new(960, 540)));
        Assert.True(Metres(s, 500, 527) > 31);
        RemoveStage(s, GeneratorStage.Highways);

        for (int z = 0; z < s.World.Size; z++)
            for (int x = 0; x < s.World.Size; x++)
                if (island.Contains(x, z) || erased.Contains(x, z)) Assert.Equal(0, s.World.Water![x, z]);
                else if (alone.World.Water![x, z] != s.World.Water![x, z]) Assert.Fail($"Water differs at {x}, {z}");

        int CountWet(GridRect r) => Enumerable.Range(r.Z0, r.Z1 - r.Z0).Sum(z => s.World.Water!.Row(z)[r.X0..r.X1].ToArray().Count(w => w > 0));
    }

    [Theory]
    [InlineData(0, true)] // Drained.
    [InlineData(28, true)] // Filled again to a lower level.
    [InlineData(0, false)] // Drained on one side of the road only.
    public void A_lake_whose_water_was_changed_by_hand_gets_no_strip_of_its_old_water(byte level, bool bothSides)
    {
        var alone = Alone(FeatureKind.Lake);
        var s = OnLowGround();
        LayHighways(s, 6, (new(60, 500), new(960, 500)));
        var lake = Press(s, FeatureKind.Lake);
        AssertDryStrip(alone, s);
        Assert.True(s.Edits.Run(s.World, "Water", session =>
        {
            var water = s.World.Water!;
            session.Touch(water, new(0, 0, s.World.Size, s.World.Size));
            for (int z = 0; z < (bothSides ? s.World.Size : 500); z++)
                foreach (ref byte w in water.Row(z)) if (w > 0) w = level;
        }));
        var before = (byte[])s.World.Water!.Data.Clone();
        var record = Cells(lake);

        RemoveStage(s, GeneratorStage.Highways);

        if (bothSides)
        {
            Assert.Equal(before, s.World.Water.Data);
            Assert.Equal(record, Cells(s.Settings.PlacedFeatures[0]));
        }
        else Assert.Equal(Wet(alone.World) - record.Count(c => c.Item2 < 500), Wet(s.World));
    }

    [Fact]
    public void Two_overlapping_lakes_at_different_levels_are_full_once_the_highway_goes()
    {
        void PressBoth(Site s)
        {
            var options = new FeatureOptions { Rows = [new FeatureRow { Kind = FeatureKind.Lake, Count = 1, ScaleMin = 3, ScaleMax = 3 }] };
            foreach (var (x, offset) in new[] { (420, 0), (620, 4) })
                Assert.True(s.Edits.Run(s.World, "Lake", session => FeatureStage.PlaceByHand(s.World, FeatureKind.Lake, x, 500, options,
                    s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, 40, 1, session, offset, s.Settings, s.Bridges)));
        }
        var alone = OnLowGround();
        PressBoth(alone);
        Assert.Equal(2, alone.Settings.PlacedFeatures.Select(f => f.WaterLevel).Distinct().Count());
        var s = OnLowGround();
        var start = Take(s);
        LayHighways(s, 6, (new(60, 500), new(960, 500)));
        PressBoth(s);
        AssertDryStrip(alone, s);

        RemoveStage(s, GeneratorStage.Highways);
        Assert.Equal(alone.World.Height.Data, s.World.Height.Data);
        // Full everywhere. Where both lakes cover the strip, the first one fills it.
        Assert.Equal(alone.World.Water!.Data.Select(w => w > 0), s.World.Water!.Data.Select(w => w > 0));
        var (first, second) = (s.Settings.PlacedFeatures[0], s.Settings.PlacedFeatures[1]);
        Assert.Empty(Cells(first).Intersect(Cells(second)));
        foreach (var f in s.Settings.PlacedFeatures)
            Assert.All(Cells(f), c => Assert.Equal(f.WaterLevel, s.World.Water[c.Item1, c.Item2]));
        Assert.Equal(Wet(s.World), Cells(first).Count + Cells(second).Count);
        DropAll(s);
        AssertGrids(start, s);
    }

    [Fact]
    public void A_long_river_placed_on_a_highway_is_full_once_the_highway_goes()
    {
        Site Build(bool withRoad)
        {
            var s = OnUnevenGround((x, _) => 60 - x / 100f);
            s.World.Water = new Grid<byte>(s.World.Size, s.World.Size);
            s.World.Roads = new Grid<byte>(s.World.Size, s.World.Size);
            if (withRoad) LayHighways(s, 10, (new(372, 552), new(960, 552)));
            var options = Options(lakes: 0);
            options.LongRivers = true;
            options.RiverSegments = 1;
            Assert.True(s.Edits.Run(s.World, "River", session => FeatureStage.PlaceByHand(s.World, FeatureKind.River, 225, 525, options,
                s.Settings.PlacedFeatures, _stamps, Mixer, Loose, [], null, 38, 4, session, stages: s.Settings, bridges: s.Bridges)));
            return s;
        }
        var alone = Build(false);
        var s = Build(true);
        Assert.True(s.Settings.PlacedFeatures.Count > 1);
        Assert.Equal(alone.Settings.PlacedFeatures.Select(f => (f.X, f.Z, f.WaterLevel)), s.Settings.PlacedFeatures.Select(f => (f.X, f.Z, f.WaterLevel)));
        AssertDryStrip(alone, s);

        RemoveStage(s, GeneratorStage.Highways);
        AssertWaterAsAlone(alone, s);
        DropAll(s);
        Assert.Equal(0, Wet(s.World));
        Assert.Equal(0, DifferentCells(s));
    }

    [Fact]
    public void A_group_beside_the_highway_keeps_its_ground_when_the_lake_fills()
    {
        Site Build(bool withRoad)
        {
            var s = OnLowGround();
            if (withRoad) LayHighways(s, 6, (new(60, 500), new(960, 500)));
            Press(s, FeatureKind.Lake);
            return s;
        }
        var alone = Build(false);
        var s = Build(true);
        AssertDryStrip(alone, s);
        var group = new PoiGroup(new PoiGroupFile("rwg_group_test.xml", "Test",
            [new("shop", new Int3(0, 41, 0), 0), new("shop", new Int3(45, 41, 0), 0)]), Loose);
        Assert.True(s.Edits.Run(s.World, "Group", session => new PoiGroupPlacer(s.World, Loose).Place(group, 500, 510, 0, session)));

        RemoveStage(s, GeneratorStage.Highways);
        foreach (var prefab in s.World.Prefabs)
        {
            AssertLevel(s, prefab);
            var f = PrefabPlacer.Footprint(s.World, prefab, Loose);
            Assert.Equal(0, s.World.Water![f.X0 + 5, f.Z0 + 5]);
        }
        Assert.True(s.Edits.Run(s.World, "Delete group", session =>
            new PrefabGroup(s.World, Loose, [s.World.Prefabs[0]], []).Delete(session)));
        AssertAsAlone(alone, s);
    }

    [Fact]
    public void Reading_the_ground_under_a_tool_bridge_for_a_road_plan_leaves_no_trace()
    {
        var alone = Alone(FeatureKind.Lake);
        var s = OnLowGround();
        AddBridge(s, new(false, 500, 455, 10));
        var lake = Press(s, FeatureKind.Lake);
        AssertDryStrip(alone, s);
        s.Settings.RoadPlan = new RoadPlan(1, true, [], [], []);
        var before = Take(s);
        var records = lake.Water;

        using (s.Stages.PrepareRoadEdit(null)) { }

        AssertGrids(before, s);
        Assert.Equal(before.Records, Take(s).Records);
        Assert.Same(lake, Assert.Single(s.Settings.PlacedFeatures));
        Assert.Same(records, lake.Water);
    }

    [Fact]
    public void Highways_come_out_from_under_a_lake_without_the_game_folder()
    {
        var s = OnLowGround();
        LayHighways(s, 6, (new(60, 500), new(960, 500)));
        Press(s, FeatureKind.Lake);
        var water = (byte[])s.World.Water!.Data.Clone();
        var stages = new GeneratorStages(s.World, s.Settings, new(StampLibrary.Empty, Mixer, Loose, BiomeTable.Vanilla), s.Bridges);

        Assert.True(s.Edits.Run(s.World, "Remove highways", session => stages.Remove(GeneratorStage.Highways, session)));

        Assert.Empty(s.Settings.PlacedRoads);
        Assert.Equal(water, s.World.Water.Data);
    }
}
