using System.IO.Compression;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using MapEditor.Core.Edit;
using MapEditor.Core.GameLink;
using MapEditor.Core.Generate;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.IO;

/// <summary>
/// The editor's own project file (.7dmap): a zip holding project.json (name, size, prefabs, spawns, map_info and
/// settings), an optional history, and each layer as raw little-endian samples. Unlike a game world folder it keeps everything the
/// editor knows, including the export folder, and it saves faster because nothing is PNG-encoded.
/// </summary>
public static class ProjectStore
{
    public const string Extension = ".7dmap";
    /// <summary>
    /// 2 (v1.2.1): prefabs carry <see cref="PrefabInstance.GroundLevel"/>. Format 1 kept <c>y_is_groundlevel</c> as a
    /// plain attribute with Y unconverted, so it is read back as an unconverted ground-level prefab.
    /// 3 (v2.1.0): <see cref="ProjectSettings.Bridges"/>, the Bridge tool's list. Older projects have none, and load with it empty.
    /// 4 (v2.1.0): <see cref="Generate.SpawnOptions.NearStarterTrader"/>, on for new projects. Older projects load with it off, so
    /// their spawns stage keeps working as before.
    /// 5 (v2.3.0): <see cref="Ops.LandShapeKind.Drawn"/> and its drawing. Older projects have no drawing.
    /// 6 (v2.4.0): <see cref="ProjectSettings.Pins"/>, the playtest notes from Game Link. Older projects have none.
    /// 7 (v2.4.0): Ground records store values before and after edits (#306). Older records are still supported.
    /// 8 (v2.6.0): outline and brush strokes, traced masks, and drawing order in <see cref="Ops.LandDrawing"/> (#111).
    /// A stroke without a radius is an outline. A guide picture has placement in the settings and bytes in land/guide.png
    /// or land/guide.jpg. Older projects have no strokes or guide picture.
    /// 9 (v2.7.0): the drawing open in Land mode, <see cref="ProjectSettings.LandDraft"/> (#506). Older projects have none.
    /// 10: the Terrain card's biome choice and single-biome colour (#539).
    /// 11: the last terrain runs' mountain biome mask (#702). Older projects load without a mask.
    /// 12: placed POI groups with water in their ground records, edit order for groups and overlapping stage records,
    /// and an optional group index on each prefab (#800).
    /// 13: <see cref="ProjectSettings.CameraPaths"/>, several named camera paths (#680). Older projects have one path without
    /// a name, or none. It becomes "Path 1".
    /// 14: <see cref="GeneratorSettings.KeepAreas"/>, the areas no Generate stage changes, and the parts of roads and wilderness
    /// POIs that were cut at their edge (#1006). Older projects have none.
    /// 15: <see cref="ProjectSettings.Tunnels"/>, the tunnels in the world (#1005). Older projects have none.
    /// </summary>
    /// <remarks>
    /// Users keep projects from every release, and each release must open them all. project.json holds the records
    /// below and the whole <see cref="ProjectSettings"/> graph, including every Generate setting.
    /// <list type="bullet">
    /// <item>Safe with no format change: add a property whose default suits older files, or add an enum member at the
    /// end. For example, projects saved before the Highways plan was added load with no road plan.</item>
    /// <item>Needs a migration: rename, retype or remove a saved property, or move, rename or remove an enum member
    /// (some enums are saved as numbers, some as names). Increase this number, convert the older format in
    /// <see cref="MigrateManifest"/> (the world, as format 1's ground level is) or <see cref="MigrateSettings"/>
    /// (the settings), and note it above.</item>
    /// </list>
    /// SaveCompatibilityTests load a project saved by each release (tests/.../SaveSamples) and fail when a value is
    /// lost or changes meaning. For each release, add a sample with tools/save-samples/make-sample.ps1.
    /// </remarks>
    public const int FormatVersion = 15;

    private const string ManifestEntry = "project.json";
    private const string HistoryFile = "history.jsonl";
    private const string HeightEntry = "layers/height.u16";
    private const string BiomesEntry = "layers/biomes.u8";
    private const string RoadsEntry = "layers/roads.u8";
    private const string WaterEntry = "layers/water.u8";
    private const string RadiationEntry = "layers/radiation.u8";
    private const string PassthroughDir = "passthrough/";
    private const string ExtraDir = "extra/";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions HistoryJson = new() { IgnoreReadOnlyProperties = true };

    internal static Dictionary<string, string> FolderSaveContent(ProjectSettings settings,
        IReadOnlyDictionary<Guid, GameLinkPin>? queuedPins = null, World? world = null) => new()
    {
        ["camera path"] = ContentHash(settings.CameraPaths.Paths),
        ["Generate settings and plans"] = ContentHash(settings.Generator),
        ["pins"] = FolderSavePinContent(settings.Pins, queuedPins),
        ["POI groups"] = FolderSaveGroups(world),
        ["bridges"] = ContentHash(settings.Bridges),
        ["tunnels"] = ContentHash(settings.Tunnels),
        // The project writes the guide image separately from its settings.
        ["land guide"] = ContentHash(settings.LandGuide) + Convert.ToHexString(SHA256.HashData(settings.LandGuide?.Image ?? [])),
        ["land draft"] = ContentHash(settings.LandDraft),
    };

    private static string FolderSaveGroups(World? world) =>
        ContentHash(world?.Prefabs.Where(p => p.Group is not null).GroupBy(p => p.Group!)
            .Select(g => new { Group = g.Key, Members = g.Select(p => new { p.Name, p.Position, p.Rotation }) }).ToArray() ?? []);

    private static string FolderSavePinContent(List<GameLinkPin> pins, IReadOnlyDictionary<Guid, GameLinkPin>? queuedPins)
    {
        // The game can resend its originals. An editor change or deletion still needs a project.
        var changed = pins.Where(pin => queuedPins is null || !queuedPins.TryGetValue(pin.Id, out var original) ||
            (!ReferenceEquals(pin, original) && GameLinkPinFile.WriteLine(pin) != GameLinkPinFile.WriteLine(original)));
        var deleted = queuedPins?.Keys.Except(pins.Select(pin => pin.Id)).Order() ?? Enumerable.Empty<Guid>();
        return ContentHash(new { Changed = changed, Deleted = deleted });
    }

    private static string ContentHash<T>(T value)
    {
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(stream, value, Json);
        stream.FlushFinalBlock();
        return Convert.ToHexString(hash.Hash!);
    }

    /// <summary>Largest world a project may hold, in metres: the game's own limit.</summary>
    public const int MaxWorldSize = 16384;

    /// <summary>Most bytes one extra file, and all of them together, may hold when a project is loaded.</summary>
    public const long MaxExtraFileBytes = 256L << 20, MaxExtraBytes = 1L << 30;

    /// <summary>Largest project.json read, in bytes. Save refuses a larger one, so every saved project opens again.</summary>
    private const long MaxManifestBytes = 256L << 20;
    private const long MaxHistoryBytes = 64L << 20;

    /// <summary>Editor state stored beside the world.</summary>
    public sealed class ProjectSettings
    {
        public string? GameFolder { get; set; }
        public string? GameVersion { get; set; }
        public CameraPathList CameraPaths { get; set; } = new();

        /// <summary>The one path of a project before format 13. Load moves it to <see cref="CameraPaths"/>.</summary>
        [JsonInclude, JsonPropertyName("CameraPath"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal CameraPathSettings? OldCameraPath { get; set; }

        public List<StoredPrefabInfo> PrefabFacts { get; set; } = [];

        /// <summary>The game world folder this project was opened from or last exported to.</summary>
        public string? ExportFolder { get; set; }

        /// <summary>Whether the saved world has edits since export. Null if the export state is unknown.</summary>
        public bool? ExportHasChanges { get; set; }

        /// <summary>The Generate panel's seeds, settings, painted tiles and progress for this world.</summary>
        public Generate.GeneratorSettings? Generator { get; set; }

        /// <summary>
        /// The bridges the user built with the Bridge tool, each with the ground it replaced. The Highways stage keeps its
        /// own in <see cref="Generate.GeneratorSettings.PlacedRoads"/>. Filled in place, never replaced, so undo can restore it.
        /// </summary>
        public List<Ops.PlacedBridge> Bridges { get; set; } = [];

        /// <summary>
        /// The tunnels in the world, each with the ground and road paint it changed. Their prefab files are made from these
        /// records. Filled in place, never replaced, so undo can restore it.
        /// </summary>
        public List<Ops.PlacedTunnel> Tunnels { get; set; } = [];

        /// <summary>Playtest notes collected from Game Link, in collection order.</summary>
        public List<GameLinkPin> Pins { get; set; } = [];

        /// <summary>The picture used as a guide in Land mode.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LandGuide? LandGuide { get; set; }

        /// <summary>Collected batches that can be acknowledged after this project is saved.</summary>
        public Dictionary<string, Guid> PendingPinAcks { get; set; } = [];

        /// <summary>Project events in recording order. Stored separately so a damaged history leaves the map readable.</summary>
        [JsonIgnore]
        public List<HistoryEntry> History { get; set; } = [];

        /// <summary>The drawing open in Land mode, separate from the drawing used to build the terrain.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public LandDrawing? LandDraft { get; set; }

        /// <summary>Clears the export link and returns true if the Save As file has a different project name.</summary>
        public bool ForgetExportForSaveAs(string currentName, string path)
        {
            if (string.Equals(currentName, Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase))
                return false;

            ExportFolder = null;
            ExportHasChanges = null;
            return true;
        }

        /// <summary>
        /// A deep copy of everything saved, for a save or autosave that runs while editing carries on. Every saved field
        /// must be copied here, or saving drops it.
        /// </summary>
        public ProjectSettings Clone() => new()
        {
            GameFolder = GameFolder,
            GameVersion = GameVersion,
            CameraPaths = CameraPaths.Clone(),
            OldCameraPath = OldCameraPath?.Clone(),
            PrefabFacts = [.. PrefabFacts.Select(info => info with { Zoning = [.. info.Zoning] })],
            ExportFolder = ExportFolder,
            ExportHasChanges = ExportHasChanges,
            Generator = Generator?.Clone(),
            Bridges = [.. Bridges.Select(b => b.Clone())],
            Tunnels = [.. Tunnels.Select(t => t.Clone())],
            Pins = [.. Pins],
            LandGuide = LandGuide?.Clone(),
            PendingPinAcks = new(PendingPinAcks),
            History = [.. History],
            LandDraft = LandDraft?.Clone(),
        };
    }

    private sealed record Size2(int Width, int Height);

    private sealed record PrefabDto(string Name, string Type, int X, int Y, int Z, int Rotation, List<string[]>? Extra,
        bool GroundLevel = false, int? GroundLevelOffset = null, int? Group = null);

    private sealed record SpawnDto(float X, float Y, float Z, float RotationY);

    private sealed record PassthroughDto(string File, int Width, int Height);

    private sealed class Manifest
    {
        public int Format { get; set; }
        public string Name { get; set; } = "";
        public int Size { get; set; }
        public string MapInfo { get; set; } = "<MapInfo />";
        public List<uint>? BiomePalette { get; set; }
        public Size2? Biomes { get; set; }
        public bool Roads { get; set; }
        public bool Water { get; set; }
        public Size2? Radiation { get; set; }
        public List<PlacedPoiGroup?>? Groups { get; set; }
        public List<PrefabDto> Prefabs { get; set; } = [];
        public List<SpawnDto> Spawns { get; set; } = [];
        public List<PassthroughDto> Passthrough { get; set; } = [];
        public List<string> ExtraFiles { get; set; } = [];
        public ProjectSettings? Settings { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ProjectSettings? DrawnWorldSettings { get; set; }
    }

    /// <summary>
    /// Writes the project. The file is written beside the target first and then moved over it, so a failed
    /// save never leaves a half-written project behind.
    /// </summary>
    public static void Save(World world, string path, ProjectSettings? settings = null) => Save(world, path, settings, null);

    /// <summary>Writes a snapshot as it was when taken, while editing carries on (autosave).</summary>
    public static void Save(WorldSnapshot snapshot, string path, ProjectSettings? settings = null) =>
        Save(snapshot.World, path, settings, snapshot);

    internal static void Save(World world, string path, ProjectSettings? settings, WorldSnapshot? snapshot,
        long maxHistoryBytes = MaxHistoryBytes, long maxManifestBytes = MaxManifestBytes)
    {
        // Load refuses these, so a project saved with one could never be opened again (#22). WorldWriter checks the same.
        foreach (var name in world.ExtraFiles.Keys)
            if (!WorldFiles.IsSafeExtraName(name))
                throw new InvalidOperationException($"The world has an extra file named '{name}', which can't be kept in a project.");
        // Format 4 reads Settings before checking Format. Keep the new named enum out of that field so those
        // editors report the newer format, instead of failing to read the enum before they get to that check.
        bool hasDrawnShape = settings?.Generator is { } gen &&
            (gen.Terrain.Shape.Kind == Ops.LandShapeKind.Drawn || gen.Biomes?.PlannedFor.Kind == Ops.LandShapeKind.Drawn
                || gen.GeneratedLand?.Kind == Ops.LandShapeKind.Drawn);
        var groups = world.Prefabs.Select(p => p.Group).OfType<PlacedPoiGroup>().Distinct().ToArray();
        var groupIndices = groups.Select((g, i) => (g, i)).ToDictionary(t => t.g, t => t.i);
        var manifest = new Manifest
        {
            Format = FormatVersion,
            Name = world.Name,
            Size = world.Size,
            MapInfo = world.MapInfo.ToString(SaveOptions.DisableFormatting),
            BiomePalette = world.Biomes?.Palette,
            Biomes = world.Biomes is { } b ? new Size2(b.Indices.Width, b.Indices.Height) : null,
            Roads = world.Roads is not null,
            Water = world.Water is not null,
            Radiation = world.Radiation is { } r ? new Size2(r.Width, r.Height) : null,
            Groups = groups.Length == 0 ? null : [.. groups],
            Prefabs = world.Prefabs.Select(p => new PrefabDto(p.Name, p.Type, p.Position.X, p.Position.Y, p.Position.Z, p.Rotation,
                p.ExtraAttributes.Count == 0 ? null : p.ExtraAttributes.Select(a => new[] { a.Key, a.Value }).ToList(),
                p.GroundLevel, p.GroundLevelOffset, p.Group is { } group ? groupIndices[group] : null)).ToList(),
            Spawns = world.Spawns.Select(s => new SpawnDto(s.X, s.Y, s.Z, s.RotationY)).ToList(),
            ExtraFiles = world.ExtraFiles.Keys.ToList(),
            Settings = hasDrawnShape ? null : settings ?? new ProjectSettings(),
            DrawnWorldSettings = hasDrawnShape ? settings : null,
        };

        // A passthrough image is only used while its layer still matches it (see WorldWriter), so an edited layer's
        // original is dropped rather than carried along.
        var passthrough = world.PassthroughImages.Where(kv => Passthrough.Applies(world, kv.Key, snapshot)).ToList();
        manifest.Passthrough = passthrough.Select(kv => new PassthroughDto(kv.Key, kv.Value.Width, kv.Value.Height)).ToList();

        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        string temp = full + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                using (var entry = zip.CreateEntry(ManifestEntry, CompressionLevel.Optimal).Open())
                    JsonSerializer.Serialize(entry, manifest, Json);
                if (settings?.History is { Count: > 0 } history)
                    WriteHistory(zip, history, maxHistoryBytes);
                WriteGrid(zip, HeightEntry, world.Height, snapshot);
                if (world.Biomes is { } biomes) WriteGrid(zip, BiomesEntry, biomes.Indices, snapshot);
                if (world.Roads is { } roads) WriteGrid(zip, RoadsEntry, roads, snapshot);
                if (world.Water is { } water) WriteGrid(zip, WaterEntry, water, snapshot);
                if (world.Radiation is { } radiation) WriteGrid(zip, RadiationEntry, radiation, snapshot);
                foreach (var (file, image) in passthrough) WriteBytes(zip, PassthroughDir + file, image.Pixels);
                foreach (var (file, bytes) in world.ExtraFiles) WriteBytes(zip, ExtraDir + file, bytes);
                if (settings?.LandGuide is { Image.Length: > 0 } guide && GuideEntry(guide.Format) is { } name)
                    WriteBytes(zip, name, guide.Image);
            }
            // Load refuses a larger project.json, so keep the old file rather than replace it with one that can't open (#315).
            using (var written = ZipFile.OpenRead(temp))
                if (written.GetEntry(ManifestEntry)!.Length > maxManifestBytes)
                    throw new IOException(
                        $"The project is too large to save (project.json would be over {maxManifestBytes >> 20} MiB).");
            File.Move(temp, full, overwrite: true);
        }
        catch
        {
            // Don't leave a half-written project beside the real one.
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    public static World Load(string path) => Load(path, out _);

    public static World Load(string path, out ProjectSettings settings) => Load(path, out settings, out _);

    internal static int? ReadSize(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry(ManifestEntry);
        if (entry is null || entry.Length > MaxManifestBytes) return null;

        // Size is near the start of manifests we write. Reading a bounded prefix avoids loading the world or its history.
        using var stream = entry.Open();
        var prefix = new byte[(int)Math.Min(entry.Length, 64 * 1024)];
        stream.ReadExactly(prefix);
        // Load reads a hand-edited manifest with a UTF-8 BOM, so skip it here too.
        var json = prefix.AsSpan();
        if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) json = json[3..];
        var reader = new Utf8JsonReader(json, isFinalBlock: prefix.Length == entry.Length, state: default);
        while (reader.Read())
        {
            if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("Size"u8))
                return reader.Read() && reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int size)
                    && size is > 0 and <= MaxWorldSize ? size : null;
        }
        return null;
    }

    /// <summary>Loads a project and returns a warning to show before saving if any listed world files are missing.</summary>
    public static World Load(string path, out ProjectSettings settings, out string? missingWorldFilesWarning)
    {
        using var zip = ZipFile.OpenRead(path);
        var manifest = ReadManifest(zip);
        MigrateManifest(manifest);

        var world = new World
        {
            // A hand-edited project.json can drop these (#22).
            Name = string.IsNullOrWhiteSpace(manifest.Name) ? Path.GetFileNameWithoutExtension(path) : manifest.Name,
            Size = manifest.Size,
            Height = ReadGrid<ushort>(zip, HeightEntry, manifest.Size, manifest.Size, "height"),
            MapInfo = XDocument.Parse(manifest.MapInfo ?? throw new InvalidDataException("project.json has no MapInfo.")),
        };
        ReadLayers(zip, manifest, world);
        ReadPrefabs(manifest, world);
        foreach (var s in (manifest.Spawns ?? []).Where(s => s is not null))
            world.Spawns.Add(new SpawnPoint { X = s.X, Y = s.Y, Z = s.Z, RotationY = s.RotationY });
        foreach (var p in (manifest.Passthrough ?? []).Where(p => p is not null))
            world.PassthroughImages[p.File] = ReadOriginalImage(zip, p);
        var missingWorldFiles = ReadExtraFiles(zip, manifest, world);
        settings = ReadSettings(zip, manifest, world);
        missingWorldFilesWarning = FormatMissingWorldFilesWarning(missingWorldFiles);
        return world;
    }

    /// <summary>Reads project.json, and refuses one that is damaged, unsafe or from a newer version of the editor.</summary>
    private static Manifest ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry(ManifestEntry) ?? throw new InvalidDataException("The file is not a map editor project (no project.json).");
        if (entry.Length > MaxManifestBytes) throw new InvalidDataException("project.json is too large.");
        Manifest manifest;
        using (var s = entry.Open())
            manifest = JsonSerializer.Deserialize<Manifest>(s, Json) ?? throw new InvalidDataException("project.json is empty.");
        if (manifest.Format > FormatVersion)
            throw new InvalidDataException($"The project was saved by a newer version of the editor (format {manifest.Format}).");
        CheckManifest(manifest);
        return manifest;
    }

    /// <summary>
    /// Brings the world's part of an older project.json up to the current format, before the world is built from it.
    /// One step for each format that needs one, oldest first. <see cref="MigrateSettings"/> does the settings.
    /// </summary>
    private static void MigrateManifest(Manifest manifest)
    {
        // Format 2 added PrefabInstance.GroundLevel; format 1 kept it as an attribute, with Y unconverted.
        if (manifest.Format < 2 && manifest.Prefabs is { } prefabs)
            for (int i = 0; i < prefabs.Count; i++)
                if (prefabs[i] is { Extra: { } extra } p && extra.RemoveAll(IsGroundLevel) > 0)
                    prefabs[i] = p with { GroundLevel = true, GroundLevelOffset = p.GroundLevel ? p.GroundLevelOffset : null };
        // Format 12 added placed POI groups.
        if (manifest.Format < 12) manifest.Groups = null;

        static bool IsGroundLevel(string[] pair) =>
            pair is [GroundLevel.Attribute, not null] && bool.TryParse(pair[1], out bool ground) && ground;
    }

    private static void ReadLayers(ZipArchive zip, Manifest manifest, World world)
    {
        int size = manifest.Size;
        if (manifest.Biomes is { } bs)
        {
            var biomes = ReadGrid<byte>(zip, BiomesEntry, bs.Width, bs.Height, "biome");
            var palette = manifest.BiomePalette ?? [];
            foreach (byte index in biomes.Data)
                if (index >= palette.Count) throw new InvalidDataException("The biome layer uses a colour its palette doesn't have.");
            world.Biomes = new IndexedLayer(biomes, palette);
        }
        if (manifest.Roads) world.Roads = ReadGrid<byte>(zip, RoadsEntry, size, size, "roads");
        if (manifest.Water) world.Water = ReadGrid<byte>(zip, WaterEntry, size, size, "water");
        if (manifest.Radiation is { } rs) world.Radiation = ReadGrid<byte>(zip, RadiationEntry, rs.Width, rs.Height, "radiation");
        KeepUnfittingLayers(world);
    }

    /// <summary>Adds the prefabs, each with its placed POI group.</summary>
    private static void ReadPrefabs(Manifest manifest, World world)
    {
        var groups = manifest.Groups ?? [];
        for (int i = 0; i < groups.Count; i++)
        {
            // A stage group without its key can't belong to the stage, so it is the user's.
            if (groups[i] is { Stage: { } stage } group && string.IsNullOrWhiteSpace(stage.Key)) groups[i] = group with { Stage = null };
            if (groups[i] is { EmptiedAreas: { } emptied } changed)
            {
                GridRect[] areas = [.. emptied.Select(area => area.Clamp(world.Size, world.Size)).Where(area => !area.IsEmpty)];
                groups[i] = changed with { EmptiedAreas = areas.Length == 0 ? null : areas };
            }
        }
        foreach (var p in manifest.Prefabs ?? [])
        {
            if (p is null) continue;
            if (string.IsNullOrEmpty(p.Name)) throw new InvalidDataException("A prefab in project.json has no name.");
            var prefab = new PrefabInstance
            {
                Name = p.Name, Type = p.Type ?? "model", Position = new Int3(p.X, p.Y, p.Z), Rotation = p.Rotation,
                Group = p.Group is int index && (uint)index < groups.Count ? groups[index] : null,
                GroundLevel = p.GroundLevel, GroundLevelOffset = p.GroundLevel ? p.GroundLevelOffset : null,
            };
            foreach (var pair in p.Extra ?? [])
                if (pair is [not null, not null]) prefab.ExtraAttributes.Add(new(pair[0], pair[1]));
            world.Prefabs.Add(prefab);
        }
    }

    /// <summary>Reads the world files the editor only carries along. Returns the listed files the project doesn't have.</summary>
    private static List<string> ReadExtraFiles(ZipArchive zip, Manifest manifest, World world)
    {
        long extraBytes = 0;
        var missing = new List<string>();
        foreach (var file in manifest.ExtraFiles ?? [])
        {
            if (ReadBytes(zip, ExtraDir + file, MaxExtraFileBytes) is not { } bytes)
            {
                missing.Add(file);
                world.Warnings.Add($"The project lists the world file {file}, but the file is missing. The project may be damaged.");
                continue;
            }
            if ((extraBytes += bytes.Length) > MaxExtraBytes) throw new InvalidDataException("The project's extra files are too large.");
            world.ExtraFiles[file] = bytes;
        }
        return missing;
    }

    /// <summary>Reads the settings with the guide picture and history, and makes them fit the loaded world.</summary>
    private static ProjectSettings ReadSettings(ZipArchive zip, Manifest manifest, World world)
    {
        var settings = manifest.DrawnWorldSettings ?? manifest.Settings ?? new ProjectSettings();
        if (settings.LandGuide is not null && (settings.LandGuide = ReadGuide(zip, settings.LandGuide)) is null)
            world.Warnings.Add("The guide picture for Land mode could not be read, so it was removed.");
        settings.History = ReadHistory(zip, world);
        // The migrations read the generator's settings, so the missing parts are filled in first.
        FillMissing(settings, world.Size);
        MigrateSettings(settings, manifest.Format);
        FitToWorld(settings, world);
        return settings;
    }

    /// <summary>
    /// Brings an older project's settings up to the current format. One step for each format that needs one, oldest
    /// first. <see cref="MigrateManifest"/> does the world's part of project.json.
    /// </summary>
    private static void MigrateSettings(ProjectSettings settings, int format)
    {
        var generator = settings.Generator;
        // Format 3 added the bridge list; a project from before it has none.
        if (format < 3) settings.Bridges.Clear();
        // Format 4 added the starter-trader spawns option, on by default; older projects keep the old way.
        if (format < 4 && generator is not null) generator.Spawns.NearStarterTrader = false;
        // Format 6 added the playtest pins and their receipts.
        if (format < 6)
        {
            settings.Pins.Clear();
            settings.PendingPinAcks.Clear();
        }
        // Format 9 added the drawing open in Land mode.
        if (format < 9) settings.LandDraft = null;
        // Format 10 added the Terrain card's biome choice; an older project gets the one its controls showed.
        if (format < 10 && generator is not null)
        {
            bool severalIslands = generator.Terrain.Shape.Kind == LandShapeKind.Archipelago;
            generator.BiomeMode = generator.BiomeBands.ByHeight ? TerrainBiomeMode.ByHeight
                : !generator.BiomesOutOfDate ? TerrainBiomeMode.CurrentLayout
                : severalIslands && generator.Biomes!.Layout == BiomeLayoutKind.PerIsland ? TerrainBiomeMode.PerIsland
                : TerrainBiomeMode.AllBiomes;
            if (generator.BiomeMode == TerrainBiomeMode.AllBiomes && generator.Biomes is { Layout: BiomeLayoutKind.PerIsland } biomes)
                biomes.Layout = BiomeLayoutKind.CenterForest;
        }
        // Format 11 added the terrain runs' mountain biome mask.
        if (format < 11 && generator is not null) generator.BiomeMask = null;
        // Format 13 added the list of camera paths; an older project has one path, or none.
        if (format < 13)
        {
            var first = settings.OldCameraPath ?? new();
            first.Name = "Path 1";
            settings.CameraPaths = new() { Paths = [first] };
        }
        // Format 14 added the Keep areas.
        if (format < 14 && generator is not null) generator.KeepAreas = [];
        // Format 15 added the list of tunnels.
        if (format < 15) settings.Tunnels.Clear();
    }

    /// <summary>
    /// The checks for projects of every format, once the settings are in the current one: drops or corrects what
    /// doesn't fit the world or the other settings.
    /// </summary>
    private static void FitToWorld(ProjectSettings settings, World world)
    {
        settings.OldCameraPath = null;
        settings.CameraPaths.Normalize(world.Size);
        if (settings.Generator?.Terrain.Shape.Kind != LandShapeKind.Drawn) settings.LandDraft = null;
        FitDrawing(settings.LandDraft, world.Size);
        if (settings.Generator is not { } generator) return;
        generator.BiomeBands.ByHeight = generator.BiomeMode == TerrainBiomeMode.ByHeight;
        generator.KeepAreas = KeepArea.Normalize(generator.KeepAreas, world.Size, KeepArea.CellOf(world));
        if (generator.BiomeMask is { } mask &&
            (world.Biomes is not { } layer ||
             mask.Width != layer.Indices.Width || mask.Height != layer.Indices.Height ||
             mask.Entries.Any(entry => entry.Value.Old >= layer.Palette.Count || entry.Value.Set >= layer.Palette.Count)))
            generator.BiomeMask = null;
    }

    private static string? GuideEntry(string format) => format switch
    {
        "png" => "land/guide.png",
        "jpg" => "land/guide.jpg",
        _ => null,
    };

    private static LandGuide? ReadGuide(ZipArchive zip, LandGuide? guide)
    {
        if (guide is null || GuideEntry(guide.Format) is not { } name) return null;
        try
        {
            if (ReadBytes(zip, name, LandGuide.MaxImageBytes) is not { } bytes) return null;
            var image = LandGuide.FromBytes(bytes);
            if (image.Format != guide.Format) return null;
            guide.Image = image.Image;
            guide.PixelWidth = image.PixelWidth;
            guide.PixelHeight = image.PixelHeight;
            return guide;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            return null;
        }
    }

    private static string? FormatMissingWorldFilesWarning(List<string> files)
    {
        if (files.Count == 0) return null;

        string warning = "The project may be damaged. These world files are missing:\n\n"
            + string.Join("\n", files)
            + "\n\nSaving the project will not bring these files back.";
        if (files.Contains(WorldFiles.Level, StringComparer.OrdinalIgnoreCase))
            warning += $"\n\nWhen you export the world, the editor makes a new {WorldFiles.Level} with a new world GUID. "
                + "Games already started on this world will not match the exported world.";
        return warning;
    }

    /// <summary>Writes as much of the most recent history as the reader can load, in recording order.</summary>
    private static void WriteHistory(ZipArchive zip, List<HistoryEntry> history, long maxBytes)
    {
        var rows = new Stack<byte[]>();
        for (int i = history.Count - 1; i >= 0; i--)
        {
            byte[] row = JsonSerializer.SerializeToUtf8Bytes(history[i], HistoryJson);
            maxBytes -= row.Length + 1L;
            if (maxBytes < 0) break;
            rows.Push(row);
        }

        if (rows.Count == 0) return;
        using var stream = zip.CreateEntry(HistoryFile, CompressionLevel.Fastest).Open();
        foreach (byte[] row in rows)
        {
            stream.Write(row);
            stream.Write("\n"u8);
        }
    }

    /// <summary>Each line is independent, so a bad record does not hide the other entries.</summary>
    private static List<HistoryEntry> ReadHistory(ZipArchive zip, World world)
    {
        if (zip.GetEntry(HistoryFile) is not { } entry) return [];
        if (entry.Length > MaxHistoryBytes)
        {
            world.Warnings.Add("The project history is too large to read.");
            return [];
        }

        var history = new List<HistoryEntry>();
        bool skipped = false;
        try
        {
            // Bound the data we read even if a damaged zip gives the wrong uncompressed size.
            using var reader = new StreamReader(new MemoryStream(ReadBytes(zip, HistoryFile, MaxHistoryBytes)!));
            while (reader.ReadLine() is { } line)
            {
                try
                {
                    if (JsonSerializer.Deserialize<HistoryEntry>(line, HistoryJson) is { } row && row.Time != default
                        && !string.IsNullOrWhiteSpace(row.Kind) && !string.IsNullOrWhiteSpace(row.Text))
                    {
                        history.Add(row with { Time = row.Time.ToUniversalTime() });
                        continue;
                    }
                }
                catch (JsonException) { }
                skipped = true;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
        {
            skipped = true;
        }
        if (skipped) world.Warnings.Add("Some entries in the project history could not be read.");
        return history;
    }

    /// <summary>
    /// project.json is plain text that people and tools can edit, so a section may be missing or null ("Towns": null).
    /// Each missing part gets its defaults, and null entries are dropped from the lists, so the editor opens the
    /// project instead of failing on it later (#22).
    /// </summary>
    private static void FillMissing(ProjectSettings settings, int size)
    {
        settings.Bridges ??= [];
        settings.Tunnels = PlacedTunnel.Normalize(settings.Tunnels!, size);
        settings.CameraPaths ??= new();
        settings.Pins ??= [];
        settings.PendingPinAcks ??= [];
        settings.PrefabFacts ??= [];
        settings.PrefabFacts.RemoveAll(info => info is null || string.IsNullOrWhiteSpace(info.Name) || info.Zoning is null);
        if (settings.LandGuide is { } guide)
        {
            if (guide.Image.Length == 0) settings.LandGuide = null;
            else
            {
                guide.Opacity = Math.Clamp(guide.Opacity, 0, 100);
                // A picture that is missing a size, or that is far off the map, gets fitted to the map again.
                double limit = 8.0 * size;
                if (!(guide.Width > 0 && guide.Height > 0 && guide.Width <= limit && guide.Height <= limit
                    && Math.Abs(guide.X0) <= limit && Math.Abs(guide.Z0) <= limit))
                    guide.FitToMap(size);
            }
        }
        settings.Bridges.RemoveAll(b => b is null);
        settings.Pins.RemoveAll(pin => pin is null || !GameLinkPinFile.IsValid(pin));
        foreach (var (key, id) in settings.PendingPinAcks.ToArray())
            if (id == Guid.Empty || !GameLinkPinFile.IsWorldKey(key))
                settings.PendingPinAcks.Remove(key);
        if (settings.Generator is not { } g) return;
        g.Terrain ??= new();
        g.Terrain.BiomeWeights ??= [];
        g.Terrain.Edges ??= [Ops.EdgeStyle.Land, Ops.EdgeStyle.Land, Ops.EdgeStyle.Land, Ops.EdgeStyle.Land];
        g.Terrain.Shape ??= new();
        g.BiomeBands ??= new();
        FitDrawing(g.Terrain.Shape.Drawing, size);
        g.Towns ??= new();
        g.Towns.Rows ??= [];
        g.Towns.Rows.RemoveAll(r => r is null);
        g.Towns.Groups = PoiGroupRequest.Normalize(g.Towns.Groups);
        g.Features ??= new();
        g.Features.Rows ??= [];
        g.Features.Rows.RemoveAll(r => r is null);
        g.Highways ??= new() { Bridges = false };
        g.Wilderness ??= new();
        g.Spawns ??= new();
        g.Spawns.Biomes ??= [];
        g.Spawns.Biomes.RemoveAll(b => b is null);
        g.Sites ??= [];
        g.Sites.RemoveAll(s => s is null);
        g.DrawnOutskirts ??= [];
        g.DrawnOutskirts.RemoveAll(o => o is null);
        g.GroupSites = GroupSite.Normalize(g.GroupSites, size);
        g.PlacedFeatures ??= [];
        g.PlacedFeatures.RemoveAll(f => f is null);
        g.PlacedRoads ??= [];
        g.PlacedRoads.RemoveAll(r => r is null);
        g.PlacedWilderness ??= [];
        g.PlacedWilderness.RemoveAll(p => p is null);
        g.PlacedSpawns ??= [];
        g.PlacedSpawns.RemoveAll(s => s is null);
        g.Done ??= [];
        g.RanEmpty ??= [];
        if (g.Biomes is { } b)
        {
            b.Shares ??= [];
            b.PlannedFor ??= new();
            FitDrawing(b.PlannedFor.Drawing, size);
        }
        // A layout's PlannedFor isn't a record of the land on the map: choosing a layout makes one with the default
        // shape, and Generate without a layout plan leaves it as it was. Older saves keep their old Repaint land.
        g.GeneratedLand ??= g.Terrain.Shape.Clone();
        FitDrawing(g.GeneratedLand.Drawing, size);
    }

    private static void FitDrawing(LandDrawing? drawing, int size)
    {
        if (drawing is null) return;
        var boxes = drawing.Boxes;
        boxes.RemoveAll(box => box is null || box.Bounds.Clamp(size, size).IsEmpty);
        for (int i = 0; i < boxes.Count; i++)
        {
            var box = boxes[i];
            var bounds = box.Bounds.Clamp(size, size);
            if (bounds != box.Bounds)
                boxes[i] = box with { X0 = bounds.X0, Z0 = bounds.Z0, X1 = bounds.X1, Z1 = bounds.Z1 };
        }
        var strokes = drawing.Strokes;
        drawing.Masks.RemoveAll(mask => mask is null || mask.Width != size / Ops.LandField.Cell || !mask.HasValidRuns());
        strokes.RemoveAll(stroke => stroke is null || stroke.Points.Count < (stroke.Radius > 0 ? 1 : 3));
        for (int i = 0; i < strokes.Count; i++)
        {
            var stroke = strokes[i];
            int radius = stroke.Radius > 0
                ? Math.Clamp(stroke.Radius, Ops.LandStroke.MinBrushRadius, Ops.LandStroke.MaxBrushRadius) : 0;
            if (stroke.Points.Any(point => point != point.Clamp(size)))
                strokes[i] = new(stroke.CutsWater, stroke.Points.Select(point => point.Clamp(size)).ToArray())
                    { Order = stroke.Order, Radius = radius };
            else if (stroke.Radius != radius)
                strokes[i] = stroke with { Radius = radius };
        }
    }

    private static void WriteGrid<T>(ZipArchive zip, string name, Grid<T> grid, WorldSnapshot? snapshot) where T : unmanaged
    {
        // Fastest still shrinks typical layers 5-50x; Optimal costs seconds on an 8k heightmap.
        using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        if (snapshot?.Find(grid) is { } frozen) frozen.WriteTo(entry);
        else entry.Write(MemoryMarshal.AsBytes(grid.Data.AsSpan()));
    }

    private static void WriteBytes(ZipArchive zip, string name, byte[] bytes)
    {
        using var entry = zip.CreateEntry(name, CompressionLevel.Fastest).Open();
        entry.Write(bytes);
    }

    /// <summary>
    /// Checks everything in the manifest that decides how much is allocated or where files go, before anything is read:
    /// a project may come from someone else.
    /// </summary>
    private static void CheckManifest(Manifest m)
    {
        if (m.Size <= 0 || m.Size > MaxWorldSize) throw new InvalidDataException($"project.json has a world size of {m.Size} m; it must be 1 to {MaxWorldSize}.");
        void Layer(string what, Size2? size)
        {
            if (size is { } s && (s.Width <= 0 || s.Height <= 0 || s.Width > m.Size || s.Height > m.Size))
                throw new InvalidDataException($"The project's {what} layer is {s.Width}×{s.Height}, which doesn't fit a {m.Size} m world.");
        }
        Layer("biome", m.Biomes);
        Layer("radiation", m.Radiation);
        if (m.BiomePalette is { Count: > 256 }) throw new InvalidDataException("The project's biome palette has more than 256 colours.");
        foreach (var p in (m.Passthrough ?? []).Where(p => p is not null))
        {
            if (p.File is not (WorldFiles.Biomes or WorldFiles.Roads or WorldFiles.Water or WorldFiles.Radiation))
                throw new InvalidDataException($"The project keeps an original image for '{p.File}', which isn't a layer image.");
            if (!Png.SupportsDimensions(p.Width, p.Height))
                throw new InvalidDataException(
                    $"The project's original image '{p.File}' is {p.Width} x {p.Height}, which is outside the PNG size limits.");
        }
        foreach (var file in m.ExtraFiles ?? [])
            if (file is null || !WorldFiles.IsSafeExtraName(file))
                throw new InvalidDataException($"The project lists an extra file named '{file}', which isn't a plain file name for a world folder.");
    }

    /// <summary>
    /// A project saved before #16 can hold a biome or radiation layer whose size doesn't fit the world. Those are turned
    /// back into their images and kept as they were, as <see cref="WorldReader"/> now does for a world folder.
    /// </summary>
    private static void KeepUnfittingLayers(World world)
    {
        if (world.Biomes is { } b && !WorldFiles.CoarseLayerFits(world.Size, b.Indices.Width, b.Indices.Height))
        {
            world.PassthroughImages[WorldFiles.Biomes] = ToImage(b.Indices.Width, b.Indices.Height, (y, row) => LayerImages.EncodeBiomesRow(b, y, row));
            world.Warnings.Add(WorldFiles.CoarseLayerKept(WorldFiles.Biomes, world.Size, b.Indices.Width, b.Indices.Height));
            world.Biomes = null;
        }
        if (world.Radiation is { } r && !WorldFiles.CoarseLayerFits(world.Size, r.Width, r.Height))
        {
            world.PassthroughImages[WorldFiles.Radiation] = ToImage(r.Width, r.Height, (y, row) => LayerImages.EncodeRadiationRow(r, y, row));
            world.Warnings.Add(WorldFiles.CoarseLayerKept(WorldFiles.Radiation, world.Size, r.Width, r.Height));
            world.Radiation = null;
        }
    }

    private delegate void RowEncoder(int y, Span<byte> row);

    private static RgbaImage ToImage(int width, int height, RowEncoder encode)
    {
        var pixels = new byte[(long)width * height * 4];
        for (int y = 0; y < height; y++) encode(y, pixels.AsSpan(y * width * 4, width * 4));
        return new RgbaImage(width, height, pixels);
    }

    /// <summary>
    /// Reads a layer the manifest declares. Its entry must be there and hold exactly <paramref name="width"/> ×
    /// <paramref name="height"/> cells: a project that opened without it would lose the layer at the next save (#75).
    /// </summary>
    private static Grid<T> ReadGrid<T>(ZipArchive zip, string name, int width, int height, string what) where T : unmanaged
    {
        var entry = zip.GetEntry(name)
            ?? throw new InvalidDataException($"The project says it has a {what} layer, but its {name} is missing. The file may be damaged.");
        long expected = (long)width * height * Marshal.SizeOf<T>();
        if (entry.Length != expected)
            throw new InvalidDataException(
                $"The project's {what} layer ({name}) is {entry.Length:N0} bytes, but a {width}×{height} layer is {expected:N0}. The file may be damaged.");
        var grid = new Grid<T>(width, height);
        var bytes = MemoryMarshal.AsBytes(grid.Data.AsSpan());
        using var s = entry.Open();
        s.ReadExactly(bytes);
        return grid;
    }

    /// <summary>Reads the original image's raw RGBA pixels. Its dimensions have already been checked.</summary>
    private static RgbaImage ReadOriginalImage(ZipArchive zip, PassthroughDto image)
    {
        var entry = zip.GetEntry(PassthroughDir + image.File)
            ?? throw new InvalidDataException($"The project's original image '{image.File}' is missing. The file may be damaged.");
        long expected = (long)image.Width * image.Height * 4;
        if (entry.Length != expected)
            throw new InvalidDataException(
                $"The project's original image '{image.File}' has {entry.Length:N0} bytes of pixel data, but needs {expected:N0}. The file may be damaged.");

        var pixels = new byte[expected];
        try
        {
            using var s = entry.Open();
            s.ReadExactly(pixels);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            throw new InvalidDataException($"The project's original image '{image.File}' could not be read. The file may be damaged.", ex);
        }
        return new RgbaImage(image.Width, image.Height, pixels);
    }

    /// <summary>Reads an entry of at most <paramref name="limit"/> bytes; a larger one is refused.</summary>
    private static byte[]? ReadBytes(ZipArchive zip, string name, long limit)
    {
        if (zip.GetEntry(name) is not { } entry) return null;
        if (entry.Length > limit) throw new InvalidDataException($"{name} in the project is too large.");
        var bytes = new byte[entry.Length];
        using var s = entry.Open();
        s.ReadExactly(bytes);
        return bytes;
    }
}
