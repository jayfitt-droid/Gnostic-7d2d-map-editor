using MapEditor.Core.GameData;
using MapEditor.Core.IO;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameLink;

public static class GameLinkWorldExport
{
    /// <summary>
    /// Adds changed chunks to the pending rebuild list before writing the world. If the list cannot be saved,
    /// the export still runs and returns the error from the list.
    /// </summary>
    public static Task<Exception?> WriteAsync(string folder, World world, WorldWriteOptions options,
        GameInstall? install, GameLinkRebuildPending pending, IReadOnlyCollection<(int X, int Z)>? changes)
    {
        var data = install?.UserData ?? GameUserData.Default;
        return WriteAsync(folder, world, options, install, pending, changes,
            data.GeneratedWorldsDir, data.SavesDir, data.ModsDir);
    }

    internal static async Task<Exception?> WriteAsync(string folder, World world, WorldWriteOptions options,
        GameInstall? install, GameLinkRebuildPending pending, IReadOnlyCollection<(int X, int Z)>? changes,
        string generatedWorlds, string savesDir, string? userMods = null)
    {
        if (install is { GameLinkSupported: false })
        {
            await Task.Run(() => WorldWriter.Write(world, folder, options));
            return null;
        }

        if (changes is null && GameLinkPlaytest.IsWorldFolder(folder, generatedWorlds, install?.WorldsDir,
            install?.ModsDir, userMods))
        {
            string worldName = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)));
            changes = await Task.Run(() => GameLinkMapChanges.Find(folder, world, options.Prefabs,
                () => GameInstall.SavedGamesOn(worldName, savesDir).Count > 0));
        }

        Exception? pendingError = null;
        try
        {
            if (changes is not null) pending.Add(folder, changes);
        }
        catch (Exception ex) when (FileErrors.IsWriteError(ex))
        {
            pendingError = ex;
        }

        await Task.Run(() => WorldWriter.Write(world, folder, options));
        return pendingError;
    }
}
