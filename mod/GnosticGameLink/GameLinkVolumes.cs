using PrefabVolumes;
using static MapEditor.Core.GameLink.GameLinkRebuildArea;

namespace GnosticGameLink;

/// <summary>
/// Removes the sleeper, trigger and wall volumes that old POIs leave in rebuilt chunks. The game keeps these volumes
/// in world-wide lists apart from the chunks, and gives an old volume to any new POI volume with the same bounds.
/// </summary>
internal static class GameLinkVolumes
{
    /// <summary>
    /// Removes the volumes in <paramref name="chunks"/> that no POI of the loaded layout has at the same bounds, and
    /// despawns the sleeping enemies of those sleeper volumes. A sleeper or trigger volume goes when it touches the
    /// chunks. A wall volume goes only when it lies wholly in them, because a chunk that lists a missing wall volume
    /// never gets its walls. The game resets the volumes that stay when it removes the chunks.
    /// </summary>
    public static void Remove(World world, ISet<(int X, int Z)> chunks)
    {
        try
        {
            var owners = world.ChunkCache.ChunkProvider.GetDynamicPrefabDecorator();
            var allSleepers = new List<(int, SleeperVolume)>();
            world.GetAllSleeperVolumes(allSleepers);
            List<(int, TriggerVolume)> allTriggers;
            lock (world.triggerVolumes)
                allTriggers = world.triggerVolumes.Select(pair => (pair.Key, pair.Value)).ToList();

            var sleepers = allSleepers.Where(volume => IsOld(owners, PrefabVolumeAbs.EVolumeType.Sleeper,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks, ChunkOverlap.Part)).ToArray();
            var triggers = allTriggers.Where(volume => IsOld(owners, PrefabVolumeAbs.EVolumeType.Trigger,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks, ChunkOverlap.Part)).ToArray();
            var walls = world.GetAllWallVolumes().Where(volume => IsOld(owners, PrefabVolumeAbs.EVolumeType.Wall,
                volume.Item2.BoxMin, volume.Item2.BoxMax, chunks, ChunkOverlap.Whole)).ToArray();

            // Change the lists only after everything is found, so that a failure leaves them as they were.
            foreach (var (_, volume) in sleepers) volume.DespawnAndReset(world);
            lock (world.sleeperVolumes)
                foreach (var (id, volume) in sleepers)
                {
                    world.sleeperVolumes.Remove(id);
                    world.sleeperVolumeMap.Remove(new VolumeKey(volume));
                }
            lock (world.triggerVolumes)
                foreach (var (id, volume) in triggers)
                {
                    world.triggerVolumes.Remove(id);
                    world.triggerVolumeMap.Remove(new VolumeKey(volume));
                }
            foreach (var (id, _) in walls) world.RemoveWallVolumeAt(id);

            Log.Out($"[Gnostic Game Link] The rebuild removed {sleepers.Length} sleeper volumes, {triggers.Length} " +
                $"trigger volumes and {walls.Length} wall volumes of old POIs.");
        }
        catch (Exception ex)
        {
            Log.Warning($"[Gnostic Game Link] The rebuild could not remove the volumes of old POIs: {ex.Message}");
        }
    }

    /// <summary>
    /// Whether a volume lies in <paramref name="chunks"/> at least as much as <paramref name="least"/> and no POI of the
    /// loaded layout has a volume of that type at the same bounds.
    /// </summary>
    private static bool IsOld(DynamicPrefabDecorator? owners, PrefabVolumeAbs.EVolumeType type, Vector3i min,
        Vector3i max, ISet<(int X, int Z)> chunks, ChunkOverlap least) =>
        Overlap(new Footprint(min.x, min.z, max.x, max.z), chunks) >= least &&
        owners?.FindVolumeOwner(type, min, max) == null;
}
