using MapEditor.Core.GameLink;

namespace GnosticGameLink;

public sealed partial class GameLinkMod
{
    private static async Task<string> ReadPoisAsync(World world, string id)
    {
        if (world.ChunkCache.ChunkProvider.GetDynamicPrefabDecorator() is not { } decorator)
            return GameLinkReply.Error("not_ready", "The world POIs are not available.");

        var pois = new List<GameLinkPoi>();
        foreach (var instance in WorldPrefabs(decorator))
        {
            if (instance.prefab is not { } prefab) continue;
            var origin = instance.boundingBoxPosition;
            var size = instance.boundingBoxSize;
            pois.Add(new GameLinkPoi(prefab.PrefabName, origin.x, origin.y, origin.z, instance.rotation & 3,
                size.x, size.y, size.z, prefab.yOffset));
        }
        string text = GameLinkPoiFile.Format(pois);
        string path = GameLinkPoiFile.PathFor(GameLinkProtocol.RequestDirectory, id);
        try
        {
            await Task.Run(() => GameLinkPoiFile.Write(path, text)).ConfigureAwait(false);
            return GameLinkReply.PoisSaved(pois.Count);
        }
        catch
        {
            GameLinkPoiFile.Delete(path);
            throw;
        }
    }
}
