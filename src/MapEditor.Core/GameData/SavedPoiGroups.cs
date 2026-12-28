using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using MapEditor.Core.IO;

namespace MapEditor.Core.GameData;

public sealed class SavedPoiGroups(string folder)
{
    // Source is part of saved group keys and is never translated.
    public const string Source = "Saved groups";
    private static readonly int MaxNameLength = 255 - PoiGroupFile.Prefix.Length - ".xml".Length;
    private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
    private static readonly object FileChanges = new();
    private static readonly EnumerationOptions Search = new()
    {
        MatchCasing = MatchCasing.CaseInsensitive,
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
    };

    public static string DefaultFolder()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents)) documents = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(documents, "Gnostic Groups");
    }

    public static SavedPoiGroups Default { get; } = new(DefaultFolder());

    public static string? NameError(string name) =>
        !WorldFiles.IsSafePlainName(name) ? "Enter a valid group name. Use a file name without special characters or a trailing dot or space."
        : name.Length > MaxNameLength ? "The group name is too long."
        : null;

    private string Folder => PoiGroupFile.NormalizePath(folder);

    public (IReadOnlyList<PoiGroupFile> Files, int Skipped) ScanInstalled(GameInstall? install, PrefabSources enabled = PrefabSources.All)
    {
        var saved = Scan();
        if (install is null) return saved;
        var mods = PoiGroupFile.Scan(install, enabled);
        return ([.. mods.Files, .. saved.Files], mods.Skipped + saved.Skipped);
    }

    public (IReadOnlyList<PoiGroupFile> Files, int Skipped) Scan()
    {
        var groups = new List<PoiGroupFile>();
        int skipped = 0;
        try
        {
            foreach (string path in PathsInFolder())
            {
                try { groups.Add(RequirePieces(PoiGroupFile.Read(path, Source)) with { IsSaved = true }); }
                catch (Exception ex) when (PoiGroupFile.IsReadError(ex)) { skipped++; }
            }
        }
        catch (Exception ex) when (PoiGroupFile.IsReadError(ex)) { skipped++; }
        return (groups, skipped);
    }

    public string Save(string name, IReadOnlyList<PoiGroupPiece> pieces, int? siteGround = null)
    {
        if (pieces.Count < 2) throw new InvalidDataException("At least two eligible prefabs are needed to save a group.");
        string path = PathFor(name);
        lock (FileChanges)
        {
            RefuseCollision(name);
            WriteNew(path, stream =>
            {
                using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true });
                var document = new XDocument(new XElement("prefabs", pieces.Select(p => new XElement("decoration",
                    new XAttribute("type", "model"), new XAttribute("name", p.Name),
                    new XAttribute("position", string.Create(CultureInfo.InvariantCulture, $"{p.Position.X},{p.Position.Y},{p.Position.Z}")),
                    new XAttribute("rotation", p.Rotation & 3)))));
                // The game ignores comments. The editor needs the level even if every POI was raised.
                if (siteGround is int ground)
                    document.AddFirst(new XComment(PoiGroupFile.GroundComment + ground.ToString(CultureInfo.InvariantCulture)));
                document.Save(writer);
            });
        }
        return path;
    }

    public string Import(string path, IReadOnlyCollection<string> listedModPaths)
    {
        path = PoiGroupFile.NormalizePath(path);
        lock (FileChanges)
        {
            if (IsDirectFile(path) || listedModPaths.Any(mod => Paths.Equals(PoiGroupFile.NormalizePath(mod), path)))
            {
                RequirePieces(PoiGroupFile.Read(path, Source));
                return path;
            }

            byte[] bytes = File.ReadAllBytes(path);
            using var input = new MemoryStream(bytes);
            var file = RequirePieces(PoiGroupFile.Parse(path, Source, XDocument.Load(input)));
            // A group saved by the editor keeps its exact name, so a shared project finds it.
            string name = PoiGroupFile.NameOf(file.FileName, saved: file.SiteGround is not null);
            _ = PathFor(name);
            var files = PathsInFolder().ToArray();
            for (int n = 1; ; n++)
            {
                string suffix = n == 1 ? "" : string.Create(CultureInfo.InvariantCulture, $" ({n})");
                int length = Math.Min(name.Length, MaxNameLength - suffix.Length);
                if (char.IsHighSurrogate(name[length - 1])) length--;
                string candidate = name[..length] + suffix;
                string? match = FindName(candidate, files);
                if (match is not null)
                {
                    if (File.ReadAllBytes(match).AsSpan().SequenceEqual(bytes)) return match;
                    continue;
                }
                string target = PathFor(candidate);
                WriteNew(target, stream => stream.Write(bytes));
                return target;
            }
        }
    }

    public string Rename(string path, string name)
    {
        string target = PathFor(name);
        lock (FileChanges)
        {
            path = ExistingFile(path);
            RefuseCollision(name, path);
            if (!string.Equals(path, target, StringComparison.Ordinal)) File.Move(path, target);
        }
        return target;
    }

    public string ExistingFile(string path)
    {
        path = PoiGroupFile.NormalizePath(path);
        if (!IsDirectFile(path)) throw new InvalidDataException("Choose a file directly in the saved groups folder.");
        return PathsInFolder().FirstOrDefault(p => Paths.Equals(p, path)) ??
            throw new FileNotFoundException("The saved group file is missing.", path);
    }

    private bool IsDirectFile(string path) => Paths.Equals(Path.GetDirectoryName(path), Folder) &&
        Paths.Equals(Path.GetExtension(path), ".xml");

    private IEnumerable<string> PathsInFolder()
    {
        string path = Folder;
        string[] files;
        try { files = Directory.GetFiles(path, "*.xml", Search); }
        catch (DirectoryNotFoundException) { return []; }
        return files;
    }

    private string PathFor(string name)
    {
        if (NameError(name) is { } error) throw new ArgumentException(error, nameof(name));
        return Path.Combine(Folder, PoiGroupFile.Prefix + name + ".xml");
    }

    private static string? FindName(string name, IEnumerable<string> files) =>
        files.FirstOrDefault(path => Paths.Equals(name, PoiGroupFile.NameOf(Path.GetFileNameWithoutExtension(path), true)));

    private void RefuseCollision(string name, string? except = null)
    {
        if (FindName(name, PathsInFolder().Where(path => !Paths.Equals(path, except))) is not null)
            throw new IOException($"A saved group named \"{name}\" already exists.");
    }

    private void WriteNew(string path, Action<Stream> write)
    {
        Directory.CreateDirectory(Folder);
        string temp = Path.Combine(Folder, $"{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write);
        try
        {
            using (stream) write(stream);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    private static PoiGroupFile RequirePieces(PoiGroupFile file) => file.Pieces.Count > 0
        ? file : throw new InvalidDataException("The group file contains no prefabs.");
}
