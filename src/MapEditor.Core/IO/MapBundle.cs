using System.IO.Compression;
using System.Text;
using System.Xml;
using MapEditor.Core.GameData;
using MapEditor.Core.Messages;

namespace MapEditor.Core.IO;

/// <summary>The values written to a bundle's ModInfo.xml.</summary>
public sealed record BundleInfo(
    string Name,
    string DisplayName,
    string Description,
    string Author,
    string Version,
    string Website,
    bool SkipWithAntiCheat);

/// <summary>A world folder in GeneratedWorlds, for the picker.</summary>
public sealed record WorldFolder(string Path, string Name, long Bytes, DateTime Modified);

/// <summary>A prefab that goes into a bundle, with the files it brings (full paths).</summary>
public sealed record BundledPrefab(string Name, IReadOnlyList<string> Files, bool IsPart);

/// <summary>Prefabs excluded from the bundle, with their mod folder name or null for an unknown source.</summary>
public sealed record LeftOutMod(string? Mod, IReadOnlyList<string> Prefabs)
{
    public string Label => Mod ?? "Unknown prefab source";
}

/// <summary>
/// LocalPrefabs files to bundle, unresolved prefab names, a count of vanilla prefabs, and excluded prefabs grouped by source.
/// </summary>
public sealed record BundlePlan(
    IReadOnlyList<BundledPrefab> Prefabs,
    IReadOnlyList<string> Missing,
    int VanillaCount,
    IReadOnlyList<LeftOutMod> LeftOut);

public readonly record struct BundleProgress(long BytesDone, long BytesTotal, string File);

/// <summary>Plans and writes a mod zip with exported worlds, prefabs from LocalPrefabs and optional config.</summary>
public static class MapBundle
{
    public const string PrefabsFolder = "Prefabs/POIs";

    /// <summary>The world folders in <paramref name="dir"/>, newest first. A world is a folder with a prefabs.xml.</summary>
    public static IReadOnlyList<WorldFolder> ListWorlds(string dir)
    {
        if (!Directory.Exists(dir)) return [];
        var result = new List<WorldFolder>();
        foreach (string folder in Directory.EnumerateDirectories(dir))
        {
            if (!File.Exists(System.IO.Path.Combine(folder, WorldFiles.Prefabs))) continue;
            long bytes = 0;
            // The size it adds to a bundle: the same files Write puts in.
            foreach (string file in WorldFilesIn(folder))
                bytes += new FileInfo(file).Length;
            result.Add(new WorldFolder(folder, System.IO.Path.GetFileName(folder), bytes, Directory.GetLastWriteTime(folder)));
        }
        return [.. result.OrderByDescending(w => w.Modified)];
    }

    /// <summary>The Name that goes with a display name: spaces become hyphens, characters a folder can't hold go.</summary>
    public static string DefaultName(string displayName)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (char c in displayName.Trim())
        {
            if (char.IsWhiteSpace(c)) sb.Append('-');
            else if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
        }
        return sb.ToString().TrimEnd('.', '-');
    }

    /// <summary>An error that stops a bundle with this name, or null. Name is used as a folder name.</summary>
    public static string? NameError(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "The name is empty.";
        if (name != name.Trim()) return "The name starts or ends with a space.";
        if (name.EndsWith('.')) return "The name ends with a dot.";
        if (name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return "The name has characters a folder name can't have.";
        return null;
    }

    /// <summary>A warning for a name that works but breaks the habit of the game's mods (hyphens, no spaces), or null.</summary>
    public static string? NameWarning(string name) =>
        name.Contains(' ') ? "The name has spaces. Mod folder names usually use hyphens instead." : null;

    /// <summary>
    /// Uses the library's resolved folder for each prefab. Prefabs under <paramref name="vanillaPrefabsDir"/> are
    /// counted as vanilla. Prefabs under <paramref name="localPrefabsDir"/> are bundled. Other prefabs are excluded
    /// and grouped by <paramref name="modFolders"/> or as unknown. Part markers are followed for non-vanilla prefabs.
    /// Tunnel files are looked for on the disk: they can be newer than the library, which also knows tunnels without files.
    /// </summary>
    public static BundlePlan Plan(IEnumerable<string> worldFolders, PrefabLibrary library, string vanillaPrefabsDir,
        string localPrefabsDir, IEnumerable<string> modFolders)
    {
        string? vanilla = FullFolder(vanillaPrefabsDir);
        string? local = FullFolder(localPrefabsDir);
        string? tunnels = local is null ? null : TunnelPrefabs.FolderIn(local);
        var mods = modFolders.Select(FullFolder).OfType<string>().OrderByDescending(path => path.Length).ToArray();

        var used = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string world in worldFolders)
        {
            string file = System.IO.Path.Combine(world, WorldFiles.Prefabs);
            if (!File.Exists(file)) continue;
            foreach (var prefab in WorldXml.ReadPrefabs(file))
                if (prefab.Name.Length > 0) used.Add(prefab.Name);
        }

        var bundled = new Dictionary<string, BundledPrefab>(StringComparer.OrdinalIgnoreCase);
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var vanillaSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var leftOut = new List<(string Name, string? Mod)>();
        var queue = new Queue<(string Name, bool IsPart)>(used.Select(n => (n, false)));
        var queued = new HashSet<string>(used, StringComparer.OrdinalIgnoreCase);

        while (queue.Count > 0)
        {
            var (name, isPart) = queue.Dequeue();
            bool isTunnel = TunnelPrefabs.IsPiece(name);
            if (isTunnel && tunnels is not null && TunnelPrefabs.HasFiles(tunnels, name))
            {
                bundled[name] = new BundledPrefab(name, FilesOf(tunnels, name), isPart);
                continue;
            }
            if (library.Find(name) is not { } info || isTunnel && !TunnelPrefabs.HasFiles(info.Folder, info.Name)) { missing.Add(name); continue; }
            string? folder = FullFolder(info.Folder);
            if (IsUnder(folder, vanilla)) { vanillaSeen.Add(info.Name); continue; }

            if (folder is not null && IsUnder(folder, local))
            {
                if (Directory.Exists(folder))
                    bundled[info.Name] = new BundledPrefab(info.Name, FilesOf(folder, info.Name), isPart);
                else
                    missing.Add(info.Name);
            }
            else
            {
                string? mod = mods.FirstOrDefault(root => IsUnder(folder, root));
                leftOut.Add((info.Name, mod is null ? null : Path.GetFileName(mod)));
            }
            foreach (string part in info.Markers.Select(m => m.Part).OfType<string>())
                if (queued.Add(part)) queue.Enqueue((part, true));
        }

        var groups = leftOut.GroupBy(p => p.Mod, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key is null).ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new LeftOutMod(group.Key, [.. group.Select(p => p.Name).Order(StringComparer.OrdinalIgnoreCase)]));
        return new BundlePlan([.. bundled.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)], [.. missing],
            vanillaSeen.Count, [.. groups]);
    }

    internal static string? FullFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try { return WorldFiles.NormalizeFolder(path); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    private static bool IsUnder(string? folder, string? root) =>
        folder is not null && root is not null
        && (folder.Equals(root, StringComparison.OrdinalIgnoreCase)
            || folder.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase));

    /// <summary>The save confirmation for excluded prefabs, or null when no prefabs were excluded.</summary>
    public static MessageBoxContent? LeftOutWarning(IReadOnlyList<LeftOutMod> leftOut)
    {
        if (leftOut.Count == 0) return null;
        return new("Package the maps anyway?", "Some prefabs won't be in the package.")
        {
            BoxTitle = "The package will leave out prefabs from:",
            Box = string.Join("\n", leftOut.Select(group =>
                $"{group.Label} ({group.Prefabs.Count} prefab{(group.Prefabs.Count == 1 ? "" : "s")})")),
            Body = leftOut.Any(group => group.Mod is not null) ? "Players must install the listed mods." : "",
        };
    }

    /// <summary>Every file in the prefab's folder that shares its base name (name.tts, name.xml, name.blocks.nim ...).</summary>
    private static List<string> FilesOf(string folder, string name)
    {
        string prefix = name + ".";
        return [.. Directory.EnumerateFiles(folder)
            .Where(f => System.IO.Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The text of ModInfo.xml.</summary>
    public static string ModInfoXml(BundleInfo info)
    {
        var settings = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            IndentChars = "\t",
            NewLineChars = "\r\n",
            OmitXmlDeclaration = true,
        };
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" ?>\r\n");
        using (var w = XmlWriter.Create(sb, settings))
        {
            w.WriteStartElement("xml");
            void Value(string element, string value)
            {
                w.WriteStartElement(element);
                w.WriteAttributeString("value", value);
                w.WriteEndElement();
            }
            Value("Name", info.Name);
            Value("DisplayName", info.DisplayName);
            Value("Description", info.Description);
            if (info.Author.Length > 0) Value("Author", info.Author);
            Value("Version", info.Version);
            if (info.Website.Length > 0) Value("Website", info.Website);
            if (info.SkipWithAntiCheat) Value("SkipWithAntiCheat", "true");
            w.WriteEndElement();
        }
        sb.Append("\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// Writes the zip. The data goes to a temporary file beside it and replaces <paramref name="zipPath"/> only when
    /// all of it is written; on cancel or failure that file is deleted and an old zip is left alone.
    /// </summary>
    public static void Write(string zipPath, BundleInfo info, IEnumerable<string> worldFolders, BundlePlan plan,
        string? configFolder, Action<BundleProgress>? progress, CancellationToken cancel)
    {
        if (NameError(info.Name) is { } error) throw new ArgumentException(error, nameof(info));
        var worlds = worldFolders.ToList();

        // The zip's top level is the mod folder itself, so it unzips straight into the Mods folder.
        string root = info.Name + "/";
        // (full path, entry name)
        var files = new List<(string Path, string Entry)>();
        foreach (string world in worlds)
        {
            string name = System.IO.Path.GetFileName(world.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            AddTree(files, world, WorldFilesIn(world), root + "Worlds/" + name + "/");
        }
        foreach (var prefab in plan.Prefabs)
            foreach (string file in prefab.Files)
                files.Add((file, root + PrefabsFolder + "/" + System.IO.Path.GetFileName(file)));
        if (configFolder is { Length: > 0 })
            AddTree(files, configFolder, Directory.EnumerateFiles(configFolder, "*", SearchOption.AllDirectories), root + "Config/");

        long total = files.Sum(f => new FileInfo(f.Path).Length);
        string temp = zipPath + ".partial";
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(zipPath))!);
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var modInfo = zip.CreateEntry(root + "ModInfo.xml", CompressionLevel.Optimal);
                using (var s = modInfo.Open())
                {
                    byte[] bytes = new UTF8Encoding(false).GetBytes(ModInfoXml(info));
                    s.Write(bytes);
                }

                long done = 0;
                var buffer = new byte[1 << 20];
                foreach (var (path, entryName) in files)
                {
                    cancel.ThrowIfCancellationRequested();
                    progress?.Invoke(new BundleProgress(done, total, entryName));
                    var entry = zip.CreateEntry(entryName, CompressionLevel.Fastest);
                    entry.LastWriteTime = new DateTimeOffset(File.GetLastWriteTime(path));
                    using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
                    using var output = entry.Open();
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                        done += read;
                        progress?.Invoke(new BundleProgress(done, total, entryName));
                    }
                }
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(temp, zipPath, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (IOException) { }
            throw;
        }
    }

    /// <summary>
    /// Whether a file in a world folder is one the game writes for itself when it loads the world (checksums.txt and
    /// the *_processed / *_half copies of the heightmap and splat maps). It makes them again on a player's PC, so a
    /// bundle leaves them out, as hand-made bundles do; they would roughly double its size.
    /// </summary>
    public static bool IsGameCache(string fileName)
    {
        string name = System.IO.Path.GetFileName(fileName);
        string stem = System.IO.Path.GetFileNameWithoutExtension(name);
        return name.Equals("checksums.txt", StringComparison.OrdinalIgnoreCase)
               || stem.EndsWith("_processed", StringComparison.OrdinalIgnoreCase)
               || stem.EndsWith("_half", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The files of a world folder that go into a bundle: everything except the game's cache files and the folders
    /// <see cref="WorldWriter"/> works in (<see cref="WorldWriter.StagingDir"/>, <see cref="WorldWriter.BackupDir"/>),
    /// which an interrupted export can leave behind (#77). Other sub-folders are kept.
    /// </summary>
    public static IEnumerable<string> WorldFilesIn(string folder)
    {
        string full = System.IO.Path.GetFullPath(folder);
        foreach (string file in Directory.EnumerateFiles(full))
            if (!IsGameCache(file)) yield return file;
        foreach (string dir in Directory.EnumerateDirectories(full))
        {
            string name = System.IO.Path.GetFileName(dir);
            if (name.Equals(WorldWriter.StagingDir, StringComparison.OrdinalIgnoreCase)
                || name.Equals(WorldWriter.BackupDir, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                if (!IsGameCache(file)) yield return file;
        }
    }

    private static void AddTree(List<(string, string)> files, string folder, IEnumerable<string> found, string entryRoot)
    {
        string full = System.IO.Path.GetFullPath(folder);
        foreach (string file in found.Select(System.IO.Path.GetFullPath).Order(StringComparer.OrdinalIgnoreCase))
            files.Add((file, entryRoot + System.IO.Path.GetRelativePath(full, file).Replace('\\', '/')));
    }
}
