using MapEditor.Core.GameData;
using MapEditor.Core.Model;

namespace MapEditor.Core.GameLink;

/// <summary>A placed POI and the centre of its rotated footprint in world coordinates.</summary>
public readonly record struct GameLinkWaypoint(string Name, int X, int Z);

/// <summary>The player in north-up map coordinates, with a clockwise heading from north.</summary>
public readonly record struct GameLinkPlayerMarker(double MapX, double MapY, float Yaw);

/// <summary>The status-bar plug's connection and world match.</summary>
public enum GameLinkIndicatorState { Disconnected, OtherWorld, ThisWorld, Incompatible }

/// <summary>The status-bar plug's state and the text that explains it.</summary>
public readonly record struct GameLinkIndicator(GameLinkIndicatorState State, string Text);

/// <summary>Relates Game Link's world and positions to the editor's map.</summary>
public static class GameLinkWorld
{
    /// <summary>The world folder name the game reports, without the parent path.</summary>
    public static string? ExportName(string? exportFolder)
    {
        if (exportFolder is null) return null;
        string name = Path.GetFileName(exportFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return name is "" or "." or ".." ? null : name;
    }

    /// <summary>Checks the game world against the folder this world was written to.</summary>
    public static bool Matches(string? exportFolder, string gameWorld) =>
        ExportName(exportFolder) is { } name && string.Equals(name, gameWorld, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the game answered, but its mod is too old or does not match this editor's session.</summary>
    public static bool IsModMismatch(GameLinkError error) =>
        error is GameLinkError.UnsupportedProtocol or GameLinkError.InvalidToken;

    /// <summary>Explains a mod mismatch, or returns null for any other error.</summary>
    public static string? ModMismatchText(GameLinkError error, int gameMajorVersion = 3) => error switch
    {
        GameLinkError.UnsupportedProtocol =>
            $"Game Link connected, but the mod is older than this editor needs. Install {GameLinkInstallation.PackageName(gameMajorVersion)}.",
        GameLinkError.InvalidToken =>
            "Game Link could not verify the session: restart the game or install the mod that matches this editor.",
        _ => null,
    };

    /// <summary>
    /// Describes the latest game status for the editor's status-bar plug. <paramref name="error"/> is the error of
    /// the status reply, which is used only when there is no status.
    /// </summary>
    public static GameLinkIndicator Indicator(string? exportFolder, GameLinkStatus? status,
        GameLinkError error = GameLinkError.None, int gameMajorVersion = 3, string? wrongBuildMessage = null)
    {
        if (status is null)
            return ModMismatchText(error, gameMajorVersion) is { } mismatch
                ? new(GameLinkIndicatorState.Incompatible, mismatch)
                : new(GameLinkIndicatorState.Disconnected, wrongBuildMessage ?? "Game Link disconnected");

        const string connected = "Game Link connected: ";
        return status switch
        {
            { State: GameLinkState.Menu } => new(GameLinkIndicatorState.OtherWorld, connected + "the game is at the main menu."),
            { State: GameLinkState.Loading } => new(GameLinkIndicatorState.OtherWorld, connected + "the game is loading."),
            { State: GameLinkState.Remote } or { Hosting: false } =>
                new(GameLinkIndicatorState.OtherWorld, connected + "you joined another player's game."),
            _ when ExportName(exportFolder) is null =>
                new(GameLinkIndicatorState.OtherWorld, connected + "export this world to compare it with the game."),
            _ when !Matches(exportFolder, status.World) =>
                new(GameLinkIndicatorState.OtherWorld, connected + $"the game has '{status.World}' loaded, not this world."),
            { State: GameLinkState.Ready } => new(GameLinkIndicatorState.ThisWorld, connected + "the game has this world loaded."),
            { State: GameLinkState.Dead } => new(GameLinkIndicatorState.ThisWorld, connected + "the player is dead in this world."),
            _ => new(GameLinkIndicatorState.OtherWorld, connected + "the game is not ready."),
        };
    }

    /// <summary>The local player on this map, when the game has its exported world open.</summary>
    public static GameLinkPlayerMarker? PlayerMarker(string? exportFolder, int size, GameLinkStatus status)
    {
        if (status is not { State: GameLinkState.Ready, Hosting: true, Player: { } player } ||
            !Matches(exportFolder, status.World)) return null;

        int half = size / 2;
        double x = half + (double)player.X;
        double y = size - (half + (double)player.Z);
        return x >= 0 && x <= size && y >= 0 && y <= size && float.IsFinite(player.Yaw)
            ? new(x, y, player.Yaw)
            : null;
    }

    /// <summary>The POI at the clicked world coordinates, using the same footprint as the map.</summary>
    public static PrefabInstance? PoiAt(World world, int x, int z, PrefabLibrary prefabs, bool includeGroupParts = false) =>
        WorldQuery.PrefabAt(world, x, z, prefabs,
            info => info is { IsStreetTile: false, IsPart: false, IsInternal: false }, includeGroupParts);

    /// <summary>The POI and the centre to send to the game for a temporary waypoint.</summary>
    public static GameLinkWaypoint? WaypointAt(World world, int x, int z, PrefabLibrary prefabs)
    {
        var prefab = PoiAt(world, x, z, prefabs);
        if (prefab is null || !GameLinkProtocol.IsPrefabName(prefab.Name) || prefabs.Find(prefab.Name) is not { } info) return null;
        var (width, depth) = info.Footprint(prefab.Rotation);
        return new(prefab.Name, prefab.Position.X + width / 2, prefab.Position.Z + depth / 2);
    }
}
