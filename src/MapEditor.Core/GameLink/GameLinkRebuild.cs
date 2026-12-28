using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameLink;

/// <summary>
/// What the editor does after an export. Settings store it as a number: add members only at the end. The Export
/// dialog shows <see cref="NewPlaytest"/> before <see cref="Playtest"/>.
/// </summary>
public enum AfterExportAction { None, Playtest, Rebuild, NewPlaytest }

/// <summary>Editor-side preparation and progress checks for rebuilding a save.</summary>
public static class GameLinkRebuild
{
    /// <summary>The editor can wait through all three game-side rebuild steps and still read the result.</summary>
    public static TimeSpan WaitTimeout => GameLinkMenuTimeout.RebuildWait;

    /// <summary>
    /// The chunks to rebuild and their summary (#311): <paramref name="changed"/>, the chunks that exports changed
    /// since the last rebuild, grown by whole POIs from the current export folder, the edited world and
    /// <paramref name="kept"/>, a layout the game may still have loaded (#245). The game grows the same chunks by
    /// the POIs it has loaded. A folder prefabs.xml that can't be read adds no POIs: the change check then already
    /// counts the whole map (<see cref="GameLinkMapChanges.Find"/>).
    /// </summary>
    public static RebuildArea ExportArea(string folder, World world, PrefabLibrary library, GameLinkPlayer player,
        IEnumerable<(int X, int Z)> changed, IEnumerable<PrefabInstance>? kept = null)
    {
        string path = Path.Combine(folder, WorldFiles.Prefabs);
        List<PrefabInstance> previous;
        try { previous = WorldXml.ReadPrefabs(path); }
        catch (Exception ex) when (FileErrors.IsBadInput(ex) || ex is InvalidOperationException) { previous = []; }
        var bounds = Bounds(world);
        PrefabInstance[] all = [.. previous, .. kept ?? [], .. world.Prefabs];
        library.ReadTunnelPieces(all.Select(p => p.Name));
        var chunks = GameLinkRebuildArea.Grow(changed, bounds,
            all.Select(prefab => PrefabFootprint(prefab, library.Find(prefab.Name))));
        return new(chunks, GameLinkRebuildArea.Summarize(chunks, player.X, player.Z, bounds));
    }

    /// <summary>The chunks to send to the game for a rebuild, and their summary for the warning.</summary>
    public sealed record RebuildArea(HashSet<(int X, int Z)> Chunks, GameLinkRebuildArea.Summary Summary);

    /// <summary>The world's block rectangle in game coordinates.</summary>
    public static GameLinkRebuildArea.Footprint Bounds(World world)
    {
        int min = world.GridToWorld(0), max = world.GridToWorld(world.Size);
        return new(min, min, max, max);
    }

    /// <summary>Uses the prefab's corner and rotated size, or one block if its size is unknown.</summary>
    public static GameLinkRebuildArea.Footprint PrefabFootprint(PrefabInstance prefab, PrefabInfo? info)
    {
        var (x, _, z) = prefab.Position;
        var (width, depth) = info?.Footprint(prefab.Rotation) ?? (1, 1);
        return new(x, z, x + width, z + depth);
    }

    public static AfterExportAction ExportPreference(AfterExportAction? choice, bool? legacyOpen) =>
        choice is { } action && Enum.IsDefined(action) ? action :
        legacyOpen == true ? AfterExportAction.Playtest : AfterExportAction.None;

    /// <summary>
    /// Why "Rebuild changed chunks in the open save" can't be used, or null if it can. With no new edit since the last
    /// export to <paramref name="folder"/>, it still can while <paramref name="hasPending"/> says that earlier exports
    /// to the folder left chunks to rebuild (#311) or that a restore replaced the world in it (#838), see
    /// <see cref="GameLinkRebuildPending.CanNeedRebuild"/>.
    /// </summary>
    public static string? UnavailableReason(string? folder, GameInstall? install, GameLinkStatus? status,
        string? previousExportFolder = null, bool? exportHasChanges = null, GameLinkError statusError = GameLinkError.None,
        Func<string, bool>? hasPending = null)
    {
        if (install is null) return "Set the game folder to rebuild an area.";
        if (!GameLinkPlaytest.CanOpen(folder, install))
            return "Export to a world folder the game uses, such as GeneratedWorlds.";
        if (exportHasChanges == false && WorldFiles.SameFolder(folder!, previousExportFolder) &&
            hasPending?.Invoke(folder!) != true)
            return "There are no map changes since the last export to this folder.";
        if (status is null)
            return GameLinkWorld.ModMismatchText(statusError, install.MajorVersion) ?? "Start the game with Gnostic Game Link to rebuild an area.";
        if (status.State == GameLinkState.Remote)
            return "Host the save to rebuild an area.";
        if (status.State != GameLinkState.Ready || status.Player is null ||
            !GameLinkOpenRequest.IsFolderName(status.Save))
            return "Enter a save and wait for the player to spawn.";
        if (!Same(status.World, Path.GetFileName(folder)!))
            return "The current save uses a different world.";
        if (!status.Hosting) return "Host the save to rebuild an area.";
        if (status.OtherPlayers) return "All other players must leave the save first.";
        if (status.Operation?.State is "leaving" or "opening" or "rebuilding")
            return "Wait for the current Game Link operation to finish.";
        return null;
    }

    /// <summary>Whether <paramref name="save"/> is the playtest save that export makes for <paramref name="world"/>.</summary>
    public static bool IsPlaytestSave(string world, string save) => Same(save, GameLinkPlaytest.SaveName(world));

    /// <summary>
    /// The warning before a rebuild of the save in <paramref name="status"/>. Cancel is the default if either
    /// caution applies.
    /// </summary>
    public static RebuildWarning Warning(GameLinkStatus status, GameLinkRebuildArea.Summary summary,
        int backupsToKeep, string? userDataRoot = null)
    {
        int kept = GameLinkClient.RebuildBackups(backupsToKeep, status.ModVersion);
        bool playtest = IsPlaytestSave(status.World, status.Save);
        var cautions = new List<string>();
        if (summary.IsMostOfMap)
            cautions.Add($"This rebuilds most of the map: {summary.ChunkCount:N0} of its {summary.MapChunkCount:N0} chunks.");
        if (!playtest)
            cautions.Add($"'{status.Save}' is not the playtest save. ITS BASES AND LOOT WILL BE LOST!");

        string where = summary.AreaCount == 1
            ? summary.FarthestMetres == 0
                ? "1 area around the player"
                : $"1 area, {summary.FarthestMetres:N0} m from the player"
            : $"{summary.AreaCount:N0} areas, the farthest {summary.FarthestMetres:N0} m from the player";
        string backupFolder = GameLinkSaveBackup.WorldDirectory(userDataRoot ?? GameUserData.Default.Root, status.World);

        return new(
            cautions,
            $"Rebuild {summary.ChunkCount:N0} {(summary.ChunkCount == 1 ? "chunk" : "chunks")}?",
            status.Save,
            where,
            "Player buildings, loot, bedrolls and land claims will be lost.",
            "Vehicles and dropped backpacks may also be removed.",
            "POIs reset, including their sleeping enemies.",
            "Trees and rocks regenerate as they would in a new save.",
            "All other chunks stay unchanged.",
            "Game Link backs up the save before rebuilding.",
            kept == 1 ? "It keeps only the " : "It keeps the ",
            kept == 1 ? "last backup" : $"last {kept} backups",
            " of each save.",
            [
                $"The game saves '{status.Save}', goes to the main menu, and loads the same save again.",
                "The rebuilt chunks are the chunks that your map changes touch since the last rebuild, and all of each " +
                "point of interest on them. The game makes them again from the exported world files.",
                $"Backups are in {backupFolder}.",
            ],
            CancelIsDefault: !playtest || summary.IsMostOfMap,
            BackupsKept: kept);
    }

    public const string RebuiltChunksHeading = "In the rebuilt chunks";
    public const string AutomaticBackupHeading = "Automatic backup";
    public const string DetailsHeading = "Details";

    /// <summary>
    /// The rebuild warning in parts for the dialog and the clipboard.
    /// </summary>
    public sealed record RebuildWarning(
        IReadOnlyList<string> Cautions,
        string Heading,
        string SaveName,
        string Where,
        string Lost,
        string MayBeRemoved,
        string PoiReset,
        string TreesAndRocksReset,
        string Unchanged,
        string Backup,
        string BackupRetentionPrefix,
        string BackupRetentionEmphasis,
        string BackupRetentionSuffix,
        IReadOnlyList<string> Details,
        bool CancelIsDefault,
        int BackupsKept)
    {
        /// <summary>The whole warning as plain text, for the clipboard.</summary>
        public string ToText()
        {
            return string.Join("\n\n", [
                $"{Heading}\n{SaveName}\n{Where}",
                .. Cautions,
                $"{RebuiltChunksHeading}\n{Lost}\n{MayBeRemoved}\n{PoiReset}\n{TreesAndRocksReset}\n{Unchanged}",
                $"{AutomaticBackupHeading}\n{Backup}\n{BackupRetentionPrefix}{BackupRetentionEmphasis}{BackupRetentionSuffix}",
                $"{DetailsHeading}\n{string.Join("\n", Details)}",
            ]);
        }
    }

    public static bool IsSameSave(GameLinkStatus first, GameLinkStatus second) =>
        Same(first.World, second.World) && Same(first.Save, second.Save);

    public static GameLinkWaitResult Wait(GameLinkStatus? status, string world, string save, string id, bool timedOut)
    {
        if (status?.Operation is { Kind: "rebuild" } op && op.Id == id)
        {
            if (op.State == "failed") return new(GameLinkWaitState.Failed, op.Reason) { Backup = op.Backup };
            if (op.State == "blocked") return new(GameLinkWaitState.Blocked, op.Reason) { Backup = op.Backup };
            if (op.State == "done" && status is { State: GameLinkState.Ready, Hosting: true } &&
                Same(status.World, world) && Same(status.Save, save))
                return new(GameLinkWaitState.Rebuilt) { Chunks = op.Chunks, Backup = op.Backup };
        }
        return new(timedOut ? GameLinkWaitState.TimedOut : GameLinkWaitState.Waiting);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
