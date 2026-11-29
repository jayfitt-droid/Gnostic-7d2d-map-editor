namespace GnosticGameLink;

/// <summary>
/// Does for the loaded rebuilt chunks what the game does when a chunk unloads and loads. The rebuild makes a loaded chunk
/// again in the same chunk object, so the game skips both steps.
/// </summary>
internal static class GameLinkLoadedChunks
{
    /// <summary>
    /// Before the chunks are made again: runs the game's block-unload step on each loaded chunk in
    /// <paramref name="keys"/>, which removes the blocks' particle effects (such as hazard fire), looping sounds and map
    /// icons, and clears the chunk's wall volume IDs, which the game's chunk reset keeps.
    /// </summary>
    public static void Unload(World world, ChunkCluster cache, HashSetLong keys)
    {
        var chunks = keys.Select(key => cache.GetChunkSync(key)).Where(chunk => chunk != null).ToArray();
        foreach (var chunk in chunks) chunk.wallVolumes.Clear();
        try
        {
            foreach (var chunk in chunks)
                for (int i = 0; i < chunk.m_BlockLayers.Length; i++)
                    chunk.m_BlockLayers[i]?.OnUnload(world, chunk.X * 16, i * 4, chunk.Z * 16);
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not remove the old block effects in the rebuilt chunks: {ex.Message}");
        }
    }

    /// <summary>
    /// After the chunks are made again: makes the wall colliders of each shown chunk in <paramref name="keys"/> again from
    /// its new wall volumes. The game makes them only when it shows a different chunk object.
    /// </summary>
    public static void ShowWalls(ChunkCluster cache, HashSetLong keys)
    {
        try
        {
            foreach (long key in keys)
            {
                if (!cache.DisplayedChunkGameObjects.TryGetValue(key, out var shown) || shown.chunk == null ||
                    shown.chunk != cache.GetChunkSync(key))
                    continue;
                shown.RemoveWallVolumes();
                // Unity destroys the old colliders only at the end of the frame, so the new ones need a new parent.
                shown.wallVolumesParentT = null;
                shown.wallVolumes = null;
                if (shown.chunk.GetWallVolumes().Count > 0)
                    GameManager.Instance.StartCoroutine(shown.HandleWallVolumes(shown.chunk, cache));
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not make the walls in the rebuilt chunks again: {ex.Message}");
        }
    }
}
