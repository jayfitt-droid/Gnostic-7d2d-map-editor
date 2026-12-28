using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;
using MapEditor.Core.Ops;

namespace MapEditor.Core.GameLink;

public static class GameLinkWorldExport
{
    /// <summary>
    /// Adds changed chunks to the pending rebuild list before writing the world. If the list cannot be saved,
    /// the export still runs and returns the error from the list. A finished write also ends the folder's "restored"
    /// note (#838). The files of <paramref name="tunnels"/> are written before anything else: if that fails, neither the
    /// world folder nor the list changes.
    /// </summary>
    public static Task<Exception?> WriteAsync(string folder, World world, WorldWriteOptions options,
        GameInstall? install, GameLinkRebuildPending pending, IReadOnlyCollection<(int X, int Z)>? changes,
        Action<Exception>? logError = null, IReadOnlyList<PlacedTunnel>? tunnels = null)
    {
        var data = install?.UserData ?? GameUserData.Default;
        return WriteAsync(folder, world, options, install, pending, changes,
            data.GeneratedWorldsDir, data.SavesDir, data.ModsDir, logError, tunnels, data.LocalPrefabsDir);
    }

    internal static async Task<Exception?> WriteAsync(string folder, World world, WorldWriteOptions options,
        GameInstall? install, GameLinkRebuildPending pending, IReadOnlyCollection<(int X, int Z)>? changes,
        string generatedWorlds, string savesDir, string? userMods = null, Action<Exception>? logError = null,
        IReadOnlyList<PlacedTunnel>? tunnels = null, string? localPrefabs = null)
    {
        if (tunnels is { Count: > 0 } && localPrefabs is not null) await Task.Run(() => TunnelExport.WriteFiles(tunnels, localPrefabs));
        if (changes is null && GameLinkPlaytest.IsWorldFolder(folder, generatedWorlds, install?.WorldsDir,
            install?.ModsDir, userMods))
        {
            string worldName = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
            changes = await Task.Run(() => GameLinkMapChanges.Find(folder, world, options.Prefabs,
                () => GameInstall.SavedGamesOn(worldName, savesDir).Count > 0));
        }

        Exception? pendingError = null;
        IReadOnlyCollection<(int X, int Z)> added = [];
        try
        {
            if (changes is not null) added = pending.Add(folder, changes);
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            pendingError = ex;
        }

        try
        {
            await Task.Run(() => WorldWriter.Write(world, folder, options));
        }
        catch (Exception ex) when (added.Count != 0 && ex is not (WorldWriteIncompleteException or OperationCanceledException))
        {
            // The writer left the world's files as they were. Earlier exports still need their rebuilds (#594).
            try { pending.UndoAdd(folder, added); }
            catch (Exception cleanupError) { Log(cleanupError); }
            throw;
        }

        // A note that stays only offers a rebuild that isn't necessary.
        try { pending.ForgetRestored(folder); }
        catch (Exception ex) when (FileErrors.IsWriteError(ex)) { Log(ex); }
        return pendingError;

        void Log(Exception error)
        {
            try
            {
                if (logError is null) System.Diagnostics.Trace.TraceError(error.ToString());
                else logError(error);
            }
            catch (Exception) { /* A failed log must not change the result of the export. */ }
        }
    }
}
