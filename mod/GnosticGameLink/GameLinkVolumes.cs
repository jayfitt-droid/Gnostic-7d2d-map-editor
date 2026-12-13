#if !GAME2
using PrefabVolumes;
#endif
using static MapEditor.Core.GameLink.GameLinkRebuildArea;

namespace GnosticGameLink;

/// <summary>
/// Resets the sleeper, trigger and wall volumes and the POI trigger data in rebuilt chunks. The game keeps the volumes
/// in world-wide lists apart from the chunks, and gives an old volume to any new POI volume with the same bounds.
/// </summary>
internal static partial class GameLinkVolumes
{
#if !GAME2
    /// <summary>
    /// Removes the volumes that <see cref="RemovesVolume"/> selects in <paramref name="chunks"/>, and despawns the
    /// sleeping enemies of the removed sleeper volumes. The chunk generation then makes the volumes of the new POIs
    /// from the new world files. The game resets the volumes that stay when it removes the chunks.
    /// </summary>
    /// <returns>The removed sleeper volumes, which active quests can still hold.</returns>
    public static HashSet<SleeperVolume> Remove(World world, ISet<(int X, int Z)> chunks)
    {
        var removed = new HashSet<SleeperVolume>();
        try
        {
            if (world.ChunkCache.ChunkProvider.GetDynamicPrefabDecorator() is not { } owners)
            {
                Log.Warning("[Gnostic Game Link] The rebuild removed no sleeper, trigger or wall volumes: the game has no list of POIs.");
                return removed;
            }
            var allSleepers = new List<(int, SleeperVolume)>();
            world.GetAllSleeperVolumes(allSleepers);
            List<(int, TriggerVolume)> allTriggers;
            lock (world.triggerVolumes)
                allTriggers = world.triggerVolumes.Select(pair => (pair.Key, pair.Value)).ToList();

            var sleepers = allSleepers.Where(volume => Removes(owners, PrefabVolumeAbs.EVolumeType.Sleeper,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks)).ToArray();
            var triggers = allTriggers.Where(volume => Removes(owners, PrefabVolumeAbs.EVolumeType.Trigger,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks)).ToArray();
            var walls = world.GetAllWallVolumes().Where(volume => Removes(owners, PrefabVolumeAbs.EVolumeType.Wall,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks)).ToArray();

            // Change the lists only after everything is found, so that a failure leaves them as they were.
            foreach (var (_, volume) in sleepers) volume.DespawnAndReset(world);
            lock (world.sleeperVolumes)
                foreach (var (id, volume) in sleepers)
                {
                    world.sleeperVolumes.Remove(id);
                    world.sleeperVolumeMap.Remove(new VolumeKey(volume));
                    volume.PrefabInstance?.sleeperVolumes.Remove(volume);
                    removed.Add(volume);
                }
            lock (world.triggerVolumes)
                foreach (var (id, volume) in triggers)
                {
                    world.triggerVolumes.Remove(id);
                    world.triggerVolumeMap.Remove(new VolumeKey(volume));
                    volume.PrefabInstance?.triggerVolumes.Remove(volume);
                }
            foreach (var (id, volume) in walls)
            {
                world.RemoveWallVolumeAt(id);
                volume.PrefabInstance?.wallVolumes.Remove(volume);
            }

            Log.Out($"[Gnostic Game Link] The rebuild removed {sleepers.Length} sleeper volumes, {triggers.Length} " +
                $"trigger volumes and {walls.Length} wall volumes in the rebuilt chunks.");
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not remove the volumes in the rebuilt chunks: {ex.Message}");
        }
        return removed;
    }
#endif

    /// <summary>
    /// After the chunks are made again: points the active "clear" quests that hold <paramref name="removed"/> volumes
    /// at the new volumes of their POI, as when such a quest starts. A quest whose POI has no new volumes yet keeps the
    /// removed ones until the save is loaded again.
    /// </summary>
    public static void RefreshQuests(World world, HashSet<SleeperVolume> removed)
    {
        if (removed.Count == 0 || QuestEventManager.Current is not { } quests) return;
        try
        {
            var decorator = world.ChunkCache.ChunkProvider.GetDynamicPrefabDecorator();
            foreach (var entry in quests.SleeperVolumeUpdateDictionary.ToArray())
            {
                // The game's setup expects a POI at the quest's position.
                if (!entry.Value.SleeperVolumes.Any(removed.Contains) ||
                    decorator?.GetPrefabFromWorldPos((int)entry.Key.x, (int)entry.Key.z) == null)
                    continue;
                var fresh = new SleeperEventData();
                fresh.SetupData(entry.Key);
                if (fresh.SleeperVolumes.Count == 0) continue;

                fresh.EntityList.AddRange(entry.Value.EntityList);
                foreach (var volume in entry.Value.SleeperVolumes) quests.SleeperVolumePositionRemoved(volume.Center);
                quests.SleeperVolumeUpdateDictionary[entry.Key] = fresh;
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not update the active quests in the rebuilt chunks: {ex.Message}");
        }
    }

    /// <summary>
    /// After the chunks are made again: removes the game's trigger data of each POI that touches
    /// <paramref name="chunks"/>, which holds the old chunks' block triggers and volumes. The game reads the triggers
    /// of the player's POI again at once, so that a trigger the player uses now works, and checks the player's POI again
    /// on its next tick, as the new ground can put the player in a different POI.
    /// </summary>
    public static void ResetPoiTriggers(World world, EntityPlayer player, ISet<(int X, int Z)> chunks)
    {
        try
        {
            var manager = world.triggerManager;
            foreach (var poi in manager.PrefabDataDict.Keys.Where(poi => Touches(poi, chunks)).ToArray())
            {
                manager.RemoveFromUpdateList(poi);
                manager.RemovePrefabData(poi);
            }
            if (player.prefab != null && Touches(player.prefab, chunks))
            {
                manager.AddPrefabData(player.prefab, player.entityId);
                player.lastTimePrefabChecked = 0f;
            }
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not reset the POI triggers in the rebuilt chunks: {ex.Message}");
        }
    }

#if !GAME2
    private static bool Removes(DynamicPrefabDecorator owners, PrefabVolumeAbs.EVolumeType type, Vector3i min,
        Vector3i max, ISet<(int X, int Z)> chunks) =>
        RemovesVolume(new Footprint(min.x, min.z, max.x, max.z), chunks, type == PrefabVolumeAbs.EVolumeType.Wall,
            () => owners.FindVolumeOwner(type, min, max) != null);
#endif

    private static bool Touches(PrefabInstance poi, ISet<(int X, int Z)> chunks) =>
        Overlap(GameLinkChunkRebuild.FootprintOf(poi), chunks) != ChunkOverlap.None;
}
