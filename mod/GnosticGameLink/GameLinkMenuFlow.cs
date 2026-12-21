using MapEditor.Core.GameLink;
using Platform;
using UnityEngine;
using Step = MapEditor.Core.GameLink.GameLinkMenuTimeout.Step;

namespace GnosticGameLink;

/// <summary>Advances one menu operation at a time on Unity's main thread.</summary>
internal sealed partial class GameLinkMenuFlow
{
    private readonly GameLinkMenuTimeout timeout = new();
    private World? leavingWorld;
    private GameLinkOpenRequest? target;
    private GameLinkRebuildRequest? rebuild;
    private (string World, string Save, SaveLocation Location, GameLinkRebuildArea.Footprint[] Prefabs)? leftSave;
    private XUiC_SavegamesList.ListEntry? selected;
    private XUiC_SavegamesList.ListEntry? blockedEntry;
    private Step step = Step.Idle;
    private string id = "";
    private string kind = "";
    private string state = "";
    private string reason = "";
    private int chunks;
    private string backup = "";
    private int backupsToKeep;
    private Task<(string Folder, List<string> Problems)>? backupTask;

    public bool Busy => step != Step.Idle;
    public object? Operation => id.Length == 0 ? null : new { id, kind, state, reason, chunks, backup };

    public string Leave(GameManager game, World world)
    {
        if (LeaveRefusal(game, world) is { } refusal)
            return GameLinkReply.Error(refusal, "The game cannot leave this save right now.");
        leavingWorld = world;
        leftSave = null;
        return Begin(GameLinkProtocol.CreateOperationId(), "leave", "leaving", Step.Disconnect);
    }

    public string Open(string requestId)
    {
        string? error = GameLinkOpenRequest.Take(GameLinkProtocol.RequestDirectory, requestId, DateTimeOffset.UtcNow, out target);
        if (error != null)
            return GameLinkReply.Error(error, "The open request is missing, invalid or expired.");
        leftSave = null;
        return Begin(requestId, "open", "opening", Step.OpenPage);
    }

    public string Rebuild(string requestId, int keep)
    {
        string? error = GameLinkRebuildRequest.Take(GameLinkProtocol.RequestDirectory, requestId,
            DateTimeOffset.UtcNow, out var request);
        if (error != null)
            return GameLinkReply.Error(error, "The rebuild request is missing, invalid or expired.");
        if (state != "at_menu" || leftSave is not { } previous ||
            !Same(request!.World, previous.World) || !Same(request.Save, previous.Save))
            return GameLinkReply.Error("save_not_found", "The game did not just leave this save.");
        rebuild = request;
        target = new(request.World, request.Save, create: false);
        string reply = Begin(requestId, "rebuild", "rebuilding", Step.Backup);
        backupsToKeep = keep;
        return reply;
    }

    private string Begin(string operationId, string operationKind, string progress, Step firstStep)
    {
        id = operationId;
        kind = operationKind;
        state = progress;
        reason = "";
        chunks = 0;
        backup = "";
        backupsToKeep = GameLinkSaveBackup.DefaultKeep;
        backupTask = null;
        blockedEntry = null;
        Enter(firstStep);
        return GameLinkReply.Accepted(id);
    }

    private void Enter(Step next)
    {
        step = next;
        timeout.Enter(step, Time.realtimeSinceStartup);
    }

    private void Finish(string progress, string failure = "")
    {
        if (kind is "leave" or "open")
        {
            string detail = failure.Length == 0 ? "" : $" reason={failure}";
            Log.Out($"[Gnostic Game Link] {kind.ToUpperInvariant()} id={id} {state} -> {progress}{detail}");
        }
        state = progress;
        reason = failure;
        step = Step.Idle;
        leavingWorld = null;
        target = null;
        rebuild = null;
        if (progress != "at_menu") leftSave = null;
        selected = null;
#if !GAME2
        saveStorage = null;
#endif
        backupTask = null;
    }

    public void Update()
    {
        try
        {
            var game = GameManager.Instance;
            if (!Busy)
            {
                if (game?.World != null) leftSave = null;
                return;
            }
            if (timeout.Expired(Time.realtimeSinceStartup))
            {
                Finish("failed", "timeout");
                return;
            }

            switch (step)
            {
                case Step.Disconnect:
                    if (LeaveRefusal(game, leavingWorld!) is { } refusal)
                        Finish("failed", refusal);
                    else
                    {
                        var cache = leavingWorld!.ChunkCache;
                        leftSave = (GamePrefs.GetString(EnumGamePrefs.GameWorld), GamePrefs.GetString(EnumGamePrefs.GameName),
                            SaveLocation.Current,
                            GameLinkChunkRebuild.Prefabs(cache.ChunkProvider));
                        game.Disconnect();
                        Enter(Step.WaitForMenu);
                    }
                    break;
                case Step.WaitForMenu:
                    if (UsableMenu() != null) Finish("at_menu");
                    break;
                case Step.Backup:
                    BackUpSave();
                    break;
                case Step.OpenPage:
                    OpenPage(target!);
                    break;
                case Step.SelectTarget:
                    SelectTarget(target!);
                    break;
                case Step.PressStart:
                    PressStart(target!);
                    break;
                case Step.WaitForSave:
                case Step.WaitForReturn:
                    FinishWhenReady(game);
                    break;
            }
        }
        catch (Exception ex)
        {
            // Keep the listener available if the game rejects a menu action.
            Log.Warning($"[Gnostic Game Link] Menu operation failed: {ex}");
            if (Busy) Finish("failed", rebuild != null && step is (Step.WaitForSave or Step.WaitForReturn)
                ? "reset_failed" : "failed");
        }
    }

    private void FinishWhenReady(GameManager game)
    {
        var world = game.World;
        var player = world?.GetPrimaryPlayer();
        if (!ConnectionManager.Instance.IsServer || game.IsStartingGame ||
            player == null || !player.IsSpawned() || player.IsDead() ||
            !Same(GamePrefs.GetString(EnumGamePrefs.GameWorld), target!.World) ||
            !Same(GamePrefs.GetString(EnumGamePrefs.GameName), target.Save))
            return;
        if (rebuild is null || step == Step.WaitForReturn)
        {
            Finish("done");
            return;
        }
        if (HasOtherPlayers(world!))
        {
            Finish("failed", "players");
            return;
        }
        if (!leftSave!.Value.Location.IsCurrent)
        {
            Finish("failed", "save_not_found");
            return;
        }
        chunks = GameLinkChunkRebuild.Run(game, world!, player, rebuild, leftSave.Value.Prefabs);
        if (chunks > 0)
            Enter(Step.WaitForReturn);
        else
            Finish("failed", "reset_failed");
    }

    /// <summary>
    /// Copies the save that the game just left to the Game Link backup folder, on a worker thread so the game does not
    /// stop. The save files are closed at the main menu. If the copy fails, the rebuild stops before the save opens.
    /// </summary>
    private void BackUpSave()
    {
        if (backupTask == null)
        {
            var (world, save, location, _) = leftSave!.Value;
            string saveDirectory = location.DirectoryFor(world, save);
#if GAME2
            string userDataRoot = GameIO.GetUserGameDataDir();
#else
            // Use the launch profile's root regardless of the game's save storage setting.
            string userDataRoot = GameIO.GetDeviceLocalUserGameDataDir();
#endif
            var time = DateTime.Now;
            int keep = backupsToKeep;
            backupTask = Task.Run(() =>
            {
                string worldDirectory = GameLinkSaveBackup.WorldDirectory(userDataRoot, world);
                string folder = GameLinkSaveBackup.Create(saveDirectory, worldDirectory, save, time);
                return (folder, GameLinkSaveBackup.RemoveOld(worldDirectory, save, keep, Path.GetFileName(folder)));
            });
            return;
        }
        if (!backupTask.IsCompleted) return;

        var task = backupTask;
        backupTask = null;
        if (task.Status != TaskStatus.RanToCompletion)
        {
            string error = task.Exception?.GetBaseException().Message ?? "The copy was cancelled.";
            Log.Error($"[Gnostic Game Link] REBUILD id={id} could not back up the save, so nothing was rebuilt: {error}");
            Finish("failed", "backup_failed");
            return;
        }
        backup = task.Result.Folder;
        Log.Out($"[Gnostic Game Link] REBUILD id={id} backed up the save to {backup}");
        foreach (string problem in task.Result.Problems)
            Log.Warning($"[Gnostic Game Link] {problem}");
        Enter(Step.OpenPage);
    }

    public static bool HasOtherPlayers(World world) =>
        ConnectionManager.Instance.ClientCount() > 0 || world.GetLocalPlayers().Count > 1;

    private static string? LeaveRefusal(GameManager game, World world)
    {
        var connection = ConnectionManager.Instance;
        if (game == null || game.World != world || connection == null || !connection.IsServer)
            return "not_ready";
        if (HasOtherPlayers(world)) return "players";
        if (!game.IsSafeToDisconnect() || SaveInProgress(world)) return "busy";
        return null;
    }

    private static bool SaveInProgress(World world)
    {
        if (world.ChunkCache.ChunkProvider is not ChunkProviderGenerateWorld provider ||
            provider.m_RegionFileManager is not { } region)
            return false;

        // The region writer holds saveLock during a write and takes the queue locks inside it.
        if (!Monitor.TryEnter(region.saveLock)) return true;
        try
        {
            lock (region.chunkMemoryStreamsToSave)
                if (region.chunkMemoryStreamsToSave.Count != 0) return true;
            lock (region.chunksToSave)
                return region.chunksToSave.Count != 0;
        }
        finally
        {
            Monitor.Exit(region.saveLock);
        }
    }

    private static LocalPlayerUI? UsableMenu()
    {
        var game = GameManager.Instance;
        var connection = ConnectionManager.Instance;
        var ui = LocalPlayerUI.primaryUI;
        if (game == null || game.World != null || game.IsStartingGame ||
            connection == null || connection.CurrentMode != ProtocolManager.NetworkType.None ||
            PlatformApplicationManager.IsRestartRequired || PlatformApplicationManager.isRestarting ||
            ui == null || ui.xui == null)
            return null;

        var windows = ui.windowManager;
        string? modal = windows?.GetModalWindow()?.Id;
        return modal != null && windows!.IsWindowOpen(modal) && IsMenuPage(modal) ? ui : null;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
