using System.Collections.Concurrent;
using System.Globalization;
using System.Xml;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameData;

public enum MarkerType
{
    None,
    /// <summary>A lot RWG fills with a POI (street tiles and some large POIs).</summary>
    POISpawn,
    /// <summary>A spot for a small part prefab (kiosks, traffic lights, cars...).</summary>
    PartSpawn,
    RoadExit,
}

/// <summary>A POI marker from a prefab's sidecar, in prefab-local block coords (x east, z north, unrotated).</summary>
public sealed record PrefabMarker(
    Int3 Start,
    Int3 Size,
    MarkerType Type,
    string Group = "",
    string Tags = "",
    int Rotations = 0,
    float PartChance = 1,
    string? Part = null)
{
    /// <summary>
    /// This marker after one quarter turn of a prefab of size <paramref name="prefabSize"/>, the same way the
    /// game turns markers with the prefab: counter-clockwise seen from above, (x, z) to (size.z - z, x).
    /// </summary>
    public PrefabMarker TurnedOnce(Int3 prefabSize)
    {
        int ax = prefabSize.Z - Start.Z, az = Start.X;
        int bx = prefabSize.Z - (Start.Z + Size.Z), bz = Start.X + Size.X;
        return this with
        {
            Start = new Int3(Math.Min(ax, bx), Start.Y, Math.Min(az, bz)),
            Size = new Int3(Size.Z, Size.Y, Size.X),
        };
    }
}

/// <summary>Metadata from a prefab's .xml sidecar (Data/Prefabs/**/name.xml).</summary>
public sealed record PrefabInfo(
    string Name,
    string Folder,
    Int3 Size,
    int YOffset,
    int RotationToFaceNorth,
    int DifficultyTier,
    IReadOnlyList<string> Tags,
    string? PreviewImagePath)
{
    public IReadOnlyList<string> Zoning { get; init; } = [];

    public IReadOnlyList<PrefabMarker> Markers { get; init; } = [];

    /// <summary>Themes RWG keeps apart (ThemeTags), and how far apart (ThemeRepeatDistance).</summary>
    public IReadOnlyList<string> ThemeTags { get; init; } = [];
    public int ThemeRepeatDistance { get; init; } = 300;

    /// <summary>How far apart RWG keeps two copies of this prefab.</summary>
    public int DuplicateRepeatDistance { get; init; } = 1000;

    /// <summary>RWG's POI budget cost: (TotalVertices + 50000) / 100000, in whole points.</summary>
    public float DensityScore { get; init; }

    /// <summary>Whether the sidecar sets DifficultyTier; without it the game uses tier 0.</summary>
    public bool HasDifficultyTier { get; init; } = true;

    /// <summary>The sidecar's TraderArea flag: the prefab is a trader compound.</summary>
    public bool TraderArea { get; init; }

    /// <summary>Trader compounds, where the game's quests start.</summary>
    public bool IsTrader => TraderArea || HasTraderName(Name);

    internal static bool HasTraderName(string name) => name.StartsWith("trader_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The sidecar's QuestTags (clear, fetch, trader...). The game counts a prefab with any as a quest POI.</summary>
    public IReadOnlyList<string> QuestTags { get; init; } = [];

    /// <summary>A prefab the game lists as a POI for quests (Prefab.HasQuestTag).</summary>
    public bool IsQuestPoi => QuestTags.Count > 0;

    public bool HasQuestTag(string tag) => QuestTags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));

    /// <summary>Footprint on the ground after rotating by <paramref name="rotation"/> quarter turns.</summary>
    public (int X, int Z) Footprint(int rotation) => (rotation & 1) == 0 ? (Size.X, Size.Z) : (Size.Z, Size.X);

    /// <summary>RWG's 150 m town street tiles (rwg_tile_*).</summary>
    public bool IsStreetTile => Name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Small pieces RWG drops onto markers (Data/Prefabs/Parts).</summary>
    public bool IsPart => HasTag("part");

    /// <summary>A bridge (Navezgane's, or the modular rwg_bridge sections), which stands over water by design.</summary>
    public bool IsBridge => HasBridgeName(Name, IsPart);

    /// <summary>
    /// The one rule for which prefabs are bridges: the name has the word "bridge", with no letter right before or after it,
    /// so a pub named St Bridget's isn't one (#976). Parts aren't bridges, nor are street tiles with a bridge on them.
    /// </summary>
    internal static bool HasBridgeName(string name, bool isPart)
    {
        const string Word = "bridge";
        if (isPart || name.StartsWith("rwg_tile_", StringComparison.OrdinalIgnoreCase)) return false;
        for (int at = 0; (at = name.IndexOf(Word, at, StringComparison.OrdinalIgnoreCase)) >= 0; at++)
        {
            int end = at + Word.Length;
            if ((at == 0 || !char.IsLetter(name[at - 1])) && (end == name.Length || !char.IsLetter(name[end]))) return true;
        }
        return false;
    }

    /// <summary>The same for a prefab with nothing but its name known: the game's parts are named part_*.</summary>
    internal static bool HasBridgeName(string name) => HasBridgeName(name, name.StartsWith("part_", StringComparison.OrdinalIgnoreCase));

    /// <summary>A modular bridge section, which hangs from its deck: it has no ground of its own, as the other bridges do.</summary>
    public bool IsBridgeSection => Name.StartsWith("rwg_bridge_", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The heightmap value roads meet the prefab at, for a prefab whose bottom is at <paramref name="y"/>: the modular
    /// bridge sections' deck (its top block, 12 up), or for anything else its ground (the bottom less one and its YOffset).
    /// </summary>
    public int RoadLevelAbove(int y) => IsBridgeSection ? y + 12 : y - 1 - YOffset;

    /// <summary>Prefabs the game only uses for testing or navigation, not for placing in worlds.</summary>
    public bool IsInternal => HasTag("testonly") || HasTag("navonly")
        || Path.GetFileName(Folder).Equals("Test", StringComparison.OrdinalIgnoreCase);

    public bool HasTag(string tag) => Tags.Any(t => t.Equals(tag, StringComparison.OrdinalIgnoreCase));

    /// <summary>The district word of a street tile name (rwg_tile_downtown_cap gives "downtown").</summary>
    public string? District => IsStreetTile && Name.Split('_') is { Length: >= 4 } parts ? parts[2] : null;

    /// <summary>The markers after the prefab is placed with <paramref name="rotation"/> quarter turns.</summary>
    public List<PrefabMarker> RotatedMarkers(int rotation)
    {
        var size = Size;
        var result = Markers.ToList();
        for (int r = 0; r < (rotation & 3); r++)
        {
            for (int i = 0; i < result.Count; i++) result[i] = result[i].TurnedOnce(size);
            size = new Int3(size.Z, size.Y, size.X);
        }
        return result;
    }

    /// <summary>
    /// The way the prefab's front faces once placed with <paramref name="rotation"/>: 0 north, 1 west,
    /// 2 south, 3 east. RotationToFaceNorth is the rotation that turns the front north, and each further
    /// quarter turn goes counter-clockwise.
    /// </summary>
    public int FrontDirection(int rotation) => (rotation - RotationToFaceNorth) & 3;
}

[Flags]
public enum PrefabSources
{
    Game = 1,
    Mods = 2,
    Local = 4,
    All = Game | Mods | Local,
}

/// <summary>
/// A section of the prefab browser or the Placed list. Mods with the same name share one, whatever the case. Sections
/// sort in list order: LocalPrefabs, each mod by name, prefabs that aren't installed, then the game.
/// </summary>
public readonly record struct PrefabSection(PrefabSources Source, string Title) : IComparable<PrefabSection>
{
    /// <summary>The section for placed prefabs that the library doesn't have, for example after a mod is removed.</summary>
    public static PrefabSection NotInstalled { get; } = new(0, "Not in the game folder");

    private int Rank => Source switch
    {
        PrefabSources.Local => 0,
        PrefabSources.Mods => 1,
        PrefabSources.Game => 3,
        _ => 2,
    };

    public int CompareTo(PrefabSection other)
    {
        int c = Rank.CompareTo(other.Rank);
        return c != 0 ? c : StringComparer.OrdinalIgnoreCase.Compare(Title, other.Title);
    }

    public bool Equals(PrefabSection other) =>
        Source == other.Source && string.Equals(Title, other.Title, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Source, StringComparer.OrdinalIgnoreCase.GetHashCode(Title ?? ""));
}

/// <summary>
/// All prefabs available to a game install: vanilla Data/Prefabs, prefabs from installed mods, and LocalPrefabs
/// in the install's user data folder.
/// </summary>
public sealed class PrefabLibrary
{
    private readonly Dictionary<string, PrefabInfo> _byName;

    private readonly Dictionary<string, PrefabSources>? _sources;
    private readonly Dictionary<string, PrefabInfo>? _candidates;
    /// <summary>The mod whose file is used, by prefab name.</summary>
    private readonly Dictionary<string, string>? _mods;

    /// <summary>
    /// The pieces of the editor's tunnels, from files and from the project's records. They are kept apart from the other prefabs,
    /// so that no list, count or generator offers them. Pieces are only added: a name stands for one content for ever.
    /// Shared by the copies from <see cref="ForGenerator"/>, and safe to read while another thread adds.
    /// </summary>
    private readonly ConcurrentDictionary<string, PrefabInfo> _tunnelPieces;

    private PrefabLibrary(Dictionary<string, PrefabInfo> byName, Dictionary<string, PrefabSources>? sources = null,
        Dictionary<string, PrefabInfo>? candidates = null, Dictionary<string, string>? mods = null,
        ConcurrentDictionary<string, PrefabInfo>? tunnelPieces = null)
    {
        _byName = byName;
        _tunnelPieces = tunnelPieces ?? new(StringComparer.OrdinalIgnoreCase);
        if (tunnelPieces is null)
            foreach (string name in byName.Keys.Where(TunnelPrefabs.IsPiece).ToArray())
            {
                _tunnelPieces[name] = byName[name];
                byName.Remove(name);
                sources?.Remove(name);
            }
        _sources = sources;
        _candidates = candidates;
        _mods = mods;
    }

    public static PrefabLibrary Empty { get; } = new(new(StringComparer.OrdinalIgnoreCase));

    /// <summary>A library of the given prefabs, for tests and tools.</summary>
    public static PrefabLibrary Of(IEnumerable<PrefabInfo> prefabs) =>
        new(prefabs.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase));

    public int Count => (_candidates ?? _byName).Count;

    public IEnumerable<PrefabInfo> All => (_candidates ?? _byName).Values;

    internal IEnumerable<PrefabInfo> AllKnown => _byName.Values;

    /// <summary>Where the tunnel files of this library's game install are, or null when it isn't from an install.</summary>
    public string? TunnelFolder { get; private init; }

    /// <summary>Adds pieces of tunnels, so that <see cref="Find"/> knows them. <see cref="Empty"/>, which has no game folder, stays empty.</summary>
    internal void AddTunnelPieces(IEnumerable<PrefabInfo> pieces)
    {
        if (ReferenceEquals(this, Empty)) return;
        foreach (var piece in pieces) _tunnelPieces.TryAdd(piece.Name, piece);
    }

    /// <summary>
    /// Looks in the tunnel folder for those of <paramref name="names"/> that are pieces of tunnels and aren't known yet: another
    /// project, or an export after this library was loaded, can have written them.
    /// </summary>
    internal void ReadTunnelPieces(IEnumerable<string> names)
    {
        if (TunnelFolder is not { } folder) return;
        foreach (string name in names.Where(n => TunnelPrefabs.IsPiece(n) && !_tunnelPieces.ContainsKey(n)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!TunnelPrefabs.HasFiles(folder, name)) continue;
            try
            {
                if (TryRead(Path.Combine(folder, name + ".xml")) is { } info) AddTunnelPieces([info]);
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException) { /* It stays unknown. */ }
        }
    }

    public PrefabSources SourcesFor(string name) =>
        _tunnelPieces.ContainsKey(name) ? PrefabSources.Local : _sources is not null ? _sources.GetValueOrDefault(name) : _byName.ContainsKey(name) ? PrefabSources.Game : 0;

    /// <summary>The sources that are turned on. A game prefab that a mod overrides counts as the game's while mods are off.</summary>
    private PrefabSources Allowed { get; init; } = PrefabSources.All;

    /// <summary>The source a prefab is listed under: of the sources that are turned on, the one the game loads last.</summary>
    public PrefabSources SourceInUse(string name)
    {
        if (_tunnelPieces.ContainsKey(name)) return PrefabSources.Local;
        var sources = SourcesFor(name) & Allowed;
        if (sources.HasFlag(PrefabSources.Local)) return PrefabSources.Local;
        if (sources.HasFlag(PrefabSources.Mods)) return PrefabSources.Mods;
        return sources;
    }

    /// <summary>The browser section that lists a prefab: LocalPrefabs, its mod, or the game.</summary>
    public PrefabSection SectionFor(string name) => SourceInUse(name) switch
    {
        PrefabSources.Local => new(PrefabSources.Local, "LocalPrefabs"),
        PrefabSources.Mods => new(PrefabSources.Mods, _mods?.GetValueOrDefault(name) ?? "Mods"),
        _ => new(PrefabSources.Game, "Game"),
    };

    /// <summary>The Placed list's section for a prefab: as <see cref="SectionFor"/>, but a name the library doesn't have isn't the game's.</summary>
    public PrefabSection PlacedSectionFor(string name) =>
        Find(name) is not null ? SectionFor(name) : PrefabSection.NotInstalled;

    /// <summary>Matching prefabs in browser order: LocalPrefabs, each mod by name, then the game; by name within each section.</summary>
    public List<PrefabInfo> BrowserResults(Func<PrefabInfo, bool> matches) =>
        All.Where(matches)
            .Select(p => (Prefab: p, Section: SectionFor(p.Name)))
            .OrderBy(row => row.Section)
            .ThenBy(row => row.Prefab.Name, StringComparer.OrdinalIgnoreCase)
            .Select(row => row.Prefab)
            .ToList();

    /// <summary>Counts names from each optional source that are absent from the base game.</summary>
    public (int Mods, int Local) OptionalSourceCounts()
    {
        int mods = 0, local = 0;
        if (_sources is not null)
            foreach (var sources in _sources.Values)
            {
                if (sources.HasFlag(PrefabSources.Game)) continue;
                if (sources.HasFlag(PrefabSources.Mods)) mods++;
                if (sources.HasFlag(PrefabSources.Local)) local++;
            }
        return (mods, local);
    }

    /// <summary>Filters candidates while keeping lookups for prefabs already on the map.</summary>
    public PrefabLibrary ForGenerator(PrefabSources allowed)
    {
        if (_candidates is null && allowed == PrefabSources.All) return this;
        var candidates = _byName.Values.Where(p => (SourcesFor(p.Name) & allowed) != 0)
            .ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        return new PrefabLibrary(_byName, _sources, candidates, _mods, _tunnelPieces) { Skipped = Skipped, Allowed = allowed, TunnelFolder = TunnelFolder };
    }

    internal PrefabInfo? FindCandidate(string name) => (_candidates ?? _byName).GetValueOrDefault(name);

    public PrefabInfo? Find(string name) => _byName.GetValueOrDefault(name) ?? _tunnelPieces.GetValueOrDefault(name);

    /// <summary>
    /// The entry of <paramref name="choices"/> to select in place of <paramref name="previous"/>: the one with the same
    /// name, whatever the case, or null. A game folder that is read again has new entries, which never equal the old ones.
    /// </summary>
    public static PrefabInfo? ChooseSelection(IEnumerable<PrefabInfo> choices, PrefabInfo? previous) =>
        previous is null ? null : choices.FirstOrDefault(p => p.Name.Equals(previous.Name, StringComparison.OrdinalIgnoreCase));

    public static PrefabLibrary Load(GameInstall install) =>
        Load(SourceRoots(install, null, null), TunnelPrefabs.FolderIn(install.UserData.LocalPrefabsDir));

    /// <summary>
    /// The folders that hold an install's prefabs, in load order: a later folder wins on a duplicate name, as in the
    /// game. <paramref name="userModsDir"/> and <paramref name="localPrefabsDir"/> default to the install's user data.
    /// </summary>
    public static IReadOnlyList<string> SearchRoots(GameInstall install, string? userModsDir = null, string? localPrefabsDir = null)
        => SourceRoots(install, userModsDir, localPrefabsDir).Select(root => root.Path).ToArray();

    private static IEnumerable<(string Path, PrefabSources Source, string? Mod)> SourceRoots(GameInstall install,
        string? userModsDir, string? localPrefabsDir)
    {
        yield return (install.PrefabsDir, PrefabSources.Game, null);
        foreach (string mod in install.ModFolders(userModsDir))
        {
            string prefabs = Path.Combine(mod, "Prefabs");
            if (Directory.Exists(prefabs)) yield return (prefabs, PrefabSources.Mods, PoiGroupFile.ModName(mod));
        }
        // The user's own prefabs go last so they win, as in the game.
        string local = localPrefabsDir ?? install.UserData.LocalPrefabsDir;
        if (Directory.Exists(local)) yield return (local, PrefabSources.Local, null);
    }

    /// <summary>
    /// How many prefab files, or whole folders, couldn't be read (broken, locked or not allowed) and were left out.
    /// A folder the game data can't enter counts once.
    /// </summary>
    public int Skipped { get; private init; }

    /// <summary>
    /// Scans folders for prefab .xml files. Later roots win on duplicate names (mods override vanilla). Files and
    /// folders that can't be read are skipped and counted in <see cref="Skipped"/>, so one bad file or locked folder
    /// can't stop the rest of the library loading (#17).
    /// </summary>
    public static PrefabLibrary Load(IEnumerable<string> roots) =>
        Load(roots.Select(path => (path, PrefabSources.Game, (string?)null)));

    private static PrefabLibrary Load(IEnumerable<(string Path, PrefabSources Source, string? Mod)> roots, string? tunnelFolder = null)
    {
        var result = new Dictionary<string, PrefabInfo>(StringComparer.OrdinalIgnoreCase);
        var sources = new Dictionary<string, PrefabSources>(StringComparer.OrdinalIgnoreCase);
        var mods = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        // Folders that can't be entered are left out rather than ending the scan.
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var (root, source, mod) in roots)
        {
            var found = new ConcurrentBag<PrefabInfo>();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.xml", options);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                skipped++;
                continue;
            }
            try
            {
                Parallel.ForEach(files, file =>
                {
                    try
                    {
                        // Every prefab has a .tts beside its .xml; this skips unrelated xml files.
                        if (!File.Exists(Path.ChangeExtension(file, ".tts"))) return;
                        if (TryRead(file) is { } info) found.Add(info);
                    }
                    catch (Exception e) when (e is XmlException or IOException or UnauthorizedAccessException)
                    {
                        // A broken, locked or unreadable sidecar should not stop the rest of the library loading.
                        Interlocked.Increment(ref skipped);
                    }
                });
            }
            catch (AggregateException e) when (e.InnerExceptions.All(i => i is IOException or UnauthorizedAccessException))
            {
                // The folder went away or became unreadable part-way through: keep what was read.
                skipped++;
            }
            foreach (var info in found)
            {
                result[info.Name] = info;
                sources[info.Name] = sources.GetValueOrDefault(info.Name) | source;
                if (mod is not null) mods[info.Name] = mod;
            }
        }
        return new PrefabLibrary(result, sources, mods: mods) { Skipped = skipped, TunnelFolder = tunnelFolder };
    }

    public static PrefabInfo? TryRead(string file)
    {
        using var reader = XmlReader.Create(file, new XmlReaderSettings { IgnoreComments = true });
        string jpg = Path.ChangeExtension(file, ".jpg");
        return Read(reader, Path.GetFileNameWithoutExtension(file), Path.GetDirectoryName(file)!, File.Exists(jpg) ? jpg : null);
    }

    /// <summary>Reads a prefab's properties. <paramref name="folder"/> is where its files are, or will be.</summary>
    internal static PrefabInfo? Read(XmlReader reader, string name, string folder, string? preview = null)
    {
        Int3? size = null;
        int yOffset = 0, rotation = 0, tier = 0;
        bool trader = false, hasTier = false;
        IReadOnlyList<string> themeTags = [];
        int themeRepeat = 300, duplicateRepeat = 1000;
        float density = 0;
        IReadOnlyList<string> tags = [], zoning = [], questTags = [];
        var props = new Dictionary<string, string>();

        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.Name != "property") continue;
            // Stats.TotalVertices sets the density score; every other property we read sits at the top level.
            if (reader.Depth == 2 && reader.GetAttribute("name") == "TotalVertices" && reader.GetAttribute("value") is { } vertices)
            {
                density = (ParseInt(vertices) + 50000) / 100000;
                continue;
            }
            if (reader.Depth != 1) continue;
            string? value = reader.GetAttribute("value");
            if (value is null || reader.GetAttribute("name") is not { } property) continue;
            switch (property)
            {
                case "PrefabSize": size = ParseInt3(value); break;
                case "YOffset": yOffset = ParseInt(value); break;
                case "RotationToFaceNorth": rotation = ParseInt(value); break;
                case "DifficultyTier": tier = ParseInt(value); hasTier = true; break;
                case "Tags": tags = SplitList(value); break;
                case "Zoning": zoning = SplitList(value); break;
                case "QuestTags": questTags = SplitList(value); break;
                case "ThemeTags": themeTags = SplitList(value.Replace(" ", "")); break;
                case "ThemeRepeatDistance": themeRepeat = ParseInt(value); break;
                case "DuplicateRepeatDistance": duplicateRepeat = ParseInt(value); break;
                case "TraderArea": trader = value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase); break;
                default:
                    if (property.StartsWith("POIMarker", StringComparison.Ordinal)) props[property] = value;
                    break;
            }
        }
        if (size is null) return null;

        return new PrefabInfo(name, folder, size.Value, yOffset, rotation, tier, tags, preview)
        {
            Zoning = zoning,
            Markers = ReadMarkers(props),
            TraderArea = trader,
            QuestTags = questTags,
            HasDifficultyTier = hasTier,
            ThemeTags = themeTags,
            ThemeRepeatDistance = themeRepeat,
            DuplicateRepeatDistance = duplicateRepeat,
            DensityScore = density,
        };
    }

    /// <summary>Reads the parallel POIMarker* lists the way the game's marker list does: one marker per start.</summary>
    private static List<PrefabMarker> ReadMarkers(Dictionary<string, string> p)
    {
        if (!p.TryGetValue("POIMarkerStart", out var starts) || !p.TryGetValue("POIMarkerSize", out var sizes)) return [];
        string[] Get(string key, char separator) => p.TryGetValue(key, out var v) ? v.Split(separator) : [];
        var start = starts.Split('#');
        var size = sizes.Split('#');
        var type = Get("POIMarkerType", ',');
        var group = Get("POIMarkerGroup", ',');
        var tags = Get("POIMarkerTags", '#');
        var part = Get("POIMarkerPartToSpawn", ',');
        var rot = Get("POIMarkerPartRotations", ',');
        var chance = Get("POIMarkerPartSpawnChance", ',');

        var markers = new List<PrefabMarker>(start.Length);
        for (int i = 0; i < start.Length; i++)
        {
            if (ParseInt3(start[i]) is not { } s) continue;
            markers.Add(new PrefabMarker(
                s,
                i < size.Length && ParseInt3(size[i]) is { } sz ? sz : default,
                i < type.Length && Enum.TryParse<MarkerType>(type[i].Trim(), true, out var t) ? t : MarkerType.None,
                i < group.Length ? group[i].Trim() : "",
                i < tags.Length ? tags[i].Trim() : "",
                i < rot.Length ? ParseInt(rot[i]) : 0,
                i < chance.Length && float.TryParse(chance[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float c) ? c : 1,
                i < part.Length && part[i].Trim() is { Length: > 0 } name ? name : null));
        }
        return markers;
    }

    private static string[] SplitList(string value) =>
        value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static int ParseInt(string s) =>
        int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : 0;

    private static Int3? ParseInt3(string s)
    {
        var parts = s.Split(',');
        return parts.Length == 3 ? new Int3(ParseInt(parts[0]), ParseInt(parts[1]), ParseInt(parts[2])) : null;
    }
}
