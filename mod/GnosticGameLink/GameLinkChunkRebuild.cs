using MapEditor.Core.GameLink;
using UnityEngine;

namespace GnosticGameLink;

/// <summary>Resets selected save chunks through the game's region and generation APIs.</summary>
internal static class GameLinkChunkRebuild
{
    public static GameLinkRebuildArea.Footprint[] Prefabs(IChunkProvider provider)
    {
        var prefabs = new List<PrefabInstance>();
        provider.GetDynamicPrefabDecorator()?.GetAllPrefabs(prefabs);
        return prefabs.Select(FootprintOf).ToArray();
    }

    /// <summary>The blocks that <paramref name="prefab"/> covers on the map.</summary>
    public static GameLinkRebuildArea.Footprint FootprintOf(PrefabInstance prefab)
    {
        var start = prefab.boundingBoxPosition;
        var end = start + prefab.boundingBoxSize;
        return new GameLinkRebuildArea.Footprint(start.x, start.z, end.x, end.z);
    }

    public static int Run(GameManager game, World world, EntityPlayerLocal player, GameLinkRebuildRequest request,
        GameLinkRebuildArea.Footprint[] previousPrefabs)
    {
        var cache = world.ChunkCache;
        if (cache.ChunkProvider is not ChunkProviderGenerateWorld provider || provider.m_RegionFileManager == null ||
            !world.GetWorldExtent(out var min, out var max))
            return 0;

        // The editor's changed chunks, without those outside the world, and whole POIs the game has loaded on them.
        var bounds = new GameLinkRebuildArea.Footprint(min.x, min.z, max.x, max.z);
        var positions = GameLinkRebuildArea.Grow(request.Chunks, bounds, previousPrefabs.Concat(Prefabs(provider)));
        if (positions.Count == 0) return 0;

        var keys = new HashSetLong();
        foreach (var (x, z) in positions) keys.Add(WorldChunkCache.MakeChunkKey(x, z));
        long centre = Key(World.worldToBlockPos(new Vector3(request.X, 0, request.Z)));
        if (player.AttachedToEntity != null) player.Detach();

        // The game's chunk thread must not load an old chunk from the save, or make a chunk of a POI, while the rebuild
        // removes and makes the chunks.
        var pause = System.Diagnostics.Stopwatch.StartNew();
        bool paused = PauseChunkThread(provider);
        bool generated = true;
        try
        {
            // Remove live instances before generation can add the new prefab entities.
            var entities = world.Entities.list
                .Where(entity => entity is not EntityPlayer &&
                    keys.Contains(Key(World.worldToBlockPos(entity.GetPosition()))))
                .ToArray();
            foreach (var entity in entities)
                world.RemoveEntity(entity.entityId, EnumRemoveEntityReason.Despawned);

            var removedSleepers = GameLinkVolumes.Remove(world, positions);

            ClearPlayerMarkers(game.GetPersistentPlayerList(), keys);
            LockManager.Instance.ForceUnlockByChunk(keys);

            // Chunk generation places the decorations, so they are made again from the new world files first.
            GameLinkDecorations.Rebuild(world, positions, keys);
            GameLinkLoadedChunks.Unload(world, cache, keys);
            provider.RemoveChunks(keys);

            // Generate loaded chunks in place. The regular provider generates the rest on demand.
            foreach (long key in keys)
            {
                if (key != centre && !cache.ContainsChunkSync(key)) continue;
                GameLinkLoadedChunks.ClearWallIds(cache, key);
                if (!provider.GenerateSingleChunk(cache, key, true)) generated = false;
            }
            world.m_ChunkManager.ResendChunksToClients(keys);
            GameLinkLoadedChunks.ShowWalls(cache, keys);
            GameLinkVolumes.RefreshQuests(world, removedSleepers);
            GameLinkVolumes.ResetPoiTriggers(world, player, positions);
        }
        finally
        {
            if (paused)
            {
                ResumeChunkThread(provider);
                Log.Out($"[Gnostic Game Link] The rebuild paused the game's chunk loading for {pause.ElapsedMilliseconds} ms.");
            }
        }
        if (!generated) return 0;

        player.TeleportToPosition(new Vector3(request.X, -1f, request.Z));
        return keys.Count;
    }

    /// <summary>
    /// Stops the game's chunk thread and waits until it has finished the chunk it is making. Returns false, and stops
    /// nothing, when the game has no running chunk thread (in client mode, or after the thread failed).
    /// </summary>
    private static bool PauseChunkThread(ChunkProviderGenerateWorld provider)
    {
        var thread = provider.threadInfo;
        if (provider.bClientMode || thread == null || thread.HasTerminated()) return false;
        provider.StopUpdate();
        return true;
    }

    /// <summary>
    /// Starts the chunk thread that <see cref="PauseChunkThread"/> stopped, as the game starts it. It makes the chunks
    /// that the world asked for while it was stopped.
    /// </summary>
    private static void ResumeChunkThread(ChunkProviderGenerateWorld provider) =>
        provider.threadInfo ??= ThreadManager.StartThread("GenerateChunks", null, provider.GenerateChunksThread, null,
            null, null, _useRealThread: true);

    private static void ClearPlayerMarkers(PersistentPlayerList players, HashSetLong keys)
    {
        bool changedBedroll = false;
        foreach (var data in players.Players.Values)
        {
            var claims = data.GetLandProtectionBlocks();
            for (int i = claims.Count - 1; i >= 0; i--)
                if (keys.Contains(Key(claims[i]))) players.RemoveLandProtectionBlock(claims[i]);

            if (!data.HasBedrollPos || !keys.Contains(Key(data.BedrollPos))) continue;
            data.ClearBedroll();
            data.BedrollPos = new Vector3i(0, PersistentPlayerData.cBedrollUnsetY, 0);
            changedBedroll = true;
        }
        if (changedBedroll) players.SavePersistentPlayerData();
    }

    private static long Key(Vector3i block) =>
        WorldChunkCache.MakeChunkKey(World.toChunkXZ(block.x), World.toChunkXZ(block.z));
}
