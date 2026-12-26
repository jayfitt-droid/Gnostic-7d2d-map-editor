using System.Numerics;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.Tests;

public sealed class WildernessStageTests
{
    private const int Size = 4096;
    private const uint Forest = 0x004000, Desert = 0xFFE477;

    private static readonly RwgMixer Mixer = RwgMixer.Parse(XDocument.Parse("""
        <rwgmixer>
          <world name="t">
            <property name="world_size" value="0,99000"/>
            <property class="wilderness"><property name="count" value="3, 6, 9"/></property>
            <property class="forest_wilderness"><property name="count" value="4, 8, 12"/></property>
          </world>
        </rwgmixer>
        """), Size);

    private static readonly PrefabMarker Exit = new(new Int3(12, 0, 0), new Int3(6, 1, 4), MarkerType.RoadExit);

    private static PrefabInfo Poi(string name, int size, int tier, string[] tags, params PrefabMarker[] markers) =>
        new(name, "POIs", new Int3(size, 20, size), -1, 0, tier, tags, null) { Markers = markers, DuplicateRepeatDistance = 0 };

    private static readonly PrefabLibrary Library = PrefabLibrary.Of(
    [
        Poi("cabin_01", 30, 1, ["wilderness"], Exit),
        Poi("camp_01", 20, 0, ["wilderness"]),
        Poi("farm_01", 40, 2, ["wilderness"], Exit, new PrefabMarker(new Int3(5, 0, 5), new Int3(10, 1, 10), MarkerType.POISpawn, Tags: "shed")),
        Poi("shed_01", 10, 0, ["wilderness", "shed"]),
        Poi("house_01", 30, 1, ["residential"]),
        new PrefabInfo("rwg_tile_gateway_straight", "RWGTiles", new Int3(150, 22, 150), -12, 0, 0, ["streettile"], null),
    ]);

    /// <summary>Gentle hills, the west half forest and the east desert.</summary>
    private static World Land(int size = Size)
    {
        var world = TestWorlds.Blank(size);
        world.Water = new Grid<byte>(size, size);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
                world.Height[x, z] = TerrainBrush.ToRaw(40 + 3 * MathF.Sin(x / 200f) * MathF.Cos(z / 170f));
        int biomeSize = size / 4;
        world.Biomes = TestWorlds.SplitBiomes(biomeSize, biomeSize / 2, [Forest, Desert]);
        return world;
    }

    private static void Highway(World world, float z, EditSession? session = null)
    {
        var path = new RoadPath([new Vector2(100, z), new Vector2(world.Size - 100, z)], RoadType.Asphalt, 9);
        RoadOp.Draw(world, path, session ?? new EditSession("Road", world));
    }

    private static WildernessResult Run(World world, List<WildernessPoi> pois, WildernessOptions? options = null, EditSession? session = null,
        IReadOnlyList<GridRect>? keepClear = null) =>
        WildernessStage.Run(world, options ?? new WildernessOptions(), pois, Library, Mixer, BiomeTable.Vanilla, [],
            session ?? new EditSession("Wilderness", world), keepClear: keepClear);

    private static WildernessPoi SavedPoi(World world, string name, int gx, int gz, int rotation)
    {
        var (sx, sz) = Library.Find(name)!.Footprint(rotation);
        int x0 = Math.Clamp((int)MathF.Round(gx - sx / 2f), 0, Math.Max(0, world.Size - sx));
        int z0 = Math.Clamp((int)MathF.Round(gz - sz / 2f), 0, Math.Max(0, world.Size - sz));
        return new WildernessPoi
        {
            Name = name, X = world.GridToWorld(x0), Z = world.GridToWorld(z0), Rotation = rotation,
            Seed = 5, ByHand = true, Drawn = false,
        };
    }

    private static string? BiomeAt(World world, int gx, int gz) => TownGenerator.BiomeTagAt(world, BiomeTable.Vanilla, gx, gz);

    [Fact]
    public void Kept_pois_with_no_candidates_can_be_saved_and_taken_down_as_soon_as_the_stage_returns()
    {
        var world = Land(1024);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        var heightsBefore = (ushort[])world.Height.Data.Clone();
        var roadsBefore = (byte[])world.Roads.Data.Clone();
        var cabin = SavedPoi(world, "cabin_01", 240, 420, 0);
        var compound = new WildernessPoi
        {
            Name = "kept_compound", X = world.GridToWorld(520), Z = world.GridToWorld(420), ByHand = true,
        };
        List<WildernessPoi> pois = [cabin, compound];
        var library = PrefabLibrary.Of([Poi(cabin.Name, 30, 1, ["residential"]), Poi(compound.Name, 360, 2, ["residential"])]);
        var edits = new EditRunner(new UndoStack());
        var settings = new ProjectStore.ProjectSettings { Generator = new GeneratorSettings { PlacedWilderness = pois } };
        var folder = Directory.CreateTempSubdirectory("mapeditor-kept-pois-");
        try
        {
            WildernessResult? result = null;
            byte[]? cabinGround = null, compoundGround = null;
            Assert.True(edits.Run(world, "Redraw kept POIs", session =>
            {
                result = WildernessStage.Run(world, new WildernessOptions(), pois, library, Mixer, BiomeTable.Vanilla, [], session);
                compoundGround = compound.Ground;
                cabinGround = cabin.Ground;
            }));
            string path = Path.Combine(folder.FullName, "kept.7dmap");
            ProjectStore.Save(world, path, settings);
            ProjectStore.Load(path, out var loaded);
            Assert.Contains("The game folder has no wilderness prefabs.", result!.Notes);
            Assert.All(pois, poi => Assert.True(poi.Drawn));
            Assert.NotEmpty(cabinGround!);
            Assert.NotEmpty(compoundGround!);
            Assert.NotEqual(heightsBefore, world.Height.Data);
            var saved = loaded.Generator!.PlacedWilderness;
            Assert.Equal(pois.Select(p => p.Name), saved.Select(p => p.Name));
            Assert.Equal(cabinGround, saved[0].Ground);
            Assert.Equal(compoundGround, saved[1].Ground);

            Assert.True(edits.Run(world, "Take down wilderness", session => Assert.Equal(2, WildernessStage.TakeDown(world, pois, session))));
            Assert.Empty(world.Prefabs);
            Assert.Equal(heightsBefore, world.Height.Data);
            Assert.Equal(roadsBefore, world.Roads.Data);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public void Cancelling_wilderness_after_redrawing_a_kept_poi_rolls_back()
    {
        var world = Land(1024);
        world.Roads = new Grid<byte>(world.Size, world.Size);
        var heightsBefore = (ushort[])world.Height.Data.Clone();
        var roadsBefore = (byte[])world.Roads.Data.Clone();
        var poi = SavedPoi(world, "cabin_01", 240, 420, 0);
        List<WildernessPoi> pois = [poi];
        using var cancel = new CancellationTokenSource();
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Exception? error = null;
        edits.Failed += (_, e) => error = e.Error;

        Assert.False(edits.Run(world, "Wilderness", session =>
            WildernessStage.Run(world, new WildernessOptions(), pois, Library, Mixer, BiomeTable.Vanilla,
                CancelAfterRedraw(), session, cancel: cancel.Token)));

        Assert.Equal(cancel.Token, Assert.IsType<OperationCanceledException>(error).CancellationToken);
        Assert.False(Assert.Single(pois).Drawn);
        Assert.Empty(pois[0].Ground);
        Assert.Empty(world.Prefabs);
        Assert.Equal(heightsBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);
        Assert.Null(undo.Undo());

        IEnumerable<TownSite> CancelAfterRedraw()
        {
            Assert.True(poi.Drawn);
            cancel.Cancel();
            yield break;
        }
    }

    private sealed class SourceInstall : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("mapeditor-prefab-sources-").FullName;

        public SourceInstall(bool includeLocalOverride = false, bool secondMod = false)
        {
            string game = Path.Combine(_root, "game");
            string profile = Path.Combine(_root, "profile");
            string data = Path.Combine(game, "Data", "Prefabs");
            string mod = Path.Combine(game, "Mods", "ExampleMod");
            Write(Path.Combine(game, "Data", "Config", "biomes.xml"), "<biomes />");
            Write(Path.Combine(game, "Data", "Config", "rwgmixer.xml"), "<rwgmixer />");
            Write(Path.Combine(mod, "ModInfo.xml"), "<xml />");
            WritePrefab(data, "game_poi", 30);
            WritePrefab(data, "override_poi", 20);
            WritePrefab(Path.Combine(mod, "Prefabs"), "override_poi", 30);
            WritePrefab(Path.Combine(mod, "Prefabs"), "mod_poi", 30);
            WritePrefab(Path.Combine(profile, "LocalPrefabs"), "local_poi", 30);
            // Loads after ExampleMod, so its shared_poi is the one in use, but its name sorts first.
            string second = Path.Combine(game, "Mods", "SecondMod");
            if (secondMod)
            {
                Write(Path.Combine(second, "ModInfo.xml"), "<xml><Name value=\"second\" /><DisplayName value=\"Another_Mod\" /></xml>");
                WritePrefab(Path.Combine(mod, "Prefabs"), "shared_poi", 30);
                WritePrefab(Path.Combine(second, "Prefabs"), "shared_poi", 40);
            }
            if (includeLocalOverride)
                WritePrefab(Path.Combine(profile, "LocalPrefabs"), "override_poi", 40);
            Library = PrefabLibrary.Load(GameInstall.Open(game, profile));
        }

        public PrefabLibrary Library { get; }

        private static void WritePrefab(string folder, string name, int size)
        {
            Write(Path.Combine(folder, name + ".xml"), $"""
                <prefab>
                    <property name="PrefabSize" value="{size},20,{size}" />
                    <property name="Tags" value="wilderness" />
                    <property name="DuplicateRepeatDistance" value="0" />
                </prefab>
                """);
            Write(Path.Combine(folder, name + ".tts"), "");
        }

        private static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public void Generator_filter_keeps_game_overrides_and_lookup_for_excluded_names()
    {
        using var install = new SourceInstall();
        var library = install.Library;
        var filtered = library.ForGenerator(PrefabSources.Game);

        Assert.Equal(PrefabSources.Game, library.SourcesFor("game_poi"));
        Assert.Equal(PrefabSources.Game | PrefabSources.Mods, library.SourcesFor("OVERRIDE_POI"));
        Assert.Equal(PrefabSources.Mods, library.SourcesFor("mod_poi"));
        Assert.Equal(PrefabSources.Local, library.SourcesFor("local_poi"));
        Assert.Equal((1, 1), library.OptionalSourceCounts());
        Assert.Equal(30, library.Find("override_poi")!.Size.X);
        Assert.Equal(["game_poi", "override_poi"], filtered.All.Select(p => p.Name).Order().ToArray());
        foreach (var prefab in library.All)
            Assert.Same(prefab, filtered.Find(prefab.Name));
        Assert.Same(library, library.ForGenerator(PrefabSources.All));
    }

    [Fact]
    public void Browser_lists_each_prefab_under_its_winning_source()
    {
        using var install = new SourceInstall(includeLocalOverride: true);
        var library = install.Library;

        Assert.Equal(PrefabSources.All, library.SourcesFor("override_poi"));
        Assert.Equal(40, library.Find("override_poi")!.Size.X);
        Assert.Equal(PrefabSources.Local, library.SourceInUse("OVERRIDE_POI"));
        Assert.Equal(PrefabSources.Mods, library.SourceInUse("mod_poi"));
        Assert.Equal(PrefabSources.Game, library.SourceInUse("game_poi"));
        Assert.Equal((PrefabSources)0, library.SourceInUse("missing_poi"));
        Assert.Equal(["local_poi", "override_poi", "mod_poi", "game_poi"],
            library.BrowserResults(_ => true).Select(p => p.Name));
        Assert.Equal(["local_poi", "mod_poi", "game_poi"],
            library.BrowserResults(p => p.Size.X == 30).Select(p => p.Name));

        var filtered = library.ForGenerator(PrefabSources.Game);
        Assert.Equal(PrefabSources.Game, filtered.SourceInUse("override_poi"));
        Assert.Equal("Game", filtered.SectionFor("override_poi").Title);
        Assert.Equal("ExampleMod", library.ForGenerator(PrefabSources.Game | PrefabSources.Mods).SectionFor("override_poi").Title);
        Assert.Equal(["game_poi", "override_poi"], filtered.BrowserResults(_ => true).Select(p => p.Name));

        using var withoutLocalOverride = new SourceInstall();
        Assert.Equal(PrefabSources.Mods, withoutLocalOverride.Library.SourceInUse("override_poi"));
        Assert.Equal(PrefabSources.Game, PrefabLibrary.Of([library.Find("game_poi")!]).SourceInUse("GAME_POI"));
    }

    [Fact]
    public void Browser_gives_each_mod_its_own_section()
    {
        using var install = new SourceInstall(includeLocalOverride: true, secondMod: true);
        var library = install.Library;

        Assert.Equal(["local_poi", "override_poi", "shared_poi", "mod_poi", "game_poi"],
            library.BrowserResults(_ => true).Select(p => p.Name));
        Assert.Equal(["LocalPrefabs", "Another Mod", "ExampleMod", "Game"],
            library.BrowserResults(_ => true).Select(p => library.SectionFor(p.Name).Title).Distinct());
        Assert.Equal(40, library.Find("shared_poi")!.Size.X);
        Assert.Equal(new PrefabSection(PrefabSources.Mods, "ExampleMod"),
            library.ForGenerator(PrefabSources.Mods).SectionFor("MOD_POI"));
        // Mod names that differ only in case share a section, as the browser's order expects.
        Assert.Single(new HashSet<PrefabSection> { new(PrefabSources.Mods, "ExampleMod"), new(PrefabSources.Mods, "examplemod") });
    }

    [Fact]
    public void Wilderness_places_only_enabled_candidates_and_keeps_existing_prefabs()
    {
        using var install = new SourceInstall();
        var world = Land(1500);
        var library = install.Library.ForGenerator(PrefabSources.Game);
        var edits = new EditRunner(new UndoStack());
        var existing = new PrefabInstance { Name = "mod_poi", Position = new Int3(0, 40, 0) };
        Assert.True(edits.Run(world, "Place existing prefab", session =>
        {
            session.TouchList(world.Prefabs, p => p.Clone(), new GridRect(0, 0, world.Size, world.Size));
            world.Prefabs.Add(existing);
        }));
        Assert.True(edits.Run(world, "Generate wilderness", session =>
            WildernessStage.Run(world, new WildernessOptions { Seed = 7, Amount = 0 }, [], library, Mixer,
                BiomeTable.Vanilla, [], session)));

        Assert.Contains(existing, world.Prefabs);
        var generated = world.Prefabs.Where(p => p != existing).ToList();
        Assert.NotEmpty(generated);
        Assert.All(generated, p => Assert.Contains(p.Name, new[] { "game_poi", "override_poi" }));
    }

    /// <summary>Checks seeded POIs and gravel roads, including the ground data needed to take them down.</summary>
    [Fact]
    public void A_seeded_wilderness_run_gives_the_same_world_and_records()
    {
        var world = Land(1500);
        var pois = new List<WildernessPoi>();
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Draw highway", session => Highway(world, 750, session)));
        Assert.True(edits.Run(world, "Generate wilderness", session =>
            Run(world, pois, new WildernessOptions { Seed = 7, Amount = 0 }, session)));

        Assert.NotEmpty(world.Prefabs);
        Assert.Contains(pois, poi => poi.Road is not null);
        var records = pois.Select(poi =>
        {
            var record = poi.Clone();
            record.Ground = SeededFingerprint.UnpackGround(poi.Ground);
            record.Road = null;
            return record;
        });
        var roads = pois.Select(poi =>
        {
            var road = poi.Road?.Clone();
            if (road is not null) road.Ground = SeededFingerprint.UnpackGround(road.Ground);
            return road;
        });
        SeededFingerprint.Check(GeneratorStage.Wilderness,
            ("heights", SeededFingerprint.Raster(world.Height), "129965E661F76D76FE9EA9ACFF02C8394D5E8E9BC7F848CA93C6DCFA9C193092"),
            ("roads", SeededFingerprint.Raster(world.Roads!), "729E4D23EADCCE10D9DBA9262F99B1119D5AEAB3342307E9FB47CEA01CD7F746"),
            ("prefabs", SeededFingerprint.Record(world.Prefabs), "4E0D9ED478E4080389D3B6E3CAA0F7D0A8DAA186038BB44D11F3D0D7723AFC84"),
            ("wilderness POI records", SeededFingerprint.Record(records), "D580AAE173B6A10BB5B8FCAE103F906AB63EB95DD1EA4117663B24E35EF165BE"),
            ("wilderness road records", SeededFingerprint.Record(roads), "E437E56A296DE57850D03824140F165F1481648ECBDE0C4B05978E39023EF895"));
    }

    [Fact]
    public void Counts_come_from_the_biome_class_else_the_shared_one()
    {
        Assert.Equal((4, 8, 12), WildernessStage.Counts(Mixer, "forest"));
        Assert.Equal((3, 6, 9), WildernessStage.Counts(Mixer, "desert"));
        Assert.Equal(12, WildernessStage.CountFor(Mixer, new WildernessOptions { CountScale = 1.5f }, "forest"));
        Assert.Equal(9, WildernessStage.CountFor(Mixer, new WildernessOptions { Amount = 2 }, "snow"));
    }

    [Fact]
    public void Pois_go_on_flat_ground_of_one_biome_in_their_own_cells()
    {
        var world = Land();
        var pois = new List<WildernessPoi>();
        var result = Run(world, pois, new WildernessOptions { Roads = false });

        // 8 in the forest, 6 in the desert; the other biomes have no land.
        Assert.Equal(14, result.Added.Count);
        Assert.Equal(8, result.Added.Count(p => BiomeAt(world, world.WorldToGrid(p.X), world.WorldToGrid(p.Z)) == "forest"));
        Assert.Contains(result.Notes, n => n.Contains("snow"));
        Assert.DoesNotContain(pois.SelectMany(p => p.Prefabs), p => p.Name == "house_01");
        var cells = new HashSet<(int, int)>();
        foreach (var poi in pois)
        {
            var info = Library.Find(poi.Name)!;
            var f = PrefabPlacer.Footprint(world, info, poi.X, poi.Z, poi.Rotation);
            Assert.True(cells.Add((f.X0 / 150, f.Z0 / 150)), "two POIs in one cell");
            // Away from the map's edge row.
            Assert.InRange(f.X0, 150, Size - 150);
            // Flat at its own height under it, and standing on that ground.
            int ground = (int)MathF.Round(World.HeightToMetres(world.Height[f.X0, f.Z0]));
            Assert.Equal(ground, (int)MathF.Round(World.HeightToMetres(world.Height[f.X1 - 1, f.Z1 - 1])));
            Assert.Equal(PrefabPlacer.PrefabY(info, ground), poi.Prefabs[0].Y);
        }
        // The farm's lot gets a shed.
        if (pois.FirstOrDefault(p => p.Name == "farm_01") is { } farm)
            Assert.Contains(farm.Prefabs, p => p.Name == "shed_01");
        Assert.Equal(result.Prefabs, world.Prefabs.Count);
    }

    [Fact]
    public void Gravel_roads_run_from_road_exits_to_the_highway()
    {
        var world = Land();
        Highway(world, 2000);
        int asphalt = world.Roads!.Data.Count(r => r == (byte)RoadType.Asphalt);
        var pois = new List<WildernessPoi>();
        var result = Run(world, pois, new WildernessOptions { MaxRoad = 3000, Gap = 30 });

        var withExit = pois.Where(p => p.Name is "cabin_01" or "farm_01").ToList();
        Assert.NotEmpty(withExit);
        Assert.All(withExit, p => Assert.NotNull(p.Road));
        Assert.All(pois.Where(p => p.Name is "camp_01" or "shed_01"), p => Assert.Null(p.Road));
        Assert.All(withExit, p => Assert.Equal(RoadType.Gravel, p.Road!.Type));
        Assert.True(world.Roads.Data.Count(r => r == (byte)RoadType.Gravel) > 1000);
        // No POI on or within the gap of the highway, and the cells it crosses hold none.
        foreach (var poi in pois)
        {
            var f = PrefabPlacer.Footprint(world, Library.Find(poi.Name)!, poi.X, poi.Z, poi.Rotation);
            Assert.True(f.Z1 + 30 <= 2000 - 9 || f.Z0 - 30 >= 2000 + 9, $"{poi.Name} at {f.Z0}-{f.Z1}");
            Assert.NotEqual(2000 / 150, (f.Z0 + f.Z1) / 2 / 150);
        }

        // With a short limit, POIs far from it get no road and are told of.
        var near = Land();
        Highway(near, 2000);
        var few = new List<WildernessPoi>();
        var r2 = Run(near, few, new WildernessOptions { MaxRoad = 200 });
        Assert.Contains(r2.Notes, n => n.Contains("more than 200 m"));
        Assert.Contains(few, p => p.Name is "cabin_01" or "farm_01" && p.Road is null);
        Assert.True(asphalt > 0);
    }

    /// <summary>How many gravel pixels no unbroken road paint joins to the asphalt, or with no asphalt to the first gravel.</summary>
    private static int CutOffGravel(World world)
    {
        var roads = world.Roads!;
        var reached = new bool[roads.Data.Length];
        var open = new Stack<int>();
        for (int i = 0; i < reached.Length; i++)
            if (roads.Data[i] == (byte)RoadType.Asphalt) { reached[i] = true; open.Push(i); }
        if (open.Count == 0)
        {
            int first = Array.IndexOf(roads.Data, (byte)RoadType.Gravel);
            reached[first] = true;
            open.Push(first);
        }
        while (open.TryPop(out int i))
            foreach (int next in new[] { i - 1, i + 1, i - world.Size, i + world.Size })
                if (next >= 0 && next < reached.Length && !reached[next] && RoadPaint.IsRoad(roads.Data[next]))
                {
                    reached[next] = true;
                    open.Push(next);
                }
        return Enumerable.Range(0, reached.Length).Count(i => roads.Data[i] == (byte)RoadType.Gravel && !reached[i]);
    }

    private static PrefabLibrary ExitLibrary(params int[] widths) => PrefabLibrary.Of(
        [.. widths.Select(w => Poi($"exit_{w}", 30, 1, ["wilderness"], new PrefabMarker(new Int3(12, 0, 0), new Int3(w, 1, 1), MarkerType.RoadExit)))]);

    private static void PlaceByHand(World world, PrefabLibrary library, List<WildernessPoi> pois) =>
        WildernessStage.Run(world, new WildernessOptions { CountScale = 0 }, pois, library, Mixer, BiomeTable.Vanilla, [],
            new EditSession("Wilderness", world));

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(9)]
    public void A_gravel_road_meets_the_highway_wherever_it_lies_on_the_grid(int exitWidth)
    {
        var library = ExitLibrary(exitWidth);
        var gaps = new List<int>();
        for (int offset = 0; offset < 10; offset++)
        {
            var world = Land(1024);
            Highway(world, 600 + offset);
            var poi = new WildernessPoi
            {
                Name = $"exit_{exitWidth}", X = world.GridToWorld(435), Z = world.GridToWorld(450), Seed = 5, ByHand = true,
            };
            PlaceByHand(world, library, [poi]);
            Assert.NotNull(poi.Road);
            if (CutOffGravel(world) > 0) gaps.Add(offset);
        }
        Assert.Empty(gaps);
    }

    [Fact]
    public void Gravel_roads_meet_the_gravel_roads_laid_before_them()
    {
        var library = ExitLibrary(3, 5);
        var gaps = new List<string>();
        int joined = 0;
        for (int seed = 0; seed < 5; seed++)
        {
            var world = Land(1024);
            Highway(world, 900);
            var random = new Random(seed);
            var pois = new List<WildernessPoi>();
            for (int z = 150; z < 750; z += 150)
                for (int x = 300; x < 700; x += 150)
                    pois.Add(new WildernessPoi
                    {
                        Name = random.Next(2) == 0 ? "exit_3" : "exit_5", Rotation = random.Next(4), Seed = 5, ByHand = true,
                        X = world.GridToWorld(x + random.Next(60)), Z = world.GridToWorld(z + random.Next(60)),
                    });
            PlaceByHand(world, library, pois);
            joined += pois.Count(p => p.Road is { } road && road.Points[^1][1] < 880);
            if (CutOffGravel(world) is > 0 and var cut) gaps.Add($"{seed}: {cut}");
        }
        Assert.True(joined > 0);
        Assert.True(gaps.Count == 0, string.Join(", ", gaps));
    }

    [Fact]
    public void A_gravel_road_joins_farther_along_where_the_nearest_pavement_is_too_high()
    {
        var library = ExitLibrary(3);
        var world = Land(1024);
        Array.Fill(world.Height.Data, TerrainBrush.ToRaw(40));
        // The pavement ends at z 404, so it only clips the cells from z 400, whose centres stay on the low ground.
        Highway(world, 395);
        for (int z = 380; z < 410; z++)
            for (int x = 400; x < 500; x++)
                if (RoadPaint.IsRoad(world.Roads![x, z])) world.Height[x, z] = TerrainBrush.ToRaw(52);
        var poi = new WildernessPoi { Name = "exit_3", X = world.GridToWorld(435), Z = world.GridToWorld(450), Seed = 5, ByHand = true };
        PlaceByHand(world, library, [poi]);
        Assert.NotNull(poi.Road);
        Assert.False(poi.Road.Points[^1][0] is >= 400 and < 500);
        Assert.Equal(0, CutOffGravel(world));
    }

    [Fact]
    public void With_no_roads_the_first_gravel_road_runs_to_another_poi_and_the_rest_join_it()
    {
        var library = ExitLibrary(3);
        var world = Land(1024);
        List<WildernessPoi> pois = [.. new[] { (250, 300), (520, 330), (380, 610) }.Select(at => new WildernessPoi
        {
            Name = "exit_3", X = world.GridToWorld(at.Item1), Z = world.GridToWorld(at.Item2), Seed = 5, ByHand = true,
        })];
        PlaceByHand(world, library, pois);
        Assert.All(pois, p => Assert.NotNull(p.Road));
        Assert.Equal(0, CutOffGravel(world));
    }

    [Fact]
    public void Removing_wilderness_pois_and_driveways_after_heightmap_import_keeps_the_imported_ground()
    {
        var world = Land(1024);
        var undo = new UndoStack();
        var edits = new EditRunner(undo);
        Assert.True(edits.Run(world, "Highway", s => Highway(world, 600, s)));
        var roadsBefore = (byte[])world.Roads!.Data.Clone();
        var heightsBefore = (ushort[])world.Height.Data.Clone();
        var poi = SavedPoi(world, "cabin_01", 450, 500, 0);
        var settings = new GeneratorSettings { PlacedWilderness = [poi] };
        Assert.True(edits.Run(world, "Wilderness", s => Run(world, settings.PlacedWilderness,
            new WildernessOptions { CountScale = 0, MaxRoad = 3000, Gap = 30 }, s)));
        Assert.True(poi.Drawn);
        Assert.NotNull(poi.Road);
        Assert.Contains((byte)RoadType.Gravel, world.Roads.Data);

        // Match the grades of both the POI and the driveway so the old records would restore their original ground.
        var imported = new Grid<ushort>(world.Size, world.Size);
        world.Height.Data.CopyTo(imported.Data, 0);
        Assert.NotEqual(heightsBefore, imported.Data);
        Assert.True(edits.Run(world, "Import Heightmap", s => HeightmapFile.ApplyImported(world, imported, settings, PrefabLibrary.Empty, s)));
        Assert.Single(world.Prefabs);
        Assert.True(edits.Run(world, "Remove POI", s => WildernessStage.Remove(world, settings.PlacedWilderness, [poi], s)));
        Assert.Empty(world.Prefabs);
        Assert.Equal(imported.Data, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);

        Assert.NotNull(undo.Undo()); // Remove POI
        Assert.NotNull(undo.Undo()); // Import Heightmap
        var restored = Assert.Single(settings.PlacedWilderness);
        Assert.True(edits.Run(world, "Remove POI", s => WildernessStage.Remove(world, settings.PlacedWilderness, [restored], s)));
        Assert.Empty(world.Prefabs);
        Assert.Equal(heightsBefore, world.Height.Data);
        Assert.Equal(roadsBefore, world.Roads.Data);
    }

    [Fact]
    public void Pois_and_gravel_roads_keep_off_a_drawn_bridges_deck_and_ramps()
    {
        // Where a POI with a road exit and the start of its gravel road go when the land is free...
        var options = new WildernessOptions { MaxRoad = 3000 };
        var first = Land();
        Highway(first, 2000);
        var firstPois = new List<WildernessPoi>();
        Run(first, firstPois, options);
        var poi = firstPois.First(p => p.Road is not null);
        var f = PrefabPlacer.Footprint(first, Library.Find(poi.Name)!, poi.X, poi.Z, poi.Rotation);
        var taken = new GridRect(f.X0 - 20, f.Z0 - 20, f.X1 + 20, f.Z1 + 20);
        Assert.Contains(first.Roads!.Data.Select((r, i) => (r, i)), c => c.r == (byte)RoadType.Gravel && Inside(taken, c.i));

        // ...is kept clear when a Bridge tool bridge stands there (taken down while the stage runs, as the app does) (#31).
        var world = Land();
        Highway(world, 2000);
        var pois = new List<WildernessPoi>();
        Run(world, pois, options, keepClear: [taken]);
        Assert.NotEmpty(pois);
        int gap = options.Gap;
        foreach (var p in pois)
            foreach (var placed in p.Prefabs)
            {
                var r = PrefabPlacer.Footprint(world, Library.Find(placed.Name)!, placed.X, placed.Z, placed.Rotation);
                Assert.False(r.X0 - gap < taken.X1 && r.X1 + gap > taken.X0 && r.Z0 - gap < taken.Z1 && r.Z1 + gap > taken.Z0,
                    $"{placed.Name} at {r} is within {gap} m of the drawn bridge at {taken}");
            }
        Assert.DoesNotContain(world.Roads!.Data.Select((r, i) => (r, i)), c => c.r == (byte)RoadType.Gravel && Inside(taken, c.i));

        static bool Inside(GridRect a, int i) => i % Size >= a.X0 && i % Size < a.X1 && i / Size >= a.Z0 && i / Size < a.Z1;
    }

    [Fact]
    public void A_road_between_a_town_and_a_poi_close_by_keeps_to_each_ones_ground_at_its_edge()
    {
        // A street tile at 46 m and, 23 m east of it (just past the gap), a POI at 40 m. The town tile comes first in
        // the list, as towns do; the held ground round each overlaps between them (#32).
        var world = Land();
        var tile = Library.Find("rwg_tile_gateway_straight")!;
        var poi = Library.Find("cabin_01")!;
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(world.GridToWorld(1000), PrefabPlacer.PrefabY(tile, 46), world.GridToWorld(1000)) });
        world.Prefabs.Add(new PrefabInstance { Name = poi.Name, Position = new Int3(world.GridToWorld(1173), PrefabPlacer.PrefabY(poi, 40), world.GridToWorld(1050)) });

        var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions());
        float Hold(int x, int z) => grid.Hold[grid.CellOf(new Vector2(x, z))];

        Assert.Equal(40, Hold(1180, 1065));
        Assert.Equal(46, Hold(1140, 1065));
        // The cell 8 m from the POI's edge keeps near the POI's ground, the one 5 m from the tile's near the tile's.
        float nearPoi = Hold(1165, 1065), nearTile = Hold(1155, 1065);
        Assert.InRange(nearPoi, 40, 43);
        Assert.InRange(nearTile, 44, 46);
        Assert.True(nearTile > nearPoi);
        // A road reads it as an even climb, not a step per 10 m cell: from the POI to the tile, under 1 m a metre.
        for (int x = 1185; x > 1140; x--)
            Assert.InRange(grid.HoldAt(new Vector2(x - 1, 1065)) - grid.HoldAt(new Vector2(x, 1065)), 0, 1);
    }

    [Fact]
    public void A_gravel_road_meets_a_highway_at_its_height_and_leaves_its_ground_alone()
    {
        // Flat ground at 38 m with a north-south highway, and a street tile at 42 m 15 m east of it. A gravel road comes
        // down past the tile's corner onto the highway, where the tile's held ground reaches.
        const int size = 1024;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Water = new Grid<byte>(size, size) };
        world.Height.Data.AsSpan().Fill(TerrainBrush.ToRaw(38));
        RoadOp.Draw(world, new RoadPath([new Vector2(500, 50), new Vector2(500, 950)], RoadType.Asphalt, 5), new EditSession("Road", world));
        var tile = Library.Find("rwg_tile_gateway_straight")!;
        world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(world.GridToWorld(520), PrefabPlacer.PrefabY(tile, 42), world.GridToWorld(400)) });
        var asphalt = Enumerable.Range(0, size * size).Where(i => world.Roads!.Data[i] == (byte)RoadType.Asphalt).ToList();
        var before = asphalt.ToDictionary(i => i, i => world.Height.Data[i]);

        var grid = new HighwayStage.PathGrid(world, Library, new HighwayOptions());
        var path = new RoadPath([new Vector2(600, 620), new Vector2(560, 580), new Vector2(502, 540)], RoadType.Gravel, 3);
        float[]? profile = null;
        RoadOp.Draw(world, path, new EditSession("Gravel", world), (w, line) => profile = HighwayStage.RwgProfile(w, line, true, grid));

        // It ends on the highway at the highway's height, and the highway's ground is as it was (#34).
        Assert.InRange(profile![^1], 37.5f, 38.5f);
        Assert.All(asphalt, i => Assert.Equal(before[i], world.Height.Data[i]));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(52)]
    public void Pois_keep_room_from_a_town_on_higher_ground_for_a_road_to_climb_between(int townGround)
    {
        // Street tiles on a checkerboard of stage 5's 150 m cells, so every free cell has a tile on each side. A POI
        // there is 20 m or more from them; tiles 12 m above the land need 4 x 12 + 6 = 54 m (#33).
        var world = Land();
        var tile = Library.Find("rwg_tile_gateway_straight")!;
        for (int z = 0; z + 150 <= Size; z += 150)
            for (int x = (z / 150 % 2) * 150; x + 150 <= Size; x += 300)
                world.Prefabs.Add(new PrefabInstance { Name = tile.Name, Position = new Int3(world.GridToWorld(x), PrefabPlacer.PrefabY(tile, townGround), world.GridToWorld(z)) });
        var tiles = world.Prefabs.Select(p => PrefabPlacer.Footprint(world, p, Library)).ToList();
        var pois = new List<WildernessPoi>();
        Run(world, pois, new WildernessOptions { Roads = false, CountScale = 6 });

        int checkedPois = 0;
        foreach (var p in pois)
        {
            var info = Library.Find(p.Name)!;
            var r = PrefabPlacer.Footprint(world, info, p.X, p.Z, p.Rotation);
            int ground = info.RoadLevelAbove(world.Prefabs.First(q => q.Name == p.Name && q.Position.X == p.X && q.Position.Z == p.Z).Position.Y);
            int need = Math.Max(20, 4 * Math.Abs(townGround - ground) + 6);
            foreach (var t in tiles)
            {
                int dx = Math.Max(0, Math.Max(t.X0 - r.X1, r.X0 - t.X1)), dz = Math.Max(0, Math.Max(t.Z0 - r.Z1, r.Z0 - t.Z1));
                Assert.True(Math.Max(dx, dz) >= need, $"{p.Name} at ground {ground} is {Math.Max(dx, dz)} m from a tile at {townGround} m (needs {need})");
            }
            checkedPois++;
        }
        // On level ground POIs still go 20 m from a town.
        if (townGround == 40) Assert.True(checkedPois > 0);
    }

    /// <summary>
    /// A 1 km world at 40 m with a highway along z = 200 and a plateau at 70 m north of z = 320, its edge a 1:1 slope.
    /// <paramref name="ramp"/>: east of x = 500 the plateau falls at 1:10 to the plain, so a flatter way down goes round.
    /// </summary>
    private static World Plateau(bool ramp)
    {
        const int size = 1024;
        var world = new World { Name = "T", Size = size, Height = new Grid<ushort>(size, size), Water = new Grid<byte>(size, size) };
        world.Biomes = new IndexedLayer(new Grid<byte>(size / 4, size / 4), [Forest]);
        for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                float top = !ramp || x < 500 ? 70 : Math.Max(40, 70 - (x - 500) / 10f);
                world.Height[x, z] = TerrainBrush.ToRaw(40 + (top - 40) * Math.Clamp((z - 290) / 30f, 0, 1));
            }
        RoadOp.Draw(world, new RoadPath([new Vector2(50, 200), new Vector2(size - 50, 200)], RoadType.Asphalt, 9), new EditSession("Road", world));
        return world;
    }

    /// <summary>The steepest grade of the ground along a road's centreline, over each 8 m (two centreline points).</summary>
    private static float SteepestGrade(World world, HighwayRoad road)
    {
        var line = RoadOp.Centreline([.. road.Points.Select(p => new Vector2(p[0], p[1]))], RoadOp.CornerRounding(road.Type));
        float Ground(Vector2 p) => World.HeightToMetres(world.Height[(int)p.X, (int)p.Y]);
        float steepest = 0;
        for (int i = 2; i < line.Count; i++)
            steepest = Math.Max(steepest, MathF.Abs(Ground(line[i]) - Ground(line[i - 2])) / Math.Max(1, Vector2.Distance(line[i], line[i - 2])));
        return steepest;
    }

    [Fact]
    public void A_driveway_off_a_steep_plateau_goes_round_by_the_flatter_way_and_keeps_to_a_drivable_grade()
    {
        // Straight down to the highway is a 30 m drop on a 1:1 slope; round by the ramp in the east it is far gentler (#332).
        var world = Plateau(ramp: true);
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        var poi = SavedPoi(world, "cabin_01", 300, 480, 0);
        var pois = new List<WildernessPoi> { poi };
        var result = Run(world, pois, new WildernessOptions { CountScale = 0, MaxRoad = 3000 });

        Assert.NotNull(poi.Road);
        Assert.Empty(result.Notes);
        // It reaches the highway, and nowhere along it is steeper than the cap (1 in 4), with some room for sampling whole metres.
        var end = poi.Road.Points[^1];
        Assert.InRange(end[1], 190, 210);
        float steepest = SteepestGrade(world, poi.Road);
        Assert.True(steepest <= 0.3f, $"The driveway climbs {steepest:0.00} m a metre");

        // Taking the stage down puts the ground and the roads back.
        WildernessStage.TakeDown(world, pois, new EditSession("Down", world));
        Assert.Equal(ground, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);
    }

    [Fact]
    public void The_grade_cap_cuts_and_fills_between_fixed_points_and_reports_ends_too_steep_for_it()
    {
        // 4 m apart: level at 10 m, a 6 m bank down into a 10 m wide dip at 4 m, and back up. The ends are held.
        var line = Enumerable.Range(0, 21).Select(i => new Vector2(4 * i, 0)).ToList();
        float[] heights = [10, 10, 10, 10, 10, 10, 10, 10, 4, 4, 4, 4, 10, 10, 10, 10, 10, 10, 10, 10, 10];
        var fixedAt = line.Select((_, i) => i == 0 || i == line.Count - 1).ToArray();
        var floor = new float[line.Count];
        var old = (float[])heights.Clone();

        Assert.True(HighwayStage.CapGrade(heights, line, fixedAt, floor, 0.25f));
        Assert.Equal(10, heights[0]);
        Assert.Equal(10, heights[^1]);
        for (int i = 1; i < line.Count; i++)
            Assert.InRange(MathF.Abs(heights[i] - heights[i - 1]), 0, 0.25f * 4 + 1e-4f);
        // The banks are cut down as far as the dip is filled up: the deepest change each way is the same.
        float cut = Enumerable.Range(0, line.Count).Max(i => old[i] - heights[i]);
        float fill = Enumerable.Range(0, line.Count).Max(i => heights[i] - old[i]);
        Assert.Equal(cut, fill, 0.01f);
        Assert.True(cut > 0);

        // Held ends 12 m apart in height over 20 m: no profile keeps to the cap, so the road climbs evenly between them.
        var shortLine = line.Take(6).ToList();
        float[] steep = [0, 0, 0, 0, 0, 12];
        Assert.False(HighwayStage.CapGrade(steep, shortLine, [true, false, false, false, false, true], new float[6], 0.25f));
        Assert.Equal([0, 2.4f, 4.8f, 7.2f, 9.6f, 12], steep.Select(h => MathF.Round(h, 2)));
    }

    [Fact]
    public void A_poi_on_a_mesa_with_no_drivable_way_down_gets_no_driveway_and_a_note()
    {
        // A plateau 200 m across with a 1:1 slope all round.
        var world = Plateau(ramp: false);
        for (int z = 0; z < world.Size; z++)
            for (int x = 0; x < world.Size; x++)
            {
                float d = Math.Max(Math.Abs(x - 300), Math.Abs(z - 480));
                world.Height[x, z] = TerrainBrush.ToRaw(Math.Clamp(170 - d, 40, 70));
            }
        var ground = (ushort[])world.Height.Data.Clone();
        var poi = SavedPoi(world, "cabin_01", 300, 480, 0);
        var pois = new List<WildernessPoi> { poi };
        var result = Run(world, pois, new WildernessOptions { CountScale = 0, MaxRoad = 3000 });

        Assert.True(poi.Drawn);
        Assert.Null(poi.Road);
        Assert.Contains("1 POI has no way to a road that is not blocked or too steep", Assert.Single(result.Notes));
        WildernessStage.TakeDown(world, pois, new EditSession("Down", world));
        Assert.Equal(ground, world.Height.Data);
    }

    [Fact]
    public void A_rerun_takedown_and_undo_put_everything_back_exactly()
    {
        var world = Land();
        Highway(world, 2100);
        var ground = (ushort[])world.Height.Data.Clone();
        var roads = (byte[])world.Roads!.Data.Clone();
        var pois = new List<WildernessPoi>();
        var session = new EditSession("Wilderness", world);
        Run(world, pois, null, session);
        Assert.NotEqual(ground, world.Height.Data);
        Assert.NotEmpty(world.Prefabs);

        var step = session.ToStep();
        step.Swap();
        Assert.Equal(ground, world.Height.Data);
        Assert.Empty(world.Prefabs);
        Assert.Empty(pois);
        step.Swap();
        Assert.NotEmpty(pois);

        // A re-run with another seed takes the last run out first.
        Run(world, pois, new WildernessOptions { Seed = 9 });
        WildernessStage.TakeDown(world, pois, new EditSession("Down", world));
        Assert.Empty(pois);
        Assert.Empty(world.Prefabs);
        Assert.Equal(ground, world.Height.Data);
        Assert.Equal(roads, world.Roads.Data);
    }

    [Fact]
    public void POIs_placed_by_hand_stay_through_reruns_and_come_back_after_a_takedown()
    {
        var world = Land();
        var placed = SavedPoi(world, "camp_01", 1000, 1000, 1);
        var pois = new List<WildernessPoi> { placed };
        var options = new WildernessOptions { Roads = false };
        Run(world, pois, new WildernessOptions { Roads = false, CountScale = 0 });
        Assert.True(placed.ByHand && placed.Drawn);
        Assert.Single(world.Prefabs);

        var result = Run(world, pois, options);
        Assert.Contains(placed, pois);
        Assert.True(placed.Drawn);
        Assert.Single(world.Prefabs, p => p.Name == "camp_01" && p.Position.X == placed.X && p.Position.Z == placed.Z);
        Assert.Equal(pois.Count, result.Added.Count + 1);

        WildernessStage.TakeDown(world, pois, new EditSession("Down", world));
        Assert.Equal([placed], pois);
        Assert.False(placed.Drawn);
        Assert.Empty(world.Prefabs);
        Run(world, pois, options);
        Assert.True(placed.Drawn);

        // Remove takes it out for good.
        WildernessStage.Remove(world, pois, [placed], new EditSession("Remove", world));
        Assert.DoesNotContain(placed, pois);
        Assert.DoesNotContain(world.Prefabs, p => p.Name == "camp_01" && p.Position.X == placed.X && p.Position.Z == placed.Z);
    }

    [Fact]
    public void The_tier_slider_moves_the_mix()
    {
        double Tier(float bias)
        {
            var world = Land();
            var pois = new List<WildernessPoi>();
            Run(world, pois, new WildernessOptions { Roads = false, TierBias = bias, CountScale = 2 });
            return pois.Average(p => Library.Find(p.Name)!.DifficultyTier);
        }
        Assert.True(Tier(-1) < Tier(0));
        Assert.True(Tier(1) > Tier(0));
    }

    [Fact]
    public void Cells_of_towns_are_left_alone()
    {
        var world = Land();
        // A town tile in every forest cell but one column.
        for (int cz = 1; cz < Size / 150 - 1; cz++)
            for (int cx = 1; cx < 12; cx++)
                world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_gateway_straight", Position = new Int3(world.GridToWorld(cx * 150), 40, world.GridToWorld(cz * 150)), Rotation = 0 });
        int tiles = world.Prefabs.Count;
        var pois = new List<WildernessPoi>();
        Run(world, pois, new WildernessOptions { Roads = false, Gap = 0 });
        foreach (var poi in pois)
        {
            var f = PrefabPlacer.Footprint(world, Library.Find(poi.Name)!, poi.X, poi.Z, poi.Rotation);
            Assert.False(f.X0 < 12 * 150 && f.X1 > 150, $"{poi.Name} at {f.X0}");
        }
        Assert.Equal(tiles, world.Prefabs.Count(p => p.Name.StartsWith("rwg_tile_")));
    }

    [Fact]
    public void A_town_tile_just_off_the_map_still_keeps_pois_out_of_its_gap()
    {
        // The editor lets a street tile stand off the map (with a warning). Its gap still reaches onto the map.
        var world = Land(1024);
        world.Prefabs.Add(new PrefabInstance { Name = "rwg_tile_gateway_straight", Position = new Int3(world.GridToWorld(-152), 40, world.GridToWorld(400)), Rotation = 0 });
        var tile = PrefabPlacer.Footprint(world, world.Prefabs[0], Library);
        Assert.Equal(-2, tile.X1);
        const int gap = 500;
        var pois = new List<WildernessPoi>();
        Run(world, pois, new WildernessOptions { Roads = false, Gap = gap });
        Assert.NotEmpty(pois);
        foreach (var poi in pois)
        {
            var f = PrefabPlacer.Footprint(world, Library.Find(poi.Name)!, poi.X, poi.Z, poi.Rotation);
            Assert.False(f.X0 < tile.X1 + gap && f.Z0 < tile.Z1 + gap && f.Z1 > tile.Z0 - gap, $"{poi.Name} at ({f.X0}, {f.Z0})");
        }
    }
}
