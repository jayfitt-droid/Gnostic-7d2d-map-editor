namespace MapEditor.Core.GameData;

/// <summary>The prefabs that the editor writes for tunnels: their names, and the folder in LocalPrefabs that holds their files.</summary>
public static class TunnelPrefabs
{
    /// <summary>The start of every piece's name. A hash of the content follows, so one name always stands for the same files.</summary>
    public const string NamePrefix = "gnostic_tunnel_";

    /// <summary>The folder in LocalPrefabs. Files are only added there, because worlds of other projects can use the old ones.</summary>
    public const string FolderName = "GnosticTunnels";

    /// <summary>The files of a piece, in the order they are written. The game finds a prefab by its .tts and .xml.</summary>
    internal static readonly string[] Extensions = [".blocks.nim", ".tts", ".xml"];

    public static bool IsPiece(string? name) => name?.StartsWith(NamePrefix, StringComparison.OrdinalIgnoreCase) == true;

    public static string FolderIn(string localPrefabsDir) => Path.Combine(Path.GetFullPath(localPrefabsDir), FolderName);

    /// <summary>Whether <paramref name="folder"/> has everything the game needs to load a piece.</summary>
    internal static bool HasFiles(string folder, string name) =>
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Extensions.All(e => File.Exists(Path.Combine(folder, name + e)));
}
