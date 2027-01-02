using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using MapEditor.Core.Edit;
using MapEditor.Core.GameData;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;
using MapEditor.Core.Outskirts;

namespace MapEditor.Core.Tests;

/// <summary>
/// Users keep project files from every release, so each release must open them all. SaveSamples holds a project (and
/// a Generate preset) saved by each release's own code (tools/save-samples). Never change or remake a sample: add one
/// for each new release instead.
/// </summary>
public sealed class SaveCompatibilityTests : IDisposable
{
    [Fact]
    public void OldProjectLoadsWithAnEmptyCameraPathAndDefaultOptions()
    {
        ProjectStore.Load(SamplePath("v2.7.1" + ProjectStore.Extension), out var settings);
        var path = Assert.Single(settings.CameraPaths.Paths);
        Assert.Empty(path.Points);
        Assert.Equal(("Path 1", 40, 15), (path.Name, path.Height, path.Speed));
        Assert.Same(path, settings.CameraPaths.Current);
    }

    [Fact]
    public void CameraPathsSurviveProjectSaveAndReload()
    {
        var world = ProjectStore.Load(SamplePath("v2.7.1" + ProjectStore.Extension), out var settings);
        CameraPathPoint[] points = [new(12.5, 34.75), new(56, 78)];
        settings.CameraPaths.Current.Points.Add(new(5, 6));
        var harbour = settings.CameraPaths.Add();
        (harbour.Name, harbour.Points, harbour.Height, harbour.Speed) = ("Harbour", [.. points], 90, 22);
        settings.CameraPaths.Add();
        settings.CameraPaths.Select(harbour);
        var snapshot = settings.Clone();
        harbour.Points.Clear();
        harbour.Name = "Later";
        settings.CameraPaths.Selected = 0;
        settings.CameraPaths.Paths.RemoveAt(2);
        string path = Path.Combine(_dir, "flight" + ProjectStore.Extension);
        ProjectStore.Save(world, path, snapshot);

        ProjectStore.Load(path, out var loaded);
        Assert.Equal(["Path 1", "Harbour", "Path 2"], loaded.CameraPaths.Paths.Select(p => p.Name));
        Assert.Equal([new CameraPathPoint(5, 6)], loaded.CameraPaths.Paths[0].Points);
        var read = loaded.CameraPaths.Current;
        Assert.Equal(points, read.Points);
        Assert.Equal(("Harbour", 90, 22), (read.Name, read.Height, read.Speed));
    }

    [Theory]
    [InlineData("v2.9.0", "DrawnWorldSettings")]
    [InlineData("v2.2.0", "Settings")]
    public void Format_twelve_camera_path_becomes_path_1(string release, string section)
    {
        string old = EditedSample(release, manifest =>
        {
            manifest["Format"] = 12;
            manifest[section]!["CameraPath"] = JsonNode.Parse(
                """{ "Points": [{ "X": 12.5, "Y": 34.75 }, { "X": 56, "Y": 78 }, { "X": 999, "Y": 1 }], "Height": 90, "Speed": 22 }""");
        });
        var world = ProjectStore.Load(old, out var settings);
        Check(settings);
        string resaved = Path.Combine(_dir, "resaved" + ProjectStore.Extension);
        ProjectStore.Save(world, resaved, settings);
        using (var manifest = ReadManifest(resaved))
            Assert.False(manifest.RootElement.GetProperty(section).TryGetProperty("CameraPath", out _));
        ProjectStore.Load(resaved, out var again);
        Check(again);

        static void Check(ProjectStore.ProjectSettings settings)
        {
            var path = Assert.Single(settings.CameraPaths.Paths);
            Assert.Equal(("Path 1", 90, 22), (path.Name, path.Height, path.Speed));
            // The point outside the map is dropped, as before.
            Assert.Equal<CameraPathPoint>([new(12.5, 34.75), new(56, 78)], path.Points);
            Assert.Equal(0, settings.CameraPaths.Selected);
        }
    }

    [Theory]
    [InlineData("null", new[] { "Path 1" }, 0)]
    [InlineData("""{ "Paths": null, "Selected": 3 }""", new[] { "Path 1" }, 0)]
    [InlineData("""{ "Paths": [], "Selected": -1 }""", new[] { "Path 1" }, 0)]
    [InlineData("""{ "Paths": [null, { "Name": " " }, { "Name": "path 1", "Points": null, "Height": 999, "Speed": 0 }], "Selected": 9 }""",
        new[] { "Path 2", "path 1" }, 1)]
    public void Damaged_camera_paths_load_as_a_valid_list(string json, string[] names, int selected)
    {
        string path = EditedSample("v2.9.0", manifest =>
        {
            manifest["Format"] = 13;
            manifest["DrawnWorldSettings"]!["CameraPaths"] = JsonNode.Parse(json);
        });
        ProjectStore.Load(path, out var settings);
        Assert.Equal(names, settings.CameraPaths.Paths.Select(p => p.Name));
        Assert.Equal(selected, settings.CameraPaths.Selected);
        Assert.All(settings.CameraPaths.Paths, p =>
        {
            Assert.Empty(p.Points);
            Assert.InRange(p.Height, 5, 300);
            Assert.InRange(p.Speed, 2, 60);
        });
    }

    // The tests below lower a new project's format number, so it holds data its format never had. Each migration must
    // see its own format as current and the one before it as old.

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, true)]
    public void Bridges_load_from_format_three(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(kept ? 1 : 0, settings.Bridges.Count);
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    public void Tunnels_load_from_format_fifteen(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(kept ? 1 : 0, settings.Tunnels.Count);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void The_starter_trader_option_loads_from_format_four(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(kept, settings.Generator!.Spawns.NearStarterTrader);
        // The option is set after a missing section gets its defaults, which have it on.
        ProjectStore.Load(FormatProject(format, saved => saved["Generator"]!["Spawns"] = null), out settings);
        Assert.Equal(kept, settings.Generator!.Spawns.NearStarterTrader);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Playtest_pins_and_receipts_load_from_format_six(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(kept ? (1, 1) : (0, 0), (settings.Pins.Count, settings.PendingPinAcks.Count));
    }

    [Theory]
    [InlineData(8, false)]
    [InlineData(9, true)]
    public void The_land_draft_loads_from_format_nine(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(LandShapeKind.Drawn, settings.Generator!.Terrain.Shape.Kind);
        Assert.Equal(kept, settings.LandDraft is not null);
    }

    [Theory]
    [InlineData(9, true, null, TerrainBiomeMode.ByHeight)]
    [InlineData(9, false, null, TerrainBiomeMode.CurrentLayout)]
    [InlineData(10, true, TerrainBiomeMode.OneBiome, TerrainBiomeMode.OneBiome)]
    [InlineData(10, false, TerrainBiomeMode.OneBiome, TerrainBiomeMode.OneBiome)]
    [InlineData(10, true, null, TerrainBiomeMode.CurrentLayout)]
    public void The_biome_choice_loads_from_format_ten_and_the_height_bands_follow_it(
        int format, bool byHeight, TerrainBiomeMode? saved, TerrainBiomeMode expected)
    {
        string path = FormatProject(format, project =>
        {
            // Reading a biome choice sets ByHeight too, and a real format 9 file has no choice.
            var generator = project["Generator"]!.AsObject();
            if (saved is { } mode) generator["BiomeMode"] = (int)mode;
            else generator.Remove("BiomeMode");
            generator["BiomeBands"]!["ByHeight"] = byHeight;
        });
        ProjectStore.Load(path, out var settings);
        Assert.Equal(expected, settings.Generator!.BiomeMode);
        Assert.Equal(expected == TerrainBiomeMode.ByHeight, settings.Generator.BiomeBands.ByHeight);
    }

    [Fact]
    public void A_format_nine_project_without_height_bands_or_a_land_shape_still_gets_a_biome_choice()
    {
        string path = FormatProject(9, saved =>
        {
            // Reading a biome choice makes the missing bands.
            saved["Generator"]!.AsObject().Remove("BiomeMode");
            saved["Generator"]!["BiomeBands"] = null;
            saved["Generator"]!["Terrain"]!["Shape"] = null;
        });
        ProjectStore.Load(path, out var settings);
        Assert.Equal(TerrainBiomeMode.CurrentLayout, settings.Generator!.BiomeMode);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public void The_biome_mask_loads_from_format_eleven(int format, bool kept)
    {
        ProjectStore.Load(FormatProject(format), out var settings);
        Assert.Equal(kept, settings.Generator!.BiomeMask is not null);
    }

    [Theory]
    [InlineData(11, false)]
    [InlineData(12, true)]
    public void Placed_poi_groups_load_from_format_twelve(int format, bool kept)
    {
        var world = ProjectStore.Load(FormatProject(format), out _);
        Assert.Equal(kept, Assert.Single(world.Prefabs).Group is not null);
    }

    [Theory]
    [InlineData(12, "Path 1", 90)]
    [InlineData(13, "Harbour", 50)]
    public void Camera_paths_load_from_format_thirteen(int format, string name, int height)
    {
        string path = FormatProject(format, saved => saved["CameraPath"] = JsonNode.Parse("""{ "Height": 90 }"""));
        ProjectStore.Load(path, out var settings);
        var read = Assert.Single(settings.CameraPaths.Paths);
        Assert.Equal((name, height), (read.Name, (int)read.Height));
        Assert.Null(settings.OldCameraPath);
    }

    [Theory]
    // Only an offset saved with GroundLevel says that Y was converted. The attribute means it wasn't.
    [InlineData(1, false, "true", true, null, 0)]
    [InlineData(1, true, "True", true, -2, 0)]
    [InlineData(1, false, "false", false, null, 1)]
    [InlineData(1, false, "yes", false, null, 1)]
    [InlineData(2, false, "true", false, null, 1)]
    [InlineData(2, true, "true", true, -2, 1)]
    public void The_ground_level_attribute_is_read_only_in_format_one(
        int format, bool saved, string attribute, bool expected, int? offset, int attributesKept)
    {
        string path = CraftedFiles.CraftedProject(_dir, manifest =>
        {
            manifest["Format"] = format;
            manifest["Prefabs"] = new JsonArray(null, new JsonObject
            {
                ["Name"] = "trader_joel", ["Y"] = 43, ["GroundLevel"] = saved, ["GroundLevelOffset"] = -2,
                ["Extra"] = new JsonArray(null, new JsonArray("help"), new JsonArray("help", null),
                    new JsonArray(GroundLevel.Attribute, attribute), new JsonArray("help", "x")),
            });
        });
        var prefab = Assert.Single(ProjectStore.Load(path).Prefabs);
        Assert.Equal((expected, offset, 43), (prefab.GroundLevel, prefab.GroundLevelOffset, prefab.Position.Y));
        Assert.Equal(attributesKept, prefab.ExtraAttributes.Count(a => a.Key == GroundLevel.Attribute));
        Assert.Equal(new("help", "x"), prefab.ExtraAttributes[^1]);
        Assert.Equal(attributesKept + 1, prefab.ExtraAttributes.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(13)]
    public void Null_lists_in_project_json_load_as_empty(int format)
    {
        string path = FormatProject(format, saved =>
        {
            foreach (var list in new[] { "Bridges", "Tunnels", "Pins", "PendingPinAcks", "PrefabFacts", "CameraPaths" }) saved[list] = null;
        }, manifest =>
        {
            foreach (var list in new[] { "Groups", "Prefabs", "Spawns", "Passthrough", "ExtraFiles" }) manifest[list] = null;
        });
        var world = ProjectStore.Load(path, out var settings);
        Assert.Empty(world.Prefabs);
        Assert.Empty(world.ExtraFiles);
        Assert.Empty(settings.Bridges);
        Assert.Empty(settings.Tunnels);
        Assert.Empty(settings.Pins);
        Assert.Empty(settings.PendingPinAcks);
        Assert.Empty(settings.PrefabFacts);
        Assert.Equal("Path 1", Assert.Single(settings.CameraPaths.Paths).Name);
    }

    [Fact]
    public void Load_warnings_keep_their_order()
    {
        string path = FormatProject(13, saved => saved["LandGuide"] = JsonNode.Parse("""{ "Format": "png" }"""),
            manifest => manifest["ExtraFiles"] = new JsonArray("lost.xml"));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        using (var history = new StreamWriter(zip.CreateEntry("history.jsonl").Open()))
            history.Write("damaged");
        var world = ProjectStore.Load(path, out _, out string? missing);
        Assert.Collection(world.Warnings,
            w => Assert.Contains("lost.xml", w),
            w => Assert.Contains("guide picture", w),
            w => Assert.Contains("project history", w));
        Assert.Contains("lost.xml", missing);
    }

    /// <summary>
    /// A project with a placed POI group, and settings that the migrations for older formats change, saved now and then
    /// marked as an older format. A test of the biome choice sets it up itself.
    /// </summary>
    private string FormatProject(int format, Action<JsonNode>? editSettings = null, Action<JsonNode>? editManifest = null)
    {
        var world = TestWorlds.Flat(256);
        world.Biomes = new(new Grid<byte>(32, 32), [BiomeLayout.ForestColor]);
        world.Prefabs.Add(new() { Name = "shop", Group = new(Guid.NewGuid(), "Test", 40, [1, 2, 3]) });
        var mask = new BiomeMaskRecord();
        mask.SetGridSize(32, 32);
        mask.AddEntry(5, 0, 0);
        var pin = new GameLinkPin(Guid.NewGuid(), 1, 40, 2, 0, "Sample", "Test Save", DateTimeOffset.UnixEpoch, "Note");
        var settings = new ProjectStore.ProjectSettings
        {
            Bridges = [new() { Pieces = 2 }],
            Tunnels = [TunnelTests.Record()],
            Pins = [pin],
            PendingPinAcks = { [GameLinkPins.WorldKey(pin.World)] = pin.Id },
            LandDraft = new() { Boxes = [new(32, 32, 128, 128)] },
            Generator = new() { BiomeMask = mask },
            CameraPaths = new() { Paths = [new() { Name = "Harbour", Height = 50 }] },
        };
        settings.Generator.Terrain.Shape = new() { Kind = LandShapeKind.Drawn, Drawing = settings.LandDraft.Clone() };

        string path = Path.Combine(_dir, "format" + ProjectStore.Extension);
        ProjectStore.Save(world, path, settings);
        EditManifest(path, manifest =>
        {
            manifest["Format"] = format;
            editSettings?.Invoke(manifest["DrawnWorldSettings"]!);
            editManifest?.Invoke(manifest);
        });
        return path;
    }

    /// <summary>A copy of a sample with changes in its project.json.</summary>
    private string EditedSample(string release, Action<JsonNode> edit)
    {
        string path = Path.Combine(_dir, "edited" + ProjectStore.Extension);
        File.Copy(SamplePath(release + ProjectStore.Extension), path);
        EditManifest(path, edit);
        return path;
    }

    private static void EditManifest(string path, Action<JsonNode> edit)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
        var entry = zip.GetEntry("project.json")!;
        JsonNode manifest;
        using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
        edit(manifest);
        entry.Delete();
        using var updated = zip.CreateEntry("project.json").Open();
        JsonSerializer.Serialize(updated, manifest);
    }

    public static TheoryData<string> Samples => ["v1.2.0", "v1.2.1", "v2.0.0-beta.1", "v2.0.0-beta.3", "v2.0.0-beta.4", "v2.0.0", "v2.1.0", "v2.2.0-rc.1", "v2.2.0-rc.2", "v2.2.0-rc.3", "v2.2.0", "v2.3.0-rc.1", "v2.3.0-rc.2", "v2.3.0-rc.3", "v2.3.0", "v2.4.0-rc.1", "v2.4.0-rc.2", "v2.4.0-rc.3", "v2.4.0", "v2.5.0-rc.1", "v2.5.0", "v2.6.0", "v2.7.0-rc.1", "v2.7.0-rc.2", "v2.7.0", "v2.7.1", "v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples made with a playtest pin and its receipt (the sample tool adds them from v2.4.0 on).</summary>
    private static readonly HashSet<string> PinSamples = ["v2.4.0-rc.2", "v2.4.0-rc.3", "v2.4.0", "v2.5.0-rc.1", "v2.5.0", "v2.6.0", "v2.7.0-rc.1", "v2.7.0-rc.2", "v2.7.0", "v2.7.1", "v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples made with Land mode data and an empty stage mark, from v2.6.0 on.</summary>
    private static readonly HashSet<string> LandSamples = ["v2.6.0", "v2.7.0-rc.1", "v2.7.0-rc.2", "v2.7.0", "v2.7.1", "v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples made with the generated land and erosion on, from v2.7.0-rc.1 on.</summary>
    private static readonly HashSet<string> GeneratedLandSamples = ["v2.7.0-rc.1", "v2.7.0-rc.2", "v2.7.0", "v2.7.1", "v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples with game details, a Land draft and a road plan. The sample tool adds them from v2.8.0 on.</summary>
    private static readonly HashSet<string> ProjectDataSamples = ["v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples with placed POI groups, a planned group site and a group request, from v2.9.0 on.</summary>
    private static readonly HashSet<string> GroupSamples = ["v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples with two camera paths, from v2.10.0-rc.1 on.</summary>
    private static readonly HashSet<string> CameraPathSamples = ["v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    /// <summary>Samples with two Keep areas and a tunnel, from v2.11.0-rc.1 on.</summary>
    private static readonly HashSet<string> KeepAreaAndTunnelSamples = ["v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    public static TheoryData<string> PresetSamples => ["v2.0.0-beta.1", "v2.0.0-beta.3", "v2.0.0-beta.4", "v2.0.0", "v2.1.0", "v2.2.0-rc.1", "v2.2.0-rc.2", "v2.2.0-rc.3", "v2.2.0", "v2.3.0-rc.1", "v2.3.0-rc.2", "v2.3.0-rc.3", "v2.3.0", "v2.4.0-rc.1", "v2.4.0-rc.2", "v2.4.0-rc.3", "v2.4.0", "v2.5.0-rc.1", "v2.5.0", "v2.6.0", "v2.7.0-rc.1", "v2.7.0-rc.2", "v2.7.0", "v2.7.1", "v2.8.0-rc.1", "v2.8.0", "v2.8.1", "v2.9.0-rc.1", "v2.9.0", "v2.10.0-rc.1", "v2.10.0", "v2.11.0-rc.1", "v2.11.0-rc.2", "v2.11.0"];

    // Format 10 migrates out-of-date per-island plans on land shapes other than Several islands.
    private const string BiomeLayoutPath = "$.Settings.Generator.Biomes.Layout";
    private const string DrawnBiomeLayoutPath = "$.DrawnWorldSettings.Generator.Biomes.Layout";

    // Format 13 moves the one camera path to CameraPaths.
    private const string DrawnCameraPath = "$.DrawnWorldSettings.CameraPath";

    /// <summary>
    /// Saved values that change on purpose when a sample is saved again, by sample and JSON path. For paths other
    /// than $.Format, add an entry only with its migration in ProjectStore and a test of the migrated value.
    /// </summary>
    private static readonly Dictionary<string, string[]> Migrated = new()
    {
        // Format 1 → 2: the y_is_groundlevel attribute became PrefabInstance.GroundLevel.
        ["v1.2.0"] = ["$.Format", "$.Prefabs[1].Extra"],
        // Format 2 → 3: saving again writes the current format number (and the bridge list, which old files lack).
        ["v1.2.1"] = ["$.Format"],
        ["v2.0.0-beta.1"] = ["$.Format"],
        ["v2.0.0-beta.3"] = ["$.Format"],
        ["v2.0.0-beta.4"] = ["$.Format"],
        ["v2.0.0"] = ["$.Format"],
        // Format 5 added the saved land drawing. Older projects only change their format number.
        ["v2.1.0"] = ["$.Format"],
        ["v2.2.0-rc.1"] = ["$.Format", BiomeLayoutPath],
        ["v2.2.0-rc.2"] = ["$.Format", BiomeLayoutPath],
        ["v2.2.0-rc.3"] = ["$.Format", BiomeLayoutPath],
        ["v2.2.0"] = ["$.Format", BiomeLayoutPath],
        // Format 6 added playtest pins.
        ["v2.3.0-rc.1"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.3.0-rc.2"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.3.0-rc.3"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.3.0"] = ["$.Format", DrawnBiomeLayoutPath],
        // Format 7 adds new ground record kinds. Existing records keep their bytes.
        ["v2.4.0-rc.1"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.4.0-rc.2"] = ["$.Format", DrawnBiomeLayoutPath],
        // Format 8 adds outlines to saved drawings.
        ["v2.4.0-rc.3"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.4.0"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.5.0-rc.1"] = ["$.Format", DrawnBiomeLayoutPath],
        ["v2.5.0"] = ["$.Format", DrawnBiomeLayoutPath],
        // Format 9 adds an optional Land mode draft.
        ["v2.6.0"] = ["$.Format"],
        // Format 11 adds an optional terrain biome mask.
        ["v2.7.0-rc.1"] = ["$.Format"],
        ["v2.7.0-rc.2"] = ["$.Format"],
        ["v2.7.0"] = ["$.Format"],
        ["v2.7.1"] = ["$.Format"],
        // Format 13 moves the camera path to a list of named paths.
        ["v2.8.0-rc.1"] = ["$.Format", DrawnCameraPath],
        ["v2.8.0"] = ["$.Format", DrawnCameraPath],
        ["v2.8.1"] = ["$.Format", DrawnCameraPath],
        ["v2.9.0-rc.1"] = ["$.Format", DrawnCameraPath],
        ["v2.9.0"] = ["$.Format", DrawnCameraPath],
        // Format 14 adds the Keep areas, and format 15 the tunnels.
        ["v2.10.0-rc.1"] = ["$.Format"],
        ["v2.10.0"] = ["$.Format"],
    };

    private readonly string _dir = Directory.CreateTempSubdirectory("mapeditor-compat-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string SamplePath(string name) => Path.Combine(AppContext.BaseDirectory, "SaveSamples", name);

    [Theory]
    [MemberData(nameof(Samples))]
    public void Old_project_loads_with_its_world(string release)
    {
        var world = ProjectStore.Load(SamplePath(release + ProjectStore.Extension), out var settings);

        if (ProjectDataSamples.Contains(release))
            AssertSampleProjectData(settings);
        else
        {
            Assert.Null(settings.GameFolder);
            Assert.Null(settings.GameVersion);
            Assert.Empty(settings.PrefabFacts);
            Assert.Null(settings.LandDraft);
            Assert.Null(settings.Generator?.RoadPlan);
        }
        if (settings.Generator is { } generator)
        {
            Assert.Equal(0, generator.BiomeBlendWidth);
            Assert.Equal(GeneratedLandSamples.Contains(release), generator.Terrain.Erosion.Enabled);
        }
        Assert.Equal("Sample", world.Name);
        Assert.Equal(256, world.Size);
        Assert.Equal((ushort)(10000 + 7 * 3 + 9 * 5), world.Height[7, 9]);
        Assert.Equal((ushort)(10000 + 255 * 3 + 255 * 5), world.Height[255, 255]);
        Assert.Equal([0x004000u, 0xFFE477u, 0xBA00FFu], world.Biomes!.Palette);
        Assert.Equal(1, world.Biomes.Indices[3, 4]);
        Assert.Equal(2, world.Biomes.Indices[5, 6]);
        Assert.Equal((byte)RoadType.Gravel, world.Roads![5, 6]);
        Assert.Equal((byte)RoadType.Asphalt, world.Roads[7, 6]);
        Assert.Equal(30, world.Water![7, 8]);
        Assert.Equal(255, world.Radiation![1, 1]);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], world.PassthroughImages[WorldFiles.Water].Pixels);
        Assert.Equal([1, 2, 3], world.ExtraFiles[WorldFiles.Level]);
        Assert.Equal("sample", WorldXml.GetProperty(world.MapInfo, "Description"));
        Assert.Equal(@"C:\out\Sample", settings.ExportFolder);
        // The Bridge tool's list came in format 3: every older project loads with none.
        Assert.NotNull(settings.Bridges);
        Assert.Empty(settings.Bridges);
        // Keep areas came in format 14, and tunnels in format 15.
        if (KeepAreaAndTunnelSamples.Contains(release)) AssertSampleKeepAreasAndTunnel(settings);
        else
        {
            Assert.Empty(settings.Generator?.KeepAreas ?? []);
            Assert.Empty(settings.Tunnels);
        }
        if (PinSamples.Contains(release))
        {
            var pin = Assert.Single(settings.Pins);
            Assert.Equal((new Guid("5a3c0e7d-2f4b-4e61-9d8a-1b2c3d4e5f60"), -18.25f, 62f, 49f, 225f, "Sample", "Test Save",
                new DateTimeOffset(2026, 11, 23, 12, 34, 56, TimeSpan.Zero), "Check the \"café\"."),
                (pin.Id, pin.X, pin.Y, pin.Z, pin.Yaw, pin.World, pin.Save, pin.Time, pin.Note));
            Assert.Equal(pin.Id, settings.PendingPinAcks[GameLinkPins.WorldKey("Sample")]);
        }
        else
        {
            Assert.Empty(settings.Pins);
            Assert.Empty(settings.PendingPinAcks);
        }

        var house = world.Prefabs[0];
        Assert.Equal(("house_old_01", "model", new Int3(-10, 37, 20), 3, false), (house.Name, house.Type, house.Position, house.Rotation, house.GroundLevel));
        Assert.Equal(new KeyValuePair<string, string>("help", "x"), Assert.Single(house.ExtraAttributes));

        // A ground-level prefab keeps Y as the game's editor wrote it; only v1.2.1 and later know its offset.
        var gun = world.Prefabs[1];
        Assert.Equal(("store_gun_01", new Int3(40, 2, -30), 1, true), (gun.Name, gun.Position, gun.Rotation, gun.GroundLevel));
        Assert.Empty(gun.ExtraAttributes);
        if (release == "v1.2.0")
        {
            Assert.Null(gun.GroundLevelOffset);
            Assert.Equal(2, world.Prefabs.Count);
        }
        else
        {
            Assert.Equal(-4, gun.GroundLevelOffset);
            var book = world.Prefabs[2];
            Assert.Equal(("store_book_01", true, (int?)null), (book.Name, book.GroundLevel, book.GroundLevelOffset));
        }

        if (CameraPathSamples.Contains(release)) AssertSampleCameraPaths(settings);

        if (GroupSamples.Contains(release)) AssertSampleGroups(world, settings);
        else Assert.All(world.Prefabs, p => Assert.Null(p.Group));

        Assert.Equal(2, world.Spawns.Count);
        Assert.Equal((1.5f, 40f, -7f, 90f), (world.Spawns[0].X, world.Spawns[0].Y, world.Spawns[0].Z, world.Spawns[0].RotationY));
        Assert.Equal((-20.25f, 41f, 33f, 270f), (world.Spawns[1].X, world.Spawns[1].Y, world.Spawns[1].Z, world.Spawns[1].RotationY));

        if (LandSamples.Contains(release))
        {
            var gen = Assert.IsType<GeneratorSettings>(settings.Generator);
            AssertSampleDrawing(gen.Terrain.Shape);
            AssertSampleDrawing(Assert.IsType<BiomeLayoutSettings>(gen.Biomes).PlannedFor);
            Assert.Equal(GeneratorStage.Wilderness, Assert.Single(gen.RanEmpty));
            if (GeneratedLandSamples.Contains(release)) AssertSampleDrawing(Assert.IsType<LandShape>(gen.GeneratedLand));

            var guide = Assert.IsType<LandGuide>(settings.LandGuide);
            Assert.Equal(("png", 2, 1), (guide.Format, guide.PixelWidth, guide.PixelHeight));
            Assert.Equal((24d, 40d, 160d, 65, false), (guide.X0, guide.Z0, guide.Width, guide.Opacity, guide.Visible));
            Assert.NotEmpty(guide.Image);
        }
        else
        {
            Assert.Null(settings.LandGuide);
            if (release.StartsWith("v1.")) Assert.Null(settings.Generator);
            else Assert.Empty(Assert.IsType<GeneratorSettings>(settings.Generator).RanEmpty);
        }
    }

    private static void AssertSampleCameraPaths(ProjectStore.ProjectSettings settings)
    {
        Assert.Equal(["Path 1", "Harbour"], settings.CameraPaths.Paths.Select(p => p.Name));
        Assert.Equal([new CameraPathPoint(5, 6)], settings.CameraPaths.Paths[0].Points);
        var harbour = settings.CameraPaths.Current;
        Assert.Equal(("Harbour", 90, 22), (harbour.Name, harbour.Height, harbour.Speed));
        Assert.Equal<CameraPathPoint>([new(12.5, 34.75), new(56, 78)], harbour.Points);
    }

    private static void AssertSampleKeepAreasAndTunnel(ProjectStore.ProjectSettings settings)
    {
        Assert.Collection(Assert.IsType<GeneratorSettings>(settings.Generator).KeepAreas,
            box =>
            {
                Assert.Equal((new Guid("3d1f6b52-8c47-4e0a-9b6d-2a5c7e9f1034"), true), (box.Id, box.IsBox));
                Assert.Equal<LandPoint>([new(16, 24), new(80, 96)], box.Points);
            },
            outline =>
            {
                Assert.Equal((new Guid("b7a90c1e-5f23-4d68-8e14-6c0d3b2a9f75"), false), (outline.Id, outline.IsBox));
                Assert.Equal<LandPoint>([new(128, 128), new(200, 136), new(160, 208)], outline.Points);
            });

        var tunnel = Assert.Single(settings.Tunnels);
        Assert.Equal([new(120.5f, 40, 38), new(120.5f, 100, 38.5f), new(124.25f, 160, 39)], tunnel.Line);
        Assert.Equal((9, 6, RoadType.Gravel, 7), (tunnel.Width, tunnel.InsideHeight, tunnel.Surface, tunnel.GroundOrder));
        Assert.Equal(new(AlongZ: true, At: 60, Inward: 1, Along: 20), tunnel.Start);
        Assert.Equal(new(AlongZ: true, At: 140, Inward: -1, Along: 100.0779f), tunnel.End);
        Assert.Equal<byte[]>([[1, 2], [3], [4, 5, 6]], tunnel.Grounds);
        var piece = Assert.Single(tunnel.Prefabs);
        Assert.Equal(("gnostic_tunnel_0123456789abcdef", -16, 34, -68), (piece.Name, piece.X, piece.Y, piece.Z));
    }

    private static void AssertSampleGroups(World world, ProjectStore.ProjectSettings settings)
    {
        Assert.Equal(6, world.Prefabs.Count);
        var mall = Assert.IsType<PlacedPoiGroup>(world.Prefabs[3].Group);
        Assert.Same(mall, world.Prefabs[4].Group);
        Assert.Equal((new Guid("0c9b7a52-4d1e-4f38-a6b5-7e8d9c0b1a2f"), "Mall", 38, 24, 5L), (mall.Id, mall.Name, mall.Ground, mall.Blend, mall.Order));
        Assert.Equal<byte>([1, 2, 3], mall.GroundRecord);
        Assert.Null(mall.Stage);
        var (name, facts) = Assert.Single(Assert.IsAssignableFrom<IReadOnlyDictionary<string, StoredPrefabInfo>>(mall.Facts));
        Assert.Equal(("mall_01", "mall_01", new Int3(40, 20, 30), -3, 2, 4), (name, facts.Name, facts.Size, facts.YOffset, facts.RotationToFaceNorth, facts.DifficultyTier));

        var airport = Assert.IsType<PlacedPoiGroup>(world.Prefabs[5].Group);
        Assert.Equal(("Airport", 41, new PoiGroupOrigin("rwg_group_airport.xml|TestMod", 3)), (airport.Name, airport.Ground, airport.Stage));

        var generator = Assert.IsType<GeneratorSettings>(settings.Generator);
        Assert.Equal(new PoiGroupRequest("rwg_group_airport.xml|TestMod", "Airport", "TestMod", 2), Assert.Single(generator.Towns.Groups));
        Assert.Equal(new GroupSite("rwg_group_airport.xml|TestMod", "Airport", 120, 130, 1, 60, 40), Assert.Single(generator.GroupSites));
    }

    private static void AssertSampleProjectData(ProjectStore.ProjectSettings settings)
    {
        Assert.Equal(@"C:\Games\7 Days To Die", settings.GameFolder);
        Assert.Equal("V 2.6 (b6)", settings.GameVersion);
        Assert.Collection(settings.PrefabFacts,
            gun =>
            {
                Assert.Equal(("store_gun_01", new Int3(25, 14, 30), -4, 1, 2, true, false, false, false, false),
                    (gun.Name, gun.Size, gun.YOffset, gun.RotationToFaceNorth, gun.DifficultyTier, gun.HasDifficultyTier,
                        gun.IsPart, gun.IsStreetTile, gun.IsBridge, gun.IsTrader));
                Assert.Equal<string>(["commercial", "downtown"], gun.Zoning);
            },
            house =>
            {
                // The older samples say that it is a bridge, but the name decides (#976).
                Assert.Equal(("house_old_01", new Int3(17, 9, 21), -2, 3, 0, false, true, true, false, true),
                    (house.Name, house.Size, house.YOffset, house.RotationToFaceNorth, house.DifficultyTier, house.HasDifficultyTier,
                        house.IsPart, house.IsStreetTile, house.IsBridge, house.IsTrader));
                Assert.Equal<string>(["residential"], house.Zoning);
            });

        var draft = Assert.IsType<LandDrawing>(settings.LandDraft);
        Assert.Equal(new LandBox(40, 56, 152, 176, CutsWater: true, Seed: 13, Fill: 45, Roughness: 25, Order: 1),
            Assert.Single(draft.Boxes));
        var stroke = Assert.Single(draft.Strokes);
        Assert.Equal((true, 24, 2), (stroke.CutsWater, stroke.Radius, stroke.Order));
        Assert.Equal<LandPoint>([new(72, 96), new(104, 120)], stroke.Points);
        int maskWidth = 256 / LandField.Cell;
        var cells = new sbyte[maskWidth * maskWidth];
        cells[0] = 1;
        cells[1] = -1;
        Assert.Equal(LandMask.FromCells(cells, maskWidth) with { Order = 3 }, Assert.Single(draft.Masks));

        var plan = Assert.IsType<RoadPlan>(settings.Generator?.RoadPlan);
        Assert.Equal(37, plan.Seed);
        Assert.True(plan.DeckWrecks);
        Assert.Collection(plan.Roads,
            bridge =>
            {
                Assert.Equal((HighwayKind.Bridge, false, true, (int?)1, false, false, false),
                    (bridge.Kind, bridge.StartsAtTown, bridge.EndsAtTown, bridge.Crossing, bridge.Removed, bridge.Pinned, bridge.JoinedByHand));
                Assert.Equal(new PlannedRoadBridge(true, 96, 64, 2, 58), bridge.Bridge);
                Assert.Equal<RoadPlanPoint>([new(96, 64), new(96, 96)], bridge.Points);
                Assert.Equal<RoadPlanPoint>([new(96, 64), new(96, 80), new(96, 96)], bridge.Line);
            },
            approach =>
            {
                Assert.Equal((HighwayKind.Country, true, false, (int?)1, true, true, true),
                    (approach.Kind, approach.StartsAtTown, approach.EndsAtTown, approach.Crossing, approach.Removed,
                        approach.Pinned, approach.JoinedByHand));
                Assert.Null(approach.Bridge);
                Assert.Equal<RoadPlanPoint>([new(32, 64), new(96, 64)], approach.Points);
                Assert.Equal<RoadPlanPoint>([new(32, 64), new(64, 64), new(96, 64)], approach.Line);
            });
        Assert.Equal(new RoadPlanPoint(144.5f, 180), Assert.Single(plan.Unconnected));
        Assert.Equal("One town exit is unconnected.", Assert.Single(plan.Notes));
    }

    private static void AssertSampleDrawing(LandShape shape)
    {
        Assert.Equal(LandShapeKind.Drawn, shape.Kind);
        var drawing = Assert.IsType<LandDrawing>(shape.Drawing);
        Assert.Equal(new LandBox(32, 48, 144, 160, Seed: 7, Fill: 55, Roughness: 35, Order: 1),
            Assert.Single(drawing.Boxes));
        Assert.Collection(drawing.Strokes,
            outline =>
            {
                Assert.Equal((false, 0, 2), (outline.CutsWater, outline.Radius, outline.Order));
                Assert.Equal<LandPoint>([new(64, 64), new(192, 64), new(128, 192)], outline.Points);
            },
            brush =>
            {
                Assert.Equal((true, 32, 3), (brush.CutsWater, brush.Radius, brush.Order));
                Assert.Equal<LandPoint>([new(112, 80), new(144, 112)], brush.Points);
            });
        Assert.Equal(new LandMask(4, 8, "L1W1n62"), Assert.Single(drawing.Masks));
    }

    [Fact]
    public void Empty_stage_results_survive_cloning_and_saving_a_project()
    {
        var world = ProjectStore.Load(SamplePath("v2.5.0" + ProjectStore.Extension), out var settings);
        var generator = settings.Generator!;
        generator.RanEmpty.UnionWith([GeneratorStage.Highways, GeneratorStage.Wilderness]);
        var snapshot = settings.Clone();
        generator.RanEmpty.Clear();

        var path = Path.Combine(_dir, "empty-stages" + ProjectStore.Extension);
        ProjectStore.Save(world, path, snapshot);
        ProjectStore.Load(path, out var loaded);
        Assert.Equal([GeneratorStage.Highways, GeneratorStage.Wilderness], loaded.Generator!.RanEmpty.Order());
    }

    [Fact]
    public void New_project_declares_format_fifteen()
    {
        var world = ProjectStore.Load(SamplePath("v2.2.0" + ProjectStore.Extension), out var settings);
        string path = Path.Combine(_dir, "current" + ProjectStore.Extension);
        ProjectStore.Save(world, path, settings);
        using var manifest = ReadManifest(path);
        Assert.Equal(15, ProjectStore.FormatVersion);
        Assert.Equal(15, manifest.RootElement.GetProperty("Format").GetInt32());
    }

    [Fact]
    public void Format_ten_without_a_biome_mask_still_loads()
    {
        string path = SamplePath("v2.7.1" + ProjectStore.Extension);
        using var manifest = ReadManifest(path);
        Assert.Equal(10, manifest.RootElement.GetProperty("Format").GetInt32());
        Assert.False(manifest.RootElement.GetProperty("DrawnWorldSettings").GetProperty("Generator")
            .TryGetProperty("BiomeMask", out _));

        ProjectStore.Load(path, out var loaded);
        Assert.Equal(TerrainBiomeMode.ByHeight, loaded.Generator!.BiomeMode);
        Assert.Null(loaded.Generator.BiomeMask);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Biome_mask_with_wrong_dimensions_or_out_of_range_index_is_dropped(bool wrongDimensions)
    {
        var world = ProjectStore.Load(SamplePath("v2.7.1" + ProjectStore.Extension), out var settings);
        var grid = world.Biomes!.Indices;
        // Use the same cell count with a different stride, or a cell just past the end of the actual grid.
        var mask = new BiomeMaskRecord();
        mask.SetGridSize(wrongDimensions ? grid.Width / 2 : grid.Width, wrongDimensions ? grid.Height * 2 : grid.Height);
        mask.AddEntry(wrongDimensions ? 0 : grid.Data.Length, 0, 0);
        settings.Generator!.BiomeMask = mask;
        string path = Path.Combine(_dir, "invalid-mask.7dmap");
        ProjectStore.Save(world, path, settings);

        var loadedWorld = ProjectStore.Load(path, out var loaded);
        Assert.Equal(grid.Data, loadedWorld.Biomes!.Indices.Data);
        Assert.Null(loaded.Generator!.BiomeMask);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projects_without_generated_land_use_the_terrain_shape(bool hasLayout)
    {
        var world = ProjectStore.Load(SamplePath("v2.2.0" + ProjectStore.Extension), out var settings);
        var generator = settings.Generator!;
        generator.Terrain.Shape = new() { Kind = LandShapeKind.Island, Seed = 10 };
        generator.Biomes = hasLayout ? new() { PlannedFor = new() { Kind = LandShapeKind.Peninsula, Seed = 20 } } : null;

        string path = Path.Combine(_dir, "no-generated-land" + ProjectStore.Extension);
        ProjectStore.Save(world, path, settings);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("project.json")!;
            JsonNode manifest;
            using (var stream = entry.Open()) manifest = JsonNode.Parse(stream)!;
            manifest["Settings"]!["Generator"]!.AsObject().Remove("GeneratedLand");
            entry.Delete();
            using var updated = zip.CreateEntry("project.json").Open();
            JsonSerializer.Serialize(updated, manifest);
        }

        ProjectStore.Load(path, out var loaded);
        var restored = Assert.IsType<GeneratorSettings>(loaded.Generator);
        var source = restored.Terrain.Shape;
        Assert.True(source.SameLand(restored.GeneratedLand));
        Assert.NotSame(source, restored.GeneratedLand);
    }

    [Fact]
    public void Generated_drawn_land_survives_cloning_and_saving_a_project()
    {
        var world = ProjectStore.Load(SamplePath("v2.2.0" + ProjectStore.Extension), out var settings);
        var generator = settings.Generator!;
        generator.Terrain.Shape = new() { Kind = LandShapeKind.Island };
        generator.Biomes = null;
        var box = new LandBox(16, 32, world.Size + 1, world.Size + 1);
        generator.GeneratedLand = new() { Kind = LandShapeKind.Drawn, Drawing = new() { Boxes = [box] } };

        var snapshot = settings.Clone();
        generator.GeneratedLand.Drawing!.Boxes.Clear();
        var path = Path.Combine(_dir, "generated-drawn-land" + ProjectStore.Extension);
        ProjectStore.Save(world, path, snapshot);
        using var manifest = ReadManifest(path);
        Assert.True(manifest.RootElement.TryGetProperty("DrawnWorldSettings", out var drawn));
        Assert.Equal(JsonValueKind.Object, drawn.ValueKind);
        Assert.Equal("Drawn", drawn.GetProperty("Generator").GetProperty("GeneratedLand").GetProperty("Kind").GetString());

        ProjectStore.Load(path, out var loaded);
        var generated = Assert.IsType<LandShape>(loaded.Generator!.GeneratedLand);
        Assert.Equal(LandShapeKind.Drawn, generated.Kind);
        Assert.Equal(box with { X1 = world.Size, Z1 = world.Size }, Assert.Single(generated.Drawing!.Boxes));
    }

    [Fact]
    public void Project_save_preserves_playtest_pins_and_receipts()
    {
        var world = ProjectStore.Load(SamplePath("v2.3.0" + ProjectStore.Extension), out var settings);
        var pin = new GameLinkPin(Guid.NewGuid(), -18.25f, 62, 49, 225, "Sample", "Test Save",
            new DateTimeOffset(2026, 11, 23, 12, 34, 56, TimeSpan.Zero), "Check the \"caf\u00e9\".");
        settings.Pins.Add(pin);
        string key = GameLinkPins.WorldKey(pin.World);
        settings.PendingPinAcks.Add(key, pin.Id);
        var snapshot = settings.Clone();
        settings.Pins.Clear();
        settings.PendingPinAcks.Clear();

        string path = Path.Combine(_dir, "pins" + ProjectStore.Extension);
        ProjectStore.Save(world, path, snapshot);
        ProjectStore.Load(path, out var loaded);

        var read = Assert.Single(loaded.Pins);
        Assert.Equal((pin.Id, pin.X, pin.Y, pin.Z, pin.Yaw, pin.World, pin.Save, pin.Time, pin.Note),
            (read.Id, read.X, read.Y, read.Z, read.Yaw, read.World, read.Save, read.Time, read.Note));
        Assert.Equal(pin.Id, loaded.PendingPinAcks[key]);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Old_project_keeps_every_saved_value(string release)
    {
        string old = SamplePath(release + ProjectStore.Extension);
        string resaved = Path.Combine(_dir, release + ProjectStore.Extension);
        var world = ProjectStore.Load(old, out var settings);
        var migrated = Migrated.GetValueOrDefault(release) ?? [];
        if (migrated.Contains(BiomeLayoutPath) || migrated.Contains(DrawnBiomeLayoutPath))
        {
            Assert.Equal(TerrainBiomeMode.AllBiomes, settings.Generator!.BiomeMode);
            Assert.Equal(BiomeLayoutKind.CenterForest, settings.Generator.Biomes!.Layout);
        }
        ProjectStore.Save(world, resaved, settings);

        var problems = new List<string>();
        using (var before = ReadManifest(old))
        using (var after = ReadManifest(resaved))
            Compare(before.RootElement, after.RootElement, "$", null, migrated, problems);
        Assert.True(problems.Count == 0,
            $"Saving a {release} project again loses or changes what it held:\n" + string.Join("\n", problems));
    }

    private string ProjectWithLegacyPlacements()
    {
        string old = Path.Combine(_dir, "legacy" + ProjectStore.Extension);
        File.Copy(SamplePath("v2.2.0" + ProjectStore.Extension), old);
        using (var zip = ZipFile.Open(old, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("project.json")!;
            JsonNode manifest;
            using (var stream = entry.Open())
                manifest = JsonNode.Parse(stream)!;
            manifest["Settings"]!["Generator"] = JsonNode.Parse("""
                {
                  "Sites": [{ "Township": "town", "Cells": [[1, 1]], "Pinned": true }],
                  "PlacedFeatures": [{ "Kind": "Crater", "Pinned": true }],
                  "PlacedWilderness": [{ "Name": "camp_01", "Pinned": true }]
                }
                """);
            entry.Delete();
            using var updated = zip.CreateEntry("project.json").Open();
            JsonSerializer.Serialize(updated, manifest);
        }

        return old;
    }

    [Fact]
    public void Legacy_generate_placements_round_trip_with_their_saved_names()
    {
        var world = ProjectStore.Load(ProjectWithLegacyPlacements(), out var settings);
        var generator = Assert.IsType<GeneratorSettings>(settings.Generator);
        Assert.Equal("town", Assert.Single(generator.Sites).Township);
        Assert.True(Assert.Single(generator.PlacedFeatures).ByHand);
        Assert.True(Assert.Single(generator.PlacedWilderness).ByHand);

        string resaved = Path.Combine(_dir, "resaved" + ProjectStore.Extension);
        ProjectStore.Save(world, resaved, settings);
        using var saved = ReadManifest(resaved);
        var generate = saved.RootElement.GetProperty("Settings").GetProperty("Generator");
        Assert.False(generate.GetProperty("Sites")[0].TryGetProperty("Pinned", out _));
        Assert.True(generate.GetProperty("PlacedFeatures")[0].GetProperty("Pinned").GetBoolean());
        Assert.True(generate.GetProperty("PlacedWilderness")[0].GetProperty("Pinned").GetBoolean());
    }

    [Fact]
    public void Feature_records_round_trip_as_the_same_arrays()
    {
        // The second feature has empty records, and the third is as an old or hand-edited file can have it.
        const string Records = "\"Cells\":[[1,2],[2,2]],\"Water\":[[300,200,310],[301,200,311]],\"Clipped\":[[200,300,12],[200,300,-40]]";
        var generator = JsonSerializer.Deserialize<GeneratorSettings>($$"""
            { "PlacedFeatures": [
                { "Kind": "River", "Drawn": true, {{Records}}, "SparedGround": [[300,205,207]] },
                { "Kind": "Lake", "Pinned": true, "Held": [[40,50,-900],[41,50,12]] },
                { "Kind": "Lake", "Cells": null, "Water": null, "Clipped": null, "SparedGround": null, "Held": null }
            ] }
            """)!;
        string path = Path.Combine(_dir, "records" + ProjectStore.Extension);
        ProjectStore.Save(TestWorlds.Blank(512, "Records"), path, new ProjectStore.ProjectSettings { Generator = generator });

        var world = ProjectStore.Load(path, out var settings);
        var river = settings.Generator!.PlacedFeatures[0];
        Assert.Equal([[1, 2], [2, 2]], river.Cells);
        Assert.Equal([[300, 200, 310], [301, 200, 311]], river.Water);
        Assert.Equal([[200, 300, 12], [200, 300, -40]], river.Clipped);
        Assert.Equal([[300, 205, 207]], river.SparedGround!);
        Assert.Null(river.Held);
        Assert.Equal([[40, 50, -900], [41, 50, 12]], settings.Generator.PlacedFeatures[1].Held!);

        string resaved = Path.Combine(_dir, "records-again" + ProjectStore.Extension);
        ProjectStore.Save(world, resaved, settings);
        foreach (string file in new[] { path, resaved })
        {
            using var saved = ReadManifest(file);
            var features = saved.RootElement.GetProperty("Settings").GetProperty("Generator").GetProperty("PlacedFeatures");
            Assert.Contains(Records + ",\"SparedGround\":[[300,205,207]]", JsonSerializer.Serialize(features[0]));
            Assert.Contains("\"Cells\":[],\"Water\":[],\"Clipped\":[],\"Held\":[[40,50,-900],[41,50,12]],\"Placement\"", JsonSerializer.Serialize(features[1]));
            Assert.Contains("\"Cells\":null,\"Water\":null,\"Clipped\":null,\"Placement\"", JsonSerializer.Serialize(features[2]));
        }
    }

    [Fact]
    public void A_pinned_wilderness_poi_from_an_old_project_stays_when_the_stage_runs()
    {
        var world = ProjectStore.Load(ProjectWithLegacyPlacements(), out var settings);
        var pois = Assert.IsType<GeneratorSettings>(settings.Generator).PlacedWilderness;
        var poi = Assert.Single(pois);
        Assert.True(poi.ByHand);
        Assert.False(poi.Drawn);
        var library = PrefabLibrary.Of([new PrefabInfo("camp_01", "POIs", new Int3(20, 20, 20), -1, 0, 0, ["wilderness"], null)]);
        var options = new WildernessOptions { Roads = false, CountScale = 0 };
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Generate wilderness", session =>
            WildernessStage.Run(world, options, pois, library, RwgMixer.Empty, BiomeTable.Vanilla, [], session)));

        Assert.Same(poi, Assert.Single(pois));
        Assert.True(poi.Drawn);
        Assert.Single(world.Prefabs, p => p.Name == "camp_01" && p.Position.X == poi.X && p.Position.Z == poi.Z);
    }

    [Theory]
    [MemberData(nameof(PresetSamples))]
    public void Old_generate_preset_keeps_every_saved_value(string release)
    {
        // AppSettings reads and writes presets with the default options, as here.
        string json = File.ReadAllText(SamplePath(release + "-preset.json"));
        var preset = JsonSerializer.Deserialize<GeneratorPreset>(json)!;
        Assert.Equal("Sample preset", preset.Name);
        Assert.Equal(GeneratedLandSamples.Contains(release), preset.Terrain.Erosion.Enabled);

        var problems = new List<string>();
        using (var before = JsonDocument.Parse(json))
        using (var after = JsonDocument.Parse(JsonSerializer.Serialize(preset)))
            Compare(before.RootElement, after.RootElement, "$", typeof(GeneratorPreset), [], problems);
        Assert.True(problems.Count == 0,
            $"Saving a {release} Generate preset again loses or changes what it held:\n" + string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void Old_projects_with_generator_settings_load_with_deck_wrecks_on(string release)
    {
        // The option came after every release sample, so none of them holds it: the default is on, as for a new project.
        ProjectStore.Load(SamplePath(release + ProjectStore.Extension), out var settings);
        if (settings.Generator is { } g) Assert.True(g.Highways.DeckWrecks);
        Assert.True(new HighwayOptions().DeckWrecks);
    }

    [Fact]
    public void An_old_project_defaults_to_a_30_m_sea_with_ground_that_moves()
    {
        ProjectStore.Load(SamplePath("v2.5.0" + ProjectStore.Extension), out var settings);

        var generator = Assert.IsType<GeneratorSettings>(settings.Generator);
        Assert.Equal(30, generator.SeaLevel);
        Assert.False(generator.KeepGroundHeight);
    }

    [Fact]
    public void New_highway_options_and_worlds_start_with_bridges_on()
    {
        Assert.True(new HighwayOptions().Bridges);
        Assert.True(GeneratorSettings.ForNewWorld(3, [], 40).Highways.Bridges);
    }

    [Fact]
    public void Game_defaults_turn_bridges_on_when_applied()
    {
        var preset = GeneratorPreset.GameDefaults;
        Assert.True(preset.Highways.Bridges);
        var settings = new GeneratorSettings { Highways = { Bridges = false } };
        settings.ApplyNewWorldPreset(preset);
        Assert.True(settings.Highways.Bridges);
    }

    [Theory]
    [InlineData("{\"Seed\":3}", false)]
    [InlineData("{\"Seed\":3,\"Bridges\":false}", false)]
    [InlineData("{\"Seed\":3,\"Bridges\":true}", true)]
    public void Highway_options_keep_the_saved_bridge_value(string json, bool expected)
    {
        Assert.Equal(expected, JsonSerializer.Deserialize<HighwayOptions>(json)!.Bridges);
    }

    [Fact]
    public void Generator_settings_and_presets_without_highway_options_load_with_bridges_off()
    {
        Assert.False(JsonSerializer.Deserialize<GeneratorSettings>("{}")!.Highways.Bridges);
        Assert.False(JsonSerializer.Deserialize<GeneratorPreset>("{}")!.Highways.Bridges);
    }

    [Theory]
    [InlineData("v2.0.0-beta.1", false)]
    [InlineData("v2.0.0-beta.3", true)]
    public void Old_projects_and_presets_keep_the_bridge_setting(string release, bool expected)
    {
        ProjectStore.Load(SamplePath(release + ProjectStore.Extension), out var settings);
        Assert.Equal(expected, settings.Generator!.Highways.Bridges);

        string json = File.ReadAllText(SamplePath(release + "-preset.json"));
        var preset = JsonSerializer.Deserialize<GeneratorPreset>(json)!;
        Assert.Equal(expected, preset.Highways.Bridges);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Project_save_round_trips_the_bridge_setting(bool bridges)
    {
        var world = ProjectStore.Load(SamplePath("v2.8.1" + ProjectStore.Extension), out var settings);
        settings.Generator!.Highways.Bridges = bridges;
        string path = Path.Combine(_dir, "bridges" + ProjectStore.Extension);
        ProjectStore.Save(world, path, settings);

        using var manifest = ReadManifest(path);
        Assert.Equal(bridges, manifest.RootElement.GetProperty("DrawnWorldSettings").GetProperty("Generator")
            .GetProperty("Highways").GetProperty("Bridges").GetBoolean());
        ProjectStore.Load(path, out var loaded);
        Assert.Equal(bridges, loaded.Generator!.Highways.Bridges);
    }

    [Fact]
    public void The_deck_wrecks_option_is_saved_and_read_back_either_way()
    {
        foreach (bool on in new[] { true, false })
        {
            var json = JsonSerializer.Serialize(new HighwayOptions { DeckWrecks = on });
            Assert.Equal(on, JsonSerializer.Deserialize<HighwayOptions>(json)!.DeckWrecks);
        }
        Assert.True(JsonSerializer.Deserialize<HighwayOptions>("{\"Seed\":3,\"Bridges\":true}")!.DeckWrecks);
    }

    [Fact]
    public void Beta3_generator_settings_load_with_their_meaning()
    {
        ProjectStore.Load(SamplePath("v2.0.0-beta.3" + ProjectStore.Extension), out var settings);
        var g = settings.Generator!;
        // tools/save-samples fills each enum with its last member.
        Assert.Equal(LandShapeKind.Peninsula, g.Terrain.Shape.Kind);
        Assert.Equal(MapEdge.West, g.Terrain.Shape.PeninsulaEdge);
        Assert.Equal([EdgeStyle.Water, EdgeStyle.Water], g.Terrain.Edges);
        Assert.Equal([TerrainType.Mountains, TerrainType.Mountains], g.PaintedTerrain);
        Assert.Equal(BiomeLayoutKind.Line, g.Biomes!.Layout);
        Assert.Equal([GeneratorStage.Spawns], g.Done);
        Assert.Equal(HighwayKind.Bridge, g.PlacedRoads[0].Kind);
        Assert.Equal(FeatureKind.Crater, g.PlacedFeatures[0].Kind);
        Assert.Single(g.Sites);
        Assert.Single(g.PlacedWilderness);
        Assert.Single(g.PlacedSpawns);
    }

    // ---- Enum values ----

    /// <summary>
    /// Every enum member a save can hold, with the value or name it is saved as. A file stores some enums as numbers
    /// and some as names (JsonStringEnumConverter), so moving, renaming or removing a member changes what old files
    /// mean. Add new members at the end, and add them here.
    /// </summary>
    private static readonly Dictionary<Type, string> SavedEnums = new()
    {
        [typeof(BiomeLayoutKind)] = "CenterForest=0 CenterWasteland=1 Circle=2 Circle2=3 Line=4 PerIsland=5",
        [typeof(EdgeStyle)] = "None=0 Land=1 Water=2",
        [typeof(FeatureKind)] = "Lake=0 River=1 Canyon=2 Crater=3",
        [typeof(GeneratorStage)] = "Terrain=0 TownSites=1 Features=2 Highways=3 Wilderness=4 Spawns=5",
        [typeof(OutskirtMethod)] = "Flow=0 Buildings=1",
        [typeof(HighwayKind)] = "Highway=0 Ring=1 Country=2 JoinUp=3 Bridge=4",
        [typeof(LandShapeKind)] = "Edges=0 Island=1 Archipelago=2 Peninsula=3 Drawn=4",
        [typeof(MapEdge)] = "North=0 East=1 South=2 West=3",
        [typeof(RoadType)] = "None=0 Gravel=1 Asphalt=2 Water=3",
        [typeof(RwgBiome)] = "Forest=0 BurntForest=1 Desert=2 Snow=3 Wasteland=4",
        [typeof(TunnelStyle)] = "RockWithConcretePortals=0",
        [typeof(TerrainBiomeMode)] = "CurrentLayout=0 OneBiome=1 AllBiomes=2 PerIsland=3 ByHeight=4",
        [typeof(TerrainType)] = "None=0 Plains=1 Hills=2 Mountains=3",
        [typeof(TraderMode)] = "RwgCaps=0 OnePerTown=1",
    };

    [Fact]
    public void Saved_enum_members_keep_their_values()
    {
        var problems = new List<string>();
        foreach (var type in ReachableEnums())
            if (!SavedEnums.ContainsKey(type))
                problems.Add($"{type.Name} is saved but not listed in SavedEnums: add \"{Describe(type)}\".");
        foreach (var (type, savedNames) in SavedEnums)
        {
            var now = Describe(type).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var listed = savedNames.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            foreach (var member in listed)
                if (!now.Contains(member))
                    problems.Add($"{type.Name}: {member} is gone or has another value. Old saves hold it. Now: {Describe(type)}");
            foreach (var member in now.Where(m => !listed.Contains(m)))
                problems.Add($"{type.Name}: {member} is not listed in SavedEnums: add it there.");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    private static string Describe(Type type) =>
        string.Join(' ', Enum.GetValues(type).Cast<object>().Select(v => $"{v}={Convert.ToInt64(v)}"));

    /// <summary>Enum types in any property that project.json or a preset stores.</summary>
    private static HashSet<Type> ReachableEnums()
    {
        var found = new HashSet<Type> { typeof(RoadType) }; // the road layer holds RoadType values
        var seen = new HashSet<Type>();
        void Walk(Type t)
        {
            t = Nullable.GetUnderlyingType(t) ?? t;
            if (t.IsEnum) { found.Add(t); return; }
            if (t.IsPrimitive || t == typeof(string) || !seen.Add(t)) return;
            if (t.IsArray) { Walk(t.GetElementType()!); return; }
            if (t.IsGenericType) foreach (var a in t.GetGenericArguments()) Walk(a);
            if (t.Namespace?.StartsWith("MapEditor") != true) return;
            foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                if (p.SetMethod?.IsPublic == true && p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                    Walk(p.PropertyType);
        }
        Walk(typeof(ProjectStore.ProjectSettings));
        Walk(typeof(GeneratorPreset));
        return found;
    }

    // ---- JSON comparison ----

    private static readonly JsonSerializerOptions Contract = new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    [Theory]
    [InlineData("intact")]
    [InlineData("missing-list")]
    [InlineData("unknown-index")]
    [InlineData("format-eleven")]
    public void Group_snapshot_round_trip_and_invalid_references(string variant)
    {
        var world = TestWorlds.Flat(256);
        var identity = new PlacedPoiGroup(Guid.NewGuid(), "Test", 40, [1, 2, 3]);
        world.Prefabs.AddRange([
            new PrefabInstance { Name = "shop", Position = new(-1, 40, 0), Group = identity },
            new PrefabInstance { Name = "car", Position = new(1, 44, 0), Group = identity },
            new PrefabInstance { Name = "loose", Position = new(4, 41, 3) },
        ]);
        using var snapshot = WorldSnapshot.Take(world);
        var edits = new EditRunner(new UndoStack());
        Assert.True(edits.Run(world, "Ungroup", session => PlacedGroupSites.Ungroup(world, PrefabLibrary.Empty, identity, session, null, null)));
        string path = Path.Combine(_dir, "group.7dmap");
        ProjectStore.Save(snapshot, path);
        if (variant != "intact")
        {
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var entry = zip.GetEntry("project.json")!;
            System.Text.Json.Nodes.JsonObject manifest;
            using (var input = entry.Open())
                manifest = System.Text.Json.Nodes.JsonNode.Parse(input)!.AsObject();
            if (variant == "missing-list") manifest.Remove("Groups");
            if (variant == "unknown-index") manifest["Prefabs"]![0]!["Group"] = 999;
            if (variant == "format-eleven") manifest["Format"] = 11;
            entry.Delete();
            using var output = zip.CreateEntry("project.json").Open();
            JsonSerializer.Serialize(output, manifest);
        }
        var saved = ProjectStore.Load(path, out _);
        Assert.Null(saved.Prefabs[2].Group);
        if (variant == "intact")
        {
            var group = Assert.IsType<PlacedPoiGroup>(saved.Prefabs[0].Group);
            Assert.Equal(identity.Id, group.Id);
            Assert.Equal(identity.Name, group.Name);
            Assert.Equal(identity.Ground, group.Ground);
            Assert.Equal(identity.GroundRecord, group.GroundRecord);
            Assert.Same(group, saved.Prefabs[1].Group);
            Assert.Contains("POI groups", ProjectStore.FolderSaveContent(new(), world: saved).Keys);
        }
        else
        {
            Assert.Null(saved.Prefabs[0].Group);
            if (variant == "unknown-index") Assert.NotNull(saved.Prefabs[1].Group);
            else Assert.Null(saved.Prefabs[1].Group);
        }
    }

    private static JsonDocument ReadManifest(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        using var s = zip.GetEntry("project.json")!.Open();
        return JsonDocument.Parse(s);
    }

    /// <summary>
    /// Checks that everything the old file held is in the new one with the same value. Below a known type, a property
    /// with no setter is skipped: it is worked out from the others and never read back. Above it (project.json's own
    /// records) every value counts.
    /// </summary>
    private static void Compare(JsonElement old, JsonElement now, string path, Type? type, string[] migrated, List<string> problems)
    {
        if (migrated.Contains(path)) return;
        if (path is "$.Settings" or "$.DrawnWorldSettings") type = typeof(ProjectStore.ProjectSettings);
        type = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
        var info = type is null ? null : Contract.GetTypeInfo(type);

        if (old.ValueKind != now.ValueKind)
        {
            problems.Add($"{path}: was {old.GetRawText()}, now {Short(now)}");
            return;
        }
        switch (old.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in old.EnumerateObject())
                {
                    // The one saved value that a migration removes. Other migrated values must still be saved.
                    if ($"{path}.{prop.Name}" == DrawnCameraPath && migrated.Contains(DrawnCameraPath)) continue;
                    // Old town plans can contain this retired flag. Loading skips it and saving drops it.
                    if (type == typeof(TownSite) && prop.Name == "Pinned") continue;
                    Type? child = null;
                    if (info?.Kind == JsonTypeInfoKind.Object)
                    {
                        var p = info.Properties.FirstOrDefault(p => p.Name == prop.Name);
                        if (p is null) { problems.Add($"{path}.{prop.Name}: the program no longer has this setting"); continue; }
                        if (p.Set is null) continue;
                        child = p.PropertyType;
                    }
                    else if (info?.Kind == JsonTypeInfoKind.Dictionary)
                        child = info.ElementType;
                    if (!now.TryGetProperty(prop.Name, out var value))
                        problems.Add($"{path}.{prop.Name}: missing after saving again");
                    else
                        Compare(prop.Value, value, $"{path}.{prop.Name}", child, migrated, problems);
                }
                break;
            case JsonValueKind.Array:
                int count = now.GetArrayLength();
                if (old.GetArrayLength() != count)
                {
                    problems.Add($"{path}: had {old.GetArrayLength()} items, now {count}");
                    break;
                }
                var element = info?.Kind == JsonTypeInfoKind.Enumerable ? info.ElementType : null;
                for (int i = 0; i < count; i++)
                    Compare(old[i], now[i], $"{path}[{i}]", element, migrated, problems);
                break;
            default:
                if (old.GetRawText() != now.GetRawText())
                    problems.Add($"{path}: was {old.GetRawText()}, now {Short(now)}");
                break;
        }
    }

    private static string Short(JsonElement e)
    {
        string text = e.GetRawText();
        return text.Length <= 80 ? text : text[..80] + "…";
    }
}
