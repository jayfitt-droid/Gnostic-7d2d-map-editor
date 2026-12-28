using MapEditor.Core.GameData;

namespace MapEditor.Core.GameLink;

public enum GameLinkWaitState { Waiting, AtMenu, Teleport, Blocked, Failed, TimedOut, Rebuilt, GameClosed }

/// <summary>Counts status requests that failed in a row, to tell that the game closed during a wait.</summary>
public sealed class GameLinkMissedReplies
{
    /// <summary>The number of failed status replies in a row after which the game counts as closed.</summary>
    public const int Limit = 3;

    private int _missed;

    /// <summary>Records a status reply. Returns true once <see cref="Limit"/> replies in a row have failed.</summary>
    public bool Record(bool replied)
    {
        _missed = replied ? 0 : _missed + 1;
        return _missed >= Limit;
    }
}

public readonly record struct GameLinkWaitResult(GameLinkWaitState State, string Reason = "")
{
    public int Chunks { get; init; }

    /// <summary>The folder with the save's backup that a rebuild made, or empty if it made none (#290).</summary>
    public string Backup { get; init; } = "";
}

/// <summary>The result of <see cref="GameLinkPlaytest.StartNew"/>.</summary>
/// <param name="Folder">The playtest save folder.</param>
/// <param name="Backup">
/// The backup folder, or null if there was no save, the backup failed, or a cancel stopped it before it was complete.
/// </param>
/// <param name="Error">Why the save is not deleted, with the folder and the cause, or null if the save is gone.</param>
/// <param name="Problems">Old backups that could not be deleted. The new save can still start.</param>
public sealed record GameLinkPlaytestReset(string Folder, string? Backup, string? Error, IReadOnlyList<string> Problems)
{
    /// <summary>
    /// A cancel stopped the step before it deleted anything: the save and the old backups did not change. A complete
    /// new backup can stay, in <see cref="Backup"/>, if the cancel came just after it was made.
    /// </summary>
    public bool Cancelled { get; init; }
}

/// <summary>Targets and progress checks for opening an exported world.</summary>
public static class GameLinkPlaytest
{
    public static bool CanOpen(string? folder, GameInstall? install) =>
        install is not null && IsWorldFolder(folder, install.UserData.GeneratedWorldsDir,
            install.WorldsDir, install.ModsDir, install.UserData.ModsDir);

    internal static bool IsWorldFolder(string? folder, string generatedWorlds, string? gameWorlds,
        string? gameMods, string? userMods)
    {
        if (string.IsNullOrWhiteSpace(folder)) return false;
        string full;
        try { full = Normalize(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException) { return false; }
        if (Path.GetDirectoryName(full) is not { } parent || !GameLinkOpenRequest.IsFolderName(Path.GetFileName(full)))
            return false;
        if (IsRoot(parent, generatedWorlds) || IsRoot(parent, gameWorlds)) return true;
        if (!Same(Path.GetFileName(parent), "Worlds") || Path.GetDirectoryName(parent) is not { } mod ||
            Path.GetDirectoryName(mod) is not { } mods)
            return false;
        return IsRoot(mods, gameMods) || IsRoot(mods, userMods);

        static bool IsRoot(string path, string? root) => root is not null && Same(path, Normalize(root));
        static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    public static string SaveName(string world)
    {
        // This suffix is part of the save folder name and is never translated.
        const string suffix = " Playtest";
        string name = new string(world.Where(GameLinkOpenRequest.IsFolderNameCharacter).ToArray()).Trim().TrimEnd('.');
        if (name.Length > 255 - suffix.Length)
        {
            int length = 255 - suffix.Length;
            if (char.IsHighSurrogate(name[length - 1])) length--;
            name = name[..length].TrimEnd();
        }
        return name.Length == 0 ? "Playtest" : name + suffix;
    }

    /// <summary>
    /// The playtest save's folder for <paramref name="world"/>: <c>{savesDirectory}\{world}\{world} Playtest</c>.
    /// </summary>
    /// <exception cref="ArgumentException">The world name is not a folder name, so the folder could be elsewhere.</exception>
    public static string SaveDirectory(string savesDirectory, string world)
    {
        if (!GameLinkOpenRequest.IsFolderName(world))
            throw new ArgumentException($"'{world}' is not a world folder name.", nameof(world));
        string saves = Path.TrimEndingDirectorySeparator(Path.GetFullPath(savesDirectory));
        string worldDirectory = Path.GetFullPath(Path.Combine(saves, world));
        string folder = Path.GetFullPath(Path.Combine(worldDirectory, SaveName(world)));
        if (!Same(Path.GetDirectoryName(worldDirectory) ?? "", saves) || !Same(Path.GetDirectoryName(folder) ?? "", worldDirectory) ||
            !Same(Path.GetFileName(folder), SaveName(world)))
            throw new ArgumentException($"'{world}' does not give a playtest save folder in '{saves}'.", nameof(world));
        return folder;
    }

    /// <summary>True if the playtest save of <paramref name="world"/> has a folder in <paramref name="savesDirectory"/>.</summary>
    public static bool SaveExists(string savesDirectory, string world) =>
        GameLinkOpenRequest.IsFolderName(world) && Directory.Exists(SaveDirectory(savesDirectory, world));

    /// <summary>
    /// Backs up the playtest save of <paramref name="world"/> and then deletes it, so that the game makes a new save
    /// from the exported world (#373). The backup goes to the same folder as a rebuild's backup (#290), and the newest
    /// <paramref name="keep"/> backups of the save stay (#777). Only the playtest save folder is deleted, and
    /// only after its backup is complete. Call it only while the save files are closed: the game is closed or at the main menu.
    /// </summary>
    /// <param name="cancel">
    /// Stops the step before it deletes old backups or the save, and returns a result with
    /// <see cref="GameLinkPlaytestReset.Cancelled"/>: the save stays, the old backups stay, and no incomplete backup
    /// stays. A cancel after that has no effect, so a cancel never leaves the save partly deleted.
    /// </param>
    /// <exception cref="ArgumentException">The world name is not a folder name.</exception>
    public static GameLinkPlaytestReset StartNew(string world, DateTime time, int keep, CancellationToken cancel = default,
        GameUserData? userData = null)
    {
        userData ??= GameUserData.Default;
        return StartNew(userData.SavesDir, userData.Root, world, time, keep, cancel);
    }

    /// <inheritdoc cref="StartNew(string, DateTime, int, CancellationToken, GameUserData?)"/>
    /// <param name="savesDirectory">The game's saves folder, normally <c>%APPDATA%\7DaysToDie\Saves</c>.</param>
    /// <param name="userDataRoot">The game's user data folder, which holds <c>GnosticGameLink\Backups</c>.</param>
    /// <param name="copied">Called after each file of the save is copied to the backup.</param>
    internal static GameLinkPlaytestReset StartNew(string savesDirectory, string userDataRoot, string world, DateTime time,
        int keep, CancellationToken cancel = default, Action<string>? copied = null)
    {
        string folder = SaveDirectory(savesDirectory, world);
        if (cancel.IsCancellationRequested) return new(folder, null, null, []) { Cancelled = true };
        if (!Directory.Exists(folder)) return new(folder, null, null, []);

        string save = SaveName(world);
        string worldDirectory;
        string backup;
        try
        {
            worldDirectory = GameLinkSaveBackup.WorldDirectory(userDataRoot, world);
            backup = GameLinkSaveBackup.Create(folder, worldDirectory, save, time, cancel, copied);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return new(folder, null, null, []) { Cancelled = true };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new(folder, null, $"Could not make a backup of the playtest save '{folder}', so the editor did not delete it: {ex.Message}", []);
        }

        // The last point at which a cancel changes nothing: next, old backups and then the save are deleted.
        if (cancel.IsCancellationRequested) return new(folder, backup, null, []) { Cancelled = true };
        List<string> problems;
        try
        {
            problems = GameLinkSaveBackup.RemoveOld(worldDirectory, save, keep, Path.GetFileName(backup));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problems = [$"Could not delete the old backups of '{save}': {ex.Message}"];
        }

        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(folder, backup, $"Could not delete the old playtest save '{folder}': {ex.Message} Its backup is in '{backup}'.", problems);
        }
        return new(folder, backup, null, problems);
    }

    /// <summary>Checks whether New Game can enter the full save name without changing it.</summary>
    public static bool CanEnterSaveName(string save) =>
        save.Length is > 0 and <= 50 && save[0] != '.' && save[^1] != '.' && save.Trim() == save &&
        save.All(c => c is >= '\u0100' or >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or ' ' or '.');

    /// <summary>Accepts the menu only once the corresponding leave operation reaches it.</summary>
    public static GameLinkWaitResult WaitForMenu(GameLinkStatus? status, string id, bool timedOut)
    {
        if (status?.Operation is { Kind: "leave" } op && op.Id == id)
        {
            if (op.State == "failed") return new(GameLinkWaitState.Failed, op.Reason);
            if (op.State == "at_menu" && status.State == GameLinkState.Menu) return new(GameLinkWaitState.AtMenu);
        }
        return Pending(timedOut);
    }

    /// <summary>Allows teleport only after the target save is ready and its open operation, if sent, is done.</summary>
    public static GameLinkWaitResult WaitForSave(GameLinkStatus? status, string world, string save, string? id, bool timedOut)
    {
        var op = status?.Operation;
        bool matchingOpen = id is not null && op is { Kind: "open" } && op.Id == id;
        if (matchingOpen && op!.State == "failed") return new(GameLinkWaitState.Failed, op.Reason);
        if (matchingOpen && op!.State == "blocked") return new(GameLinkWaitState.Blocked, op.Reason);
        if (id is null && status is { State: GameLinkState.Menu, Blocked: { } blocked } &&
            Same(blocked.World, world) && Same(blocked.Save, save))
            return new(GameLinkWaitState.Blocked, blocked.Reason);
        if (status is { Hosting: true, State: GameLinkState.Ready } && Same(status.World, world) && Same(status.Save, save) &&
            (id is null ? op?.State is not ("leaving" or "opening" or "rebuilding") : matchingOpen && op!.State == "done"))
            return new(GameLinkWaitState.Teleport);
        return Pending(timedOut);
    }

    private static GameLinkWaitResult Pending(bool timedOut) =>
        new(timedOut ? GameLinkWaitState.TimedOut : GameLinkWaitState.Waiting);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
