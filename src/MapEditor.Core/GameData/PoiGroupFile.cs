using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameData;

public sealed record PoiGroupPiece(string Name, Int3 Position, int Rotation);

/// <summary>A group from a mod or the saved groups folder. Y is always the bottom of the prefab box.</summary>
public sealed record PoiGroupFile(string Path, string Mod, IReadOnlyList<PoiGroupPiece> Pieces)
{
    public string FileName => System.IO.Path.GetFileNameWithoutExtension(Path);
    internal const string Prefix = "rwg_group_";
    public bool IsSaved { get; init; }
    public string Name => NameOf(FileName, IsSaved);
    internal int? SiteGround { get; init; }
    internal const string GroundComment = "Gnostic group ground: ";

    /// <summary>What the mod asks of the group's site, or null when its files don't say.</summary>
    public PoiGroupRules? Rules { get; init; }

    /// <summary>Names the group in a project: no path, because mod folders get new names and projects move between PCs.</summary>
    public string Key => $"{FileName}|{Mod}";

    /// <summary>The name shown for a group file's name.</summary>
    internal static string NameOf(string fileName, bool saved = false)
    {
        string name = fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? fileName[Prefix.Length..] : fileName;
        return saved ? name : DisplayName(name);
    }

    internal static string DisplayName(string name)
    {
        string words = Regex.Replace(name.Replace('_', ' ').Trim(), "(?<=[a-z0-9])(?=[A-Z])", " ");
        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    public static string NormalizePath(string path) => System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));

    public static PoiGroupFile Read(string path, string mod = "From file")
    {
        path = NormalizePath(path);
        return Parse(path, mod, XDocument.Load(path));
    }

    internal static PoiGroupFile Parse(string path, string mod, XDocument document)
    {
        var root = document.Root;
        if (root?.Name.LocalName is not ("prefabs" or "group" or "decorations"))
            throw new InvalidDataException("The file does not contain a prefab group.");

        var pieces = new List<PoiGroupPiece>();
        foreach (var e in root.Elements("decoration"))
        {
            string? name = (string?)e.Attribute("name");
            if (string.IsNullOrWhiteSpace(name) || !WorldXml.TryParseInt3((string?)e.Attribute("position"), out var position))
                continue;
            int.TryParse((string?)e.Attribute("rotation"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int rotation);
            pieces.Add(new(name, position, rotation & 3));
        }
        string? ground = document.Nodes().OfType<XComment>().Select(c => c.Value)
            .FirstOrDefault(c => c.StartsWith(GroundComment, StringComparison.Ordinal));
        return new(path, mod, pieces)
        {
            SiteGround = ground is not null && int.TryParse(ground.AsSpan(GroundComment.Length),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out int level) ? level : null,
        };
    }

    /// <summary>The groups in installed mods; none when prefabs from Mods are turned off.</summary>
    public static (IReadOnlyList<PoiGroupFile> Files, int Skipped) Scan(GameInstall install, PrefabSources enabled = PrefabSources.All)
    {
        if (!enabled.HasFlag(PrefabSources.Mods)) return ([], 0);
        var files = new List<PoiGroupFile>();
        var rules = new Dictionary<string, IReadOnlyDictionary<string, PoiGroupRules>>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        try
        {
            foreach (string folder in install.ModFolders())
            {
                string mod = ModName(folder);
                try
                {
                    foreach (string path in Directory.EnumerateFiles(folder, "rwg_group_*.xml",
                        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true,
                            AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive }))
                    {
                        if (!seen.Add(NormalizePath(path))) continue;
                        try
                        {
                            var file = Read(path, mod);
                            string beside = System.IO.Path.GetDirectoryName(file.Path)!;
                            if (!rules.TryGetValue(beside, out var known)) rules[beside] = known = PoiGroupRules.ReadFolder(beside);
                            files.Add(file with { Rules = known.GetValueOrDefault(file.FileName) });
                        }
                        catch (Exception ex) when (IsReadError(ex)) { skipped++; }
                    }
                }
                catch (Exception ex) when (IsReadError(ex)) { skipped++; }
            }
        }
        catch (Exception ex) when (IsReadError(ex)) { skipped++; }
        return (files.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToArray(), skipped);
    }

    public static bool IsReadError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or XmlException or ArgumentException or NotSupportedException;

    /// <summary>The mod's name from its ModInfo.xml, or the folder name.</summary>
    internal static string ModName(string folder)
    {
        try
        {
            var root = XDocument.Load(System.IO.Path.Combine(folder, "ModInfo.xml")).Root;
            var info = root?.Element("ModInfo") ?? root;
            foreach (string key in new[] { "DisplayName", "Name" })
                if ((string?)info?.Element(key)?.Attribute("value") is { } name && !string.IsNullOrWhiteSpace(name))
                    return name.Trim().Replace('_', ' ');
        }
        catch (Exception ex) when (IsReadError(ex)) { }
        return System.IO.Path.GetFileName(NormalizePath(folder)).Replace('_', ' ');
    }
}
