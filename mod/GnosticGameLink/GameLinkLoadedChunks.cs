namespace GnosticGameLink;

/// <summary>
/// Does for the loaded rebuilt chunks what the game does when a chunk unloads and loads. The rebuild makes a loaded chunk
/// again in the same chunk object, so the game skips both steps.
/// </summary>
internal static class GameLinkLoadedChunks
{
    /// <summary>
    /// Before the chunks are made again: runs the game's unload steps, except for entities, on each loaded chunk in
    /// <paramref name="keys"/>, in the game's order. This removes the biome particles, the block entities' state (such
    /// as power wires and trader doors), the block models, and the blocks' particle effects (such as hazard fire),
    /// looping sounds and map icons. A step that fails does not stop the others.
    /// </summary>
    public static void Unload(World world, ChunkCluster cache, HashSetLong keys)
    {
        int failures = 0;
        Exception? first = null;
        void Run(Action step)
        {
            try
            {
                step();
            }
            catch (Exception ex)
            {
                failures++;
                first ??= ex;
            }
        }

        foreach (long key in keys)
        {
            if (cache.GetChunkSync(key) is not { } chunk) continue;
            Run(() =>
            {
                if (chunk.biomeParticles != null)
                    foreach (var particles in chunk.biomeParticles) UnityEngine.Object.Destroy(particles);
                chunk.biomeParticles = null;
                chunk.spawnedBiomeParticles = false;
            });
            foreach (var entity in chunk.tileEntities.list.ToArray()) Run(() => entity.OnUnload(world));
            Run(chunk.RemoveBlockEntityTransforms);
            for (int i = 0; i < chunk.m_BlockLayers.Length; i++)
            {
                var layer = chunk.m_BlockLayers[i];
                int y = i * 4;
#if GAME2
                if (layer != null) Run(() => layer.OnUnload(world, 0, chunk.X * 16, y, chunk.Z * 16));
#else
                if (layer != null) Run(() => layer.OnUnload(world, chunk.X * 16, y, chunk.Z * 16));
#endif
            }
        }
        if (first != null)
            Log.Warning($"[Gnostic Game Link] The rebuild could not unload {failures} parts of the old rebuilt chunks: {first.Message}");
    }

    /// <summary>
    /// Clears the wall volume IDs of the loaded chunk <paramref name="key"/> just before it is made again. The game's
    /// chunk reset keeps them, and they can name removed volumes. The game's chunk thread can load a chunk at any time,
    /// so this runs for each chunk right before it is made again.
    /// </summary>
    public static void ClearWallIds(ChunkCluster cache, long key) => cache.GetChunkSync(key)?.wallVolumes.Clear();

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
