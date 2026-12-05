namespace MapEditor.Core.GameLink;

/// <summary>The pending game position for each world, ordered from oldest to newest.</summary>
internal static class GameLinkShowFile
{
    private const int MaxWorlds = 16;

    internal static void Replace(List<GameLinkPin> requests, GameLinkPin request)
    {
        requests.RemoveAll(old => string.Equals(old.World, request.World, StringComparison.OrdinalIgnoreCase));
        requests.Add(request);
        if (requests.Count > MaxWorlds)
            requests.RemoveRange(0, requests.Count - MaxWorlds);
    }

    internal static GameLinkPin? Take(List<GameLinkPin> requests, string worldKey)
    {
        int index = requests.FindIndex(request => GameLinkPinFile.WorldKey(request.World) == worldKey);
        if (index < 0) return null;
        var request = requests[index];
        requests.RemoveAt(index);
        return request;
    }
}
