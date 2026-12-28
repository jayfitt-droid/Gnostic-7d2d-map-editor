using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.IO;

public sealed class WorldWriteOptions
{
    /// <summary>Allow writing into a folder that already has files (derived caches are deleted).</summary>
    public bool Overwrite { get; init; }

    /// <summary>A main.ttw template for a world with a missing, incompatible or wrong level file.</summary>
    public byte[]? LevelTemplate { get; init; }

    /// <summary>The target install, used to check and find a compatible main.ttw.</summary>
    public GameInstall? Install { get; init; }

    /// <summary>
    /// Give main.ttw a new world GUID, and keep it in the world for later saves. Use this when saving as a
    /// new world, so the copy and the original are not the same world to the game. A destination folder that already
    /// has a main.ttw for the same game version and format, or a wrong one, keeps its own world GUID instead (#593).
    /// </summary>
    public bool NewLevelGuid { get; init; }

    /// <summary>Use the world's existing main.ttw when saving back to a world folder, unless the game shows no ground with it.</summary>
    public bool PreserveExistingLevel { get; init; }

    /// <summary>Write the world's main.ttw exactly as it is, also a wrong one.</summary>
    public bool CopyLevel { get; init; }

    /// <summary>
    /// The prefabs the game will load, used to write every prefab at ground level with the YOffset the game will add
    /// (see <see cref="GroundLevel"/>). Without it, only prefabs read at ground level are written that way.
    /// </summary>
    public PrefabLibrary? Prefabs { get; init; }
}

/// <summary>
/// Writes a <see cref="World"/> as a game world folder the game can load and process. Everything is written to a
/// staging folder first; only when that has all succeeded are the files swapped into the destination, with the old
/// ones kept aside and put back if the swap fails. If rollback fails, the backup is kept for recovery.
/// </summary>
public static class WorldWriter
{
    /// <summary>Sub-folders the writer uses inside the destination while it works; removed when it's done.</summary>
    public const string StagingDir = ".mapeditor-staging", BackupDir = ".mapeditor-backup";

    /// <summary>
    /// Put in <see cref="BackupDir"/> once every new file is in place: a backup with it holds only replaced files and
    /// can be deleted. A backup without it is from a write that stopped part way and may hold the only copies of the
    /// world's files (#72).
    /// </summary>
    public const string BackupDoneMarker = "export-finished.txt";

    /// <summary>Refuses a folder that already has files in it, as <see cref="Write"/> does without <see cref="WorldWriteOptions.Overwrite"/>.</summary>
    public static void CheckEmpty(string folder)
    {
        folder = WorldFiles.NormalizeFolder(folder);
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any(e => !IsOwnDir(e)))
            throw new IOException($"'{folder}' is not empty.");
    }

    public static void Write(World world, string folder, WorldWriteOptions? options = null)
    {
        options ??= new WorldWriteOptions();
        folder = WorldFiles.NormalizeFolder(folder);

        // Check everything that can be checked before the destination is touched.
        foreach (var name in world.ExtraFiles.Keys)
            if (!WorldFiles.IsSafeExtraName(name))
                throw new InvalidOperationException($"The world has an extra file named '{name}', which can't be written into a world folder.");
        byte[] level = ChooseLevel(world, folder, options);

        bool created = !Directory.Exists(folder);
        if (!options.Overwrite) CheckEmpty(folder);
        CheckOldBackup(Path.Combine(folder, BackupDir));
        Directory.CreateDirectory(folder);

        // A staging folder left by an earlier write that was cut off (the editor closed or crashed) only holds new
        // files, so it is ours to clear.
        string stage = Path.Combine(folder, StagingDir);
        try
        {
            DeleteDir(stage);
            Directory.CreateDirectory(stage);
            Commit(folder, stage, WriteFiles(world, stage, level, options.Prefabs));
        }
        catch
        {
            TryDeleteDir(stage);
            if (created) TryDeleteDir(folder);
            throw;
        }
        TryDeleteDir(stage);
        world.ExtraFiles[WorldFiles.Level] = level;
    }

    private static byte[] ChooseLevel(World world, string folder, WorldWriteOptions options)
    {
        byte[]? existing = world.ExtraFiles.GetValueOrDefault(WorldFiles.Level);
        if (existing is not null && options.CopyLevel) return existing;
        if (!LevelFile.ShowsNoGround(existing)) return LevelFile.WithFolderGuid(ChooseLevelBytes(existing, options), folder);

        byte[] level = NewLevel(options);
        string? guid = LevelFile.ReadWorldGuid(folder, level, existing);
        return LevelFile.WithGuidIfAny(level, guid ?? (options.NewLevelGuid ? null : LevelFile.GetWorldGuid(existing)));
    }

    private static byte[] ChooseLevelBytes(byte[]? existing, WorldWriteOptions options)
    {
        if (existing is not null && options.PreserveExistingLevel) return existing;
        if (existing is not null && !LevelFile.NeedsCompatibleTemplate(existing, options.Install))
            return options.NewLevelGuid ? LevelFile.WithNewGuid(existing) : existing;
        return NewLevel(options);
    }

    private static byte[] NewLevel(WorldWriteOptions options)
    {
        byte[]? template = options.LevelTemplate;
        if (template is null || LevelFile.ShowsNoGround(template) || LevelFile.NeedsCompatibleTemplate(template, options.Install))
            template = options.Install is null ? null : LevelFile.LoadTemplate(options.Install);
        if (template is null)
            throw new InvalidOperationException("The world needs a compatible main.ttw from a world generated by this game version.");
        return LevelFile.WithNewGuid(template);
    }

    private static bool IsOwnDir(string path) =>
        Path.GetFileName(path) is StagingDir or BackupDir && Directory.Exists(path);

    /// <summary>
    /// Clears a backup an earlier write finished with (or an empty one). Refuses to go on when one is from a write
    /// that stopped part way: its files may be the only copies of the world's original files (#72).
    /// </summary>
    private static void CheckOldBackup(string backup)
    {
        if (!Directory.Exists(backup)) return;
        if (File.Exists(Path.Combine(backup, BackupDoneMarker)) || !Directory.EnumerateFileSystemEntries(backup).Any())
        {
            DeleteDir(backup);
            return;
        }
        throw new IOException(
            $"An earlier export to this world stopped before it finished. The world's original files are in '{backup}'. "
            + "Move them back into the world folder, or delete that folder if you don't need them, then export again.");
    }

    /// <summary>Writes every file of the world into <paramref name="folder"/>; returns their names.</summary>
    private static HashSet<string> WriteFiles(World world, string folder, byte[] level, PrefabLibrary? prefabs)
    {
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string P(string file)
        {
            written.Add(file);
            return Path.Combine(folder, file);
        }

        HeightRaw.Write(P(WorldFiles.Height), world.Height);
        WorldXml.WriteMapInfo(P(WorldFiles.MapInfo), world.MapInfo, world.Size);
        WorldXml.WritePrefabs(P(WorldFiles.Prefabs), world.Prefabs, prefabs);
        WorldXml.WriteSpawns(P(WorldFiles.Spawns), world.Spawns);

        foreach (string file in LayerFiles)
        {
            if (Passthrough.Applies(world, file)) WritePassthrough(world, file, P);
            else if (LayerImage(world, file) is { } layer)
                Png.WriteRows(P(file), layer.Width, layer.Height, PngPixelFormat.Rgba8, layer.Rows);
        }

        foreach (var (name, bytes) in world.ExtraFiles)
            if (!name.Equals(WorldFiles.Level, StringComparison.OrdinalIgnoreCase)) File.WriteAllBytes(P(name), bytes);
        File.WriteAllBytes(P(WorldFiles.Level), level);
        return written;
    }

    /// <summary>The layer images the writer writes, in the order it writes them.</summary>
    internal static readonly string[] LayerFiles = [WorldFiles.Biomes, WorldFiles.Roads, WorldFiles.Water, WorldFiles.Radiation];

    /// <summary>
    /// The size and top-down RGBA rows of the layer image <paramref name="file"/> as <see cref="Write"/> writes it, or
    /// null if the world has no such layer and the file is not written.
    /// </summary>
    internal static (int Width, int Height, Png.RowSource Rows)? LayerImage(World world, string file)
    {
        if (Passthrough.Applies(world, file))
        {
            var image = world.PassthroughImages[file];
            return (image.Width, image.Height, (y, row) => image.Pixels.AsSpan(y * image.Width * 4, image.Width * 4).CopyTo(row));
        }
        return file switch
        {
            WorldFiles.Biomes when world.Biomes is { } biomes => (biomes.Indices.Width, biomes.Indices.Height,
                (y, row) => LayerImages.EncodeBiomesRow(biomes, y, row)),
            WorldFiles.Roads when world.Roads is { } roads => (roads.Width, roads.Height,
                (y, row) => LayerImages.EncodeRoadsRow(roads, y, row)),
            WorldFiles.Water when world.Water is { } water => (water.Width, water.Height,
                (y, row) => LayerImages.EncodeWaterRow(water, y, row)),
            WorldFiles.Radiation when world.Radiation is { } radiation => (radiation.Width, radiation.Height,
                (y, row) => LayerImages.EncodeRadiationRow(radiation, y, row)),
            _ => null,
        };
    }

    private static void WritePassthrough(World world, string file, Func<string, string> path)
    {
        var image = world.PassthroughImages[file];
        Png.WriteRgba(path(file), image.Width, image.Height, image.Pixels);
    }

    /// <summary>
    /// Moves the staged files into <paramref name="folder"/>. The files they replace, any layer file the world no
    /// longer has, and the game's stale caches are moved aside first and deleted at the end; if any move fails,
    /// everything is moved back as it was. If something can't be moved back, the backup is kept and the error names it.
    /// </summary>
    private static void Commit(string folder, string stage, HashSet<string> written)
    {
        // Write checked that any old backup was safe to clear and cleared it.
        string backup = Path.Combine(folder, BackupDir);
        Directory.CreateDirectory(backup);
        var setAside = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var placed = new List<string>();
        try
        {
            foreach (var file in Directory.GetFiles(folder))
            {
                string name = Path.GetFileName(file);
                // Stale caches would make the game skip reprocessing (it checks checksums.txt).
                if (!written.Contains(name) && !WorldFiles.Modelled.Contains(name) && !WorldFiles.IsDerived(name)) continue;
                Move(file, Path.Combine(backup, name));
                setAside.Add(name);
            }
            foreach (var name in written)
            {
                Move(Path.Combine(stage, name), Path.Combine(folder, name));
                placed.Add(name);
            }
        }
        catch (Exception ex)
        {
            bool removedNewFiles = true;
            foreach (var name in placed)
                if (!setAside.Contains(name))
                    removedNewFiles &= TryMove(Path.Combine(folder, name), Path.Combine(stage, name));
            bool restored = true;
            foreach (var name in setAside) restored &= TryMove(Path.Combine(backup, name), Path.Combine(folder, name));
            if (!restored)
                throw new WorldWriteIncompleteException(
                    $"The export failed ({ex.Message}), and some of the world's original files could not be put back. "
                    + $"They are in '{backup}'. Move them back into the world folder before you export again.", ex);
            if (!removedNewFiles)
                throw new WorldWriteIncompleteException(
                    $"The export failed ({ex.Message}), and some new files could not be removed from '{folder}'.", ex);
            TryDeleteDir(backup);
            throw;
        }
        // From here the backup only holds replaced files; mark it so a backup left by a failed delete is cleared next time.
        try
        {
            File.WriteAllBytes(Path.Combine(backup, BackupDoneMarker), []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The delete below usually removes the backup anyway.
        }
        TryDeleteDir(backup);
    }

    private static void DeleteDir(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
    }

    private static void TryDeleteDir(string path)
    {
        try
        {
            DeleteDir(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the next write clears it.
        }
    }

    /// <summary>For tests: moves to a path this returns true for fail, as a locked file would. Per async flow, so parallel tests don't see it.</summary>
    internal static readonly AsyncLocal<Func<string, bool>?> FailMovesTo = new();

    private static void Move(string from, string to, bool overwrite = false)
    {
        if (FailMovesTo.Value?.Invoke(to) == true) throw new IOException($"Test: can't move to '{to}'.");
        File.Move(from, to, overwrite);
    }

    /// <summary>Moves a file back, replacing the staged version if necessary. Returns false if the move fails.</summary>
    private static bool TryMove(string from, string to)
    {
        try
        {
            Move(from, to, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
